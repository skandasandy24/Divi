#if DEBUG
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;

namespace Divi;

/// <summary>Counting Claude's usage with and without the kept notes has to give the same numbers. Example files first, then the real ones, only read.</summary>
internal static class DebugUsage
{
    public static async Task Run(string folder)
    {
        var log = new List<string>();
        int wrong = 0;
        void Check(bool good, string text) { if (!good) wrong++; log.Add($"{(good ? "ok   " : "WRONG")} {text}"); File.WriteAllLines(Path.Combine(folder, "usage.txt"), log); }
        string real = Connections.Home;
        try
        {
            string home = Path.Combine(folder, "home"), notes = Path.Combine(folder, "notes", "usage.dat"), projects = Path.Combine(home, ".claude", "projects", "example");
            if (Directory.Exists(home)) Directory.Delete(home, true);
            if (File.Exists(notes)) File.Delete(notes);
            Directory.CreateDirectory(projects);
            Connections.Home = home;
            string a = Path.Combine(projects, "a.jsonl"), b = Path.Combine(projects, "b.jsonl");
            static string Line(string id, int tokens, double hours = 1) =>
                $"{{\"type\":\"assistant\",\"timestamp\":\"{DateTime.UtcNow.AddHours(-hours):yyyy-MM-ddTHH:mm:ss.fffZ}\",\"message\":{{\"id\":\"{id}\",\"usage\":{{\"input_tokens\":{tokens},\"output_tokens\":1,\"cache_read_input_tokens\":999}}}}}}\n";
            void Same(string what, long five, long seven)
            {
                var kept = new Usage(notes).Read();
                var full = new Usage().Read();
                Check(kept.FiveHours == full.FiveHours && kept.SevenDays == full.SevenDays && full.FiveHours == five && full.SevenDays == seven, $"{what}: kept {kept.FiveHours}/{kept.SevenDays}, from the start {full.FiveHours}/{full.SevenDays}, expected {five}/{seven}");
            }

            File.WriteAllText(a, Line("m1", 99) + "{\"type\":\"user\"}\n" + Line("m1", 99) + Line("m2", 199, 30));
            Same("first count, one answer in two pieces", 100, 300);
            Same("again after a restart", 100, 300);
            File.AppendAllText(a, Line("m3", 49));
            Same("one more answer", 150, 350);
            File.WriteAllText(b, Line("m4", 9));
            Same("a new file", 160, 360);
            string half = Line("m5", 999);
            File.AppendAllText(a, half[..40]);
            Same("half a line is not counted yet", 160, 360);
            File.AppendAllText(a, half[40..]);
            Same("the line is finished", 1160, 1360);
            File.WriteAllText(b, Line("m6", 19));
            Same("a file of about the same size in its place", 1170, 1370);
            File.WriteAllText(a, Line("m7", 4));
            Same("a shorter file in its place", 25, 25);
            var bytes = File.ReadAllBytes(notes);
            File.WriteAllBytes(notes, bytes[..(bytes.Length / 2)]);
            Same("notes cut off in the middle", 25, 25);
            File.WriteAllText(notes, "nonsense nonsense nonsense");
            Same("notes that are nonsense", 25, 25);
            File.AppendAllText(a, Line("m8", 1, 24 * 6.9999));
            Same("almost a week old", 25, 27);
            Check(!System.Text.Encoding.Latin1.GetString(File.ReadAllBytes(notes)).Contains("example") && !System.Text.Encoding.Latin1.GetString(File.ReadAllBytes(notes)).Contains("m7"), "no names in the notes");
            using (File.Open(a, FileMode.Open, FileAccess.Read, FileShare.None)) { var busy = new Usage(notes).Read(); Check(busy.SevenDays == 27, $"a file that is busy: {busy.SevenDays}"); }

            // The real ones. Claude may be writing at this moment, so the count from the notes lies between two full ones.
            Connections.Home = real;
            File.Delete(notes);
            (UsageNumbers Found, long Ms, long Kb) Timed(Usage usage) { long was = ReadSoFar(); var clock = Stopwatch.StartNew(); var found = usage.Read(); return (found, clock.ElapsedMilliseconds, (ReadSoFar() - was) / 1024); }
            var one = Timed(new(notes));
            var two = Timed(new(notes));
            var three = Timed(new());
            Check(one.Found.SevenDays <= two.Found.SevenDays && two.Found.SevenDays <= three.Found.SevenDays && three.Found.SevenDays - one.Found.SevenDays < 2_000_000 && one.Found.SevenDays > 0, $"real records: same total (up to {three.Found.SevenDays - one.Found.SevenDays} new tokens meanwhile)");
            Check(two.Kb < one.Kb / 10, $"first {one.Ms} ms, {one.Kb} KB read; after a restart {two.Ms} ms, {two.Kb} KB; the old way {three.Ms} ms, {three.Kb} KB; notes {new FileInfo(notes).Length / 1024} KB");
            File.Delete(notes);
        }
        catch (Exception e) { Check(false, e.ToString()); }
        log.Add($"{wrong} wrong");
        File.WriteAllLines(Path.Combine(folder, "usage.txt"), log);
        await Task.Yield();
        Environment.Exit(wrong == 0 ? 0 : 1);
    }

    [StructLayout(LayoutKind.Sequential)] private struct Counted { public ulong A, B, C, Read, Written, Other; }
    [DllImport("kernel32.dll")] private static extern bool GetProcessIoCounters(IntPtr process, out Counted counted);
    private static long ReadSoFar() { GetProcessIoCounters(Process.GetCurrentProcess().Handle, out var counted); return (long)counted.Read; }
}
#endif
