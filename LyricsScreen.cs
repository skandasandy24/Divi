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

    /// <summary>The other letters are wanted.</summary>
    public event Action? OtherLetters;

    private readonly MediaService _media;
    private readonly Settings _settings;
    /// <summary>The lyrics word by word. Lies over everything but the buttons.</summary>
    private readonly KineticLyrics _effect;
    private readonly Border _effects = new() { Width = 56, Height = 56, Background = Brushes.Transparent, Cursor = Cursors.Hand };
    /// <summary>English letters or the song's own, as in the island. Only there for songs that have both.</summary>
    private readonly Border _letters = new() { Width = 56, Height = 56, Background = Brushes.Transparent, Cursor = Cursors.Hand, Visibility = Visibility.Collapsed };
    private readonly TextBlock _hint = Text(22, FontWeights.SemiBold, 0);
    /// <summary>Behind the time and the buttons while an effect is on.</summary>
    private readonly Border _plate = new() { Width = 620, Height = 56, CornerRadius = new(28), Background = new SolidColorBrush(Color.FromArgb(0xE6, 0x17, 0x16, 0x1B)), Visibility = Visibility.Collapsed };
    private readonly StackPanel _names = new() { Width = CoverSize };
    private readonly Grid _time = new() { Width = CoverSize }, _row = new() { Width = CoverSize };
    /// <summary>Between two songs the effect waits a moment for the next words, instead of flashing the other look.</summary>
    private readonly DispatcherTimer _leaveEffect = new() { Interval = TimeSpan.FromSeconds(2.5) };
    private bool _timed, _saying, _effectOn, _resting;
    /// <summary>The island's music page background, on the whole screen: soft spots in the cover's colours that drift.</summary>
    private readonly Mood _mood = new();
    private readonly Border _cover = new() { Width = CoverSize, Height = CoverSize, CornerRadius = new(20) };
    private readonly TextBlock _title = Text(36, FontWeights.SemiBold, 1), _artist = Text(24, FontWeights.Normal, 0.55);
    private readonly TextBlock _elapsed = Text(19, FontWeights.Normal, 0.55), _total = Text(19, FontWeights.Normal, 0.55);
    private readonly SongBar _seek = new() { Height = 28, Thickness = 5, Margin = new(16, 0, 16, 0) };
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

    public LyricsScreen(MediaService media, Settings settings)
    {
        (_media, _settings) = (media, settings);
        _effect = new(() => _media.Position + Early, () => _media.IsPlaying) { Visibility = Visibility.Collapsed };
        _leaveEffect.Tick += (_, _) => UpdateEffect(now: true);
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
        // Drifts only while it can be seen, not while minimized.
        IsVisibleChanged += (_, _) => Move();
        StateChanged += (_, _) => Move();
        Activated += (_, _) => { Topmost = true; InFront = true; Front?.Invoke(true); };
        // Behind another window it is an ordinary window, so the taskbar and the island can be above it.
        Deactivated += (_, _) => { Topmost = false; InFront = false; Front?.Invoke(false); };
        Closed += (_, _) =>
        {
            _media.Changed -= ShowSong;
            _mood.Moving = _effect.Running = false;
            _leaveEffect.Stop();
            _tick.Stop();
            _still.Stop();
            InFront = false;
        };
    }

    // ---- What the island passes on ----------------------------------------------

    public void ShowWords(IReadOnlyList<LyricLine> lines, bool timed)
    {
        _words.Show(lines, timed);
        _timed = timed;
        _effect.Show(timed ? lines : []);
        Follow(jump: true);
        UpdateEffect();
    }

    /// <summary>A sentence in place of the lyrics, or null for the lyrics.</summary>
    public void Say(string? note)
    {
        _note.Text = note ?? "";
        Fade(_note, note is null ? 0 : 1);
        Fade(_words, note is null ? 1 : 0);
        _saying = note is not null;
        if (_saying) _effect.Show([]); // Not the words of the song before.
        _words.IsHitTestVisible = !_saying && !_effectOn;
        UpdateEffect();
    }

    /// <param name="both">The song has its own letters and English ones.</param>
    public void ShowLetters(bool both, bool original)
    {
        _letters.Visibility = both ? Visibility.Visible : Visibility.Collapsed;
        _letters.ToolTip = original ? "Show in English letters" : "Show the original letters";
        Canvas.SetLeft(_hint, StageWidth - 56 * (both ? 3 : 2) - 44 - (both ? 24 : 12) - 716);
    }

    // ---- The effect -------------------------------------------------------------

    private void Move()
    {
        bool seen = IsVisible && WindowState != WindowState.Minimized;
        _effect.Running = seen && _effectOn;
        _mood.Moving = seen && !_effectOn;
    }

    private void NextEffect()
    {
        _settings.LyricsEffect = (LyricsEffect)(((int)_settings.LyricsEffect + 1) % 3);
        UpdateEffect(now: true);
        string name = _settings.LyricsEffect switch { LyricsEffect.WhiteOnBlack => "White on black", LyricsEffect.BlackOnWhite => "Black on white", _ => "Normal" };
        if (_settings.LyricsEffect != LyricsEffect.None && !_effectOn) name += _saying ? ", with the next lyrics" : ". Not for this song: its lyrics have no times";
        _hint.Text = name;
        var show = new DoubleAnimationUsingKeyFrames();
        foreach (var (value, at) in new[] { (1.0, 0.12), (1.0, 2.2), (0.0, 2.6) }) show.KeyFrames.Add(new LinearDoubleKeyFrame(value, TimeSpan.FromSeconds(at)));
        _hint.BeginAnimation(OpacityProperty, show);
    }

    /// <param name="now">Without waiting for the words of the next song.</param>
    private void UpdateEffect(bool now = false)
    {
        bool chosen = _settings.LyricsEffect != LyricsEffect.None, on = chosen && _timed && !_saying;
        if (on || now || !_effectOn) _leaveEffect.Stop(); else { _leaveEffect.Stop(); _leaveEffect.Start(); return; }
        _effect.Dark = _settings.LyricsEffect != LyricsEffect.BlackOnWhite;
        // The buttons in the corner lie on the effect itself, the others on a dark plate.
        var ink = on && !_effect.Dark ? Brushes.Black : Brushes.White;
        System.Windows.Documents.TextElement.SetForeground(_exit, ink);
        System.Windows.Documents.TextElement.SetForeground(_effects, ink);
        System.Windows.Documents.TextElement.SetForeground(_letters, ink);
        _hint.Foreground = ink;
        if (on == _effectOn) return;
        _effectOn = on;
        _effect.Visibility = _plate.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        foreach (var part in new UIElement[] { _cover, _names, _words, _note }) part.Visibility = on ? Visibility.Collapsed : Visibility.Visible;
        _words.IsHitTestVisible = !on && !_saying;
        // With an effect, one small row at the very bottom, so that it is not in the way of the words.
        _buttons.LayoutTransform = on ? new ScaleTransform(0.5, 0.5) : Transform.Identity;
        _row.Width = on ? 140 : CoverSize;
        _time.Width = on ? 420 : CoverSize;
        Canvas.SetLeft(_row, on ? 666 : Left0);
        Canvas.SetLeft(_time, on ? 826 : Left0);
        Canvas.SetTop(_row, on ? 1019 : 900);
        Canvas.SetTop(_time, on ? 1024 : 846);
        _still.Interval = TimeSpan.FromSeconds(on ? 2 : 3);
        if (!_resting) StayAwhile();
        ShowControls(!on || !_resting, 0);
        if (on)
        {
            _effect.Opacity = 0;
            Fade(_effect, 1, 260);
        }
        Move();
    }

    /// <summary>With an effect on, the time and the buttons are only there while the mouse moves.</summary>
    private void ShowControls(bool shown, double ms)
    {
        foreach (var part in new UIElement[] { _plate, _time, _row })
        {
            Fade(part, shown ? 1 : 0, ms);
            part.IsHitTestVisible = shown;
        }
    }

    // ---- Building ---------------------------------------------------------------

    private UIElement Build()
    {
        var stage = new Canvas { Width = StageWidth, Height = StageHeight };

        _cover.Effect = new DropShadowEffect { BlurRadius = 90, ShadowDepth = 36, Direction = 270, Opacity = 0.6, Color = Colors.Black };
        Place(stage, _cover, Left0, 190);

        _artist.Margin = new(0, 6, 0, 0);
        _names.Children.Add(_title);
        _names.Children.Add(_artist);
        Place(stage, _names, Left0, 750);
        Place(stage, _plate, (StageWidth - 620) / 2, StageHeight - 56 - 14);

        _time.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        _time.ColumnDefinitions.Add(new());
        _time.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        _seek.Moved += ShowTimes;
        _elapsed.VerticalAlignment = _total.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(_seek, 1);
        Grid.SetColumn(_total, 2);
        _time.Children.Add(_elapsed);
        _time.Children.Add(_seek);
        _time.Children.Add(_total);
        Place(stage, _time, Left0, 846);

        _buttons.Children.Add(Press(new Icon("skip-back", 32), () => _ = _media.Previous(), 64));
        _play.Child = new Icon("play", 30) { Foreground = new SolidColorBrush(Color.FromRgb(0x14, 0x12, 0x18)), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        _buttons.Children.Add(Press(_play, () => _ = _media.PlayPause(), 76, margin: 34));
        _buttons.Children.Add(Press(new Icon("skip-forward", 32), () => _ = _media.Next(), 64));
        _row.Children.Add(_buttons);
        Place(stage, _row, Left0, 900);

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

        _effects.Child = new Icon("sparkle", 30) { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        _effects.ToolTip = "Lyrics effect";
        _effects.Opacity = 0.5;
        _effects.MouseEnter += (_, _) => Fade(_effects, 1, 120);
        _effects.MouseLeave += (_, _) => Fade(_effects, 0.5, 120);
        _effects.MouseLeftButtonDown += (_, e) => e.Handled = true; // Two quick clicks are two looks on, not a double click.
        _effects.MouseLeftButtonUp += (_, e) => { e.Handled = true; NextEffect(); };
        Place(stage, _effects, StageWidth - 56 * 2 - 44 - 12, 40);
        _letters.Child = new Icon("translate", 30) { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        _letters.Opacity = 0.5;
        _letters.MouseEnter += (_, _) => Fade(_letters, 1, 120);
        _letters.MouseLeave += (_, _) => Fade(_letters, 0.5, 120);
        _letters.MouseLeftButtonDown += (_, e) => e.Handled = true;
        _letters.MouseLeftButtonUp += (_, e) => { e.Handled = true; OtherLetters?.Invoke(); };
        Place(stage, _letters, StageWidth - 56 * 3 - 44 - 24, 40);
        _hint.Width = 700;
        _hint.TextAlignment = TextAlignment.Right;
        _hint.IsHitTestVisible = false;
        Place(stage, _hint, StageWidth - 56 * 2 - 44 - 12 - 716, 53);

        // The cover's colours drift behind everything, over the whole screen, beyond the stage when the screen isn't 16:9.
        var veil = new Border { Background = _veil };
        var root = new Grid();
        root.Children.Add(_mood);
        root.Children.Add(veil);
        root.Children.Add(_effect);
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
            // No extra shift: the play icon is already drawn a little right in its box, so that its weight is in the middle.
            _playIcon = playing.Kind = icon;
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
            _cover.Background = CoverArt.Brush(art);
            _cover.Child = null;
        }

        // The new colours flow into the drifting background.
        var colors = CoverArt.Palette(art);
        _mood.Show(colors);
        // Bright colours get a darker veil, so the screen stays dark and the white words stay readable.
        double light = colors.Average(c => (0.299 * c.R + 0.587 * c.G + 0.114 * c.B) / 255);
        byte alpha = (byte)(0x70 + Math.Clamp((light - 0.3) / 0.5, 0, 1) * (0xB4 - 0x70));
        _veil.BeginAnimation(SolidColorBrush.ColorProperty, new ColorAnimation(Color.FromArgb(alpha, 10, 6, 18), TimeSpan.FromMilliseconds(900)));
    }

    private void Follow(bool jump = false)
    {
        _words.Follow(_media.Position + Early, jump);
        ShowTimes();
    }

    private void ShowTimes()
    {
        var now = _seek.Follow(_media);
        bool known = _media.Duration > TimeSpan.Zero;
        _elapsed.Text = known ? Format(now) : "";
        _total.Text = known ? Format(_media.Duration) : "";
    }

    private static string Format(TimeSpan t) =>
        t.TotalHours >= 1 ? $"{(int)t.TotalHours}:{t:mm\\:ss}" : $"{(int)t.TotalMinutes}:{t:ss}";

    // ---- Mouse and keys -------------------------------------------------------------

    /// <summary>The pointer and the leave button go while the mouse rests.</summary>
    private void Rest()
    {
        _still.Stop();
        // With an effect the words come first: the buttons go even with the mouse on them, but not out of the hand.
        if (_effectOn && _seek.IsMouseCaptured) { StayAwhile(); return; }
        if (!_effectOn && (_buttons.IsMouseOver || _seek.IsMouseOver || _exit.IsMouseOver || _effects.IsMouseOver || _letters.IsMouseOver)) return;
        _resting = true;
        Mouse.OverrideCursor = null;
        Cursor = Cursors.None;
        ForceCursor = true;
        Fade(_exit, 0, 400);
        Fade(_effects, 0, 400);
        Fade(_letters, 0, 400);
        if (_effectOn) ShowControls(false, 400);
    }

    /// <summary>The buttons stay for a few seconds from now.</summary>
    private void StayAwhile()
    {
        _still.Stop();
        _still.Start();
    }

    /// <summary>A click without moving the mouse counts as well.</summary>
    protected override void OnPreviewMouseUp(MouseButtonEventArgs e)
    {
        base.OnPreviewMouseUp(e);
        StayAwhile();
    }

    private void Wake()
    {
        if (Cursor == Cursors.None)
        {
            Cursor = null;
            ForceCursor = false;
            _resting = false;
            Fade(_exit, _exit.IsMouseOver ? 1 : 0.5, 200);
            Fade(_effects, _effects.IsMouseOver ? 1 : 0.5, 200);
            Fade(_letters, _letters.IsMouseOver ? 1 : 0.5, 200);
            if (_effectOn) ShowControls(true, 200);
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var at = e.GetPosition(this);
        if ((at - _lastMouse).Length < 2) return; // Windows sends a move now and then without one.
        _lastMouse = at;
        Wake();
        StayAwhile();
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
    internal KineticLyrics Effect => _effect;
    internal bool EffectOn => _effectOn;
    internal Border Letters => _letters;
    internal void PressLetters() => _letters.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = MouseLeftButtonUpEvent });
    internal void PressEffects() => _effects.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = MouseLeftButtonUpEvent });
    internal bool ControlsShown => _row.IsHitTestVisible;
    internal void RestNow() => Rest();
    internal void WakeNow() { Wake(); StayAwhile(); }
    internal Rect Panel => _plate.TransformToAncestor(this).TransformBounds(new(_plate.RenderSize));
    internal (UIElement Play, UIElement Time) Controls => (_play, _seek);
    internal SongBar SeekNow => _seek;
    internal string TimesNow => _elapsed.Text;
    internal bool MoodMoving => _mood.Moving;
    internal string Now => $"note '{_note.Text}', song '{_title.Text}', time {_elapsed.Text}/{_total.Text}, cursor {(Cursor == Cursors.None ? "hidden" : "shown")}";
#endif
}
