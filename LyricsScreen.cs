using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Divi;

/// <summary>
/// Lyrics on the whole screen: the song's cover, blurred and dark, behind everything; the sharp cover, the
/// song, the time and the buttons on the left; the lyrics on the right. The user picked this from drawings
/// (look 1, soft background). Drawn on a 1920 x 1080 stage that grows or shrinks with the screen.
/// </summary>
public sealed class LyricsScreen : Window
{
    private const double StageWidth = 1920, StageHeight = 1080, Left0 = 170, CoverSize = 520;

    /// <summary>The same head start as the island's lyrics, so that a line can be read in time.</summary>
    private static readonly TimeSpan Early = TimeSpan.FromSeconds(0.25);

    /// <summary>In front of everything: the island and the taskbar step aside.</summary>
    public static bool InFront { get; private set; }

    /// <summary>Came to the front or went behind something.</summary>
    public event Action<bool>? Front;

    private readonly MediaService _media;
    private readonly Grid _back = new() { ClipToBounds = true };
    private readonly Border _cover = new() { Width = CoverSize, Height = CoverSize, CornerRadius = new(20) };
    private readonly TextBlock _title = Text(36, FontWeights.SemiBold, 1), _artist = Text(24, FontWeights.Normal, 0.55);
    private readonly TextBlock _elapsed = Text(19, FontWeights.Normal, 0.55), _total = Text(19, FontWeights.Normal, 0.55);
    private readonly Border _fill = new() { Height = 5, CornerRadius = new(2.5), Background = Brushes.White, HorizontalAlignment = HorizontalAlignment.Left };
    private readonly Grid _seek = new() { Height = 28, Background = Brushes.Transparent, Cursor = Cursors.Hand, Margin = new(16, 0, 16, 0) };
    private readonly Border _play = new() { Width = 76, Height = 76, CornerRadius = new(38), Background = Brushes.White, Cursor = Cursors.Hand };
    private readonly StackPanel _buttons = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
    private readonly LyricsView _words = new() { TextScale = 2.8, LineGap = 10 };
    private readonly TextBlock _note = Text(40, FontWeights.SemiBold, 0.5);
    private readonly Border _exit = new() { Width = 56, Height = 56, Background = Brushes.Transparent, Cursor = Cursors.Hand, ToolTip = "Leave full screen (Esc)" };
    private readonly DispatcherTimer _tick = new(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(50) };
    private readonly DispatcherTimer _still = new() { Interval = TimeSpan.FromSeconds(3) };
    private readonly SolidColorBrush _veil = new(Color.FromArgb(0xB8, 10, 6, 18));
    private Track? _shown;
    private string _playIcon = "";
    private Point _lastMouse;

    public LyricsScreen(MediaService media)
    {
        _media = media;
        Title = "Divi lyrics";
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        Background = Brushes.Black;
        Foreground = Brushes.White;
        FontFamily = new FontFamily("Segoe UI Variable Display, Segoe UI");
        ShowActivated = true;
        Topmost = true;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Content = Build();

        _media.Changed += ShowSong;
        _tick.Tick += (_, _) => Follow();
        _still.Tick += (_, _) => Rest();
        _words.Picked += async at => { await _media.Seek(at + TimeSpan.FromMilliseconds(20)); Follow(jump: true); };

        SourceInitialized += (_, _) => FillScreen();
        Loaded += (_, _) => { ShowSong(); Follow(jump: true); _tick.Start(); _still.Start(); TakeFront(); };
        Activated += (_, _) => { Topmost = true; InFront = true; Front?.Invoke(true); };
        // Behind another window it is an ordinary window, so the taskbar and the island can be above it.
        Deactivated += (_, _) => { Topmost = false; InFront = false; Front?.Invoke(false); };
        Closed += (_, _) =>
        {
            _media.Changed -= ShowSong;
            _tick.Stop();
            _still.Stop();
            InFront = false;
        };
    }

    // ---- What the island passes on ----------------------------------------------

    public void ShowWords(IReadOnlyList<LyricLine> lines, bool timed)
    {
        _words.Show(lines, timed);
        Follow(jump: true);
    }

    /// <summary>A sentence in place of the lyrics, or null for the lyrics.</summary>
    public void Say(string? note)
    {
        _note.Text = note ?? "";
        Fade(_note, note is null ? 0 : 1);
        Fade(_words, note is null ? 1 : 0);
        _words.IsHitTestVisible = note is null;
    }

    // ---- Building ---------------------------------------------------------------

