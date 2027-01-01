using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Divi;

internal enum CopiedKind { Text, Link, Colour, Picture }

/// <summary>One thing that was copied.</summary>
internal sealed class Copied
{
    public required CopiedKind Kind { get; init; }
    /// <summary>The whole text, or "" for a picture.</summary>
    public string Text { get; init; } = "";
    /// <summary>The picture as a PNG file: a screenshot takes many times less room like this.</summary>
    public byte[]? Picture { get; init; }
    public BitmapSource? Small { get; init; }
    public (int Wide, int High) Size { get; init; }
    public Color Colour { get; init; }
    /// <summary>The same for two equal things.</summary>
    public required string Key { get; init; }
    public DateTime At { get; set; } = DateTime.Now;
    public bool Pinned { get; set; }

    public string Title => Kind == CopiedKind.Picture ? $"Picture {Size.Wide} x {Size.High}" : _line ??= OneLine(Text);
    private string? _line;

    private static string OneLine(string text)
    {
        if (text.Length > 400) text = text[..400];
        return Regex.Replace(text, @"\s+", " ").Trim();
    }

    public string Note(DateTime now)
    {
        var age = now - At;
        string when = age < TimeSpan.FromMinutes(1) ? "just now" : age < TimeSpan.FromHours(1) ? $"{(int)age.TotalMinutes} min ago"
            : age < TimeSpan.FromDays(1) ? $"{(int)age.TotalHours} h ago" : $"{(int)age.TotalDays} d ago";
        return $"{Kind}, {when}";
    }
}

/// <summary>
/// The last things that were copied, for the clipboard box. Kept in memory only: nothing is written to the disk or sent
/// anywhere, and it is all gone when Divi closes. What password managers mark as private is not looked at.
/// </summary>
internal sealed partial class ClipboardHistory : IDisposable
{
    public const int Most = 25;
    private const int LongestText = 500_000;
    private const long MostPictures = 60_000_000;

    private readonly Dispatcher _ui;
    private readonly List<Copied> _all = [];
    private Thread? _thread;
    private Dispatcher? _reader;
    private volatile string? _own;

    public ClipboardHistory(Dispatcher ui) => _ui = ui;

    /// <summary>The newest first.</summary>
    public IReadOnlyList<Copied> All => _all;
    public event Action? Changed;

    public bool On
    {
        get => _thread is not null;
        set
        {
            if (value == On) return;
            if (value) Start();
            else { Stop(); Forget(pinsToo: true); }
        }
    }

    internal void Add(Copied item)
    {
        if (_all.Find(c => c.Key == item.Key) is { } before)
        {
            before.At = item.At;
            _all.Remove(before);
            _all.Insert(0, before);
        }
        else _all.Insert(0, item);
        // Pinned ones stay, whatever comes after them.
        while (_all.Count(c => !c.Pinned) > Most || _all.Where(c => !c.Pinned).Sum(c => (long)(c.Picture?.Length ?? 0)) > MostPictures && _all.Count(c => !c.Pinned) > 1)
            _all.Remove(_all.Last(c => !c.Pinned));
        Changed?.Invoke();
    }

    /// <summary>For a box that shows it: something about an entry is different.</summary>
    public void Say() => Changed?.Invoke();

    public void Pin(Copied item, bool pin) { item.Pinned = pin; Changed?.Invoke(); }
    public void Remove(Copied item) { if (_all.Remove(item)) Changed?.Invoke(); }
    public void Forget(bool pinsToo = false) { if (_all.RemoveAll(c => pinsToo || !c.Pinned) > 0) Changed?.Invoke(); }

    // ---- Copying again ------------------------------------------------------

    /// <summary>Puts it on the clipboard again. It keeps its place in the list.</summary>
    public Task<bool> Copy(Copied item)
    {
        _own = item.Key;
        return Put(() =>
        {
            if (item.Picture is null) return new DataObject(DataFormats.UnicodeText, item.Text);
            var data = new DataObject();
            data.SetImage(Decode(item.Picture));
            data.SetData("PNG", new MemoryStream(item.Picture));
            return data;
        });
    }

    /// <summary>Another program can be using the clipboard at that moment, so it is tried a few times.</summary>
    public static async Task<bool> Put(Func<DataObject> make)
    {
        for (int i = 0; i < 8; i++)
        {
            try { Clipboard.SetDataObject(make(), copy: true); return true; }
            catch (ExternalException) { await Task.Delay(50); }
        }
        return false;
    }

    // ---- Listening ----------------------------------------------------------

