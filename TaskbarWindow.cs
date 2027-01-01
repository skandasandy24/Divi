using System.ComponentModel;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;
using Windows.Networking.Connectivity;

namespace Divi;

/// <summary>
/// Divi's own taskbar, on the main screen: its window, its place and the Windows taskbar it stands in for.
/// What is on it is in TaskbarWindow.Content.cs.
/// </summary>
public sealed partial class TaskbarWindow : Window
{
    private const double Gap = 14, Headroom = 30;

    private readonly Settings _settings;
    private readonly MediaService _media;
    private readonly AudioService _audio;
    private readonly Action _openSettings;
    private readonly bool _demo;

    private readonly Grid _stage = new();
    private readonly TranslateTransform _shift = new();
    /// <summary>0 = in place, 1 = below the screen.</summary>
    private readonly Spring _slide = new(1, 0.32, 0.08);
    private readonly DispatcherTimer _watch = new() { Interval = TimeSpan.FromMilliseconds(250) };
    private readonly DispatcherTimer _soon = new() { Interval = TimeSpan.FromMilliseconds(60) };

    private GlassPane? _glass;
    private IntPtr _handle;
    private FullApp? _full;
    private uint _shellMessage, _restartMessage, _barMessage;
    private bool _registered, _sliding, _closing, _opening;
    private long _ticks, _leftAt;
    private double _scale = 1, _fit = 1;
    private TimeSpan _lastFrame;

    /// <param name="demo">Only draws. Leaves the Windows taskbar and the real apps alone.</param>
    public TaskbarWindow(Settings settings, MediaService media, AudioService audio, Action openSettings, bool demo = false)
    {
        (_settings, _media, _audio, _openSettings, _demo) = (settings, media, audio, openSettings, demo);
        Title = "Divi taskbar";
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true;
        Background = null;
        Foreground = Brushes.White;
        Topmost = true;
        ShowInTaskbar = ShowActivated = false;
        UseLayoutRounding = true;
        FontFamily = new("Segoe UI Variable Text, Segoe UI");
        Content = _stage;
        _stage.RenderTransform = _shift;

        _watch.Tick += (_, _) => Watch();
        _soon.Tick += (_, _) => { _soon.Stop(); ReadApps(); };
        _stage.LayoutUpdated += (_, _) => { Fit(); PlaceGlass(); };
        _stage.MouseRightButtonUp += (_, _) => BarMenu();
        PreviewMouseDown += (_, _) => Boxes?.Remember();
        _settings.PropertyChanged += OnSetting;
        _media.Changed += ShowSong;
        _audio.VolumeChanged += ShowSound;
        SystemEvents.DisplaySettingsChanged += OnDisplayChanged;
        SystemEvents.PowerModeChanged += OnPowerChanged;
        NetworkInformation.NetworkStatusChanged += OnNetworkChanged;

        LightMode.Changed += LightChanged;
        _copies = new(Dispatcher);
        SourceInitialized += (_, _) => Begin();
        Closed += (_, _) => End();
        Build();
        Place();
    }

    // ---- Beginning and end --------------------------------------------------

    private void Begin()
    {
        _handle = new WindowInteropHelper(this).Handle;
        Native.MakeOverlay(this);
        if (_demo) { SlideTo(0, now: true); return; }

        HwndSource.FromHwnd(_handle)!.AddHook(OnMessage);
        _shellMessage = RegisterWindowMessage("SHELLHOOK");
        _restartMessage = RegisterWindowMessage("TaskbarCreated");
        _barMessage = RegisterWindowMessage("DiviBar");
        RegisterShellHookWindow(_handle);

        var pins = _settings.TaskbarPins ?? OpenApps.WindowsPins();
        var tidy = OpenApps.Tidy(pins);
        if (_settings.TaskbarPins is null || !tidy.SequenceEqual(pins)) _settings.TaskbarPins = tidy;
        RealTaskbar.Hide();
        Reserve();
        ReadApps();
        ShowNetwork();
        PaceWatch();
        _watch.Start();
        WatchFront();
        PrepareAnimator();
        SlideTo(0);
        Boxes = new(_settings, _media, _audio, Brightness, _handle, SpotOf, BarTop, keys: true) { OwnMenu = OwnMenu, Copies = _copies };
        ShowClipboard();
    }

