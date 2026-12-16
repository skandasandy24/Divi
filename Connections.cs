using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace Divi;

public enum Link { NotInstalled, Off, On, Taken }

/// <summary>
/// Connects other apps to Divi by adding a small entry to their own settings, or an extension to an
/// editor. Whether an app is connected is read from there too. A copy of the settings file is kept
/// next to it before Divi is added, and disconnecting removes only what Divi added.
/// </summary>
public static partial class Connections
{
    private const string Backup = ".divi-backup", ExtensionId = "divi.divi-island";
    /// <summary>Where Divi's entries go, and for which cases. Version 0.8.0 also used the last one, which is only cleaned up now.</summary>
    private static readonly (string Name, string? Case, bool Used)[] ClaudeEvents = [("Stop", null, true), ("StopFailure", "rate_limit", true), ("PermissionRequest", null, false)];
    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>The user's folder. Tests point this at a copy.</summary>
    internal static string Home { get; set; } = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
    /// <summary>Where editors are usually installed. Tests point this at a copy.</summary>
    internal static string[] ProgramFolders { get; set; } =
    [
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs"),
        Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
    ];
    /// <summary>The names and folders of installed programs, as Windows lists them. Tests replace this.</summary>
    internal static Func<IEnumerable<(string Name, string Folder)>> Installed { get; set; } = ReadInstalled;

    private static string Exe => Environment.ProcessPath!.Replace('\\', '/');

    public static Link State(string app) => app switch
    {
        "claude" => Directory.Exists(Path.GetDirectoryName(ClaudeFile)) || AgentPrograms.Claude() is not null ? Safely(() => ClaudeCommands().Any()) : Link.NotInstalled,
        "codex" => Directory.Exists(Path.GetDirectoryName(CodexFile)) || AgentPrograms.Codex() is not null ? CodexState() : Link.NotInstalled,
        _ => Editor(app) is { } editor ? Safely(() => File.Exists(editor.List) && File.ReadAllText(editor.List).Contains($"\"{ExtensionId}\"")) : Link.NotInstalled,
    };

    private static Link Safely(Func<bool> connected)
    {
        try { return connected() ? Link.On : Link.Off; }
        catch (Exception e) when (Expected(e)) { return Link.Off; }
    }

    /// <summary>An app was connected or disconnected here.</summary>
    public static event Action? Changed;

    /// <summary>Returns null when it worked, or words for the user when it didn't.</summary>
    public static async Task<string?> Set(string app, bool on)
    {
        try
        {
            switch (app)
            {
                case "claude": SetClaude(on); return null;
                case "codex": return SetCodex(on);
                default: return await SetEditor(app, on);
            }
        }
        catch (Exception e) when (Expected(e))
        {
            return "Its settings couldn't be read or changed, so nothing was touched.";
        }
        finally { Changed?.Invoke(); }
    }

    private static bool Expected(Exception e) =>
        e is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException or FormatException or System.ComponentModel.Win32Exception;

    /// <summary>Puts entries right that still point at where Divi used to be, or that an older version made.</summary>
    public static void FollowMove()
    {
        try
        {
            if (File.Exists(ClaudeFile) && (ClaudeCommands().Count == 1 || ClaudeCommands().Any(c => !c.Contains($"\"{Exe}\"", StringComparison.OrdinalIgnoreCase)))) SetClaude(true);
            if (CodexState() == Link.On && !File.ReadAllText(CodexFile).Contains($"\"{Exe}\"", StringComparison.OrdinalIgnoreCase)) SetCodex(true);
        }
        catch (Exception e) when (Expected(e)) { }
    }

    // ---- Claude Code --------------------------------------------------------

    private static string ClaudeFile => Path.Combine(Home, ".claude", "settings.json");

    private static JsonObject ReadClaude() =>
        File.Exists(ClaudeFile) ? JsonNode.Parse(File.ReadAllText(ClaudeFile)) as JsonObject ?? throw new FormatException() : [];

    private static bool IsOurs(JsonNode? hook) =>
        hook is JsonObject && hook["command"] is JsonValue value && value.TryGetValue(out string? command)
        && command.Contains("Divi.exe", StringComparison.OrdinalIgnoreCase) && command.Contains("--event claude");

