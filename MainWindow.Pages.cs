using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using Windows.Devices.Radios;

namespace Divi;

/// <summary>What the island's pages contain: music, calendar, timer, controls and system stats.</summary>
public partial class MainWindow
{
    internal enum Page { Now, Shelf, Calendar, Timer, Controls, System, Usage }

    private static readonly Color Orange = Color.FromRgb(0xFF, 0xB3, 0x40);
    private static readonly Color Green = Color.FromRgb(0x4C, 0xD9, 0x64);
    private static readonly Color Red = Color.FromRgb(0xFF, 0x5A, 0x52);

    private readonly SolidColorBrush _accent = new(CoverArt.DefaultAccent);
    private readonly DispatcherTimer _barTimer = new(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(33) };
    private readonly DispatcherTimer _statTimer = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly Countdown _timer = new();
    private readonly SystemInfo _system = new();
    private readonly DispatcherTimer _usageTimer = new() { Interval = TimeSpan.FromSeconds(10) };
    private readonly Usage _usage = new(Usage.Notes);
    private bool _counting, _asking, _askingCodex, _claudeUsage = true, _codexUsage = true;

    private Page _page;
    private bool _monthOpen;
    private long _lastWheel, _lastSlowCheck;
    private readonly DispatcherTimer _linkTimer = new() { Interval = TimeSpan.FromSeconds(4) };
    private bool _lookingForDevices;
    private Radio? _wifi, _bluetooth;
    private (int Percent, bool PluggedIn)? _battery;
    private bool _batteryKnown;

    private void BuildPages()
    {
        for (int i = 0; i < 5; i++)
        {
            Bars.Children.Add(new Rectangle
            {
                Width = 3, Height = 4, RadiusX = 1.5, RadiusY = 1.5, Margin = new Thickness(1, 0, 1, 0),
                Fill = _accent, VerticalAlignment = VerticalAlignment.Center,
            });
        }
        _usageTimer.Tick += (_, _) => UpdateUsage();

        _barTimer.Tick += (_, _) => MoveBars();
        _statTimer.Tick += (_, _) => UpdateStats();
        WatchWheel();
        Ribbon.Changed += ShowDay;
        Ribbon.MiddleClicked += () => ShowMonth(true);
        MonthDays.Picked += day => { Ribbon.GoTo(day); ShowMonth(false); };
        MonthDays.Changed += MonthChanged;
        MonthChanged();
        ShowDay();
        SetTile(LockButton, "lock-key", "Lock the PC", "", false, true);
        BuildLyrics();
        _linkTimer.Tick += (_, _) => UpdateControls();
        _volumeLevel.Moved += Audio.SetVolume;
        _volumeLevel.IconClicked += Audio.ToggleMute;
        _brightnessLevel.Moved += Brightness.Set;
        UpdateTimer();
    }

    // ---- Pages and tabs -----------------------------------------------------

    private List<(Page Page, string Icon, string Name)> AvailablePages()
    {
        List<(Page, string, string)> pages = [(Page.Now, _settings.Music ? "music-notes" : "clock", "Now")];
        // Only while something is on it, or it was just emptied.
        if (_settings.Shelf && (_shelf.Count > 0 || _page == Page.Shelf && _open)) pages.Add((Page.Shelf, "tray", "Shelf"));
        if (_settings.Calendar) pages.Add((Page.Calendar, "calendar-dots", _settings.Reminders ? "Calendar and reminders" : "Calendar"));
        if (_settings.Timer) pages.Add((Page.Timer, "timer", "Timer and focus"));
        if (_settings.Controls) pages.Add((Page.Controls, "sliders-horizontal", "Controls"));
        if (_settings.SystemStats) pages.Add((Page.System, "pulse", "System"));
        if (_settings.UsagePage && (_claudeUsage || _codexUsage)) pages.Add((Page.Usage, "gauge", !_codexUsage ? "Claude usage" : !_claudeUsage ? "Codex usage" : "Claude and Codex usage"));
        return pages;
    }

    /// <summary>The icon of the page that is showing, between the two arrows.</summary>
    private void ShowPageIcon()
    {
        var pages = AvailablePages();
        if (!pages.Exists(p => p.Page == _page)) _page = Page.Now;
        var (_, icon, name) = pages.Find(p => p.Page == _page);
        PageIcon.Kind = icon;
        PageBox.ToolTip = name;
        PreviousPage.Visibility = NextPage.Visibility = pages.Count > 1 ? Visibility.Visible : Visibility.Hidden;
    }

    private void PreviousPage_Click(object sender, RoutedEventArgs e) => Turn(-1);
    private void NextPage_Click(object sender, RoutedEventArgs e) => Turn(1);

