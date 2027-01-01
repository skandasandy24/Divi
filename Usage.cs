using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Divi;

/// <param name="Used">0 to 100.</param>
/// <param name="Minutes">How long the limit's period is.</param>
/// <param name="Resets">When it starts over, if known.</param>
public sealed record AppLimit(double Used, double Minutes, DateTime? Resets)
{
    public string Name => Minutes >= 1440 ? $"{Math.Round(Minutes / 1440)}-day" : Minutes >= 60 ? $"{Math.Round(Minutes / 60)}-hour" : "usage";
    public string Period => Minutes >= 1440 ? Count(Minutes / 1440, "day") : Minutes >= 60 ? Count(Minutes / 60, "hour") : "limit";

    private static string Count(double number, string unit) => Math.Round(number) is var n && n == 1 ? $"1 {unit}" : $"{n} {unit}s";
}

/// <param name="FiveHours">Claude tokens on this PC in the last 5 hours.</param>
/// <param name="Claude">Its 5-hour and weekly limit, if Claude Code noted them.</param>
/// <param name="ClaudeAt">When it noted them. That is not all the time.</param>
/// <param name="CodexAt">When Codex told or noted its limits.</param>
public sealed record UsageNumbers(long FiveHours, long SevenDays, IReadOnlyList<AppLimit> Claude, DateTime? ClaudeAt, IReadOnlyList<AppLimit> Codex, DateTime? CodexAt = null);

/// <summary>
/// Counts what Claude Code and Codex used, from the session files they keep on this PC. Takes only
/// numbers and times out of them. Each file is read once, and after that only what was added, also after Divi was
/// closed: how far each was read and what was counted is kept in %LOCALAPPDATA%\Divi\usage.dat. Numbers only.
/// </summary>
/// <param name="notes">Where that is kept. Without a place, nothing is.</param>
public sealed class Usage(string? notes = null)
{
    public static string Notes => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Divi", "usage.dat");

    private const int Format = 1;
    private static readonly TimeSpan SaveAgain = TimeSpan.FromMinutes(5);

    /// <param name="To">How far it was read.</param>
    /// <param name="End">A number made of the last bytes before that. Another one means another file in its place.</param>
    private readonly record struct Place(long To, ulong End);

    // Files and answers by a number made of their name, which can't be turned back into it.
    private readonly Dictionary<ulong, Place> _readTo = [];
    private readonly Dictionary<ulong, (DateTime At, long Tokens)> _answers = [];
    private bool _loaded, _changed;
    private DateTime _saved;
    private (DateTime At, DateTime Resets, bool Short)? _limit;
    private DateTime _lastAnswer;

