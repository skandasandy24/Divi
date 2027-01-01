#if DEBUG
using System.Diagnostics;
using System.IO;
using System.Windows;
using Microsoft.Win32;

namespace Divi;

/// <summary>Opens made-up apps, files and game links the way every part of Divi does, and looks at what arrives. No real app is started.</summary>
internal static class DebugOpening
{
    private const string Scheme = "divi-test-link", List = @"shell:AppsFolder\", Mark = "Divi test ";

    public static async Task Run(Application app, string folder)
    {
        var log = new List<string>();
        int wrong = 0;
        void Check(bool good, string text) { if (!good) wrong++; log.Add($"{(good ? "ok   " : "WRONG")} {text}"); File.WriteAllLines(Path.Combine(folder, "opening.txt"), log); }
        folder = Path.GetFullPath(folder);
        string got = Path.Combine(folder, "got.txt"), note = Path.Combine(folder, "note.exe"), menu = Environment.GetFolderPath(Environment.SpecialFolder.Programs);
        var entries = new List<string>();
        string? failed = null;
        OpenApps.CouldNotOpen += name => failed = name;
        static HashSet<IntPtr> Folders() => OpenApps.Read([]).SelectMany(a => a.Windows).Where(w => AppWatch.ClassOf(w.Handle) == "CabinetWClass").Select(w => w.Handle).ToHashSet();
        string Arrived() { try { return File.Exists(got) ? File.ReadAllText(got).Trim() : ""; } catch (IOException) { return ""; } }

        async Task Try(string text, Action open, string? expected)
        {
            File.Delete(got);
            failed = null;
            var before = Folders();
            open();
            for (int i = 0; i < 50 && Arrived() == "" && failed is null; i++) await Task.Delay(100);
            await Task.Delay(expected is null ? 1500 : 300);
            var extra = Folders().Except(before).ToList();
            extra.ForEach(OpenApps.Close);
            Check(extra.Count == 0 && (expected is null ? Arrived() == "" && failed is not null : Arrived() == expected && failed is null), $"{text}: {(expected is null ? $"nothing opened, told \"{failed}\"" : "arrived " + Arrived())}{(extra.Count > 0 ? ", A FOLDER OPENED" : "")}");
        }