    private static List<string> ClaudeCommands()
    {
        var hooks = ReadClaude()["hooks"] as JsonObject;
        return [.. from place in ClaudeEvents
                   from matcher in hooks?[place.Name] as JsonArray ?? []
                   from hook in (matcher as JsonObject)?["hooks"] as JsonArray ?? []
                   where IsOurs(hook)
                   select (string)hook!["command"]!];
    }

    private static void SetClaude(bool on)
    {
        var all = ReadClaude();
        if (all["hooks"] is not null and not JsonObject) throw new FormatException();
        if (all["hooks"] is not JsonObject hooks)
        {
            if (!on) return;
            all["hooks"] = hooks = [];
        }
        foreach (var (name, only, used) in ClaudeEvents)
        {
            if (hooks[name] is not null and not JsonArray) throw new FormatException();
            var matchers = hooks[name] as JsonArray;
            bool removed = false;
            foreach (var matcher in matchers?.ToList() ?? [])
            {
                if ((matcher as JsonObject)?["hooks"] is not JsonArray list) continue;
                var ours = list.Where(IsOurs).ToList();
                foreach (var hook in ours) list.Remove(hook);
                if (ours.Count == 0) continue;
                removed = true;
                if (list.Count == 0) matchers!.Remove(matcher);
            }
            if (on && used)
            {
                if (matchers is null) hooks[name] = matchers = [];
                var entry = new JsonObject
                {
                    // async: Claude doesn't wait for Divi.
                    ["hooks"] = new JsonArray(new JsonObject { ["type"] = "command", ["command"] = $"\"{Exe}\" --event claude", ["async"] = true, ["timeout"] = 10 }),
                };
                if (only is not null) entry.Insert(0, "matcher", only);
                matchers.Add((JsonNode)entry);
            }
            else if (removed && matchers!.Count == 0) hooks.Remove(name);
        }
        string old = File.Exists(ClaudeFile) ? File.ReadAllText(ClaudeFile) : "\n";
        var format = new JsonSerializerOptions(Indented) { NewLine = old.Contains("\r\n") ? "\r\n" : "\n" };
        Write(ClaudeFile, all.ToJsonString(format) + (old.EndsWith('\n') ? format.NewLine : ""), keepCopy: !old.Contains("--event claude"));
    }

    // ---- Codex --------------------------------------------------------------

    private static string CodexFile => Path.Combine(Home, ".codex", "config.toml");

    [GeneratedRegex(@"^[ \t]*notify[ \t]*=", RegexOptions.Multiline)]
    private static partial Regex NotifyLine();
    [GeneratedRegex(@"^[ \t]*notify[ \t]*=.*Divi\.exe.*--event.*codex.*(\n|$)", RegexOptions.Multiline | RegexOptions.IgnoreCase)]
    private static partial Regex OurNotifyLine();

    private static Link CodexState()
    {
        try
        {
            string text = File.Exists(CodexFile) ? File.ReadAllText(CodexFile) : "";
            return OurNotifyLine().IsMatch(text) ? Link.On : NotifyLine().IsMatch(text) ? Link.Taken : Link.Off;
        }
        catch (Exception e) when (Expected(e)) { return Link.Off; }
    }

    private static string? SetCodex(bool on)
    {
        string text = File.Exists(CodexFile) ? File.ReadAllText(CodexFile) : "";
        string without = OurNotifyLine().Replace(text, "");
        if (on && NotifyLine().IsMatch(without)) return "Codex already tells another program when it finishes, so Divi left that alone.";
        // At the very top, because further down it would belong to a [section].
        string line = text.Contains("\r\n") ? "\r\n" : "\n";
        Write(CodexFile, on ? $"notify = [\"{Exe}\", \"--event\", \"codex\"]{line}{without}" : without, keepCopy: without == text);
        return null;
    }

    private static void Write(string file, string text, bool keepCopy)
    {
        // The copy is always the version without Divi in it.
        if (keepCopy && File.Exists(file)) File.Copy(file, file + Backup, overwrite: true);
        // Written next to it and swapped in, so the file is never half finished.
        string fresh = file + ".divi-new";
        Directory.CreateDirectory(Path.GetDirectoryName(file)!); // Installed, but never started yet.
        File.WriteAllText(fresh, text);
        File.Move(fresh, file, overwrite: true);
    }