    private void End()
    {
        _closing = true;
        Boxes?.Dispose();
        _copies.Dispose();
        LightMode.Changed -= LightChanged;
        _watch.Stop();
        _soon.Stop();
        CompositionTarget.Rendering -= OnFrame;
        _settings.PropertyChanged -= OnSetting;
        _media.Changed -= ShowSong;
        _audio.VolumeChanged -= ShowSound;
        SystemEvents.DisplaySettingsChanged -= OnDisplayChanged;
        SystemEvents.PowerModeChanged -= OnPowerChanged;
        NetworkInformation.NetworkStatusChanged -= OnNetworkChanged;
        _glass?.Dispose();
        _glass = null;
        _animator?.Dispose();
        _animator = null;
        _previews?.Close();
        _previews = null;
        if (_demo) return;
        StopWatchingFront();
        StopWatchingOverflow();
        DeregisterShellHookWindow(_handle);
        Release();
        RealTaskbar.Restore();
    }

    private void OnSetting(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(Settings.TaskbarLook) or nameof(Settings.Outline) or nameof(Settings.OutlineWidth)
                or nameof(Settings.TaskbarLeft) or nameof(Settings.TaskbarShowDesktop) or nameof(Settings.TaskbarSize)
                or nameof(Settings.TaskbarFull) or nameof(Settings.TaskbarBackground):
                if (e.PropertyName is nameof(Settings.TaskbarLook) or nameof(Settings.TaskbarFull) or nameof(Settings.TaskbarBackground) && !_demo)
                    CrashLog.Note($"Taskbar look {_settings.TaskbarLook}, full width {Full}, background {_settings.TaskbarBackground}");
                Build();
                Place();
                if (_demo) break;
                Reserve();
                ReadApps();
                ShowNetwork();
                break;
            case nameof(Settings.TaskbarTransparency): Repaint(); break;
            case nameof(Settings.ClipboardHistory) or nameof(Settings.DiviBoxes): ShowClipboard(); break;
            case nameof(Settings.Clock24) or nameof(Settings.TaskbarSeconds): ShowTime(); break;
            case nameof(Settings.TaskbarTime) or nameof(Settings.TaskbarDate): ShowTime(); ShowSong(); break;
            case nameof(Settings.TaskbarBattery) or nameof(Settings.TaskbarBatteryStyle): ShowBattery(); break;
            case nameof(Settings.Music) or nameof(Settings.TaskbarMusic): ShowSong(); break;
            case nameof(Settings.TaskbarPins) or nameof(Settings.TaskbarFlash): ReadApps(); break;
            case nameof(Settings.WindowAnimation): PrepareAnimator(); break;
            case nameof(Settings.TaskbarPreviews): _previews?.Leave(now: true); foreach (var (_, button) in _buttons) button.ShowTip(!_settings.TaskbarPreviews); break;
            case nameof(Settings.TaskbarNames): _namesFit = true; ShowNames(); break;
            case nameof(Settings.TaskbarAutoHide):
                if (_demo) break;
                Reserve();
                PaceWatch();
                break;
        }
    }

    private readonly ClipboardHistory _copies;

    /// <summary>The button and what is behind it. Without Divi's own boxes there is no place to show the history.</summary>
    private void ShowClipboard()
    {
        bool on = _settings is { ClipboardHistory: true, DiviBoxes: true };
        _clip.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        if (!_demo && !_closing) _copies.On = on;
        if (!on && Boxes?.Now?.Kind == BoxKind.Clipboard) Boxes.Close();
    }

    private void PaceWatch() => _watch.Interval = TimeSpan.FromMilliseconds(_settings.TaskbarAutoHide ? 80 : LightMode.Wait(250, 500));

    private void LightChanged()
    {
        if (_closing) return;
        UseGlass();
        PrepareAnimator();
        if (!_demo) PaceWatch();
    }

    /// <summary>There while something shows through the bar, and gone in light mode.</summary>
    private void UseGlass()
    {
        if (Blurred && !LightMode.Now && !_demo) { _glass ??= GlassPane.Create(); PlaceGlass(); }
        else { _glass?.Dispose(); _glass = null; }
    }

    private void OnDisplayChanged(object? sender, EventArgs e) => Dispatcher.BeginInvoke(() =>
    {
        if (_closing) return;
        _previews?.Leave(now: true);
        Place();
        if (!_demo) Reserve();
    });

    private void OnNetworkChanged(object sender) => Dispatcher.BeginInvoke(ShowNetwork);

    /// <summary>Plugged in or out, or the level changed: Windows says so here.</summary>
    private void OnPowerChanged(object? sender, PowerModeChangedEventArgs e) => Dispatcher.BeginInvoke(ShowBattery);

    // ---- Place on the screen ------------------------------------------------

    private bool Full => _settings.TaskbarFull;
    private bool Attached => Full || _settings.TaskbarLook is TaskbarLook.Facet or TaskbarLook.Notch;
    private double Body => Full ? 58 : _settings.TaskbarLook switch { TaskbarLook.Facet => 68, TaskbarLook.Notch => 66, _ => 64 };
    /// <summary>Whether Windows blurs what is behind the bar.</summary>
    private bool Blurred => Full ? _settings.TaskbarBackground == TaskbarBackground.Translucent : _settings.TaskbarLook == TaskbarLook.Glass;
    private double Hidden => (Body + Gap + 8) * _scale;

    private void Place()
    {
        // The looks were drawn on a 1920 wide screen. Smaller ones get a bar in proportion.
        _scale = Math.Clamp(SystemParameters.PrimaryScreenWidth / 1920, 0.75, 1) * _settings.TaskbarSize switch { TaskbarSize.Small => 0.86, TaskbarSize.Large => 1.14, _ => 1 };
        ApplyScale();
        Width = SystemParameters.PrimaryScreenWidth;
        Height = Math.Ceiling((Body + Gap + Headroom) * _scale);
        Left = 0;
        Top = SystemParameters.PrimaryScreenHeight - Height;
        _shift.Y = _slide.Value * Hidden;
    }

    private void ApplyScale() => _stage.LayoutTransform = new ScaleTransform(_scale * _fit, _scale * _fit);

    /// <summary>With very many apps, everything gets a little smaller instead of running off the screen.</summary>
    private void Fit()
    {
        double needed = _bar.Children.Cast<UIElement>().Sum(c => c.DesiredSize.Width) * _scale;
        double room = SystemParameters.PrimaryScreenWidth - 48;
        if (needed > room && _settings.TaskbarNames && _namesFit)
        {
            _namesFit = false; // Names go first, before anything gets smaller.
            ShowNames();
            return;
        }
        double fit = needed > 0 ? Math.Min(1, room / needed) : 1;
        if (Math.Abs(fit - _fit) < 0.004) return;
        _fit = fit;
        ApplyScale();
    }

    private void PlaceGlass()
    {
        if (_glass is null || _handle == IntPtr.Zero || _bar.Children.Count == 0 || !_bar.IsDescendantOf(this)) return;
        if (_slide.Value > 0.98) { _glass.Hide(); return; }
        var dpi = VisualTreeHelper.GetDpi(this);
        var body = (FrameworkElement)_bar.Children[0];
        var box = body.TransformToAncestor(this).TransformBounds(new(0, 0, body.ActualWidth, body.ActualHeight));
        box.Scale(dpi.DpiScaleX, dpi.DpiScaleY);
        _glass.Place(_handle, new((int)(Left * dpi.DpiScaleX), (int)(Top * dpi.DpiScaleY), (int)(Width * dpi.DpiScaleX), (int)(Height * dpi.DpiScaleY)), box, square: Full);
    }

    private void SlideTo(double target, bool now = false)
    {
        if (target != 0) _previews?.Leave(now: true);
        _slide.Target = target;
        if (now || !SystemParameters.ClientAreaAnimation)
        {
            _slide.Snap();
            _shift.Y = _slide.Value * Hidden;
            PlaceGlass();
        }
        else if (!_sliding && _slide.Value != target)
        {
            _sliding = true;
            _lastFrame = TimeSpan.Zero;
            CompositionTarget.Rendering += OnFrame;
        }
    }

    private void OnFrame(object? sender, EventArgs e)
    {
        var now = ((RenderingEventArgs)e).RenderingTime;
        if (now == _lastFrame) return;
        _slide.Advance(_lastFrame == TimeSpan.Zero ? 1.0 / 60 : Math.Min((now - _lastFrame).TotalSeconds, 0.05), 0.002);
        _lastFrame = now;
        _shift.Y = _slide.Value * Hidden;
        PlaceGlass();
        if (_slide.Value != _slide.Target) return;
        CompositionTarget.Rendering -= OnFrame;
        _sliding = false;
    }

    /// <summary>Asks Windows to keep maximized windows clear of the bar.</summary>
    private void Reserve()
    {
        if (_settings.TaskbarAutoHide) { Release(); return; } // Windows get the whole screen, and the bar comes over them.
        var data = new RealTaskbar.BarData { Size = Marshal.SizeOf<RealTaskbar.BarData>(), Window = _handle, Message = _barMessage, Edge = 3 };
        if (!_registered) _registered = RealTaskbar.SHAppBarMessage(0, ref data) != IntPtr.Zero;
        var dpi = VisualTreeHelper.GetDpi(this);
        int bottom = (int)Math.Round(SystemParameters.PrimaryScreenHeight * dpi.DpiScaleY);
        int tall = (int)Math.Ceiling((Attached ? Body : Body + Gap * 1.6) * _scale * dpi.DpiScaleY);
        (data.Left, data.Right, data.Bottom, data.Top) = (0, (int)Math.Round(SystemParameters.PrimaryScreenWidth * dpi.DpiScaleX), bottom, bottom - tall);
        RealTaskbar.SHAppBarMessage(3, ref data);
    }

    private void Release()
    {
        if (!_registered) return;
        var data = new RealTaskbar.BarData { Size = Marshal.SizeOf<RealTaskbar.BarData>(), Window = _handle };
        RealTaskbar.SHAppBarMessage(1, ref data);
        _registered = false;
    }

    // ---- Windows around it --------------------------------------------------

    private IntPtr OnMessage(IntPtr window, int message, IntPtr w, IntPtr l, ref bool handled)
    {
        if (message == _shellMessage)
        {
            if ((int)w == 0x8006) _calling.Add(l); // The app wants attention.
            if (!_soon.IsEnabled) _soon.Start();
        }
        else if (message == _restartMessage)
        {
            // Explorer came back, with its taskbar and without knowing about this one.
            _registered = false;
            RealTaskbar.Hide();
            Reserve();
        }
        return IntPtr.Zero;
    }

    private void Watch()
    {
        PutOverflowAway();
        ShowTime();
        if (Environment.TickCount64 - _batteryReadAt > 30_000) ShowBattery();
        RealTaskbar.KeepHidden();
        _full = AppWatch.Find(_full, false);
        var front = Native.GetForegroundWindow();
        if (front != IntPtr.Zero && !IsPanel(front) && !AppWatch.IsShell(front) && !AppWatch.OwnedByDivi(front)) _lastApp = front;
        // Start, Search and the other Windows panels bring the bar up over a fullscreen app or game, like Windows' own taskbar.
        bool windowsOpen = _full is not null && IsPanel(front);
        if (windowsOpen && !_overFull) Native.PutOnTop(_handle);
        _overFull = windowsOpen;
        SlideTo((_full is null || windowsOpen) && !LyricsScreen.InFront && Wanted() ? 0 : 1);
        // A game or a film keeps the keys of Windows as they are.
        if (Boxes is { Now: null }) Boxes.Remember();
        Boxes?.Listen(_full is null && !LyricsScreen.InFront);
        KeepOnTop();
        if (++_ticks % (_settings.TaskbarAutoHide ? 12 : 4) == 0) ReadApps(); // In case Windows kept something to itself.
    }

    /// <summary>
    /// While the bar is up, nothing but other always-on-top windows may cover it. A game left behind
    /// (Fortnite and other Unreal games) can slip above it when the focus goes to another app: the bar comes back over it.
    /// </summary>
    private void KeepOnTop()
    {
        if (_slide.Target != 0 || _handle == IntPtr.Zero) return;
        var dpi = VisualTreeHelper.GetDpi(this);
        int bottom = (int)Math.Round((Top + Height) * dpi.DpiScaleY);
        int top = bottom - (int)Math.Round(Body * _scale * dpi.DpiScaleY);
        var above = Native.NormalWindowAbove(_handle, 0, top, (int)Math.Round(Width * dpi.DpiScaleX), bottom,
            w => AppWatch.IsShell(w) || AppWatch.OwnedByDivi(w));
        if (above == IntPtr.Zero) return;
        long now = Environment.TickCount64;
        if (above == _raisedOver && now - _raisedAt < 2000) return; // Tried a moment ago: no fight with a window that keeps its place.
        if (above != _raisedOver) CrashLog.Note($"Bar put back on top, it was under {AppWatch.ClassOf(above)}");
        (_raisedOver, _raisedAt) = (above, now);
        Native.PutOnTop(_handle);
        PlaceGlass();
    }

    private IntPtr _raisedOver;
    private long _raisedAt;

    /// <summary>With auto-hide, the bar is there while the mouse is at the bottom edge or on the bar, or something of it is open.</summary>
    private bool Wanted()
    {
        if (!_settings.TaskbarAutoHide) return true;
        bool shown = _slide.Target == 0;
        bool needed = _dragging is not null || _menu?.IsOpen == true || _opening || _previews?.Busy == true || Boxes?.Now is not null || IsPanel(Native.GetForegroundWindow());
        if (Native.GetCursorPos(out var at))
        {
            var dpi = VisualTreeHelper.GetDpi(this);
            double bottom = SystemParameters.PrimaryScreenHeight * dpi.DpiScaleY, right = SystemParameters.PrimaryScreenWidth * dpi.DpiScaleX;
            bool onScreen = at.X >= 0 && at.X < right;
            needed |= onScreen && at.Y >= bottom - 2; // The edge.
            needed |= shown && onScreen && at.Y >= bottom - (Body + Gap) * _scale * dpi.DpiScaleY && _stage.IsMouseOver; // On the bar.
        }
        long now = Environment.TickCount64;
        if (needed) { _leftAt = 0; return true; }
        if (!shown) return false;
        if (_leftAt == 0) _leftAt = now;
        return now - _leftAt < 700; // A moment before it goes, in case the mouse comes back.
    }

    /// <summary>The parts of Windows that the bar's buttons open.</summary>
    private static bool IsPanel(IntPtr window) => AppWatch.ClassOf(window) is "ControlCenterWindow" or "Windows.UI.Core.CoreWindow" or "TopLevelWindowForOverflowXamlIsland" or Windows10.Overflow or "Shell_TrayWnd" or "#32768";

    /// <summary>
    /// The hidden icons of other programs, in Windows' own little window, without its taskbar.
    /// Win+B puts the focus on the taskbar's arrow even while it is hidden; that arrow is then pressed.
    /// </summary>
    internal async void HiddenIcons()
    {
        if (_opening) return;
        if (Windows10.Here) { await HiddenIconsOn10(); return; }
        _opening = true;
        try
        {
            if (IsOverflow(Native.GetForegroundWindow())) { Keys(Escape); return; } // A second click closes it.
            // Windows keeps the little window hidden between uses. It goes to its place before it shows,
            // and is put back the moment Windows moves it, so it never flashes at Windows' own spot.
            var overflow = FindWindow("TopLevelWindowForOverflowXamlIsland", null);
            if (overflow != IntPtr.Zero)
            {
                Unsee(overflow); // Until it stands in its place: Windows shows it at its own spot first.
                PlaceOverflow(overflow);
            }
            WatchOverflow(overflow);
            if (!await PressArrow()) return;
            for (int i = 0; i < 12; i++)
            {
                await Task.Delay(40);
                if (IsOverflow(Native.GetForegroundWindow())) { PlaceOverflow(Native.GetForegroundWindow()); break; }
            }
        }
        finally
        {
            _opening = false;
            // Whatever happened, it gets its shape back: never an invisible window that holds the focus.
            if (_overflow != IntPtr.Zero && IsWindowVisible(_overflow)) PlaceOverflow(_overflow);
            Reveal();
            // Its own moves are over once it has shown; the hook goes a little later.
            var watch = _overflowWatch;
            _ = Task.Delay(600).ContinueWith(_ => Dispatcher.BeginInvoke(() => { if (watch == _overflowWatch) StopWatchingOverflow(); }));
        }

        static bool IsOverflow(IntPtr window) => AppWatch.ClassOf(window) == "TopLevelWindowForOverflowXamlIsland";
    }

    private IntPtr _overflow10, _overflowFront;

    private async Task HiddenIconsOn10()
    {
        if (_overflow10 != IntPtr.Zero && IsWindowVisible(_overflow10)) { Windows10.Hide(_overflow10); _overflow10 = IntPtr.Zero; return; } // A second click closes it.
        _opening = true;
        try
        {
            var window = await Windows10.OpenOverflow();
            if (window == IntPtr.Zero || _closing) return;
            PlaceOverflow(window);
            Native.SetForegroundWindow(window);
            (_overflow10, _overflowFront) = (window, Native.GetForegroundWindow());
        }
        finally { _opening = false; }
    }

    /// <summary>On Windows 10: closes it when something else is used, in case Windows does not.</summary>
    private void PutOverflowAway()
    {
        if (_overflow10 == IntPtr.Zero || _opening) return;
        var front = Native.GetForegroundWindow();
        if (IsWindowVisible(_overflow10) && (front == IntPtr.Zero || front == _overflow10 || front == _overflowFront || AppWatch.ClassOf(front) == "#32768")) return; // An icon's own menu may be open.
        Windows10.Hide(_overflow10);
        _overflow10 = IntPtr.Zero;
    }

    // The panels of Windows. Windows 10 has others than Windows 11, and other keys for them.
    private void OpenBox(BoxKind kind, Action windows)
    {
        _previews?.Leave(now: true);
        if (Boxes is { On: true } boxes) boxes.Toggle(kind); else windows();
    }

    internal Boxes? Boxes { get; private set; }
    internal BrightnessService? Brightness { get; init; }

    private double BarTop() => ((FrameworkElement)_bar.Children[^1]).PointToScreen(new(0, 0)).Y / VisualTreeHelper.GetDpi(this).DpiScaleY;

    /// <summary>Where on the bar a box belongs. Start and Search stand over the middle of the bar, or at the left with the apps there.</summary>
    private Rect SpotOf(BoxKind kind)
    {
        UpdateLayout(); // Its theme may have changed a moment ago.
        FrameworkElement on = kind switch { BoxKind.Hidden => _caret!, BoxKind.Quick => _network, BoxKind.News => _bell, BoxKind.Clipboard => _clip, _ => _settings.TaskbarLeft ? _start : _bar };
        if (!on.IsVisible) on = _bar;
        var dpi = VisualTreeHelper.GetDpi(this);
        var at = on.PointToScreen(new(0, 0));
        var end = on.PointToScreen(new(on.ActualWidth, on.ActualHeight));
        return new(at.X / dpi.DpiScaleX, at.Y / dpi.DpiScaleY, (end.X - at.X) / dpi.DpiScaleX, (end.Y - at.Y) / dpi.DpiScaleY);
    }

    private async void OpenSearch()
    {
        if (_searching) return;
        _searching = true;
        bool close = _searchWasOpen;
        _searchWasOpen = false;
        try
        {
            if (close) { await Task.Run(() => WindowsSearch.Close(_lastApp)); return; }
            if (Windows10.Here || !await Task.Run(() => WindowsSearch.Press(_handle))) Keys(WinKey, S);
        }
        finally { _searching = false; }
    }

    /// <summary>
    /// Windows closes Search the moment the mouse goes down outside it, so a click can't ask any more whether it was open.
    /// While the mouse is on the button, Divi keeps an eye on it instead: a second click then closes Search and doesn't open it anew.
    /// </summary>
    private async void WatchSearch(Button button)
    {
        if (_watchingSearch || _demo || Windows10.Here) return;
        _watchingSearch = true;
        try
        {
            while (button.IsMouseOver && !_closing)
            {
                if (await Task.Run(WindowsSearch.IsOpen)) _searchSeenAt = Environment.TickCount64;
                await Task.Delay(100);
            }
        }
        finally { _watchingSearch = false; }
    }

    private bool _searching, _searchWasOpen, _watchingSearch;
    private long _searchSeenAt = -1000;
    /// <summary>The app last used, whatever panel is in front of it now.</summary>
    private IntPtr _lastApp;

    private void OpenNotifications() => OpenBox(BoxKind.News, () => { if (Windows10.Here) Keys(WinKey, A); else Keys(WinKey, N); });
    private void OpenCalendar() => OpenBox(BoxKind.News, () => { if (Windows10.Here) Keys(WinKey, Alt, D); else Keys(WinKey, N); });
    private void OpenNetwork() => OpenBox(BoxKind.Quick, () => { if (Windows10.Here) QuickControls.Open("ms-availablenetworks:"); else Keys(WinKey, A); });
    private void OpenSound() => OpenBox(BoxKind.Quick, OpenWindowsSound);
    private async void OpenWindowsSound()
    {
        if (!Windows10.Here) { Keys(WinKey, A); return; }
        var at = _sound.PointToScreen(new(_sound.ActualWidth / 2, 0));
        double top = ((FrameworkElement)_bar.Children[^1]).PointToScreen(new(0, 0)).Y;
        await Windows10.OpenVolume((int)at.X, (int)top - 10);
    }

    /// <summary>Windows puts the little window where its own arrow would be. It goes right above Divi's arrow instead.</summary>
    private void PlaceOverflow(IntPtr window)
    {
        if (OverflowSpot(window) is not var (x, y, box)) return;
        if (box.Left == x && box.Top == y) return;
        SetWindowPos(window, IntPtr.Zero, x, y, 0, 0, 0x0001 | 0x0004 | 0x0010); // Size and order stay, no focus change.
    }

    private bool InPlace(IntPtr window) => OverflowSpot(window) is var (x, y, box) && box.Left == x && box.Top == y;

    private (int X, int Y, Box Now)? OverflowSpot(IntPtr window)
    {
        if (_caret is null || !_caret.IsVisible || !GetWindowRect(window, out var box)) return null;
        var dpi = VisualTreeHelper.GetDpi(this);
        var top = _caret.PointToScreen(new(_caret.ActualWidth / 2, 0));
        var body = (FrameworkElement)_bar.Children[^1];
        double barTop = body.PointToScreen(new(0, 0)).Y;
        int width = box.Right - box.Left, height = box.Bottom - box.Top;
        int x = (int)Math.Clamp(top.X - width / 2.0, 8, SystemParameters.PrimaryScreenWidth * dpi.DpiScaleX - width - 8);
        int y = (int)(barTop - height - 10 * dpi.DpiScaleY);
        return (x, y, box);
    }

    private bool _overFull;
    private WindowWatch? _frontWatch;

    /// <summary>Looks again the moment another window comes to the front, so the Windows key gets the bar at once.</summary>
    private void WatchFront()
    {
        _frontWatch?.Dispose();
        _frontWatch = new(3, 3, 0, (_, _) => { if (!_closing) Watch(); }); // Foreground changed (3).
    }

    private void StopWatchingFront()
    {
        _frontWatch?.Dispose();
        _frontWatch = null;
    }

    private IntPtr _overflow;
    private WindowWatch? _overflowWatch;

    /// <param name="hidden">Nobody is to see it at all.</param>
    private void WatchOverflow(IntPtr overflow, bool hidden = false)
    {
        _overflowWatch?.Dispose(); // From a click a moment ago.
        _overflow = overflow;
        GetWindowThreadProcessId(FindWindow("Shell_TrayWnd", null), out uint explorer);
        // Shown (0x8002) to moved (0x800B), only Explorer's windows.
        _overflowWatch = new(0x8002, 0x800B, explorer, (window, thing) =>
        {
            if (_closing || thing != 0 || AppWatch.ClassOf(window) != "TopLevelWindowForOverflowXamlIsland") return;
            _overflow = window;
            if (hidden && _unseen != window) Unsee(window, through: true); // The first time, Windows makes it just now.
            PlaceOverflow(window);
            if (!hidden && IsWindowVisible(window) && InPlace(window)) Reveal();
#if DEBUG
            OverflowMoves++;
#endif
        });
    }

    private IntPtr _unseen;

    /// <summary>
    /// Fully seen again. The see-through style stays at full strength: taking it away while the window is open
    /// makes Windows close it, and Windows makes the window anew when Explorer restarts anyway.
    /// </summary>
    private void Reveal()
    {
        if (_unseen == IntPtr.Zero) return;
        SetLayeredWindowAttributes(_unseen, 0, 255, 2);
        _unseen = IntPtr.Zero;
    }

    private void StopWatchingOverflow()
    {
        Reveal();
        _overflowWatch?.Dispose();
        _overflowWatch = null;
    }

