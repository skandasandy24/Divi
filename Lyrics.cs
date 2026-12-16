using System.Globalization;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Divi;

/// <param name="At">When it is sung. Zero for all lines if the times are not known.</param>
public sealed record LyricLine(TimeSpan At, string Text);

/// <param name="Timed">Whether the lines know when they are sung.</param>
/// <param name="Original">The same song in its own script, if that is not English letters.</param>
public sealed record SongLyrics(bool Timed, IReadOnlyList<LyricLine> Lines, IReadOnlyList<LyricLine>? Original = null);

/// <summary>
/// Looks songs up on lrclib.net, a free collection of lyrics that needs no account. It is told the
/// song and artist, and nothing is sent unless the user turned lyrics on. Nothing is stored on disk.
/// </summary>
public sealed partial class LyricsFinder
{
    private sealed record Found(string Title, string Artist, double Seconds, string? Timed, string? Plain);

    private static readonly HttpClient Web = new() { BaseAddress = new("https://lrclib.net/"), Timeout = TimeSpan.FromSeconds(15) };
    private readonly Dictionary<string, SongLyrics?> _known = [];

    static LyricsFinder() => Web.DefaultRequestHeaders.UserAgent.ParseAdd("Divi/1.0");

    /// <returns>Null if there are none. Throws <see cref="HttpRequestException"/> or <see cref="TaskCanceledException"/> without a connection.</returns>
    public async Task<SongLyrics?> Find(string title, string artist, TimeSpan length)
    {
        string key = $"{title}\n{artist}\n{length.TotalSeconds:F0}";
        if (_known.TryGetValue(key, out var known)) return known;

        string name = Clean(title), first = Names().Split(artist)[0].Trim();
        var all = new List<Found>();
        foreach (string query in new[]
        {
            $"track_name={Uri.EscapeDataString(title)}&artist_name={Uri.EscapeDataString(first)}",
            $"track_name={Uri.EscapeDataString(name)}&artist_name={Uri.EscapeDataString(first)}",
            $"q={Uri.EscapeDataString($"{name} {first}")}",
            $"track_name={Uri.EscapeDataString(name)}",
        }.Distinct())
        {
            all.AddRange((await Search(query)).Where(f => Fits(f, name, artist, length.TotalSeconds)));
            // Arabic and others can't be converted well, so it is worth looking on for a version that somebody wrote.
            if (all.Exists(f => f.Timed is not null && Romanize.EnglishPart(Romanize.Line(f.Timed)) > 0.9)) break;
        }
        // The Japanese dictionary takes a moment to load.
        var best = await Task.Run(() => Choose(all, length.TotalSeconds));
        if (_known.Count > 60) _known.Clear();
        return _known[key] = best;
    }

    private static async Task<List<Found>> Search(string query)
    {
        using var answer = await Web.GetAsync("api/search?" + query);
        answer.EnsureSuccessStatusCode();
        using var json = JsonDocument.Parse(await answer.Content.ReadAsStringAsync());
        var found = new List<Found>();
        foreach (var one in json.RootElement.EnumerateArray())
            found.Add(new(Text("trackName", one) ?? "", Text("artistName", one) ?? "",
                one.TryGetProperty("duration", out var d) && d.ValueKind == JsonValueKind.Number ? d.GetDouble() : 0, Text("syncedLyrics", one), Text("plainLyrics", one)));
        return found;

        static string? Text(string name, JsonElement from) =>
            from.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String && value.GetString() is { Length: > 0 } text ? text : null;
    }

    /// <summary>The same song and not another version: the times have to match the recording that is playing.</summary>
    private static bool Fits(Found found, string name, string artist, double seconds)
    {
        if (found.Timed is null && found.Plain is null) return false;
        string theirs = Key(Clean(found.Title)), ours = Key(name);
        if (theirs == "" || ours == "") return false;
        bool sameName = theirs == ours;
        if (!sameName && (Math.Min(theirs.Length, ours.Length) < 4 || !theirs.Contains(ours) && !ours.Contains(theirs))) return false;
        bool sameLength = seconds > 0 && Math.Abs(found.Seconds - seconds) <= 3;
        bool sameArtist = Names().Split(artist).Any(a => Key(a) is { Length: > 1 } k && Key(found.Artist).Contains(k));
        return sameLength && (sameArtist || sameName) || sameArtist && seconds <= 0;
    }

    private static SongLyrics? Choose(List<Found> all, double seconds)
    {
        // The artist's own entry is first in the list, and sorting keeps that order for equal lengths.
        var timed = all.Where(f => f.Timed is not null).OrderBy(f => Math.Abs(f.Seconds - seconds)).Select(f => Timed(f.Timed!)).Where(l => l.Count > 2).ToList();
        // Some stop after the first verse. Those are only used if there is nothing better.
        if (timed.Where(l => l[^1].At.TotalSeconds > seconds * 0.6).ToList() is { Count: > 0 } whole) timed = whole;
        if (Pick(timed) is { } best) return new(true, WithIntro(best.Shown), best.Original is { } own ? WithIntro(own) : null);
        var plain = all.Where(f => f.Plain is not null).Select(f => f.Plain!.Split('\n').Select(t => new LyricLine(default, t.Trim())).Where(l => l.Text != "").ToList()).Where(l => l.Count > 2).ToList();
        return Pick(plain) is { } words ? new(false, words.Shown, words.Original) : null;
    }