    /// <summary>One page on or back. After the last comes the first again.</summary>
    internal void Turn(int direction)
    {
        var pages = AvailablePages();
        if (pages.Count < 2) return;
        GoTo(pages[(pages.FindIndex(p => p.Page == _page) + direction + pages.Count) % pages.Count].Page);
        SlideIn(PageIcon, 22 * direction, 0);
    }

    internal void GoTo(Page page)
    {
        _page = page;
        _monthOpen = false;
        StopTyping();
        ShowPageIcon();
        PageOpened();
        Refresh();
    }

    private FrameworkElement PageView() => _page switch
    {
        Page.Calendar => _monthOpen && _settings.Calendar ? MonthView : CalendarView,
        Page.Timer => TimerView,
        Page.Shelf => ShelfView,
        Page.Controls => ControlsView,
        Page.System => SystemView,
        Page.Usage => UsageView,
        _ => _settings.Music && Media.Track is not null ? PlayerView : TodayView,
    };

    private void Pill_MouseWheel(object sender, MouseWheelEventArgs e)
    {
        // One step per flick, so a fast wheel doesn't race through the pages.
        if (!_open || Environment.TickCount64 - _lastWheel < 260) return;
        _lastWheel = Environment.TickCount64;
        Turn(-Math.Sign(e.Delta));
    }

    private void PageOpened()
    {
        _statTimer.IsEnabled = _open && _page == Page.System;
        if (_statTimer.IsEnabled) UpdateStats();
        _usageTimer.IsEnabled = _open && _page == Page.Usage;
        if (_usageTimer.IsEnabled) UpdateUsage();
        _linkTimer.IsEnabled = _open && _page == Page.Controls;
        if (_page == Page.Controls)
        {
            ShowProjectRow(false);
            UpdateControls();
            UpdateLevels();
        }
    }

    private void PageClosed()
    {
        _monthOpen = false;
        _statTimer.Stop();
        _usageTimer.Stop();
        StopTyping();
        Ribbon.GoTo(DateTime.Today, smooth: false);
    }

    // ---- Clock, runs four times a second ------------------------------------

    private string Clock(DateTime time) => time.ToString(_settings.Clock24 ? "HH:mm" : "h:mm tt", CultureInfo.InvariantCulture);

    private void UpdateClock()
    {
        var now = DateTime.Now;
        if (_timer.TakeFinished())
        {
            if (_settings.TimerSound && !IsDemo) Countdown.PlayChime();
            UpdateTimer();
            ShowAlert(new Icon("timer", 30), "Time's up", $"Your {Minutes(_timer.Length)} timer has finished", Orange, 8);
        }
        CheckFocus();
        CheckReminders(now);
        ShowNextAsk();

        bool timing = _timer.Active;
        string clock = Clock(now);
        bool here = timing && !HasDot(DotKind.Timer); // Otherwise its dot counts down.
        bool focus = !here && _focus.Running;
        IdleClock.Text = here ? _timer.Text : focus ? _focus.Clock.Text : clock;
        var ink = focus ? _focus.Part == FocusPart.Break ? DotBreak : DotOrange : Brushes.White;
        if (IdleClock.Foreground != ink) IdleClock.Foreground = ink;
        string mark = focus ? FocusIcon : "timer";
        if (IdleIcon.Kind != mark) IdleIcon.Kind = mark;
        IdleIcon.Foreground = focus ? ink : DotOrange;
        IdleIcon.Visibility = here || focus && !FocusHasDot ? Visibility.Visible : Visibility.Collapsed;
        CompactClock.Text = BigClock.Text = HeaderClock.Text = clock;
        CompactTimer.Text = focus ? _focus.Clock.Text : _timer.Text;
        CompactTimer.Foreground = focus ? ink : DotOrange;
        CompactTimer.Visibility = here || focus ? Visibility.Visible : Visibility.Collapsed;
        Bars.Visibility = here || focus ? Visibility.Collapsed : Visibility.Visible;
        HeaderClock.Visibility = _view == TodayView ? Visibility.Collapsed : Visibility.Visible;
        DateText.Text = now.ToString("dddd, d MMMM");
        if (timing) TimerText.Text = _timer.Text;
        Ribbon.SetToday(DateTime.Today);

        bool known = Media.Duration > TimeSpan.Zero;
        var position = SeekBar.Follow(Media);
        Timeline.Visibility = known ? Visibility.Visible : Visibility.Hidden;
        if (known)
        {
            ElapsedText.Text = Format(position);
            RemainingText.Text = "-" + Format(Media.Duration - position);
        }

        if (IsLoaded && !IsDemo && Environment.TickCount64 - _lastSlowCheck > 1000)
        {
            _lastSlowCheck = Environment.TickCount64;
            CheckBattery(SystemInfo.Battery());
        }
        UpdateDots();
    }