#if DEBUG
    internal int OverflowMoves;
    internal IntPtr Overflow10 => _overflow10;
    internal void LookAround() => PutOverflowAway();
    internal bool GlassNow => _glass is not null;
    internal Brush FillNow => Fill(_settings);
    internal FrameworkElement CaretNow => _caret!;
#endif

    [DllImport("user32.dll")] private static extern int GetWindowLong(IntPtr window, int index);
    [DllImport("user32.dll")] private static extern int SetWindowLong(IntPtr window, int index, int value);
    [DllImport("user32.dll")] private static extern bool SetLayeredWindowAttributes(IntPtr window, uint key, byte alpha, uint flags);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window, out uint process);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr FindWindow(string name, string? title);

    /// <summary>What a click on the cover does: the island's music page.</summary>
    internal Action? OpenMusic { get; set; }

    private const byte WinKey = 0x5B, B = 0x42, S = 0x53, Escape = 0x1B, Alt = 0x12;

    private static void Keys(params byte[] keys)
    {
        foreach (byte key in keys) keybd_event(key, 0, 0, KeyWatch.Mine);
        foreach (byte key in keys.Reverse()) keybd_event(key, 0, 2, KeyWatch.Mine);
    }

#if DEBUG
    /// <summary>The real glass, also in a test that otherwise only draws.</summary>
    internal void RealGlass() { _glass ??= GlassPane.Create(); PlaceGlass(); }

    internal bool ClipboardShown => _clip.IsVisible;
    /// <summary>A made-up battery for test pictures.</summary>
    internal void DemoBattery(int percent, bool pluggedIn) { _demoBattery = (percent, pluggedIn); ShowBattery(); }

    internal string StateNow => $"slide {_slide.Value:F2}>{_slide.Target:F0}, scale {_scale:F2}, fit {_fit:F2}, apps {_buttons.Count}, on bar {_apps.Children.Count}, glass {_glass is not null}, reserved {_registered}, full {_full?.Kind}, names {_namesFit}, width {_bar.ActualWidth:F0}";
#endif

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern uint RegisterWindowMessage(string name);
    [DllImport("user32.dll")] private static extern bool RegisterShellHookWindow(IntPtr window);
    [DllImport("user32.dll")] private static extern bool DeregisterShellHookWindow(IntPtr window);
    [DllImport("user32.dll")] private static extern void keybd_event(byte key, byte scan, uint flags, nuint more);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr window, out Box box);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);

    [StructLayout(LayoutKind.Sequential)] private struct Box { public int Left, Top, Right, Bottom; }
}
