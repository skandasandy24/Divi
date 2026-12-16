using System.IO;

namespace Divi;

/// <summary>Finds the programs of Claude Code and Codex: on their own, from npm, or inside an editor's extension.</summary>
public static class AgentPrograms
{
    private static readonly string[] Editors = [".vscode", ".vscode-insiders", ".cursor", ".windsurf", ".antigravity", ".antigravity-ide"];
    private static readonly EnumerationOptions Deep = new() { RecurseSubdirectories = true, MaxRecursionDepth = 8, IgnoreInaccessible = true };

    private static string Npm => Path.Combine(Connections.Home, "AppData", "Roaming", "npm", "node_modules");

    public static string? Claude() => Find("claude.exe",
        [Path.Combine(Connections.Home, ".local", "bin")],
        [Path.Combine(Npm, "@anthropic-ai")],
        "anthropic.claude-code-*", Path.Combine("resources", "native-binary"));

    public static string? Codex() => Find("codex.exe",
        [Path.Combine(Connections.Home, ".local", "bin")],
        [Path.Combine(Npm, "@openai"), Path.Combine(Connections.Home, "AppData", "Local", "OpenAI", "Codex")],
        "openai.chatgpt-*", Path.Combine("bin", "windows-x86_64"));

    private static string? Find(string name, string[] places, string[] searched, string extension, string inside)
    {
        try
        {
            var path = (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (path.Where(Path.IsPathFullyQualified).Concat(places).Select(p => Path.Combine(p, name)).FirstOrDefault(File.Exists) is { } own) return own;

            var found = from folder in searched
                        where Directory.Exists(folder)
                        from file in new DirectoryInfo(folder).EnumerateFiles(name, Deep)
                        select file;
            var extensions = from editor in Editors
                             let folder = new DirectoryInfo(Path.Combine(Connections.Home, editor, "extensions"))
                             where folder.Exists
                             from one in folder.EnumerateDirectories(extension)
                             let file = new FileInfo(Path.Combine(one.FullName, inside, name))
                             where file.Exists
                             select file;
            return found.Concat(extensions).OrderByDescending(f => f.LastWriteTimeUtc).FirstOrDefault()?.FullName;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { return null; }
    }
}