    private static string Format(TimeSpan t) =>
        t.TotalHours >= 1 ? $"{(int)t.TotalHours}:{t:mm\\:ss}" : $"{(int)t.TotalMinutes}:{t:ss}";

    private static string Minutes(TimeSpan t) => $"{(int)t.TotalMinutes} minute";

    // ---- Music --------------------------------------------------------------

    private Track? _shownTrack;
    private int _skipDirection = 1;

    private void UpdateSong()
    {
        if (Media.Track is not { } track) return;
        string button = Media.IsPlaying ? "pause" : "play";
        if (PlayButton.Content is not Icon { Kind: var now } || now != button)
        {
            PlayButton.Content = new Icon(button, 21);
            Pop(PlayButton, 0.7);
        }
        if (ReferenceEquals(_shownTrack, track)) return;

        var before = _shownTrack;
        _shownTrack = track;
        // Players often send the words first and the picture a moment later. That is still the same song.
        bool newSong = before is null || before.Title != track.Title || before.Artist != track.Artist;
        if (!newSong && track.Art is null) return;

        if (newSong && _view == PlayerView) LeaveGhost();
        TitleText.Text = PeekTitle.Text = track.Title;
        ArtistText.Text = PeekArtist.Text = track.Artist;
        ShowArt(CompactArt, track.Art, 24, 1);
        ShowArt(PeekArt, track.Art, 40, 1.78);
        // A square cover fills the row. A video thumbnail is wide, so it gets less height to leave room for the words.
        bool wide = track.Art is { } art && (double)art.PixelWidth / art.PixelHeight > 1.3;
        ShowArt(PlayerArt, track.Art, wide ? 94 : 116, 1.78);
        PlayerArt.Height = wide ? 94 : 116;
        PlayerButtons.Margin = new Thickness(PlayerArt.Width + 18, 0, 0, 0);
        _accent.Color = CoverArt.Accent(track.Art);
        Backdrop.Show(CoverArt.Palette(track.Art));

        if (newSong && before is not null)
        {
            SlideIn(SongPanel, 46 * _skipDirection, 100);
            SlideIn(PeekWords, 26 * _skipDirection, 90);
            Pop(PeekArt, 0.6);
            Pop(CompactArt, 0.5);
            if (!_open && _settings.SongPeek)
            {
                _peek = true;
                _peekOver.Stop();
                _peekOver.Start();
            }
            _skipDirection = 1;
        }
        UpdateLook();
    }

    /// <summary>Wide thumbnails keep their shape, up to the given width for their height.</summary>
    private static void ShowArt(System.Windows.Controls.Border place, BitmapSource? art, double height, double widest)
    {
        place.Width = art is null ? height : Math.Round(height * Math.Clamp((double)art.PixelWidth / art.PixelHeight, 1, widest));
        place.Background = art is null ? Frozen(Color.FromArgb(0x30, 0xFF, 0xFF, 0xFF)) : CoverArt.Brush(art);
        place.Child = art is null
            ? new Icon("music-notes", height * 0.5) { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }
            : null;
    }

    // ---- Song change animation ----------------------------------------------

    /// <summary>Takes a picture of the song that is leaving and slides it out, while the new one slides in.</summary>
    private void LeaveGhost()
    {
        if (!LightMode.Moves || SongPanel.ActualWidth < 1) return;
        double dots = VisualTreeHelper.GetDpi(this).DpiScaleX * _settings.PillSize;
        var size = new Rect(0, 0, SongPanel.ActualWidth, SongPanel.ActualHeight);
        var picture = new DrawingVisual();
        using (var dc = picture.RenderOpen())
            dc.DrawRectangle(new VisualBrush(SongPanel) { Stretch = Stretch.None, ViewboxUnits = BrushMappingMode.Absolute, Viewbox = size }, null, size);
        var bitmap = new RenderTargetBitmap((int)Math.Ceiling(size.Width * dots), (int)Math.Ceiling(size.Height * dots), 96 * dots, 96 * dots, PixelFormats.Pbgra32);
        bitmap.Render(picture);
        SongGhost.Source = bitmap;

        var shift = new TranslateTransform();
        SongGhost.RenderTransform = shift;
        shift.BeginAnimation(TranslateTransform.XProperty, Ease(0, -46 * _skipDirection, 180, 0, EasingMode.EaseIn));
        var fade = Ease(1, 0, 150, 0, EasingMode.EaseIn);
        fade.Completed += (_, _) => { if (SongGhost.Source == bitmap) SongGhost.Source = null; };
        SongGhost.BeginAnimation(OpacityProperty, fade);
    }

