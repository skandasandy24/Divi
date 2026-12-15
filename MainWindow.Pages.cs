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
    internal enum Page { Now, Calendar, Controls, System, Usage }

    private static readonly Color Orange = Color.FromRgb(0xFF, 0xB3, 0x40);
    private static readonly Color Green = Color.FromRgb(0x4C, 0xD9, 0x64);
    private static readonly Color Red = Color.FromRgb(0xFF, 0x5A, 0x52);

    private readonly SolidColorBrush _accent = new(CoverArt.DefaultAccent);
    private readonly DispatcherTimer _barTimer = new(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(33) };
    private readonly DispatcherTimer _statTimer = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly Countdown _timer = new();
    private readonly SystemInfo _system = new();
    private readonly List<(TextBlock Title, TextBlock Value, TextBlock Note, LevelBar Bar)> _stats = [], _usageTiles = [];
    private readonly DispatcherTimer _usageTimer = new() { Interval = TimeSpan.FromSeconds(10) };
    private readonly Usage _usage = new();
    private bool _counting;

    private Page _page;
    private long _lastWheel, _lastSlowCheck;
    private DateTime _month = DateTime.Today, _daysFor;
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
        foreach (var name in new[] { "Processor", "Memory", "Storage", "Network" }) AddStatTile(StatTiles, _stats, name);
        foreach (var name in new[] { "Claude, last 5 hours", "Claude, last 7 days", "Codex, 5-hour limit", "Codex, 7-day limit" }) AddStatTile(UsageTiles, _usageTiles, name);
        _usageTimer.Tick += (_, _) => UpdateUsage();

        _barTimer.Tick += (_, _) => MoveBars();
        _statTimer.Tick += (_, _) => UpdateStats();
        WatchWheel();
        VolumeBar.Moved += v => { Audio.SetVolume(v); VolumeText.Text = v.ToString("P0"); };
        BrightnessBar.Moved += v => { Brightness.Set(v); BrightnessText.Text = v.ToString("P0"); };
        _volumeLevel.Moved += Audio.SetVolume;
        _volumeLevel.IconClicked += Audio.ToggleMute;
        _brightnessLevel.Moved += Brightness.Set;
        UpdateTimer();
    }

    // ---- Pages and tabs -----------------------------------------------------

    private List<(Page Page, string Icon, string Name)> AvailablePages()
    {
        List<(Page, string, string)> pages = [(Page.Now, _settings.Music ? "music-notes" : "clock", "Now")];
        if (_settings.Calendar || _settings.Timer) pages.Add((Page.Calendar, _settings.Calendar ? "calendar-dots" : "timer", "Calendar and timer"));
        if (_settings.Controls) pages.Add((Page.Controls, "sliders-horizontal", "Controls"));
        if (_settings.SystemStats) pages.Add((Page.System, "pulse", "System"));
        if (_settings.UsagePage) pages.Add((Page.Usage, "gauge", "Claude and Codex usage"));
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
        TimerWheel.StopTyping();
        ShowPageIcon();
        PageOpened();
        Refresh();
    }

    private FrameworkElement PageView() => _page switch
    {
        Page.Calendar => CalendarView,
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
        if (_page == Page.Controls)
        {
            ShowProjectRow(false);
            UpdateControls();
            UpdateLevels();
        }
    }

    private void PageClosed()
    {
        _statTimer.Stop();
        _usageTimer.Stop();
        TimerWheel.StopTyping();
        if (_month.Year != DateTime.Today.Year || _month.Month != DateTime.Today.Month)
        {
            _month = DateTime.Today;
            BuildMonth();
        }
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

        bool timing = _timer.Active;
        string clock = Clock(now);
        IdleClock.Text = timing ? _timer.Text : clock;
        IdleIcon.Visibility = timing ? Visibility.Visible : Visibility.Collapsed;
        CompactClock.Text = BigClock.Text = HeaderClock.Text = clock;
        CompactTimer.Text = _timer.Text;
        CompactTimer.Visibility = timing ? Visibility.Visible : Visibility.Collapsed;
        Bars.Visibility = timing ? Visibility.Collapsed : Visibility.Visible;
        HeaderClock.Visibility = _view == TodayView ? Visibility.Collapsed : Visibility.Visible;
        DateText.Text = now.ToString("dddd, d MMMM");
        if (timing) TimerText.Text = _timer.Text;
        if (_daysFor != DateTime.Today) BuildMonth();

        bool known = Media.Duration > TimeSpan.Zero;
        var position = Media.Position;
        Timeline.Visibility = known ? Visibility.Visible : Visibility.Hidden;
        if (known)
        {
            ElapsedText.Text = Format(position);
            RemainingText.Text = "-" + Format(Media.Duration - position);
            SeekFill.Width = SeekBar.ActualWidth * (position / Media.Duration);
        }

        double line = LineView.Width - 20;
        LineFill.Background = timing ? Frozen(Orange) : _accent;
        LineFill.Width = timing ? line * (_timer.Remaining / _timer.Length)
            : known && Media.IsPlaying && _settings.Music ? line * (position / Media.Duration) : 0;

        if (IsLoaded && !IsDemo && Environment.TickCount64 - _lastSlowCheck > 1000)
        {
            _lastSlowCheck = Environment.TickCount64;
            CheckBattery(SystemInfo.Battery());
        }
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
            PlayButton.Content = new Icon(button, 28);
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
        ShowArt(PlayerArt, track.Art, 60, 1.78);
        _accent.Color = CoverArt.Accent(track.Art);
        CrossfadeBackdrop(CoverArt.Backdrop(track.Art));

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
        place.Background = art is null ? Frozen(Color.FromArgb(0x30, 0xFF, 0xFF, 0xFF)) : new ImageBrush(art) { Stretch = Stretch.UniformToFill };
        place.Child = art is null
            ? new Icon("music-notes", height * 0.5) { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }
            : null;
    }

    // ---- Song change animation ----------------------------------------------

    /// <summary>Takes a picture of the song that is leaving and slides it out, while the new one slides in.</summary>
    private void LeaveGhost()
    {
        if (!SystemParameters.ClientAreaAnimation || SongPanel.ActualWidth < 1) return;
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
        if (!SystemParameters.ClientAreaAnimation) return;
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
        if (!SystemParameters.ClientAreaAnimation) return;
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

    private void CrossfadeBackdrop(BitmapSource next)
    {
        BackdropOld.Source = BackdropNew.Source;
        BackdropNew.Source = next;
        BackdropNew.BeginAnimation(OpacityProperty, Ease(0, 1, 500, 0));
        BackdropOld.BeginAnimation(OpacityProperty, Ease(1, 0, 700, 0));
    }

    private void UpdateBars()
    {
        bool moving = _view == CompactView && !_timer.Active && IsVisible && !_away;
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
            bar.Height += (3 + 15 * level - bar.Height) * 0.45;
        }
    }

    private async void PlayPause_Click(object sender, RoutedEventArgs e) => await Media.PlayPause();
    private async void Next_Click(object sender, RoutedEventArgs e) { _skipDirection = 1; await Media.Next(); }
    private async void Previous_Click(object sender, RoutedEventArgs e) { _skipDirection = -1; await Media.Previous(); }

    private async void SeekBar_Click(object sender, MouseButtonEventArgs e)
    {
        double part = Math.Clamp(e.GetPosition(SeekBar).X / SeekBar.ActualWidth, 0, 1);
        await Media.Seek(Media.Duration * part);
    }

    // ---- Calendar -----------------------------------------------------------

    private void BuildMonth()
    {
        _daysFor = DateTime.Today;
        var culture = CultureInfo.CurrentCulture;
        var first = new DateTime(_month.Year, _month.Month, 1);
        int weekStart = (int)culture.DateTimeFormat.FirstDayOfWeek;
        int blank = ((int)first.DayOfWeek - weekStart + 7) % 7;
        MonthTitle.Text = first.ToString("MMMM yyyy");

        Days.Children.Clear();
        for (int i = 0; i < 7; i++)
            AddDay(culture.DateTimeFormat.ShortestDayNames[(weekStart + i) % 7], (Brush)FindResource("Muted"), null);
        for (int i = 0; i < 42; i++)
        {
            var day = first.AddDays(i - blank);
            bool today = day == DateTime.Today;
            AddDay(day.Month == first.Month ? day.Day.ToString() : "", today ? Brushes.Black : Brushes.White, today ? Brushes.White : null);
        }

        void AddDay(string text, Brush color, Brush? back)
        {
            var label = new TextBlock
            {
                Text = text, Foreground = color, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            };
            label.SetResourceReference(TextBlock.FontSizeProperty, "TimeFont");
            if (back is not null) label.FontWeight = FontWeights.SemiBold;
            Days.Children.Add(new Border { Child = label, Background = text == "" ? null : back, CornerRadius = new CornerRadius(8), Margin = new Thickness(1) });
        }
    }

    private void MoveMonth(int by)
    {
        _month = _month.AddMonths(by);
        BuildMonth();
    }

    private void NextMonth_Click(object sender, RoutedEventArgs e) => MoveMonth(1);
    private void PreviousMonth_Click(object sender, RoutedEventArgs e) => MoveMonth(-1);

    private void MonthTitle_Click(object sender, MouseButtonEventArgs e)
    {
        _month = DateTime.Today;
        BuildMonth();
    }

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
        // Divi never takes the keyboard, except here: borrow it while typing and hand it back.
        TimerWheel.TypingWanted += () =>
        {
            if (IsDemo) return;
            _typedBefore = Native.GetForegroundWindow();
            Native.SetForegroundWindow(new WindowInteropHelper(this).Handle);
            TimerWheel.Focus();
        };
        TimerWheel.TypingEnded += () =>
        {
            if (!IsDemo && Native.GetForegroundWindow() == new WindowInteropHelper(this).Handle) Native.SetForegroundWindow(_typedBefore);
        };
    }

    private void PauseTimer_Click(object sender, RoutedEventArgs e) { _timer.TogglePause(); UpdateTimer(); }
    private void CancelTimer_Click(object sender, RoutedEventArgs e) { _timer.Cancel(); UpdateTimer(); }

    // ---- Volume, brightness, devices and battery ----------------------------

    private void WatchLevels()
    {
        Audio.VolumeChanged += () =>
        {
            UpdateLevels();
            // The controls page already shows the level.
            if (_settings.VolumeSlider && !(_open && _page == Page.Controls)) ShowLevel(_volumeLevel);
        };
        Brightness.Changed += () =>
        {
            UpdateLevels();
            if (_settings.BrightnessSlider && !(_open && _page == Page.Controls)) ShowLevel(_brightnessLevel);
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
        VolumeIcon.Content = new Icon(icon, 18);
        VolumeBar.Value = volume;
        VolumeText.Text = muted ? "Muted" : volume.ToString("P0");

        var shown = brightness is null ? Visibility.Collapsed : Visibility.Visible;
        if (BrightnessRow.Visibility != shown)
        {
            BrightnessRow.Visibility = shown;
            ApplySettings();
        }
        if (brightness is not { } level) return;
        _brightnessLevel.SetLevel(level, "sun");
        BrightnessBar.Value = level;
        BrightnessText.Text = level.ToString("P0");
    }

    internal void CheckBattery((int Percent, bool PluggedIn)? now)
    {
        var before = _battery;
        if (_batteryKnown && now == before) return;
        bool first = !_batteryKnown;
        _battery = now;
        _batteryKnown = true;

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
        SetTile(WifiTile, "Wi-Fi", _wifi is null ? "Not available" : wifi ? QuickControls.WifiName() ?? "On" : "Off", wifi, _wifi is not null);
        SetTile(BluetoothTile, "Bluetooth", _bluetooth is null ? "Not available" : bluetooth ? "On" : "Off", bluetooth, _bluetooth is not null);
        SetTile(ProjectTile, "Project", "Second screen", ProjectRow.Visibility == Visibility.Visible, true);
        SetTile(MicTile, "Microphone", micMuted switch { null => "Not available", true => "Muted", false => "On" }, micMuted == false, micMuted is not null);
        MicTile.Tag = new Icon(micMuted == true ? "microphone-slash" : "microphone", 17);
        WifiTile.Tag = new Icon(wifi ? "wifi-high" : "wifi-slash", 17);
        BluetoothTile.Tag = new Icon(bluetooth ? "bluetooth" : "bluetooth-slash", 17);
        DarkButton.IsChecked = QuickControls.DarkMode;
        AwakeButton.IsChecked = QuickControls.KeepAwake;
    }

    internal static void SetTile(ToggleButton tile, string name, string state, bool on, bool available)
    {
        var title = new TextBlock { Text = name, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
        var note = new TextBlock { Text = state, Opacity = 0.7, TextTrimming = TextTrimming.CharacterEllipsis };
        title.SetResourceReference(TextBlock.FontSizeProperty, "TimeFont");
        note.SetResourceReference(TextBlock.FontSizeProperty, "TimeFont");
        tile.Content = new StackPanel { Children = { title, note } };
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
    private void Mute_Click(object sender, RoutedEventArgs e) => Audio.ToggleMute();
    private void Dark_Click(object sender, RoutedEventArgs e) => QuickControls.DarkMode = DarkButton.IsChecked == true;
    private void Awake_Click(object sender, RoutedEventArgs e) => QuickControls.KeepAwake = AwakeButton.IsChecked == true;
    private void Lock_Click(object sender, RoutedEventArgs e) => Native.LockWorkStation();
    private void Open_Click(object sender, RoutedEventArgs e) => QuickControls.Open((string)((Button)sender).Tag);

    private void Project_Click(object sender, RoutedEventArgs e) => ShowProjectRow(ProjectTile.IsChecked == true);

    internal void ShowProjectRow(bool show)
    {
        ProjectTile.IsChecked = show;
        ProjectRow.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        QuickRow.Visibility = show ? Visibility.Collapsed : Visibility.Visible;
        if (!show || IsDemo) return;
        foreach (Button choice in ProjectRow.Children)
            choice.IsEnabled = QuickControls.CanProject(Enum.Parse<QuickControls.Project>((string)choice.Tag));
    }

    private void ProjectChoice_Click(object sender, RoutedEventArgs e)
    {
        QuickControls.SetProject(Enum.Parse<QuickControls.Project>((string)((Button)sender).Tag));
        ShowProjectRow(false);
    }

    // ---- System -------------------------------------------------------------

    private void AddStatTile(Panel place, List<(TextBlock, TextBlock, TextBlock, LevelBar)> list, string name)
    {
        var title = new TextBlock { Text = name, Foreground = (Brush)FindResource("Muted") };
        var value = new TextBlock { FontWeight = FontWeights.SemiBold };
        var note = new TextBlock { Foreground = (Brush)FindResource("Muted"), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom };
        var bar = new LevelBar { Thickness = 4, Height = 4, Margin = new Thickness(0, 5, 0, 0), IsHitTestVisible = false };
        title.SetResourceReference(TextBlock.FontSizeProperty, "TimeFont");
        value.SetResourceReference(TextBlock.FontSizeProperty, "TitleFont");
        note.SetResourceReference(TextBlock.FontSizeProperty, "TimeFont");
        place.Children.Add(new Border
        {
            Background = (Brush)FindResource("Tile"), CornerRadius = new CornerRadius(14), Margin = new Thickness(4), Padding = new Thickness(13, 0, 13, 0),
            Child = new StackPanel
            {
                VerticalAlignment = VerticalAlignment.Center,
                Children = { title, new Grid { Children = { value, note } }, bar },
            },
        });
        list.Add((title, value, note, bar));
    }

    private async void UpdateUsage()
    {
        if (IsDemo || _counting) return;
        _counting = true;
        if (_usageTiles[0].Value.Text == "")
            foreach (var tile in _usageTiles) (tile.Value.Text, tile.Note.Text) = ("…", "counting");
        try { ShowUsage(await Task.Run(_usage.Read)); }
        finally { _counting = false; }
    }

    internal void ShowUsage(UsageNumbers usage)
    {
        Claude(0, usage.FiveHours, usage.ShortLimit);
        Claude(1, usage.SevenDays, usage.LongLimit);
        for (int i = 0; i < 2; i++)
        {
            var (title, value, note, bar) = _usageTiles[i + 2];
            var limit = usage.Codex.ElementAtOrDefault(i);
            title.Text = limit is null ? i == 0 ? "Codex, 5-hour limit" : "Codex, 7-day limit" : $"Codex, {limit.Name} limit";
            value.Text = limit is null ? "–" : $"{limit.Used:F0}%";
            note.Text = limit is null ? "no data yet" : limit.Resets > DateTime.Now ? When(limit.Resets.Value) : "used";
            value.Foreground = limit?.Used >= 100 ? Frozen(Orange) : Brushes.White;
            bar.Value = (limit?.Used ?? 0) / 100;
        }

        void Claude(int tile, long tokens, DateTime? reached)
        {
            var (_, value, note, bar) = _usageTiles[tile];
            bar.Visibility = Visibility.Collapsed; // Claude doesn't say how much is left.
            value.Text = reached is null ? Short(tokens) : "Limit";
            value.Foreground = reached is null ? Brushes.White : Frozen(Orange);
            note.Text = reached is { } at ? When(at) : "tokens";
        }
        string When(DateTime at) => at.Date == DateTime.Today ? $"resets {Clock(at)}" : at.ToString(_settings.Clock24 ? "'until' ddd HH:mm" : "'until' ddd h tt", CultureInfo.InvariantCulture);
        static string Short(long n) => n < 1000 ? n.ToString() : n < 999_500 ? $"{n / 1e3:F0}K" : $"{n / 1e6:F1}M";
    }

    private void UpdateStats() => ShowStats(_system.Read());

    internal void ShowStats(Stats s)
    {
        Set(0, s.Cpu.ToString("P0"), $"{Environment.ProcessorCount} threads", s.Cpu);
        Set(1, $"{s.MemoryUsedGb:F1} GB", $"of {s.MemoryTotalGb:F0} GB", s.MemoryUsedGb / s.MemoryTotalGb);
        Set(2, $"{s.DiskFreeGb:F0} GB", "free", 1 - s.DiskFreeGb / s.DiskTotalGb);
        Set(3, "↓ " + Speed(s.DownPerSecond), "↑ " + Speed(s.UpPerSecond), Math.Log10(1 + s.DownPerSecond) / 8);

        void Set(int tile, string value, string note, double level)
        {
            _stats[tile].Value.Text = value;
            _stats[tile].Note.Text = note;
            _stats[tile].Bar.Value = level;
        }
        static string Speed(double bytes) => bytes < 1e6 ? $"{bytes / 1e3:F0} KB/s" : $"{bytes / 1e6:F1} MB/s";
    }
}