    private UIElement Build()
    {
        var stage = new Canvas { Width = StageWidth, Height = StageHeight };

        _cover.Effect = new DropShadowEffect { BlurRadius = 90, ShadowDepth = 36, Direction = 270, Opacity = 0.6, Color = Colors.Black };
        Place(stage, _cover, Left0, 190);

        var names = new StackPanel { Width = CoverSize };
        _artist.Margin = new(0, 6, 0, 0);
        names.Children.Add(_title);
        names.Children.Add(_artist);
        Place(stage, names, Left0, 750);

        var time = new Grid { Width = CoverSize };
        time.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        time.ColumnDefinitions.Add(new());
        time.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        _seek.Children.Add(new Border { Height = 5, CornerRadius = new(2.5), Background = new SolidColorBrush(Color.FromArgb(0x30, 255, 255, 255)) });
        _seek.Children.Add(_fill);
        _seek.MouseLeftButtonDown += (_, e) =>
        {
            if (_media.Duration <= TimeSpan.Zero || _seek.ActualWidth <= 0) return;
            _ = _media.Seek(_media.Duration * Math.Clamp(e.GetPosition(_seek).X / _seek.ActualWidth, 0, 1));
            e.Handled = true;
        };
        _elapsed.VerticalAlignment = _total.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(_seek, 1);
        Grid.SetColumn(_total, 2);
        time.Children.Add(_elapsed);
        time.Children.Add(_seek);
        time.Children.Add(_total);
        Place(stage, time, Left0, 846);

        _buttons.Children.Add(Press(new Icon("skip-back", 32), () => _ = _media.Previous(), 64));
        _play.Child = new Icon("play", 30) { Foreground = new SolidColorBrush(Color.FromRgb(0x14, 0x12, 0x18)), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        _buttons.Children.Add(Press(_play, () => _ = _media.PlayPause(), 76, margin: 34));
        _buttons.Children.Add(Press(new Icon("skip-forward", 32), () => _ = _media.Next(), 64));
        var row = new Grid { Width = CoverSize };
        row.Children.Add(_buttons);
        Place(stage, row, Left0, 900);

        _words.Width = 1000;
        _words.Height = 880;
        Place(stage, _words, 820, 100);

        _note.Width = 1000;
        _note.TextWrapping = TextWrapping.Wrap;
        _note.Opacity = 0;
        _note.IsHitTestVisible = false;
        Place(stage, _note, 820, 512);

        _exit.Child = new Icon("arrows-in-simple", 30) { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        _exit.Opacity = 0.5;
        _exit.MouseEnter += (_, _) => Fade(_exit, 1, 120);
        _exit.MouseLeave += (_, _) => Fade(_exit, 0.5, 120);
        _exit.MouseLeftButtonUp += (_, e) => { e.Handled = true; Close(); };
        Place(stage, _exit, StageWidth - 56 - 44, 40);

        // The blurred cover fills the whole screen, beyond the stage when the screen isn't 16:9.
        var veil = new Border { Background = _veil };
        var root = new Grid();
        root.Children.Add(_back);
        root.Children.Add(veil);
        root.Children.Add(new Viewbox { Child = stage, Stretch = Stretch.Uniform });
        root.MouseLeftButtonDown += (_, e) =>
        {
            if (e.ClickCount == 2 && !_words.IsMouseOver && !_buttons.IsMouseOver && !_seek.IsMouseOver) Close();
        };
        return root;
    }

    private static TextBlock Text(double size, FontWeight weight, double opacity) => new()
    {
        FontSize = size, FontWeight = weight, Foreground = Brushes.White, Opacity = opacity, TextTrimming = TextTrimming.CharacterEllipsis,
    };

    private static void Place(Canvas stage, UIElement element, double x, double y)
    {
        Canvas.SetLeft(element, x);
        Canvas.SetTop(element, y);
        stage.Children.Add(element);
    }

    /// <summary>A button with nothing but its picture: dims a little, brightens on hover, sinks when pressed.</summary>
    private static Border Press(UIElement content, Action act, double size, double margin = 0)
    {
        var button = new Border
        {
            Width = size, Height = size, Background = Brushes.Transparent, Cursor = Cursors.Hand, Margin = new(margin, 0, margin, 0),
            Child = content, Opacity = 0.88, RenderTransformOrigin = new(0.5, 0.5), RenderTransform = new ScaleTransform(1, 1),
        };
        if (content is Icon icon) { icon.HorizontalAlignment = HorizontalAlignment.Center; icon.VerticalAlignment = VerticalAlignment.Center; }
        button.MouseEnter += (_, _) => Fade(button, 1, 120);
        button.MouseLeave += (_, _) => { Fade(button, 0.88, 120); Squeeze(button, 1); };
        button.MouseLeftButtonDown += (_, e) => { e.Handled = true; Squeeze(button, 0.9); };
        button.MouseLeftButtonUp += (_, e) => { e.Handled = true; Squeeze(button, 1); act(); };
        return button;
    }

    private static void Squeeze(UIElement element, double to)
    {
        var scale = (ScaleTransform)element.RenderTransform;
        var move = new DoubleAnimation(to, TimeSpan.FromMilliseconds(110)) { EasingFunction = new QuadraticEase() };
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, move);
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, move);
    }

