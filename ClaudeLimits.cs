using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text.Json;

namespace Divi;

/// <summary>
/// Has Claude Code look up its limits again. It then notes them in its own file, where <see cref="Usage"/>
/// reads them. Claude Code does this with its own sign-in, which Divi never sees, and it costs nothing.
/// </summary>
public static class ClaudeLimits
{
    private static readonly TimeSpan Fresh = TimeSpan.FromMinutes(2), Rest = TimeSpan.FromMinutes(30);
    private static DateTime _notBefore;

    /// <param name="noted">When Claude Code last noted its limits.</param>
    public static bool ShouldAsk(DateTime? noted) => DateTime.Now >= _notBefore && !(DateTime.Now - noted < Fresh);

    public static async Task Ask()
    {
        _notBefore = DateTime.Now + Fresh;
        // Not there, too old or signed out: no use in trying every two minutes.
        if (await Task.Run(Find) is not { } program || !await Run(program)) _notBefore = DateTime.Now + Rest;
    }

    private static async Task<bool> Run(string program)
    {
        var start = new ProcessStartInfo(program)
        {
            UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Connections.Home,
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
        };
        // No hooks, or Divi would be told that Claude has answered. No session is kept.
        foreach (string word in new[] { "-p", "/usage", "--output-format", "json", "--no-session-persistence", "--strict-mcp-config", "--settings", "{\"disableAllHooks\":true}" })
            start.ArgumentList.Add(word);
        start.Environment["DISABLE_AUTOUPDATER"] = "1";
        start.Environment.Remove("CLAUDECODE");

        Process? run = null;
        try
        {
            run = Process.Start(start)!;
            run.StandardInput.Close();
            var answer = run.StandardOutput.ReadToEndAsync();
            _ = run.StandardError.ReadToEndAsync();
            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(40));
            await run.WaitForExitAsync(limit.Token);
            using var json = JsonDocument.Parse(await answer);
            var all = json.RootElement;
            // A version that doesn't know the command could take it for a question, and that would use up the limit.
            if (!all.TryGetProperty("total_cost_usd", out var cost) || cost.GetDouble() > 0) { _never = true; return false; }
            return run.ExitCode == 0 && !(all.TryGetProperty("is_error", out var wrong) && wrong.ValueKind == JsonValueKind.True);
        }
        catch (Exception e) when (e is Win32Exception or IOException or JsonException or InvalidOperationException or OperationCanceledException or FormatException)
        {
            return false;
        }
        finally
        {
            try { if (run is { HasExited: false }) run.Kill(entireProcessTree: true); } catch (Exception) { /* Just ended. */ }
            run?.Dispose();
        }
    }

    private static bool _never;

    private static string? Find() => _never ? null : AgentPrograms.Claude();
}