    /// <summary>Best is a version that somebody wrote in English letters. But it must be the song, not its translation.</summary>
    private static (List<LyricLine> Shown, List<LyricLine>? Original)? Pick(List<List<LyricLine>> versions)
    {
        if (versions.Count == 0) return null;
        var english = versions.Find(v => Romanize.EnglishPart(All(v)) > 0.985);
        var own = versions.Find(v => Romanize.EnglishPart(All(v)) <= 0.985);
        if (own is null) return (english!, null);
        var texts = Romanize.Song([.. own.Select(l => l.Text)]);
        var converted = own.Select((l, i) => l with { Text = texts[i] }).ToList();
        bool readable = Romanize.EnglishPart(All(converted)) > 0.9;
        if (english is null) return readable ? (converted, own) : (own, null);

        // Lines that are English in the original too would make a translation look like the song.
        var same = own.Where(l => Romanize.EnglishPart(l.Text) == 1).Select(l => l.Text.ToLowerInvariant()).ToHashSet();
        string written = All(english.Where(l => !same.Contains(l.Text.ToLowerInvariant())));
        string said = All(converted.Where(l => !same.Contains(l.Text.ToLowerInvariant())));
        // Even without vowels, Windows' version of Arabic tells whether these are the same words.
        bool isSong = Alike(written, readable ? said : Scripts.ByWindows(said)) >= 0.45;
        return isSong ? (english, own) : readable ? (converted, own) : (own, null);

        static string All(IEnumerable<LyricLine> lines) => string.Join(' ', lines.Select(l => l.Text));
    }

    /// <summary>How many pairs of consonants two texts share, 0 to 1. Two spellings of the same words share many.</summary>
    internal static double Alike(string one, string other)
    {
        var (a, b) = (Pairs(one), Pairs(other));
        int all = a.Values.Sum() + b.Values.Sum();
        return all == 0 ? 0 : 2.0 * a.Sum(p => Math.Min(p.Value, b.GetValueOrDefault(p.Key))) / all;

        static Dictionary<string, int> Pairs(string text)
        {
            var letters = text.ToLowerInvariant().Where(c => c is >= 'a' and <= 'z' && !"aeiouhwy".Contains(c)).ToArray();
            var pairs = new Dictionary<string, int>();
            for (int i = 1; i < letters.Length; i++)
            {
                string pair = $"{letters[i - 1]}{letters[i]}";
                pairs[pair] = pairs.GetValueOrDefault(pair) + 1;
            }
            return pairs;
        }
    }

    internal static List<LyricLine> Timed(string text)
    {
        var lines = new List<LyricLine>();
        foreach (string line in text.Split('\n'))
        {
            var stamps = Stamp().Matches(line);
            if (stamps.Count == 0) continue;
            string words = InnerStamp().Replace(Stamp().Replace(line, ""), "").Trim();
            foreach (Match stamp in stamps)
                lines.Add(new(TimeSpan.FromSeconds(int.Parse(stamp.Groups[1].Value) * 60 + double.Parse(stamp.Groups[2].Value.Replace(':', '.'), CultureInfo.InvariantCulture)), words));
        }
        lines = [.. lines.OrderBy(l => l.At)];
        // Pauses that are noted twice count once.
        for (int i = lines.Count - 1; i > 0; i--) if (lines[i].Text == "" && lines[i - 1].Text == "") lines.RemoveAt(i);
        return lines;
    }

    /// <summary>Something to show before the singing starts.</summary>
    private static List<LyricLine> WithIntro(List<LyricLine> lines) =>
        lines[0].Text != "" && lines[0].At > TimeSpan.FromSeconds(1.5) ? [new(TimeSpan.Zero, ""), .. lines] : lines;

    /// <summary>Without "(From ...)", "feat. ..." and "- Remastered".</summary>
    internal static string Clean(string title)
    {
        string clean = Extras().Replace(title, "").Trim(' ', '-', '|', '"');
        return clean == "" ? title : clean;
    }

    /// <summary>Letters only. Accents don't count, but the vowel signs of Indian scripts do.</summary>
    private static string Key(string text) => new([.. text.ToLowerInvariant().Normalize(NormalizationForm.FormD).Where(c => char.IsLetterOrDigit(c) || c is >= '\u0900' and < '\u0D80')]);

    [GeneratedRegex(@"\[(\d{1,3}):(\d{1,2}(?:[.:]\d{1,3})?)\]")] private static partial Regex Stamp();
    [GeneratedRegex(@"<\d{1,3}:\d{1,2}(?:[.:]\d{1,3})?>")] private static partial Regex InnerStamp();
    [GeneratedRegex(@"\s*[\(\[][^\)\]]*[\)\]]|\s+-\s+.*$|\s+(?:feat|ft)\.?\s.*$|\s*\|.*$", RegexOptions.IgnoreCase)] private static partial Regex Extras();
    [GeneratedRegex(@"\s*[,;&/]\s*|\s+(?:feat|ft)\.?\s+|\s+x\s+", RegexOptions.IgnoreCase)] private static partial Regex Names();
}