    private static void Fade(UIElement element, double to, double ms = 260) =>
        element.BeginAnimation(OpacityProperty, new DoubleAnimation(to, TimeSpan.FromMilliseconds(ms)));

    // ---- The song -----------------------------------------------------------------

    private void ShowSong()
    {
        string icon = _media.IsPlaying ? "pause" : "play";
        if (icon != _playIcon && _play.Child is Icon playing)
        {
            _playIcon = playing.Kind = icon;
            // The play triangle looks off centre unless it moves a little to the right.
            playing.Margin = new(icon == "play" ? 4 : 0, 0, 0, 0);
        }
        if (_media.Track is not { } track || ReferenceEquals(track, _shown)) return;
        bool sameArt = _shown is not null && _shown.Title == track.Title && _shown.Artist == track.Artist && track.Art is null;
        _shown = track;
        _title.Text = track.Title;
        _artist.Text = track.Artist;
        if (sameArt) return; // Players send the words first and the picture a moment later.
        ShowCover(track.Art);
    }

    private void ShowCover(BitmapSource? art)
    {
        if (art is null)
        {
            _cover.Background = new LinearGradientBrush(Color.FromRgb(0x3A, 0x30, 0x4A), Color.FromRgb(0x1E, 0x1A, 0x26), 45);
            _cover.Child = new Icon("music-notes", 120) { Opacity = 0.5, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        }
        else
        {
            _cover.Background = new ImageBrush(art) { Stretch = Stretch.UniformToFill };
            _cover.Child = null;
        }

        // The new blurred cover fades in over the old one, which then goes.
        UIElement layer = art is null
            ? new Border { Background = new SolidColorBrush(Color.FromRgb(0x2A, 0x22, 0x38)) }
            : new Image
            {
                // A small copy, blurred again: the same soft colours for much less work.
                Source = Small(art), Stretch = Stretch.UniformToFill, Margin = new(-260),
                Effect = new BlurEffect { Radius = 140, RenderingBias = RenderingBias.Performance },
                CacheMode = new BitmapCache(),
            };
        RenderOptions.SetBitmapScalingMode(layer, BitmapScalingMode.HighQuality);
        layer.Opacity = 0;
        _back.Children.Add(layer);
        // Bright covers get a darker veil, so the screen stays dark and the white words stay readable.
        double light = art is null ? 0 : Lightness(Small(art));
        byte alpha = (byte)(0xB8 + Math.Clamp((light - 0.35) / 0.5, 0, 1) * (0xE8 - 0xB8));
        _veil.BeginAnimation(SolidColorBrush.ColorProperty, new ColorAnimation(Color.FromArgb(alpha, 10, 6, 18), TimeSpan.FromMilliseconds(700)));
        var appear = new DoubleAnimation(1, TimeSpan.FromMilliseconds(700));
        appear.Completed += (_, _) => { while (_back.Children.Count > 1) _back.Children.RemoveAt(0); };
        layer.BeginAnimation(OpacityProperty, appear);
    }

    /// <summary>How light a picture is on average, from 0 to 1.</summary>
    private static double Lightness(BitmapSource picture)
    {
        var pixels = new FormatConvertedBitmap(picture, PixelFormats.Bgra32, null, 0);
        var bytes = new byte[pixels.PixelWidth * pixels.PixelHeight * 4];
        pixels.CopyPixels(bytes, pixels.PixelWidth * 4, 0);
        double sum = 0;
        for (int i = 0; i < bytes.Length; i += 4) sum += 0.114 * bytes[i] + 0.587 * bytes[i + 1] + 0.299 * bytes[i + 2];
        return bytes.Length == 0 ? 0 : sum / (bytes.Length / 4) / 255;
    }

    private static BitmapSource Small(BitmapSource art)
    {
        double scale = 16.0 / Math.Max(art.PixelWidth, art.PixelHeight);
        if (scale >= 1) return art;
        var small = new TransformedBitmap(art, new ScaleTransform(scale, scale));
        small.Freeze();
        return small;
    }

    private void Follow(bool jump = false)
    {
        var now = _media.Position;
        _words.Follow(now + Early, jump);
        bool known = _media.Duration > TimeSpan.Zero;
        _elapsed.Text = known ? Format(now) : "";
        _total.Text = known ? Format(_media.Duration) : "";
        _fill.Width = known && _seek.ActualWidth > 0 ? _seek.ActualWidth * Math.Clamp(now / _media.Duration, 0, 1) : 0;
    }

    private static string Format(TimeSpan t) =>
        t.TotalHours >= 1 ? $"{(int)t.TotalHours}:{t:mm\\:ss}" : $"{(int)t.TotalMinutes}:{t:ss}";

    // ---- Mouse and keys -------------------------------------------------------------

    /// <summary>The pointer and the leave button go while the mouse rests.</summary>
    private void Rest()
    {
        _still.Stop();
        if (_buttons.IsMouseOver || _seek.IsMouseOver || _exit.IsMouseOver) return;
        Mouse.OverrideCursor = null;
        Cursor = Cursors.None;
        ForceCursor = true;
        Fade(_exit, 0, 400);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var at = e.GetPosition(this);
        if ((at - _lastMouse).Length < 2) return; // Windows sends a move now and then without one.
        _lastMouse = at;
        if (Cursor == Cursors.None)
        {
            Cursor = null;
            ForceCursor = false;
            Fade(_exit, _exit.IsMouseOver ? 1 : 0.5, 200);
        }
        _still.Stop();
        _still.Start();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        switch (e.Key)
        {
            case Key.Escape: Close(); break;
            case Key.Space or Key.MediaPlayPause: _ = _media.PlayPause(); break;
            case Key.Right: _ = _media.Next(); break;
            case Key.Left: _ = _media.Previous(); break;
            default: return;
        }
        e.Handled = true;
    }

    // ---- The screen ---------------------------------------------------------------------

    /// <summary>The whole screen the mouse is on, the taskbar's part included.</summary>
    private void FillScreen()
    {
        var handle = new WindowInteropHelper(this).Handle;
        Native.GetCursorPos(out var mouse);
        var screen = MonitorFromPoint(new Spot { X = mouse.X, Y = mouse.Y }, 2);
        var info = new ScreenInfo { Size = Marshal.SizeOf<ScreenInfo>() };
        if (!GetMonitorInfo(screen, ref info)) return;
        var r = info.Whole;
        SetWindowPos(handle, IntPtr.Zero, r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top, 0x0004 | 0x0010);
    }

    /// <summary>
    /// Opened from the island, which never takes the keyboard, so Windows would leave the app before it in
    /// front. Joined to that app's input for a moment, Windows lets the lyrics come forward, Esc included.
    /// </summary>
    private void TakeFront()
    {
        var handle = new WindowInteropHelper(this).Handle;
        var front = Native.GetForegroundWindow();
        if (front == handle) return;
        uint theirs = GetWindowThreadProcessId(front, IntPtr.Zero), ours = GetCurrentThreadId();
        bool joined = theirs != 0 && theirs != ours && AttachThreadInput(ours, theirs, true);
        try
        {
            BringWindowToTop(handle);
            Native.SetForegroundWindow(handle);
            Activate();
        }
        finally { if (joined) AttachThreadInput(ours, theirs, false); }
    }

    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window, IntPtr process);
    [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
    [DllImport("user32.dll")] private static extern bool AttachThreadInput(uint from, uint to, bool join);
    [DllImport("user32.dll")] private static extern bool BringWindowToTop(IntPtr window);

    [StructLayout(LayoutKind.Sequential)] private struct Spot { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] private struct Box { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] private struct ScreenInfo { public int Size; public Box Whole, Work; public int Flags; }

    [DllImport("user32.dll")] private static extern IntPtr MonitorFromPoint(Spot point, int flags);
    [DllImport("user32.dll")] private static extern bool GetMonitorInfo(IntPtr screen, ref ScreenInfo info);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);

#if DEBUG
    internal string Now => $"note '{_note.Text}', song '{_title.Text}', time {_elapsed.Text}/{_total.Text}, cursor {(Cursor == Cursors.None ? "hidden" : "shown")}";
#endif
}