    /// <summary>On a thread of its own: a program that is slow to hand over what it copied would hold up the island.</summary>
    private void Start()
    {
        using var ready = new ManualResetEventSlim();
        _thread = new Thread(() =>
        {
            _reader = Dispatcher.CurrentDispatcher;
            var window = new HwndSource(new HwndSourceParameters("Divi clipboard") { ParentWindow = -3, WindowStyle = 0 });
            var wait = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(120) };
            int tries = 0;
            wait.Tick += (_, _) =>
            {
                wait.Stop();
                // Somebody else is reading or writing it: a moment later.
                if (!Read() && ++tries < 6) wait.Start();
            };
            window.AddHook(Hook);
            AddClipboardFormatListener(window.Handle);
            ready.Set();
            Dispatcher.Run();
            wait.Stop();
            RemoveClipboardFormatListener(window.Handle);
            window.Dispose();

            IntPtr Hook(IntPtr _, int message, IntPtr w, IntPtr l, ref bool handled)
            {
                if (message != 0x031D) return 0;
                // Many programs write it in two or three goes.
                tries = 0;
                wait.Stop();
                wait.Start();
                return 0;
            }
        }) { IsBackground = true, Name = "Clipboard" };
        _thread.SetApartmentState(ApartmentState.STA);
        _thread.Start();
        ready.Wait(2000);
    }

    private void Stop()
    {
        _reader?.BeginInvokeShutdown(DispatcherPriority.Send);
        (_thread, _reader) = (null, null);
    }

    public void Dispose() => Stop();

    /// <summary>False if it should be tried again.</summary>
    private bool Read()
    {
        Copied? item;
        try
        {
            if (Private()) return true;
            var data = Clipboard.GetDataObject();
            if (data is null) return true;
            item = Look(data);
        }
        catch (ExternalException) { return false; }
        catch (Exception) { return true; /* A program put something there that can't be read. */ }
        if (item is null) return true;
        if (_own == item.Key) { _own = null; return true; }
        _own = null;
        _ui.BeginInvoke(() => { if (On) Add(item); });
        return true;
    }

    /// <summary>The marks that password managers put beside a password, for exactly this.</summary>
    private static bool Private()
    {
        if (IsClipboardFormatAvailable(Exclude) || IsClipboardFormatAvailable(Ignore)) return true;
        if (!IsClipboardFormatAvailable(MayKeep)) return false;
        return Clipboard.GetDataObject()?.GetData("CanIncludeInClipboardHistory") is MemoryStream { Length: >= 4 } answer && BitConverter.ToInt32(answer.ToArray()) == 0;
    }

    private static readonly uint Exclude = RegisterClipboardFormat("ExcludeClipboardContentFromMonitorProcessing"),
        Ignore = RegisterClipboardFormat("Clipboard Viewer Ignore"), MayKeep = RegisterClipboardFormat("CanIncludeInClipboardHistory");

    internal static Copied? Look(IDataObject data)
    {
        if (data.GetDataPresent(DataFormats.FileDrop)) return null; // Files are for the shelf.
        if (data.GetDataPresent(DataFormats.UnicodeText) && data.GetData(DataFormats.UnicodeText) is string { Length: > 0 and <= LongestText } text)
            return string.IsNullOrWhiteSpace(text) ? null : OfText(text);
        if (data.GetData("PNG") is MemoryStream { Length: > 0 } png)
        {
            try { return OfPicture(Decode(png.ToArray())); }
            catch (Exception e) when (e is NotSupportedException or FileFormatException or IOException) { }
        }
        if (!data.GetDataPresent(DataFormats.Bitmap) || data.GetData(DataFormats.Bitmap) is not BitmapSource picture) return null;
        // Without its see-through part, which most programs leave empty: the picture would be invisible.
        return OfPicture(new FormatConvertedBitmap(picture, PixelFormats.Bgr32, null, 0));
    }

    internal static Copied OfText(string text)
    {
        string plain = text.Trim();
        var kind = LinkText().IsMatch(plain) ? CopiedKind.Link : CopiedKind.Text;
        Color colour = default;
        if (ColourText().IsMatch(plain))
        {
            kind = CopiedKind.Colour;
            string hex = plain[1..];
            if (hex.Length == 3) hex = string.Concat(hex.Select(c => $"{c}{c}"));
            int rgb = Convert.ToInt32(hex[..6], 16);
            colour = Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
        }
        return new() { Kind = kind, Text = text, Colour = colour, Key = "t:" + text };
    }

    internal static Copied OfPicture(BitmapSource picture)
    {
        var encoder = new PngBitmapEncoder { Frames = { BitmapFrame.Create(picture) } };
        using var file = new MemoryStream();
        encoder.Save(file);
        byte[] png = file.ToArray();
        double scale = Math.Min(1, 72.0 / Math.Min(picture.PixelWidth, picture.PixelHeight));
        // A copy of the small one, or it would keep the large one in memory.
        var small = new WriteableBitmap(new FormatConvertedBitmap(new TransformedBitmap(picture, new ScaleTransform(scale, scale)), PixelFormats.Pbgra32, null, 0));
        small.Freeze();
        return new() { Kind = CopiedKind.Picture, Picture = png, Small = small, Size = (picture.PixelWidth, picture.PixelHeight), Key = "p:" + Convert.ToHexString(SHA256.HashData(png)) };
    }

    private static BitmapSource Decode(byte[] png)
    {
        var picture = new BitmapImage();
        picture.BeginInit();
        picture.CacheOption = BitmapCacheOption.OnLoad;
        picture.StreamSource = new MemoryStream(png);
        picture.EndInit();
        picture.Freeze();
        return picture;
    }

    [GeneratedRegex(@"^(https?://|www\.)\S+$", RegexOptions.IgnoreCase)] private static partial Regex LinkText();
    [GeneratedRegex(@"^#([0-9a-f]{3}|[0-9a-f]{6})$", RegexOptions.IgnoreCase)] private static partial Regex ColourText();

    [DllImport("user32.dll")] private static extern bool AddClipboardFormatListener(IntPtr window);
    [DllImport("user32.dll")] private static extern bool RemoveClipboardFormatListener(IntPtr window);
    [DllImport("user32.dll")] private static extern bool IsClipboardFormatAvailable(uint format);
    [DllImport("user32.dll", EntryPoint = "RegisterClipboardFormatW", CharSet = CharSet.Unicode)] private static extern uint RegisterClipboardFormat(string name);
}
