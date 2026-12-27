#if DEBUG
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Divi;

/// <summary>Divi.exe --icons folder: the picture of every installed app and running program, as Windows gives it and as Divi shows it.</summary>
internal static class DebugIcons
{
    public static async Task Run(string folder)
    {
        var all = await Task.Run(() =>
        {
            var found = new List<string>();
            var ready = new Thread(() =>
            {
                dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application")!)!;
                foreach (dynamic item in shell.NameSpace("shell:AppsFolder").Items()) found.Add(@"shell:AppsFolder\" + (string)item.Path);
            });
            ready.SetApartmentState(ApartmentState.STA);
            ready.Start();
            ready.Join();
            foreach (var process in Process.GetProcesses()) using (process) if (AppWatch.PathOf((uint)process.Id) is { Length: > 0 } path) found.Add(path);
            if (Environment.GetEnvironmentVariable("DIVI_ICONS") is { } more) found.AddRange(more.Split(';'));
            return found.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        });
        var changed = new List<(string Of, BitmapSource Raw, BitmapSource Now)>();
        int framed = 0, still = 0, none = 0;
        await Task.Run(() => Parallel.ForEach(all, new ParallelOptions { MaxDegreeOfParallelism = 4 }, of =>
        {
            var raw = OpenApps.RawPicture(of);
            var now = OpenApps.PictureNow(of);
            if (raw is null || now is null) { Interlocked.Increment(ref none); return; }
            if (AppPictures.Framed(raw)) Interlocked.Increment(ref framed);
            if (AppPictures.Framed(now)) Interlocked.Increment(ref still);
            if (AppPictures.Framed(raw) || now.PixelWidth != raw.PixelWidth) lock (changed) changed.Add((of, raw, now));
        }));
        changed.Sort((a, b) => string.CompareOrdinal(a.Of, b.Of));
        File.WriteAllLines(Path.Combine(folder, "icons.txt"), [$"{all.Count} apps, {none} without a picture, {framed} framed before, {still} framed now, {changed.Count} put right", .. changed.Select((c, i) => $"{i}: {Path.GetFileName(c.Of)} {c.Raw.PixelWidth} -> {c.Now.PixelWidth}")]);
        var sheet = new DrawingVisual();
        RenderOptions.SetBitmapScalingMode(sheet, BitmapScalingMode.HighQuality);
        int shown = Math.Min(changed.Count, 96), rows = Math.Max(1, (shown + 11) / 12);
        using (var dc = sheet.RenderOpen())
        {
            dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0x20, 0x24, 0x2C)), null, new(0, 0, 12 * 110, rows * 70));
            for (int i = 0; i < shown; i++)
            {
                double x = i % 12 * 110 + 8, y = i / 12 * 70 + 11;
                dc.DrawImage(changed[i].Raw, new(x, y, 46, 46));
                dc.DrawImage(changed[i].Now, new(x + 50, y, 46, 46));
            }
        }
        var picture = new RenderTargetBitmap(12 * 110, rows * 70, 96, 96, PixelFormats.Pbgra32);
        picture.Render(sheet);
        var png = new PngBitmapEncoder { Frames = { BitmapFrame.Create(picture) } };
        using (var file = File.Create(Path.Combine(folder, "icons.png"))) png.Save(file);
        Environment.Exit(0);
    }
}
#endif