    /// <summary>The first time can take some seconds. Not for use from two threads at once.</summary>
    public UsageNumbers Read()
    {
        var now = DateTime.UtcNow;
        var week = now.AddDays(-7);
        bool first = !_loaded;
        if (first) { _loaded = true; Load(); }
        try
        {
            var folder = new DirectoryInfo(Path.Combine(Connections.Home, ".claude", "projects"));
            var files = folder.EnumerateFiles("*.jsonl", SearchOption.AllDirectories).Where(f => f.LastWriteTimeUtc > week).ToList();
            // A file that was written anew may take answers with it: then everything is counted again.
            var here = files.Select(f => Number(f.FullName)).ToHashSet();
            if (files.Any(f => Replaced(f, first))) Forget();
            foreach (ulong gone in _readTo.Keys.Where(k => !here.Contains(k)).ToList()) { _readTo.Remove(gone); _changed = true; }
            foreach (var file in files)
            {
                try { ReadNew(file.FullName); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* Busy. Next time. */ }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* No Claude on this PC. */ }

        foreach (var old in _answers.Where(a => a.Value.At < week).Select(a => a.Key).ToList()) _answers.Remove(old);
        if (_changed && now - _saved > SaveAgain) { Save(); (_changed, _saved) = (false, now); }
        // An answer after the limit means that it no longer applies.
        var limit = _limit is { } l && l.Resets > now && l.At >= _lastAnswer ? _limit : null;
        var (claude, at) = Claude(Path.Combine(Connections.Home, ".claude.json"));
        if (limit is { } full)
        {
            // Reached just now, which the saved percentages may not know yet.
            int minutes = full.Short ? 300 : 10080;
            claude.RemoveAll(c => c.Minutes == minutes);
            claude.Add(new(100, minutes, full.Resets.ToLocalTime()));
        }
        // Codex's own answer, unless it has noted something newer since.
        var (codex, codexAt) = CodexNoted();
        if (CodexLimits.Latest is { } told && !(codexAt > told.At)) (codex, codexAt) = (told.Limits, told.At);
        return new(
            _answers.Values.Where(a => a.At > now.AddHours(-5)).Sum(a => a.Tokens), _answers.Values.Sum(a => a.Tokens),
            claude, at, codex, codexAt);
    }

    /// <summary>Claude Code keeps the last percentages that it got in its own settings file. Nothing else is taken out of it.</summary>
    internal static (List<AppLimit> Limits, DateTime? At) Claude(string path)
    {
        try
        {
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var json = JsonDocument.Parse(file);
            var saved = json.RootElement.GetProperty("cachedUsageUtilization");
            var all = saved.GetProperty("utilization");
            var limits = new List<AppLimit>();
            foreach (var (name, minutes) in new[] { ("five_hour", 300), ("seven_day", 10080) })
            {
                if (!all.TryGetProperty(name, out var one) || one.ValueKind != JsonValueKind.Object) continue;
                if (!one.TryGetProperty("utilization", out var used) || used.ValueKind != JsonValueKind.Number) continue;
                DateTime? resets = one.TryGetProperty("resets_at", out var time) && time.ValueKind == JsonValueKind.String && time.TryGetDateTimeOffset(out var at) ? at.LocalDateTime : null;
                limits.Add(new(used.GetDouble(), minutes, resets));
            }
            return (limits, DateTimeOffset.FromUnixTimeMilliseconds(saved.GetProperty("fetchedAtMs").GetInt64()).LocalDateTime);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or KeyNotFoundException or InvalidOperationException or FormatException or ArgumentOutOfRangeException)
        {
            return ([], null); // No Claude Code here, or a newer format.
        }
    }

    private void ReadNew(string path)
    {
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        ulong name = Number(path);
        long done = _readTo.GetValueOrDefault(name).To;
        if (file.Length < done) done = 0;
        if (file.Length == done) return;
        file.Position = done;

        var buffer = new byte[1 << 20];
        int held = 0;
        while (true)
        {
            if (held == buffer.Length) Array.Resize(ref buffer, buffer.Length * 2);
            int got = file.Read(buffer, held, buffer.Length - held);
            if (got == 0) break;
            held += got;
            int start = 0;
            while (buffer.AsSpan(start, held - start).IndexOf((byte)'\n') is >= 0 and var length)
            {
                ReadLine(buffer.AsMemory(start, length));
                start += length + 1;
            }
            // A line without its end is still being written. It stays for the next time.
            done += start;
            held -= start;
            Buffer.BlockCopy(buffer, start, buffer, 0, held);
        }
        _readTo[name] = new(done, EndOf(file, done));
        _changed = true;
    }

    /// <summary>FNV-1a: always the same number for the same bytes, also the next time Divi runs.</summary>
    private static ulong Number(ReadOnlySpan<byte> bytes)
    {
        ulong number = 14695981039346656037;
        foreach (byte one in bytes) number = (number ^ one) * 1099511628211;
        return number;
    }

    private static ulong Number(string text) => Number(System.Text.Encoding.UTF8.GetBytes(text));

    private static ulong EndOf(FileStream file, long to)
    {
        var last = new byte[(int)Math.Min(256, to)];
        file.Position = to - last.Length;
        file.ReadExactly(last);
        return Number(last);
    }

    /// <param name="look">Also when its length is the same.</param>
    private bool Replaced(FileInfo info, bool look)
    {
        if (!_readTo.TryGetValue(Number(info.FullName), out var place) || !look && info.Length == place.To) return false;
        try
        {
            using var file = new FileStream(info.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            return file.Length < place.To || EndOf(file, place.To) != place.End;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; } // Busy. Next time.
    }

    // ---- Kept until the next time -------------------------------------------

    private void Forget()
    {
        _readTo.Clear();
        _answers.Clear();
        (_limit, _lastAnswer, _changed) = (null, default, true);
    }

    private void Load()
    {
        if (notes is null) return;
        try
        {
            if (!File.Exists(notes)) return;
            using var from = new BinaryReader(new MemoryStream(File.ReadAllBytes(notes)));
            if (from.ReadInt32() != Format) return;
            for (int left = from.ReadInt32(); left > 0; left--) _readTo[from.ReadUInt64()] = new(from.ReadInt64(), from.ReadUInt64());
            for (int left = from.ReadInt32(); left > 0; left--) _answers[from.ReadUInt64()] = (Time(from.ReadInt64()), from.ReadInt64());
            _lastAnswer = Time(from.ReadInt64());
            if (from.ReadBoolean()) _limit = (Time(from.ReadInt64()), Time(from.ReadInt64()), from.ReadBoolean());
            if (from.ReadInt32() != Format) Forget(); // Cut off somewhere.
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { Forget(); } // Counted anew.

        static DateTime Time(long ticks) => new(ticks, DateTimeKind.Utc);
    }

    private void Save()
    {
        if (notes is null) return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(notes)!);
            string next = notes + ".new";
            using (var to = new BinaryWriter(File.Create(next)))
            {
                to.Write(Format);
                to.Write(_readTo.Count);
                foreach (var (name, place) in _readTo) { to.Write(name); to.Write(place.To); to.Write(place.End); }
                to.Write(_answers.Count);
                foreach (var (id, answer) in _answers) { to.Write(id); to.Write(answer.At.Ticks); to.Write(answer.Tokens); }
                to.Write(_lastAnswer.Ticks);
                to.Write(_limit is not null);
                if (_limit is { } limit) { to.Write(limit.At.Ticks); to.Write(limit.Resets.Ticks); to.Write(limit.Short); }
                to.Write(Format);
            }
            File.Move(next, notes, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } // Then it is counted again next time.
    }

    private void ReadLine(ReadOnlyMemory<byte> line)
    {
        bool answer = line.Span.IndexOf("\"usage\""u8) >= 0 && line.Span.IndexOf("\"type\":\"assistant\""u8) >= 0;
        bool limit = line.Span.IndexOf("\"quotaLimits\""u8) >= 0;
        if (!answer && !limit) return;
        try
        {
            using var json = JsonDocument.Parse(line);
            var all = json.RootElement;
            if (!all.TryGetProperty("timestamp", out var time) || !time.TryGetDateTime(out var at)) return;
            at = at.ToUniversalTime();

            if (all.TryGetProperty("error", out var error) && error.ValueKind == JsonValueKind.String)
            {
                if (error.ValueEquals("rate_limit") && all.TryGetProperty("quotaLimits", out var quota) && quota.ValueKind == JsonValueKind.Object
                    && quota.TryGetProperty("resetsAt", out var resets) && resets.TryGetInt64(out long seconds) && (_limit is null || at > _limit.Value.At))
                    _limit = (at, DateTimeOffset.FromUnixTimeSeconds(seconds).UtcDateTime,
                        !quota.TryGetProperty("rateLimitType", out var type) || type.GetString() is not { } name || name.StartsWith("five_hour"));
                return;
            }

            if (!all.TryGetProperty("message", out var message) || message.ValueKind != JsonValueKind.Object) return;
            if (!message.TryGetProperty("usage", out var usage) || usage.ValueKind != JsonValueKind.Object) return;
            if (!message.TryGetProperty("id", out var id) || id.GetString() is not { } key) return;
            // One answer is written in several pieces that all repeat its usage, so the id counts it once.
            // Text that is only read again from Claude's cache is left out: it would hide everything else.
            long tokens = Count("input_tokens") + Count("output_tokens") + Count("cache_creation_input_tokens");
            if (tokens == 0) return;
            _answers[Number(key)] = (at, tokens);
            if (at > _lastAnswer) _lastAnswer = at;

            long Count(string name) => usage.TryGetProperty(name, out var value) && value.TryGetInt64(out long number) ? number : 0;
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException) { /* Not a line this knows. */ }
    }

    /// <summary>Codex notes how much of its limits is used in its newest session file.</summary>
    public static IReadOnlyList<AppLimit> Codex() => CodexNoted().Limits;

    private static (IReadOnlyList<AppLimit> Limits, DateTime? At) CodexNoted()
    {
        try
        {
            var folder = new DirectoryInfo(Path.Combine(Connections.Home, ".codex", "sessions"));
            foreach (var one in folder.EnumerateFiles("rollout-*.jsonl", SearchOption.AllDirectories).OrderByDescending(f => f.LastWriteTimeUtc).Take(5))
            {
                using var file = new FileStream(one.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                file.Seek(-Math.Min(file.Length, 512 * 1024), SeekOrigin.End);
                string? line = new StreamReader(file).ReadToEnd().Split('\n').LastOrDefault(l => l.Contains("\"rate_limits\":{"));
                if (line is null) continue;
                var limits = JsonNode.Parse(line)?["payload"]?["rate_limits"];
                var found = new List<AppLimit>();
                foreach (var limit in new[] { limits?["primary"], limits?["secondary"] })
                {
                    if (limit is null) continue;
                    DateTime? resets = (long?)limit["resets_at"] is { } at ? DateTimeOffset.FromUnixTimeSeconds(at).LocalDateTime : null;
                    found.Add(new(resets < DateTime.Now ? 0 : (double?)limit["used_percent"] ?? 0, (double?)limit["window_minutes"] ?? 0, resets));
                }
                if (found.Count > 0) return (found, one.LastWriteTime);
            }
        }
        catch (Exception) { /* No Codex here, or a newer format. */ }
        return ([], null);
    }
}
