using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Divi;

/// <summary>A file of a release, with its checksum from GitHub.</summary>
internal sealed record ReleaseFile(string Name, string Url, long Size, string Sha256);

/// <summary>A version on GitHub that has a ZIP with a checksum.</summary>
internal sealed record DiviRelease(Version Version, DateTime Published, string Notes, string Url, long Size, string Sha256)
{
    /// <summary>Says what is in the ZIP and which patches there are. From 0.16.2 on.</summary>
    public ReleaseFile? Parts { get; init; }
    /// <summary>The same version published again with other files counts as something new.</summary>
    public string Key => $"{Version} {Sha256}";
    public override string ToString() => $"{Version}  ·  {Published.ToLocalTime():d MMM yyyy}";
}

/// <summary>What the updater remembers between starts, in %APPDATA%\Divi\update.json.</summary>
internal sealed class UpdateMemory
{
    public DateTime LastCheck { get; set; }
    /// <summary>The release the user was already told about.</summary>
    public string Told { get; set; } = "";
    /// <summary>This Divi.exe, and the checksum of the ZIP it came from.</summary>
    public string Program { get; set; } = "";
    public string Sha256 { get; set; } = "";
    /// <summary>Set while a version is being put in place, for a word about it after the start.</summary>
    public string Installed { get; set; } = "";
    public string Failed { get; set; } = "";
}

