using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Divi;

/// <summary>
/// Asks Codex for its limits. Codex looks them up with its own sign-in, which Divi never sees.
/// No message is sent to it, so this uses nothing up.
/// </summary>
public static class CodexLimits
{
    private static readonly TimeSpan Fresh = TimeSpan.FromMinutes(2), Rest = TimeSpan.FromMinutes(30);
    private static DateTime _notBefore;

    /// <summary>The last answer and when it came.</summary>
    public static (DateTime At, IReadOnlyList<AppLimit> Limits)? Latest { get; private set; }

    public static bool ShouldAsk => DateTime.Now >= _notBefore;

    public static async Task Ask()
    {
        _notBefore = DateTime.Now + Fresh;
        var limits = await Task.Run(AgentPrograms.Codex) is { } program ? await Run(program) : [];
        // Not there, too old or signed out: no use in trying every two minutes.
        if (limits.Count == 0) _notBefore = DateTime.Now + Rest;
        else Latest = (DateTime.Now, limits);
    }

    private static async Task<IReadOnlyList<AppLimit>> Run(string program)
    {
        Process? run = null;
        try
        {
            run = Process.Start(new ProcessStartInfo(program, "app-server")
            {
                UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Connections.Home,
                RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
            })!;
            _ = run.StandardError.ReadToEndAsync();
            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            var to = run.StandardInput;
            to.AutoFlush = true;
            await to.WriteLineAsync("""{"id":1,"method":"initialize","params":{"clientInfo":{"name":"divi","title":"Divi","version":"1.0.0"}}}""");
            IReadOnlyList<AppLimit> found = [];
            while (await run.StandardOutput.ReadLineAsync(limit.Token) is { } line)
            {
                // Codex also reports other things in between. Those have no id of ours.
                if (JsonNode.Parse(line) is not JsonObject said || said["method"] is not null || said["id"] is not JsonValue id || !id.TryGetValue(out int number)) continue;
                if (number == 1 && said["error"] is null)
                {
                    await to.WriteLineAsync("""{"method":"initialized"}""");
                    await to.WriteLineAsync("""{"id":2,"method":"account/rateLimits/read"}""");
                    continue;
                }
                if (number == 2) found = Read(said["result"]?["rateLimits"]);
                break;
            }
            // It may be saving its sign-in, so it gets the time to end by itself.
            to.Close();
            using var ending = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            try { await run.WaitForExitAsync(ending.Token); } catch (OperationCanceledException) { /* Ended below. */ }
            return found;
        }
        catch (Exception e) when (e is Win32Exception or IOException or JsonException or InvalidOperationException or OperationCanceledException or FormatException)
        {
            return [];
        }
        finally
        {
            try { if (run is { HasExited: false }) run.Kill(entireProcessTree: true); } catch (Exception) { /* Just ended. */ }
            run?.Dispose();
        }
    }

    internal static IReadOnlyList<AppLimit> Read(JsonNode? limits)
    {
        var found = new List<AppLimit>();
        foreach (var one in new[] { limits?["primary"], limits?["secondary"] })
        {
            if (one is null || (double?)one["usedPercent"] is not { } used) continue;
            DateTime? resets = (long?)one["resetsAt"] is { } at ? DateTimeOffset.FromUnixTimeSeconds(at).LocalDateTime : null;
            found.Add(new(used, (double?)one["windowDurationMins"] ?? 0, resets));
        }
        return found;
    }
}
