using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Windows.Threading;

namespace Divi;

/// <param name="App">claude, codex, vscode or antigravity.</param>
/// <param name="Kind">answered, limit, ok or failed.</param>
/// <param name="Text">A task's name, or words about the usage limit. Can be empty.</param>
public sealed record AppEvent(string App, string Kind, string Text);

/// <summary>
/// Messages from other apps to the running island, over a named pipe that only this Windows user
/// can open. Claude Code and Codex start "Divi.exe --event", the editor extension writes directly.
/// </summary>
public static partial class AppEvents
{
    public const string Pipe = "Divi.Events";
    private const int MaxMessage = 4096;

    /// <summary>Handles "--event". Never fails or waits long, so it can't hold up the app that called it.</summary>
    public static bool Forward(string[] args)
    {
        if (args is not ["--event", var app, ..]) return false;
        try
        {
            string json = app == "codex" ? args.ElementAtOrDefault(2) ?? "" : ReadInput();
            if (Read(app, json) is { } message) Send(message);
        }
        catch (Exception) { /* Divi isn't running, or the app sent something unknown. */ }
        return true;
    }

    private static string ReadInput()
    {
        var read = Task.Run(() => new StreamReader(Console.OpenStandardInput(), Encoding.UTF8).ReadToEnd());
        return read.Wait(1500) ? read.Result : "";
    }

    /// <summary>Keeps only that there is an answer, or that the usage limit is reached. Nothing that was written or answered is passed on.</summary>
    internal static AppEvent? Read(string app, string json)
    {
        var data = JsonNode.Parse(json) as JsonObject;
        string what = (string?)data?[app == "codex" ? "type" : "hook_event_name"] ?? "";
        string? kind = (app, what) switch
        {
            ("claude", "Stop") => "answered",
            ("codex", "agent-turn-complete") => "answered",
            ("claude", "StopFailure") when (string?)data?["error"] == "rate_limit" => "limit",
            _ => null,
        };
        if (kind is null) return null;
        if (app == "codex")
        {
            var (used, words) = CodexLimit();
            return new(app, used >= 100 ? "limit" : kind, used >= 80 ? words : "");
        }
        return new(app, kind, kind == "limit" ? ClaudeLimit((string?)data?["last_assistant_message"] ?? "") : "");
    }

    [GeneratedRegex(@"hit your (?<which>[\w-]+) limit", RegexOptions.IgnoreCase)]
    private static partial Regex WhichLimit();
    [GeneratedRegex(@"resets (?<when>[\w:, ]{1,30})", RegexOptions.IgnoreCase)]
    private static partial Regex WhenReset();

    /// <summary>From "You've hit your 5-hour limit · resets 2:40pm (zone)".</summary>
    private static string ClaudeLimit(string message)
    {
        string which = WhichLimit().Match(message).Groups["which"].Value, when = WhenReset().Match(message).Groups["when"].Value.Trim();
        return when == "" ? "" : which == "" ? $"Resets {when}" : $"{char.ToUpperInvariant(which[0])}{which[1..]} limit, resets {when}";
    }

    private static (double Used, string Words) CodexLimit()
    {
        if (Usage.Codex().MaxBy(l => l.Used) is not { } fullest) return default;
        if (fullest.Used < 100) return (fullest.Used, $"{fullest.Used:F0}% of the {fullest.Name} limit used");
        string resets = fullest.Resets is { } at ? $", resets {at:ddd HH:mm}" : "";
        return (fullest.Used, $"{char.ToUpperInvariant(fullest.Name[0])}{fullest.Name[1..]} limit{resets}");
    }

    private static void Send(AppEvent message)
    {
        using var pipe = new NamedPipeClientStream(".", Pipe, PipeDirection.Out, PipeOptions.CurrentUserOnly);
        pipe.Connect(500);
        pipe.Write(JsonSerializer.SerializeToUtf8Bytes(message));
    }

    public static async Task Listen(Dispatcher ui, Action<AppEvent> received, CancellationToken stop)
    {
        while (!stop.IsCancellationRequested)
        {
            try
            {
                using var pipe = new NamedPipeServerStream(Pipe, PipeDirection.In, 4, PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                await pipe.WaitForConnectionAsync(stop).ConfigureAwait(false);
                using var limit = CancellationTokenSource.CreateLinkedTokenSource(stop);
                limit.CancelAfter(1000);
                var buffer = new byte[MaxMessage];
                int length = await pipe.ReadAtLeastAsync(buffer, MaxMessage, throwOnEndOfStream: false, limit.Token).ConfigureAwait(false);
                if (JsonSerializer.Deserialize<AppEvent>(buffer.AsSpan(0, length)) is { App: not null, Kind: not null } message)
                    _ = ui.BeginInvoke(() => received(message));
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
            catch (Exception)
            {
                // A broken message or a dropped connection. The pause keeps a lasting fault from spinning.
                try { await Task.Delay(200, stop).ConfigureAwait(false); } catch (OperationCanceledException) { }
            }
        }
    }
}