/// <summary>
/// Looks for versions on Divi's GitHub page and puts one in place: newer, the same again, or older.
/// Windows lets a running program be renamed, so the new Divi.exe takes the old one's place and the
/// old one stays beside it until the new one runs. If that doesn't start, the old one comes back.
/// </summary>
internal static class Updater
{
    public const string FinishArgument = "--finish-update";
    public const string Page = "https://github.com/skandasandy24/Divi/releases";
    private const long MaxSize = 400_000_000, MaxParts = 1_000_000;
    /// <summary>The first version with this updater. Older ones can't update themselves.</summary>
    public static readonly Version First = new(0, 16, 0);

#if DEBUG
    // Tests use their own feed and folder.
    private static readonly string? TestFeed = Environment.GetEnvironmentVariable("DIVI_UPDATE_FEED");
    private static readonly string? TestFolder = Environment.GetEnvironmentVariable("DIVI_UPDATE_TEST");
#else
    private const string? TestFeed = null, TestFolder = null;
#endif
    private static readonly string Feed = TestFeed ?? "https://api.github.com/repos/skandasandy24/Divi/releases?per_page=50";
    private static readonly string Downloads = TestFeed is null ? Page + "/download/" : "http://127.0.0.1:";
    private static readonly string MemoryPath = Path.Combine(
        TestFolder ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Divi"), "update.json");
    private static readonly string DownloadFolder = Path.Combine(
        TestFolder ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Divi"), "Update");

    private static readonly HttpClient Web = new() { Timeout = Timeout.InfiniteTimeSpan };
    private static CancellationTokenSource? _stop;

    static Updater() => Web.DefaultRequestHeaders.UserAgent.ParseAdd("Divi");

    public static Version Running { get; } = Short(typeof(App).Assembly.GetName().Version!);
    /// <summary>Newest first. Empty until the first check.</summary>
    public static IReadOnlyList<DiviRelease> Releases { get; private set; } = [];
    public static UpdateMemory Memory { get; } = Load();

    public static bool Checking { get; private set; }
    /// <summary>The version being downloaded or put in place.</summary>
    public static DiviRelease? Installing { get; private set; }
    /// <summary>0 to 1.</summary>
    public static double Progress { get; private set; }
    /// <summary>How much there is to download, in bytes. 0 until that is known.</summary>
    public static long Downloading { get; private set; }
    /// <summary>The last reinstallation found nothing new.</summary>
    public static bool NothingNew { get; private set; }
    /// <summary>What went wrong last, in words for the user. Empty when all is well.</summary>
    public static string Problem { get; private set; } = "";

    /// <summary>Raised on the thread that started the check or the installation.</summary>
    public static event Action? Changed;

    /// <summary>A newer version, or null.</summary>
    public static DiviRelease? Newer => Releases.FirstOrDefault() is { } r && r.Version > Running ? r : null;
    /// <summary>The running version as it is on GitHub now.</summary>
    public static DiviRelease? Same => Releases.FirstOrDefault(r => r.Version == Running);
    /// <summary>The running version was published again with changes after it was installed here.</summary>
    public static bool SameChanged => Same is { } r && Memory.Program == ProgramId() && Memory.Sha256 != "" && Memory.Sha256 != r.Sha256;
    public static IEnumerable<DiviRelease> Older => Releases.Where(r => r.Version < Running);
    /// <summary>What there is to tell the user about.</summary>
    public static DiviRelease? News => Newer ?? (SameChanged ? Same : null);

    // ---- Looking ------------------------------------------------------------

    /// <returns>False without a connection.</returns>
    public static async Task<bool> Check()
    {
        if (Checking || Installing is not null) return false;
        Checking = true;
        Problem = "";
        NothingNew = false;
        Changed?.Invoke();
        try
        {
            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            Releases = Read(await Web.GetStringAsync(Feed, limit.Token));
            Memory.LastCheck = DateTime.UtcNow;
            // Put in place by hand: what is on GitHub now is taken as what is running.
            if (Same is { } same && Memory.Program != ProgramId()) (Memory.Program, Memory.Sha256) = (ProgramId(), same.Sha256);
            Save();
            return true;
        }
        catch (HttpRequestException e) when (e.StatusCode is System.Net.HttpStatusCode.Forbidden or System.Net.HttpStatusCode.TooManyRequests)
        {
            Problem = "GitHub is busy right now. Try again in an hour.";
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException or IOException)
        {
            Problem = "Couldn't reach GitHub. Check your internet connection and try again.";
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or KeyNotFoundException or FormatException)
        {
            Problem = "GitHub gave an answer that Divi doesn't understand. Try again later.";
        }
        finally
        {
            Checking = false;
            Changed?.Invoke();
        }
        return false;
    }

    /// <summary>Only finished releases with a ZIP under the expected name and address, and with a checksum.</summary>
    internal static List<DiviRelease> Read(string json)
    {
        var found = new List<DiviRelease>();
        using var answer = JsonDocument.Parse(json);
        foreach (var r in answer.RootElement.EnumerateArray())
        {
            if (r.GetProperty("draft").GetBoolean() || r.GetProperty("prerelease").GetBoolean()) continue;
            var tag = Regex.Match(r.GetProperty("tag_name").GetString() ?? "", @"^v(\d{1,4}\.\d{1,4}\.\d{1,4})$");
            if (!tag.Success) continue;
            string number = tag.Groups[1].Value;
            DiviRelease? release = null;
            ReleaseFile? parts = null;
            foreach (var a in r.GetProperty("assets").EnumerateArray())
            {
                string url = a.GetProperty("browser_download_url").GetString() ?? "";
                string sum = a.TryGetProperty("digest", out var d) && d.ValueKind == JsonValueKind.String ? d.GetString()! : "";
                long size = a.GetProperty("size").GetInt64();
                string? name = a.GetProperty("name").GetString();
                if (name != $"Divi-{number}.zip" && name != $"Divi-{number}.json" || !url.StartsWith(Downloads, StringComparison.Ordinal)
                    || !Regex.IsMatch(sum, "^sha256:[0-9a-f]{64}$") || size is <= 0 or > MaxSize) continue;
                if (name.EndsWith(".json")) { if (size <= MaxParts) parts = new(name, url, size, sum[7..]); continue; }
                string notes = r.TryGetProperty("body", out var b) && b.ValueKind == JsonValueKind.String ? b.GetString()! : "";
                release = new(Version.Parse(number), r.GetProperty("published_at").GetDateTime(), Plain(notes), url, size, sum[7..]);
            }
            if (release is not null) found.Add(release with { Parts = parts });
        }
        return found.OrderByDescending(r => r.Version).ToList();
    }

    /// <summary>Release notes without their formatting signs and without the lines about downloading by hand.</summary>
    internal static string Plain(string notes)
    {
        var lines = notes.Replace("\r", "").Split('\n')
            .Where(l => !Regex.IsMatch(l, @"^\s*Download \*\*Divi-"))
            .Select(l => Regex.Replace(l, @"^\s*[-*] ", "•  "))
            .Select(l => Regex.Replace(l, @"^#+\s*", ""))
            .Select(l => Regex.Replace(l, @"\[([^\]]+)\]\([^)]+\)", "$1").Replace("**", "").Replace("`", ""));
        return Regex.Replace(string.Join("\n", lines), @"\n{3,}", "\n\n").Trim();
    }

    // ---- Putting a version in place -----------------------------------------

    public static void Cancel() => _stop?.Cancel();

    /// <returns>True when the new version is in place and this Divi has to close now.</returns>
    public static async Task<bool> Install(DiviRelease release)
    {
        if (Installing is not null) return false;
        (Installing, Progress, Problem, Downloading, NothingNew) = (release, 0, "", 0, false);
        using var stop = _stop = new CancellationTokenSource();
        Changed?.Invoke();
        string zip = Path.Combine(DownloadFolder, $"{Guid.NewGuid():N}.zip"), patch = Path.ChangeExtension(zip, ".patch");
        bool done = false;
        try
        {
            Directory.CreateDirectory(DownloadFolder);
            string exe = Environment.ProcessPath!;
            if (await ReadParts(release, stop.Token) is { } parts)
            {
                string mine = await Task.Run(() => Patch.Checksum(exe), stop.Token);
                if (mine == parts.Program)
                {
                    // Exactly what a download would put here.
                    (Memory.Program, Memory.Sha256) = (ProgramId(), release.Sha256);
                    Save();
                    NothingNew = true;
                    return false;
                }
                if (parts.Patches.FirstOrDefault(p => p.From == mine) is { } fitting && await UsePatch(release, parts, fitting, patch, stop.Token))
                {
                    CrashLog.Note($"Update: {Running} is being replaced by {release.Version}, from a patch of {fitting.Size / 1000} KB");
                    return done = true;
                }
            }
            (Progress, Downloading) = (0, release.Size);
            Changed?.Invoke();
            await Download(new("", release.Url, release.Size, release.Sha256), zip, stop.Token);
            await Task.Run(() => PutInPlace(release, zip), CancellationToken.None);
            CrashLog.Note($"Update: {Running} is being replaced by {release.Version}");
            return done = true;
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { /* The user's choice. */ }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException || LostConnection(e))
        {
            Problem = "The download stopped. Check your internet connection and try again.";
        }
        catch (InvalidDataException e)
        {
            Problem = "The download wasn't complete or not right, so nothing was changed. Try again.";
            CrashLog.Note($"Update to {release.Version} refused: {e.Message}");
        }
        catch (UnauthorizedAccessException)
        {
            Problem = "Divi may not change files in its own folder. Move the Divi folder, for example to Documents, or download the ZIP by hand.";
        }
        catch (Exception e) when (e is IOException or System.ComponentModel.Win32Exception)
        {
            Problem = "Divi couldn't be replaced. Check that the disk isn't full, then try again.";
            CrashLog.Write($"Update to {release.Version} failed", e);
        }
        finally
        {
            Remove(zip);
            Remove(patch);
            _stop = null;
            if (!done) Installing = null;
            Changed?.Invoke();
        }
        return false;
    }

    /// <summary>In the middle of a download this comes as a file error.</summary>
    private static bool LostConnection(Exception e) => e is HttpIOException or IOException { InnerException: System.Net.Sockets.SocketException };

    /// <summary>What the release says about itself, or null. The whole ZIP works without it.</summary>
    private static async Task<UpdateParts?> ReadParts(DiviRelease release, CancellationToken stop)
    {
        if (release.Parts is not { } file) return null;
        try
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(stop);
            limit.CancelAfter(TimeSpan.FromSeconds(20));
            byte[] bytes = await Web.GetByteArrayAsync(file.Url, limit.Token);
            if (bytes.Length != file.Size || Convert.ToHexStringLower(SHA256.HashData(bytes)) != file.Sha256) throw new InvalidDataException("checksum");
            var parts = JsonSerializer.Deserialize<UpdateParts>(bytes);
            return parts is { Program: not null, Patches: not null, Texts: not null, Size: > 0 and <= MaxSize } && parts.Zip == release.Sha256 ? parts : null;
        }
        catch (Exception e) when (!stop.IsCancellationRequested && e is HttpRequestException or OperationCanceledException or InvalidDataException or JsonException or IOException)
        {
            stop.ThrowIfCancellationRequested();
            CrashLog.Note($"Update: the parts of {release.Version} could not be read, {e.GetType().Name}");
            return null;
        }
    }

    /// <summary>Makes the new version from this one.</summary>
    /// <returns>False when that did not work and the whole ZIP is needed. Without a connection it throws: the ZIP would not come either.</returns>
    private static async Task<bool> UsePatch(DiviRelease release, UpdateParts parts, PatchInfo info, string file, CancellationToken stop)
    {
        string name = $"Divi-{release.Version}-from-";
        if (info.Size is <= 0 or > MaxSize || !Regex.IsMatch(info.Name, "^" + Regex.Escape(name) + "[0-9a-f]{12}\\.patch$")) return false;
        string exe = Environment.ProcessPath!, folder = Path.GetDirectoryName(exe)!, fresh = Path.Combine(folder, $"Divi.new-{Guid.NewGuid():N}.exe");
        try
        {
            Downloading = info.Size;
            Changed?.Invoke();
            await Download(new(info.Name, release.Url[..(release.Url.LastIndexOf('/') + 1)] + info.Name, info.Size, info.Sha256), file, stop);
            await Task.Run(() =>
            {
                if (Patch.Apply(exe, file, fresh, parts.Size) != parts.Program) throw new InvalidDataException("the patch made something else");
                CheckVersion(release, fresh);
                foreach (var (text, content) in parts.Texts)
                {
                    if (Path.GetFileName(text) != text || !text.EndsWith(".txt", StringComparison.OrdinalIgnoreCase)) continue;
                    string place = Path.Combine(folder, text);
                    try { if (File.Exists(place)) File.WriteAllBytes(place, Convert.FromBase64String(content)); }
                    catch (Exception e) when (e is IOException or UnauthorizedAccessException or FormatException) { }
                }
                Swap(release, fresh);
            }, CancellationToken.None);
            return true;
        }
        catch (Exception e) when (!LostConnection(e) && e is InvalidDataException or IOException or HttpRequestException { StatusCode: not null })
        {
            CrashLog.Note($"Update: no patch to {release.Version}, the whole version instead: {e.Message}");
            return false;
        }
        finally { Remove(fresh); }
    }

    private static async Task Download(ReleaseFile release, string file, CancellationToken stop)
    {
        // The time limit starts again with every piece that arrives, so a slow connection is fine.
        using var quiet = CancellationTokenSource.CreateLinkedTokenSource(stop);
        quiet.CancelAfter(TimeSpan.FromSeconds(30));
        using var answer = await Web.GetAsync(release.Url, HttpCompletionOption.ResponseHeadersRead, quiet.Token);
        answer.EnsureSuccessStatusCode();
        using var sum = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        await using (var from = await answer.Content.ReadAsStreamAsync(quiet.Token))
        await using (var to = File.Create(file))
        {
            var piece = new byte[128 * 1024];
            long total = 0;
            for (int read; (read = await from.ReadAsync(piece, quiet.Token)) > 0;)
            {
                quiet.CancelAfter(TimeSpan.FromSeconds(30));
                if ((total += read) > release.Size) throw new InvalidDataException("longer than announced");
                sum.AppendData(piece, 0, read);
                await to.WriteAsync(piece.AsMemory(0, read), quiet.Token);
                double now = (double)total / release.Size;
                if (now - Progress < 0.01 && now < 1) continue;
                Progress = now;
                Changed?.Invoke();
            }
        }
        if (Convert.ToHexStringLower(sum.GetHashAndReset()) != release.Sha256) throw new InvalidDataException("checksum");
    }

    private static void PutInPlace(DiviRelease release, string zip)
    {
        string exe = Environment.ProcessPath!, folder = Path.GetDirectoryName(exe)!;
        string fresh = Path.Combine(folder, $"Divi.new-{Guid.NewGuid():N}.exe");
        try
        {
            using (var archive = ZipFile.OpenRead(zip))
            {
                // Windows' own ZIP tools write \ between folders.
                var program = archive.Entries.FirstOrDefault(e => NameOf(e) == "Divi.exe") ?? throw new InvalidDataException("no Divi.exe");
                program.ExtractToFile(fresh);
                CheckVersion(release, fresh);

                // The texts beside it, where they are. They never hold the update up.
                foreach (var text in archive.Entries.Where(e => NameOf(e).EndsWith(".txt", StringComparison.OrdinalIgnoreCase)))
                {
                    string place = Path.Combine(folder, NameOf(text));
                    try { if (File.Exists(place)) text.ExtractToFile(place, overwrite: true); }
                    catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
                }
            }

            Swap(release, fresh);
        }
        finally { Remove(fresh); }

        static string NameOf(ZipArchiveEntry e) => e.FullName.Split('/', '\\')[^1];
    }

    private static void CheckVersion(DiviRelease release, string fresh)
    {
        var info = FileVersionInfo.GetVersionInfo(fresh);
        if (info.ProductName != "Divi" || new Version(info.FileMajorPart, info.FileMinorPart, info.FileBuildPart) != release.Version)
            throw new InvalidDataException("another program or version");
    }

    /// <summary>The new Divi.exe takes the place of this one, which stays beside it until the new one runs.</summary>
    private static void Swap(DiviRelease release, string fresh)
    {
        string exe = Environment.ProcessPath!, old = Path.Combine(Path.GetDirectoryName(exe)!, $"Divi.old-{Guid.NewGuid():N}.exe");
        File.Move(exe, old);
        try
        {
            File.Move(fresh, exe);
            (Memory.Program, Memory.Sha256, Memory.Installed, Memory.Failed) = (ProgramId(), release.Sha256, release.Version.ToString(), "");
            Save();
            Process.Start(new ProcessStartInfo(old, [FinishArgument, Environment.ProcessId.ToString(), exe]) { UseShellExecute = false })?.Dispose();
        }
        catch (Exception)
        {
            Memory.Installed = Memory.Program = "";
            Save();
            Remove(exe);
            File.Move(old, exe);
            throw;
        }
    }

    /// <summary>The replaced Divi, started once more: opens the new one, or comes back itself if that doesn't start.</summary>
    public static bool Finish(string[] args)
    {
        if (args is not [FinishArgument, var id, var exe]) return false;
        try
        {
            using var before = Process.GetProcessById(int.Parse(id));
            if (!before.WaitForExit(20_000)) before.Kill();
            before.WaitForExit(5_000);
        }
        catch (Exception e) when (e is ArgumentException or FormatException or InvalidOperationException or System.ComponentModel.Win32Exception) { /* Already gone. */ }

        if (Starts(exe)) return true;
        CrashLog.Note($"Update: {Memory.Installed} didn't start, {Running} comes back");
        // Before the move: afterwards .NET can't load what saving needs from this file any more.
        (Memory.Failed, Memory.Installed, Memory.Program) = (Memory.Installed, "", "");
        Save();
        for (int i = 0; i < 20; i++)
        {
            try
            {
                File.Delete(exe);
                File.Move(Environment.ProcessPath!, exe);
                break;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Thread.Sleep(500); }
        }
        try { Process.Start(new ProcessStartInfo(File.Exists(exe) ? exe : Environment.ProcessPath!) { UseShellExecute = false })?.Dispose(); }
        catch (System.ComponentModel.Win32Exception) { }
        return true;
    }

    /// <summary>Whether it gets to the point of being the one running Divi, and is still there a few seconds later.</summary>
    private static bool Starts(string exe)
    {
        try
        {
            using var started = Process.Start(new ProcessStartInfo(exe) { UseShellExecute = false });
            if (started is null) return false;
            // The first start unpacks files and is checked by the virus scanner, so it can take a while.
            for (int i = 0; i < 240 && !IsRunning(); i++) if (started.WaitForExit(250)) return Fine();
            return !started.WaitForExit(5_000) || Fine();

            // Closed without an error: the user quit it, or it is already making way for another version.
            bool Fine() => started.ExitCode == 0 || IsRunning();
        }
        catch (System.ComponentModel.Win32Exception) { return false; }

        static bool IsRunning()
        {
            if (!Mutex.TryOpenExisting(App.InstanceName, out var other)) return false;
            other.Dispose();
            return true;
        }
    }

    /// <summary>Deletes replaced versions and unfinished downloads. The last replaced one needs a moment to end.</summary>
    public static async Task CleanUp()
    {
        for (int i = 0; i < 6; i++)
        {
            await Task.Delay(TimeSpan.FromSeconds(10));
            bool left = await Task.Run(() =>
            {
                try
                {
                    string folder = Path.GetDirectoryName(Environment.ProcessPath!)!;
                    // Not while a version is being put in place.
                    if (Installing is not null) return true;
                    foreach (string file in Directory.GetFiles(folder, "Divi.old-*.exe").Concat(Directory.GetFiles(folder, "Divi.new-*.exe"))) Remove(file);
                    if (Directory.Exists(DownloadFolder)) foreach (string file in Directory.GetFiles(DownloadFolder, "*.zip").Concat(Directory.GetFiles(DownloadFolder, "*.patch"))) Remove(file);
                    return Directory.GetFiles(folder, "Divi.old-*.exe").Length > 0;
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
            });
            if (!left) return;
        }
    }

    // ---- Small things -------------------------------------------------------

    private static Version Short(Version v) => new(v.Major, v.Minor, v.Build);

    /// <summary>Tells one Divi.exe from another without reading all of it.</summary>
    private static string ProgramId()
    {
        var file = new FileInfo(Environment.ProcessPath!);
        return file.Exists ? $"{file.Length}-{file.LastWriteTimeUtc.Ticks}" : "";
    }

    private static void Remove(string file)
    {
        try { File.Delete(file); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    private static UpdateMemory Load()
    {
        try { return JsonSerializer.Deserialize<UpdateMemory>(File.ReadAllText(MemoryPath)) ?? new(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { return new(); }
    }

    public static void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(MemoryPath)!);
            File.WriteAllText(MemoryPath, JsonSerializer.Serialize(Memory));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