    // ---- VS Code and Antigravity --------------------------------------------

    /// <summary>
    /// The editor's command and its list of extensions, or null when it isn't there. Antigravity was split:
    /// the editor is "Antigravity IDE" now, and "Antigravity" can be the old editor or an app without extensions.
    /// </summary>
    internal static (string Command, string List)? Editor(string app)
    {
        string[] names = app == "vscode" ? ["Microsoft VS Code", "Microsoft VS Code Insiders"] : ["Antigravity IDE", "Antigravity"];
        string[] listed = app == "vscode" ? ["Microsoft Visual Studio Code", "Microsoft Visual Studio Code Insiders"] : names;
        var installed = Installed().ToList();
        for (int i = 0; i < names.Length; i++)
        {
            // Windows adds " (User)" or a version to the name.
            var elsewhere = installed.Where(p => Regex.Replace(p.Name, @"( \(.*\)| v?[\d.]+)+$", "").Equals(listed[i], StringComparison.OrdinalIgnoreCase)).Select(p => p.Folder);
            foreach (string folder in ProgramFolders.Select(p => Path.Combine(p, names[i])).Concat(elsewhere))
                if (ReadEditor(folder) is { } found) return found;
        }
        return null;
    }

    /// <summary>Every editor made from VS Code says in product.json what its command and its folder are called.</summary>
    private static (string Command, string List)? ReadEditor(string folder)
    {
        try
        {
            if (!Directory.Exists(Path.Combine(folder, "bin"))) return null;
            // VS Code itself keeps each version in a folder of its own.
            var products = new DirectoryInfo(folder).EnumerateDirectories().Select(d => d.FullName).Prepend(folder)
                .Select(d => new FileInfo(Path.Combine(d, "resources", "app", "product.json"))).Where(f => f.Exists).OrderByDescending(f => f.LastWriteTimeUtc);
            foreach (var product in products)
            {
                var about = JsonNode.Parse(File.ReadAllText(product.FullName));
                if ((string?)about?["applicationName"] is not { } name || (string?)about["dataFolderName"] is not { } data) continue;
                string command = Path.Combine(folder, "bin", name + ".cmd");
                if (File.Exists(command)) return (command, Path.Combine(Home, data, "extensions", "extensions.json"));
            }
        }
        catch (Exception e) when (Expected(e) || e is ArgumentException) { /* Being updated, or not an editor. */ }
        return null;
    }