    private static void SlideIn(UIElement element, double from, int delay)
    {
        if (!LightMode.Moves) return;
        // Start values first, or the new song would flash in place during the delay.
        var shift = new TranslateTransform(from, 0);
        element.RenderTransform = shift;
        element.BeginAnimation(OpacityProperty, null);
        element.Opacity = 0;
        shift.BeginAnimation(TranslateTransform.XProperty, Ease(from, 0, 420, delay));
        element.BeginAnimation(OpacityProperty, Ease(0, 1, 300, delay));
    }

    private static void Pop(UIElement element, double from)
    {
        if (!LightMode.Moves) return;
        var scale = new ScaleTransform();
        element.RenderTransform = scale;
        var grow = new DoubleAnimation(from, 1, TimeSpan.FromMilliseconds(380)) { EasingFunction = new BackEase { Amplitude = 0.5, EasingMode = EasingMode.EaseOut } };
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, grow);
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, grow);
        // Hand the transform back to the button's own pressed effect afterwards.
        if (element is ButtonBase) grow.Completed += (_, _) => element.ClearValue(RenderTransformProperty);
    }

    private static DoubleAnimation Ease(double from, double to, int milliseconds, int delay, EasingMode mode = EasingMode.EaseOut) =>
        new(from, to, TimeSpan.FromMilliseconds(milliseconds))
        {
            BeginTime = TimeSpan.FromMilliseconds(delay),
            EasingFunction = new CubicEase { EasingMode = mode },
        };

    private void UpdateBars()
    {
        bool moving = _view == CompactView && !_timer.Active && !_focus.Running && IsVisible && !_away;
        _barTimer.IsEnabled = moving;
        if (!IsDemo) Audio.Listening = moving && _settings.SoundBars;
    }

    private void MoveBars()
    {
        double time = Environment.TickCount64 / 1000.0;
        for (int i = 0; i < Bars.Children.Count; i++)
        {
            // With sound bars off, or in demos, a calm wave instead of the real sound.
            double level = Audio.Listening ? Audio.Level(i) : 0.45 + 0.35 * Math.Sin(time * 3 + i * 1.3);
            var bar = (Rectangle)Bars.Children[i];
            double step = (3 + 15 * level - bar.Height) * 0.45;
            // A bar that has come to rest isn't touched, so a quiet moment costs no redrawing.
            if (Math.Abs(step) > 0.02) bar.Height += step;
        }
    }

    private async void PlayPause_Click(object sender, RoutedEventArgs e) => await Media.PlayPause();
    private async void Next_Click(object sender, RoutedEventArgs e) { _skipDirection = 1; await Media.Next(); }
    private async void Previous_Click(object sender, RoutedEventArgs e) { _skipDirection = -1; await Media.Previous(); }

    // ---- Calendar -----------------------------------------------------------

    private void ShowDay()
    {
        var day = Ribbon.Day;
        int away = (day - Ribbon.Today).Days, left = (new DateTime(day.Year, 12, 31) - day).Days;
        MonthTitle.Text = day.ToString(day.Year == Ribbon.Today.Year ? "MMMM" : "MMMM yyyy", CultureInfo.InvariantCulture);
        DayNote.Text = away switch
        {
            0 => left switch { 0 => $"Last day of {day.Year}", 1 => $"1 day left in {day.Year}", _ => $"{left} days left in {day.Year}" },
            1 => "Tomorrow",
            -1 => "Yesterday",
            > 0 => $"In {away} days",
            _ => $"{-away} days ago",
        };
    }

    /// <summary>The month takes the place of the ribbon and the timer, until a day is picked or the island closes.</summary>
    internal void ShowMonth(bool show)
    {
        StopTyping();
        _monthOpen = show;
        if (show) MonthDays.Open(Ribbon.Day, Ribbon.Today);
        Refresh();
    }

    private double MonthHeight(int rows) => 84 + MonthGrid.HeightOf(rows, _settings.TextSize);

    private void MonthChanged()
    {
        MonthName.Text = MonthDays.Month.ToString("MMMM", CultureInfo.InvariantCulture);
        MonthYear.Text = MonthDays.Month.ToString("yyyy", CultureInfo.InvariantCulture);
        if (!_shapes.TryGetValue(MonthView, out var shape)) return; // Still starting.
        // Some months need four rows, others six.
        _shapes[MonthView] = shape = Sized(shape.Width, MonthHeight(MonthDays.Rows), 34);
        MonthView.Height = shape.Height;
        if (_view == MonthView) AimAt(MonthView);
    }

    private void Month_MouseWheel(object sender, MouseWheelEventArgs e)
    {
        e.Handled = true; // Not a page change.
        if (Environment.TickCount64 - _lastWheel < 120) return;
        _lastWheel = Environment.TickCount64;
        MonthDays.Turn(-Math.Sign(e.Delta));
    }

    private void MonthBack_Click(object sender, RoutedEventArgs e) => MonthDays.Turn(-1);
    private void MonthOn_Click(object sender, RoutedEventArgs e) => MonthDays.Turn(1);
    private void MonthName_Click(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        MonthDays.GoTo(DateTime.Today);
    }

    private void MonthTitle_Click(object sender, MouseButtonEventArgs e) => Ribbon.GoTo(DateTime.Today);

    // ---- Timer --------------------------------------------------------------

    internal void StartTimer(TimeSpan length)
    {
        _timer.Start(length);
        UpdateTimer();
    }

    private void UpdateTimer()
    {
        TimerSetup.Visibility = _timer.Active ? Visibility.Collapsed : Visibility.Visible;
        TimerRunning.Visibility = _timer.Active ? Visibility.Visible : Visibility.Collapsed;
        PauseButton.Content = _timer.Paused ? "Resume" : "Pause";
        TimerText.Text = _timer.Text;
        TimerEnds.Text = _timer.Paused ? "Paused" : $"Ends {Clock(DateTime.Now + _timer.Remaining)}";
        if (_view is not null) UpdateBars();
    }

    private void StartTimer_Click(object sender, RoutedEventArgs e) => StartFromWheel();

    private void StartFromWheel()
    {
        if (TimerWheel.Time == TimeSpan.Zero) return;
        TimerWheel.StopTyping();
        StartTimer(TimerWheel.Time);
    }

    private IntPtr _typedBefore;

    private void WatchWheel()
    {
        TimerWheel.Changed += () => StartButton.IsEnabled = TimerWheel.Time > TimeSpan.Zero;
        TimerWheel.Accepted += StartFromWheel;
        TimerWheel.TypingWanted += () =>
        {
            if (IsDemo) return;
            BorrowKeyboard();
            TimerWheel.Focus();
        };
        TimerWheel.TypingEnded += ReturnKeyboard;
    }

    private void PauseTimer_Click(object sender, RoutedEventArgs e) { _timer.TogglePause(); UpdateTimer(); }
    private void CancelTimer_Click(object sender, RoutedEventArgs e) { _timer.Cancel(); UpdateTimer(); }

    // ---- Volume, brightness, devices and battery ----------------------------

    private void WatchLevels()
    {
        Audio.VolumeChanged += () =>
        {
            UpdateLevels();
            if (_settings.VolumeSlider) ShowLevel(_volumeLevel);
        };
        Brightness.Changed += () =>
        {
            UpdateLevels();
            if (_settings.BrightnessSlider) ShowLevel(_brightnessLevel);
        };
        Audio.DeviceChanged += (name, connected) =>
        {
            _soundDeviceAt = Environment.TickCount64;
            if (_settings.DeviceAlerts) ShowAlert(new Icon("headphones", 30), name, connected ? "Connected" : "Disconnected", connected ? Colors.White : CoverArt.DefaultAccent);
        };
    }

    private void UpdateLevels()
    {
        if (!IsDemo) ShowLevels(Audio.Volume, Audio.Muted, Brightness.Available ? Brightness.Level : null);
    }

    internal void ShowLevels(double volume, bool muted, double? brightness)
    {
        string icon = muted ? "speaker-slash" : volume < 0.005 ? "speaker-none" : volume < 0.5 ? "speaker-low" : "speaker-high";
        _volumeLevel.SetLevel(volume, icon);

        if (brightness is not { } level) return;
        _brightnessLevel.SetLevel(level, "sun");
    }

    internal void CheckBattery((int Percent, bool PluggedIn)? now)
    {
        var before = _battery;
        if (_batteryKnown && now == before) return;
        bool first = !_batteryKnown;
        _battery = now;
        _batteryKnown = true;
        UpdateLight();

        HeaderBattery.Visibility = HeaderBatteryIcon.Visibility = now is null ? Visibility.Collapsed : Visibility.Visible;
        if (now is not { } b) return;
        HeaderBattery.Text = $"{b.Percent}%";
        HeaderBatteryIcon.Show(b.Percent, b.PluggedIn);
        var picture = new BatteryIcon(38);
        picture.Show(b.Percent, b.PluggedIn);

        if (first || !_settings.BatteryAlerts || before is not { } was) return;
        if (b.PluggedIn && !was.PluggedIn) ShowAlert(picture, "Charging", $"Battery at {b.Percent}%", Green);
        else if (!b.PluggedIn && was.PluggedIn) ShowAlert(picture, "On battery", $"{b.Percent}% left", Colors.White);
        else if (!b.PluggedIn)
        {
            foreach (int limit in new[] { 10, 20 })
            {
                if (was.Percent <= limit || b.Percent > limit) continue;
                ShowAlert(picture, "Battery is low", $"{b.Percent}% left. Plug in soon.", Red, 6);
                break;
            }
        }
    }

    // ---- Controls -----------------------------------------------------------

    private async Task FindRadios()
    {
        _wifi = await QuickControls.FindRadio(RadioKind.WiFi);
        _bluetooth = await QuickControls.FindRadio(RadioKind.Bluetooth);
        foreach (var radio in new[] { _wifi, _bluetooth })
            if (radio is not null) radio.StateChanged += (_, _) => Dispatcher.BeginInvoke(UpdateControls);
        UpdateControls();
    }

    private void UpdateControls()
    {
        if (IsDemo) return;
        bool wifi = _wifi?.State == RadioState.On, bluetooth = _bluetooth?.State == RadioState.On;
        bool? micMuted = Audio.MicMuted;
        ShowWifi(_wifi is null ? null : wifi, wifi ? QuickControls.Wifi() : null);
        if (!bluetooth) ShowBluetooth(_bluetooth is null ? null : false, []);
        else if (BluetoothName.Text == "" || BluetoothTile.IsChecked != true) ShowBluetooth(true, []);
        if (bluetooth) _ = FindDevices();
        SetTile(ProjectTile, "monitor", "Second screen", "", ProjectRow.Visibility == Visibility.Visible, true);
        SetTile(MicTile, micMuted == true ? "microphone-slash" : "microphone", "Microphone", micMuted switch { null => "Not available", true => "Muted", false => "On" }, micMuted == false, micMuted is not null);
        SetTile(DarkButton, "circle-half", "Dark mode", QuickControls.DarkMode ? "On" : "Off", QuickControls.DarkMode, true);
        SetTile(AwakeButton, "coffee", "Keep the screen awake", QuickControls.KeepAwake ? "On" : "Off", QuickControls.KeepAwake, true);
    }

    /// <summary>Asking Windows takes a moment, so the last answer stays until there is a new one.</summary>
    private async Task FindDevices()
    {
        if (_lookingForDevices) return;
        _lookingForDevices = true;
        try
        {
            var devices = await NearbyDevices.Connected();
            if (_bluetooth?.State == RadioState.On) ShowBluetooth(true, devices);
        }
        finally { _lookingForDevices = false; }
    }

    /// <param name="on">Null if this PC has no Wi-Fi.</param>
    internal void ShowWifi(bool? on, WifiLink? link)
    {
        WifiIcon.Kind = on == true ? "wifi-high" : "wifi-slash";
        WifiName.Text = link?.Name ?? "Wi-Fi";
        WifiNote.Text = on switch
        {
            null => "Not available",
            false => "Off",
            _ when link is null => "Not connected",
            _ when !link.Internet => "No internet",
            _ => link.Bars switch { null => "Connected", >= 4 => "Strong signal", 3 => "Good signal", _ => "Weak signal" },
        };
        SetLink(WifiTile, "Wi-Fi", WifiNote.Text, on);
    }

    /// <param name="on">Null if this PC has no Bluetooth.</param>
    internal void ShowBluetooth(bool? on, IReadOnlyList<NearbyDevice> devices)
    {
        BluetoothIcon.Kind = on == true ? "bluetooth" : "bluetooth-slash";
        BluetoothName.Text = devices.Count == 0 ? "Bluetooth" : devices[0].Name;
        string state = devices.Count == 0 ? "" : devices[0].Battery is { } battery ? $"{battery}% battery" : "Connected";
        BluetoothNote.Text = on switch
        {
            null => "Not available",
            false => "Off",
            _ when devices.Count == 0 => "Not connected",
            _ => devices.Count == 1 ? state : $"{state}, +{devices.Count - 1} more",
        };
        SetLink(BluetoothTile, "Bluetooth", BluetoothNote.Text, on);
        if (devices.Count > 1) BluetoothTile.ToolTip = string.Join("\n", devices.Select(d => d.Battery is { } b ? $"{d.Name}, {b}%" : d.Name));
    }

    private static void SetLink(ToggleButton tile, string name, string state, bool? on)
    {
        tile.IsChecked = on == true;
        tile.IsEnabled = on is not null;
        tile.ToolTip = $"Turn {name} {(on == true ? "off" : "on")}";
        System.Windows.Automation.AutomationProperties.SetName(tile, $"{name}: {state}");
    }

    internal static void SetTile(ToggleButton tile, string icon, string name, string state, bool on, bool available)
    {
        tile.Content = new Icon(icon, 20);
        tile.ToolTip = state == "" ? name : $"{name}: {state}";
        System.Windows.Automation.AutomationProperties.SetName(tile, name);
        tile.IsChecked = on;
        tile.IsEnabled = available;
    }

    private async void Wifi_Click(object sender, RoutedEventArgs e) => await ToggleRadio(_wifi, "ms-settings:network-wifi");
    private async void Bluetooth_Click(object sender, RoutedEventArgs e) => await ToggleRadio(_bluetooth, "ms-settings:bluetooth");

    private async Task ToggleRadio(Radio? radio, string page)
    {
        // Windows can refuse apps control of radios. Its own page always works.
        if (radio is not null && !await QuickControls.Toggle(radio)) QuickControls.Open(page);
        UpdateControls();
    }

    private void Mic_Click(object sender, RoutedEventArgs e) { Audio.ToggleMic(); UpdateControls(); }
    private void Dark_Click(object sender, RoutedEventArgs e) { QuickControls.DarkMode = DarkButton.IsChecked == true; UpdateControls(); }
    private void Awake_Click(object sender, RoutedEventArgs e) { QuickControls.KeepAwake = AwakeButton.IsChecked == true; UpdateControls(); }
    private void Lock_Click(object sender, RoutedEventArgs e) { LockButton.IsChecked = false; Native.LockWorkStation(); }

    private void Open_Click(object sender, RoutedEventArgs e)
    {
        var button = (ToggleButton)sender;
        button.IsChecked = false; // These open something, they are never on.
        QuickControls.Open((string)button.Tag);
    }

    private void Project_Click(object sender, RoutedEventArgs e) => ShowProjectRow(ProjectTile.IsChecked == true);

    internal void ShowProjectRow(bool show)
    {
        ProjectTile.IsChecked = show;
        ProjectRow.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        SwitchRow.Visibility = show ? Visibility.Collapsed : Visibility.Visible;
        if (!show || IsDemo) return;
        foreach (Button choice in ProjectChoices.Children)
            choice.IsEnabled = QuickControls.CanProject(Enum.Parse<QuickControls.Project>((string)choice.Tag));
    }

    private void ProjectBack_Click(object sender, RoutedEventArgs e) => ShowProjectRow(false);

    private void ProjectChoice_Click(object sender, RoutedEventArgs e)
    {
        QuickControls.SetProject(Enum.Parse<QuickControls.Project>((string)((Button)sender).Tag));
        ShowProjectRow(false);
    }

    // ---- System -------------------------------------------------------------

    private async void UpdateUsage()
    {
        if ((IsDemo && !DemoOnline) || _counting) return;
        _counting = true;
        if (ClaudeShortNote.Text == "") ShowUsage(new(0, 0, [], null, []));
        UsageNumbers found;
        try { ShowUsage(found = await Task.Run(_usage.Read)); }
        finally { _counting = false; }
        if (!_askingCodex && _codexUsage && CodexLimits.ShouldAsk) AskCodex();
        if (_asking || !_claudeUsage || !ClaudeLimits.ShouldAsk(found.ClaudeAt)) return;

        _asking = true;
        ClaudeNote.Text = "updating…";
        try { await ClaudeLimits.Ask(); }
        finally { _asking = false; }
        if (_open && _page == Page.Usage) UpdateUsage();
    }

    private async void AskCodex()
    {
        _askingCodex = true;
        CodexNote.Text = "updating…";
        try { await CodexLimits.Ask(); }
        finally { _askingCodex = false; }
        if (_open && _page == Page.Usage) UpdateUsage();
    }

    /// <summary>Only the apps that are switched on under Alerts & apps have a place on the usage page.</summary>
    private void FindUsageApps() => ShowUsageApps(Connections.State("claude") == Link.On,
        // With another program in that place, Codex can't be switched on or off, so it stays.
        Connections.State("codex") is Link.On or Link.Taken);

    internal void ShowUsageApps(bool claude, bool codex)
    {
        (_claudeUsage, _codexUsage) = (claude, codex);
        ClaudeUsage.Visibility = claude ? Visibility.Visible : Visibility.Collapsed;
        CodexUsage.Visibility = codex ? Visibility.Visible : Visibility.Collapsed;
        UsageLine.Visibility = claude && codex ? Visibility.Visible : Visibility.Collapsed;
        // One alone stands in the middle.
        Grid.SetColumnSpan(ClaudeUsage, codex ? 1 : 3);
        Grid.SetColumn(CodexUsage, claude ? 2 : 0);
        Grid.SetColumnSpan(CodexUsage, claude ? 1 : 3);

        var before = _page;
        ShowPageIcon();
        if (_page == before) return;
        PageOpened();
        Refresh();
    }

    internal void ShowUsage(UsageNumbers usage)
    {
        _lastUsage = usage;
        // New percentages come only now and then, so it says how old they are.
        ClaudeNote.Text = usage.Claude.Count == 0 ? usage.FiveHours > 0 ? $"{Short(usage.FiveHours)} tokens" : ""
            : _asking ? "updating…" : Age(usage.ClaudeAt);
        CodexNote.Text = _askingCodex ? "updating…" : usage.Codex.Count == 0 ? "" : Age(usage.CodexAt);
        ClaudeUsage.ToolTip = $"Claude tokens on this PC: {Short(usage.FiveHours)} in the last 5 hours, {Short(usage.SevenDays)} in the last 7 days";
        Set(ClaudeShort, ClaudeShortName, ClaudeShortNote, usage.Claude.FirstOrDefault(c => c.Minutes < 1440), "5 hours");
        Set(ClaudeLong, ClaudeLongName, ClaudeLongNote, usage.Claude.FirstOrDefault(c => c.Minutes >= 1440), "7 days");
        Set(CodexShort, CodexShortName, CodexShortNote, usage.Codex.ElementAtOrDefault(0), "5 hours");
        Set(CodexLong, CodexLongName, CodexLongNote, usage.Codex.ElementAtOrDefault(1), "7 days");

        static string Age(DateTime? at) => (DateTime.Now - at) is not { } old || old < TimeSpan.FromMinutes(10) ? ""
            : old < TimeSpan.FromHours(1) ? $"{old.TotalMinutes:F0} min ago" : old < TimeSpan.FromDays(1) ? $"{Math.Floor(old.TotalHours)} h ago" : $"{Math.Floor(old.TotalDays)} d ago";
        static string Short(long n) => n < 1000 ? n.ToString() : n < 999_500 ? $"{n / 1e3:F0}K" : $"{n / 1e6:F1}M";

        void Set(Gauge dial, TextBlock name, TextBlock note, AppLimit? limit, string usual)
        {
            // After the reset, the old number is no longer true and the new one is not known yet.
            bool over = limit?.Resets < DateTime.Now;
            name.Text = limit?.Period ?? usual;
            note.Text = limit is null ? "no data yet" : over ? "was reset" : limit.Resets is { } at ? When(at) : "used";
            dial.Show(over || limit is null ? 0 : limit.Used / 100, over || limit is null ? "\u2013" : $"{Math.Floor(limit.Used):F0}%", !over && limit?.Used >= 90 ? _usageHigh : null);
        }
    }

    private static readonly Brush _usageHigh = Frozen(Orange);

    private string When(DateTime at) => "until " + (at.Date == DateTime.Today ? Clock(at)
        : at.Date < DateTime.Today.AddDays(6) ? at.ToString("ddd ", CultureInfo.InvariantCulture) + Clock(at) : at.ToString("d MMM", CultureInfo.InvariantCulture));

    private void UpdateStats() => ShowStats(_system.Read());

    internal void ShowStats(Stats s)
    {
        CpuGauge.Show(s.Cpu, $"{s.Cpu * 100:F0}%");
        MemoryGauge.Show(s.MemoryUsedGb / s.MemoryTotalGb, s.MemoryUsedGb.ToString(s.MemoryUsedGb < 100 ? "F1" : "F0", CultureInfo.InvariantCulture) + " GB");
        DiskGauge.Show(s.DiskFreeGb / s.DiskTotalGb, $"{s.DiskFreeGb:F0} GB");
        DiskName.Text = $"{SystemInfo.Drive} free";
        bool slow = s.DownPerSecond < 1e6;
        // The ring grows by the same step for every ten times the speed, up to 100 MB/s.
        NetGauge.Show(Math.Log10(1 + s.DownPerSecond) / 8, (s.DownPerSecond / (slow ? 1e3 : 1e6)).ToString(slow ? "F0" : "F1", CultureInfo.InvariantCulture));
        NetName.Text = slow ? "↓ KB/s" : "↓ MB/s";

        CpuGauge.ToolTip = $"{Environment.ProcessorCount} threads";
        MemoryGauge.ToolTip = $"{s.MemoryUsedGb:F1} of {s.MemoryTotalGb:F0} GB of RAM in use";
        DiskGauge.ToolTip = $"{s.DiskFreeGb:F0} of {s.DiskTotalGb:F0} GB free on {SystemInfo.Drive}";
        NetGauge.ToolTip = $"↓ {Speed(s.DownPerSecond)}, ↑ {Speed(s.UpPerSecond)}";

        static string Speed(double bytes) => bytes < 1e6 ? $"{bytes / 1e3:F0} KB/s" : $"{bytes / 1e6:F1} MB/s";
    }
}