        try
        {
            string source = Path.Combine(folder, "note.cs");
            File.WriteAllText(source, $"class P{{static void Main(string[] a){{System.IO.File.WriteAllText(@\"{got}\",string.Join(\"|\",a)+\" \"+System.IO.Path.GetFileName(System.Reflection.Assembly.GetExecutingAssembly().Location));}}}}");
            using (var build = Process.Start(new ProcessStartInfo(@"C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe", ["/nologo", "/target:winexe", "/out:" + note, source]) { CreateNoWindow = true })!) await build.WaitForExitAsync();
            using (var key = Registry.CurrentUser.CreateSubKey($@"Software\Classes\{Scheme}"))
            {
                key.SetValue("", "URL:Divi test");
                key.SetValue("URL Protocol", "");
                using var command = key.CreateSubKey(@"shell\open\command");
                command.SetValue("", $"\"{note}\" \"%1\"");
            }
            string[] links = [$"{Scheme}://apps/fn:4fe75bbc:Example?action=launch", $"{Scheme}://rungameid/243470", $"{Scheme}://run/7/?a=1,2&b=x%20y;c=(z)#end"];
            for (int i = 0; i < links.Length; i++) { entries.Add(Path.Combine(menu, $"{Mark}{i}.url")); File.WriteAllText(entries[^1], $"[InternetShortcut]\r\nURL={links[i]}\r\n"); }
            string[] odd = ["a, b & c (1).exe", "100% = yes; no.exe", "ünï çödé 'x'.exe"];
            dynamic script = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell")!)!;
            for (int i = 0; i < odd.Length; i++)
            {
                File.Copy(note, Path.Combine(folder, odd[i]), true);
                entries.Add(Path.Combine(menu, $"{Mark}{3 + i}.lnk"));
                dynamic link = script.CreateShortcut(entries[^1]);
                (link.TargetPath, link.Arguments) = (Path.Combine(folder, odd[i]), "kept");
                link.Save();
            }

            List<(string Name, string Id)> all = [];
            for (int i = 0; i < 20; i++)
            {
                all = [];
                dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application")!)!;
                foreach (dynamic item in shell.NameSpace("shell:AppsFolder").Items()) all.Add(((string)item.Name, (string)item.Path));
                if (all.Count(a => a.Name.StartsWith(Mark)) == entries.Count) break;
                await Task.Delay(700);
            }
            var mine = all.Where(a => a.Name.StartsWith(Mark)).OrderBy(a => a.Name).ToList();
            Check(mine.Count == entries.Count, $"made-up entries in Windows' list: {mine.Count}");
            var searched = await BoxData.Apps();
            for (int i = 0; i < mine.Count; i++)
            {
                string expected = i < links.Length ? links[i] + " note.exe" : "kept " + odd[i - links.Length];
                var found = searched.FirstOrDefault(f => f.Name == mine[i].Name);
                await Try($"from Search and Start, {mine[i].Id}", () => OpenApps.Start(found!.Open, found.Name), expected);
                var pin = OpenApps.Read(["app:" + mine[i].Id])[0];
                await Try("  pinned to the bar", () => OpenApps.Switch(pin, IntPtr.Zero), expected);
            }
            foreach (string name in odd) await Try($"a file, {name}", () => OpenApps.Start(Path.Combine(folder, name)), name);

            await Try("an app that is gone", () => OpenApps.Start(List + "Not.There_1234567890abc!App", "Example"), null);
            Check(failed == "Example", "  told by name");
            await Try("a link that is not in the list", () => OpenApps.Start(List + "divi-none://run/1", "Example"), null);
            await Try("a file that is gone", () => OpenApps.Start(Path.Combine(folder, "gone.exe"), "Example"), null);
            await Try("the place of a file that is gone", () => OpenApps.ShowFile(Path.Combine(folder, "gone.exe")), null);

            var before = Folders();
            OpenApps.ShowFile(Path.Combine(folder, odd[0]));
            for (int i = 0; i < 50 && Folders().IsSubsetOf(before); i++) await Task.Delay(100);
            var places = OpenApps.Read([]).SelectMany(a => a.Windows).Where(w => Folders().Except(before).Contains(w.Handle)).ToList();
            Check(places.Count == 1 && places[0].Title.Contains(Path.GetFileName(folder)), "the place of a file opens its own folder: " + string.Join(", ", places.Select(p => p.Title.Contains(Path.GetFileName(folder)) ? "right" : "another")));
            places.ForEach(p => OpenApps.Close(p.Handle));

            var real = all.Except(mine).ToList();
            var lost = real.Where(a => !OpenApps.Finds(List + a.Id)).ToList();
            Check(lost.Count == 0, $"Windows finds every real entry: {real.Count - lost.Count} of {real.Count} {string.Join(", ", lost)}");
            var games = real.Where(a => a.Id.Contains("://") && !a.Id.StartsWith("http")).ToList();
            foreach (var game in games)
                Check(OpenApps.Read(["app:" + game.Id]) is [{ } g, ..] && g.Name == game.Name && await OpenApps.Picture(List + game.Id) is not null, $"game link has its name and picture: {game.Name}");
        }
        catch (Exception e) { Check(false, e.ToString()); }
        foreach (string entry in entries) File.Delete(entry);
        Registry.CurrentUser.DeleteSubKeyTree($@"Software\Classes\{Scheme}", false);
        Check(!Directory.GetFiles(menu, Mark + "*").Any(), "cleaned up");

        // The message, as the island shows it.
        var island = new MainWindow(new Settings()) { IsDemo = true };
        island.Show();
        await Task.Delay(1500);
        OpenApps.Start(List + "Not.There_1234567890abc!App", "Example Game");
        await Task.Delay(2500);
        var picture = new System.Windows.Media.Imaging.RenderTargetBitmap((int)island.ActualWidth, (int)island.ActualHeight, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
        picture.Render(island);
        var png = new System.Windows.Media.Imaging.PngBitmapEncoder { Frames = { System.Windows.Media.Imaging.BitmapFrame.Create(picture) } };
        using (var file = File.Create(Path.Combine(folder, "message.png"))) png.Save(file);
        log.Add($"{wrong} wrong");
        File.WriteAllLines(Path.Combine(folder, "opening.txt"), log);
        app.Shutdown();
    }
}
#endif