    private static IEnumerable<(string Name, string Folder)> ReadInstalled()
    {
        var found = new List<(string, string)>();
        foreach (var (hive, view) in new[] { (RegistryHive.CurrentUser, RegistryView.Default), (RegistryHive.LocalMachine, RegistryView.Registry64), (RegistryHive.LocalMachine, RegistryView.Registry32) })
        {
            try
            {
                using var root = RegistryKey.OpenBaseKey(hive, view);
                using var all = root.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Uninstall");
                foreach (string key in all?.GetSubKeyNames() ?? [])
                {
                    using var one = all!.OpenSubKey(key);
                    if (one?.GetValue("DisplayName") is string name && one.GetValue("InstallLocation") is string { Length: > 0 } folder) found.Add((name, folder.Trim('"')));
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException) { /* Not for us to read. */ }
        }
        return found;
    }

    private static async Task<string?> SetEditor(string app, bool on)
    {
        if (Editor(app) is not { } editor) return "The editor isn't there any more.";
        string file = Path.Combine(Path.GetTempPath(), $"divi-island-{Guid.NewGuid():N}.vsix");
        try
        {
            if (on) PackExtension(file);
            // Started through cmd with one more pair of quotes around it all, or a space in a folder's name breaks it.
            string what = on ? $"--install-extension \"{file}\" --force" : $"--uninstall-extension {ExtensionId}";
            var start = new ProcessStartInfo("cmd.exe", $"/d /s /c \"\"{editor.Command}\" {what}\"") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
            using var run = Process.Start(start)!;
            _ = run.StandardOutput.ReadToEndAsync();
            _ = run.StandardError.ReadToEndAsync();
            using var limit = new CancellationTokenSource(60_000);
            try { await run.WaitForExitAsync(limit.Token); }
            catch (OperationCanceledException) { return "The editor took too long to answer. Try again in a moment."; }
            return run.ExitCode == 0 ? null : $"The editor couldn't {(on ? "add" : "remove")} the Divi extension.";
        }
        finally
        {
            try { File.Delete(file); } catch (IOException) { /* Still being read. It is only a small temporary file. */ }
        }
    }

    /// <summary>An extension package is a zip with two lists of contents and the extension itself.</summary>
    internal static void PackExtension(string file)
    {
        using var zip = ZipFile.Open(file, ZipArchiveMode.Create);
        Add("[Content_Types].xml", """
            <?xml version="1.0" encoding="utf-8"?>
            <Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types"><Default Extension=".json" ContentType="application/json"/><Default Extension=".js" ContentType="application/javascript"/><Default Extension=".vsixmanifest" ContentType="text/xml"/></Types>
            """);
        Add("extension.vsixmanifest", """
            <?xml version="1.0" encoding="utf-8"?>
            <PackageManifest Version="2.0.0" xmlns="http://schemas.microsoft.com/developer/vsx-schema/2011">
              <Metadata>
                <Identity Language="en-US" Id="divi-island" Version="1.0.0" Publisher="divi"/>
                <DisplayName>Divi</DisplayName>
                <Description>Tells the Divi island when a task or a long command has finished.</Description>
                <Properties><Property Id="Microsoft.VisualStudio.Code.Engine" Value="^1.93.0"/></Properties>
              </Metadata>
              <Installation><InstallationTarget Id="Microsoft.VisualStudio.Code"/></Installation>
              <Dependencies/>
              <Assets><Asset Type="Microsoft.VisualStudio.Code.Manifest" Path="extension/package.json" Addressable="true"/></Assets>
            </PackageManifest>
            """);
        Add("extension/package.json", """
            {
              "name": "divi-island", "displayName": "Divi", "publisher": "divi", "version": "1.0.0",
              "description": "Tells the Divi island when a task or a long command has finished.",
              "engines": { "vscode": "^1.93.0" }, "extensionKind": ["ui"],
              "activationEvents": ["onStartupFinished"], "main": "./extension.js"
            }
            """);
        Add("extension/extension.js", """
            // Tells the Divi island when a task or a long terminal command has finished.
            // Sends the task's name and how it went. Commands themselves are never sent.
            const vscode = require("vscode");
            const net = require("net");

            const app = /antigravity/i.test(vscode.env.appName) ? "antigravity" : "vscode";

            function tell(ok, text) {
              const pipe = net.connect("\\\\.\\pipe\\Divi.Events");
              pipe.on("error", () => {}); // Divi isn't running.
              pipe.on("connect", () => pipe.end(JSON.stringify({ App: app, Kind: ok ? "ok" : "failed", Text: text })));
            }

            exports.activate = context => {
              const tasks = new Map(), commands = new Map();
              context.subscriptions.push(
                vscode.tasks.onDidStartTaskProcess(e => tasks.set(e.execution, Date.now())),
                vscode.tasks.onDidEndTaskProcess(e => {
                  const took = Date.now() - (tasks.get(e.execution) ?? Date.now());
                  tasks.delete(e.execution);
                  if (e.exitCode === undefined) return; // Stopped by hand.
                  if (took >= 5000 || e.exitCode !== 0) tell(e.exitCode === 0, String(e.execution.task.name).slice(0, 100));
                }),
                vscode.window.onDidStartTerminalShellExecution(e => commands.set(e.execution, Date.now())),
                vscode.window.onDidEndTerminalShellExecution(e => {
                  const took = Date.now() - (commands.get(e.execution) ?? Date.now());
                  commands.delete(e.execution);
                  if (took >= 30000 && e.exitCode !== undefined) tell(e.exitCode === 0, "");
                }));
            };
            exports.deactivate = () => {};
            """);

        void Add(string name, string text)
        {
            using var writer = new StreamWriter(zip.CreateEntry(name).Open());
            writer.Write(text);
        }
    }
}
