using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows.Media.Imaging;

namespace Divi;

/// <summary>
/// Sharper covers for songs whose player gives Windows only a small one (Spotify gives 300 pixels).
/// Looked up by title and artist on Apple's iTunes search, only while the "HD covers" switch is on.
/// A cover is used only when title and artist match; otherwise the player's own stays.
/// Nothing is saved on the PC: a cover is loaded when its song plays, and only the last few stay in memory.
/// </summary>
internal static class HdCovers
{
    public const int Size = 1000;
    /// <summary>Covers kept in memory for going back a song or repeating one: about 3 MB.</summary>
    internal const int Kept = 10;
    /// <summary>Tests put their own here.</summary>
    internal static HttpClient Web { get; set; } = new() { Timeout = TimeSpan.FromSeconds(10) };
    /// <summary>The covers of the last songs, as downloaded or still on their way, oldest first.</summary>
    private static readonly List<(string Key, Task<byte[]?> Cover)> Recent = [];
    /// <summary>Songs already looked up without a match, while Divi runs.</summary>
    private static readonly HashSet<string> Missing = [];
    /// <summary>Words that make another recording of the song, with another cover.</summary>
    private static readonly string[] Versions =
        ["live", "remix", "mix", "acoustic", "instrumental", "karaoke", "sped", "slowed", "reverb", "cover", "lofi", "8d", "unplugged", "reprise", "edit"];

    static HdCovers() => Web.DefaultRequestHeaders.UserAgent.ParseAdd("Divi/1.0");

    /// <summary>A small square cover, or none. Wide video thumbnails are never swapped for a song cover.</summary>
    public static bool Wanted(BitmapSource? art) =>
        art is null || Math.Max(art.PixelWidth, art.PixelHeight) < 600 && (double)art.PixelWidth / art.PixelHeight < 1.3;

    /// <returns>Null when there is no sure match or no connection: the player's cover stays.</returns>
    public static async Task<BitmapSource?> Find(string title, string artist)
    {
        string key = Key(title, artist);
        Task<byte[]?>? cover;
        lock (Recent)
        {
            if (Missing.Contains(key)) return null;
            // The player often tells of a song several times in a row: they all wait for the one download.
            int at = Recent.FindIndex(r => r.Key == key);
            cover = at < 0 ? Load(title, artist) : Recent[at].Cover;
            if (at >= 0) Recent.RemoveAt(at);
            Recent.Add((key, cover)); // The last one played stays longest.
            if (Recent.Count > Kept) Recent.RemoveAt(0);
        }
        try
        {
            if (await cover is { } bytes) return Picture(bytes);
            lock (Recent) Missing.Add(key);
        }
        catch (Exception)
        {
            // Offline or a hiccup: the song tries again next time.
        }
        lock (Recent) Recent.RemoveAll(r => r.Cover == cover);
        return null;
    }

    /// <summary>The cover from the web, or null without a sure match.</summary>
    private static async Task<byte[]?> Load(string title, string artist)
    {
        foreach (string country in new[] { RegionInfo.CurrentRegion.TwoLetterISORegionName, "US" }.Distinct())
            if (await Search(title, artist, country) is { } url) return await Web.GetByteArrayAsync(url);
        return null;
    }

    /// <summary>Up to 0.16.10 covers were saved on the PC. They are taken away once, and nothing else is.</summary>
    public static void RemoveSaved(string? folder = null)
    {
        folder ??= Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Divi", "Covers");
        try
        {
            if (!Directory.Exists(folder)) return;
            foreach (string file in Directory.GetFiles(folder, "*.jpg"))
                if (Regex.IsMatch(Path.GetFileName(file), @"^[0-9A-F]{20}\.jpg$")) File.Delete(file);
            if (!Directory.EnumerateFileSystemEntries(folder).Any()) Directory.Delete(folder);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } // The next start tries again.
    }

    /// <summary>The address of the best matching cover, at <see cref="Size"/> pixels.</summary>
    private static async Task<string?> Search(string title, string artist, string country)
    {
        string term = Uri.EscapeDataString($"{Core(title)} {Names(artist).FirstOrDefault()}".Trim());
        using var answer = JsonDocument.Parse(await Web.GetStringAsync(
            $"https://itunes.apple.com/search?term={term}&media=music&entity=song&limit=15&country={country}"));
        return Best(title, artist, answer.RootElement.GetProperty("results").EnumerateArray()
            .Select(r => (Title: Text(r, "trackName"), Artist: Text(r, "artistName"), Art: Text(r, "artworkUrl100"))));
    }

    internal static string? Best(string title, string artist, IEnumerable<(string Title, string Artist, string Art)> found)
    {
        string core = Core(title), whole = Simple(title);
        var names = Names(artist);
        if (core.Length == 0 || names.Count == 0) return null;
        string? best = null;
        int bestScore = -1;
        foreach (var f in found)
        {
            if (!f.Art.Contains("100x100bb") || Core(f.Title) != core) continue;
            var theirs = Names(f.Artist);
            if (!theirs.Any(names.Contains)) continue;
            // Another recording ("Live", "Remix") only if the player's title says so too.
            string other = Simple(f.Title);
            if (Versions.Any(v => HasWord(other, v) && !HasWord(whole, v))) continue;
            int score = (other == whole ? 2 : 0) + (theirs.Contains(names[0]) ? 1 : 0);
            if (score <= bestScore) continue;
            (best, bestScore) = (f.Art.Replace("100x100bb", $"{Size}x{Size}bb"), score);
        }
        return best;
    }

    /// <summary>The name of the song alone: no "(From ...)", " - Remastered" or featured artists.</summary>
    internal static string Core(string title)
    {
        string t = Regex.Replace(title, @"[\(\[].*?[\)\]]", " ");
        int dash = t.IndexOf(" - ", StringComparison.Ordinal);
        if (dash > 0) t = t[..dash];
        t = Regex.Replace(t, @"\b(feat|ft)\b\.?.*$", "", RegexOptions.IgnoreCase);
        return Simple(t);
    }

    internal static List<string> Names(string artists) =>
        Regex.Split(artists, @",|&|;|/|\bx\b|\band\b|\bfeat\b\.?|\bft\b\.?|\bwith\b", RegexOptions.IgnoreCase)
            .Select(Simple).Where(n => n.Length > 0).Distinct().ToList();

    /// <summary>Small letters, no accents, words split by single spaces.</summary>
    private static string Simple(string text)
    {
        var plain = new StringBuilder();
        foreach (char c in text.ToLowerInvariant().Normalize(NormalizationForm.FormD))
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark) plain.Append(c);
        return Regex.Replace(plain.ToString(), @"[^\p{L}\p{N}]+", " ").Trim();
    }

    private static bool HasWord(string text, string word) => $" {text} ".Contains($" {word} ", StringComparison.Ordinal);

    private static string Text(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";

    private static string Key(string title, string artist) =>
        Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(Simple(title) + "|" + Simple(artist))))[..20];

    /// <summary>A picture at its own size, but never larger than <see cref="Size"/> pixels high.</summary>
    internal static BitmapSource? Picture(byte[] bytes)
    {
        try
        {
            var frame = BitmapFrame.Create(new MemoryStream(bytes), BitmapCreateOptions.DelayCreation, BitmapCacheOption.None);
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            if (frame.PixelHeight > Size) image.DecodePixelHeight = Size;
            image.StreamSource = new MemoryStream(bytes);
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch (Exception e) when (e is NotSupportedException or FileFormatException or ArgumentException or InvalidOperationException) { return null; }
    }
}
