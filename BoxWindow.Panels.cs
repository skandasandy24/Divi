using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;
using Windows.Devices.Radios;

namespace Divi;

/// <summary>Hidden icons, quick settings, and notifications with the calendar.</summary>
internal sealed partial class BoxWindow
{
    // ---- Hidden icons -------------------------------------------------------

    private List<FrameworkElement> HiddenParts()
    {
        var grid = new UniformGrid { Columns = 5 };
        _ = Fill();
        async Task Fill()
        {
            var apps = await BoxData.Hidden();
            if (_ending) return;
            foreach (var app in apps) grid.Children.Add(HiddenTile(app));
            if (apps.Count == 0) grid.Children.Add(_look.Text("Nothing here", 12.5, dim: true));
        }
        return [new StackPanel { Children = { _look.Heading("Hidden icons"), grid } }];
    }

    /// <summary>With example data nothing real is opened or ended.</summary>
    private bool Pretend => _demo || BoxData.Demo;

    private Button HiddenTile(HiddenApp app)
    {
        FrameworkElement picture = BoxLook.Picture(app.Look == "" && app.Picture is null ? app.Path : app.Look, 24, app.Picture);
        var tile = _look.Tap(picture, () => _ = Use(app), app.Name, shape: _look.Design == BoxDesign.Facet ? PlateShape.Hexagon : null, radius: _look.Design is BoxDesign.Notch or BoxDesign.Islands ? 22 : 13);
        (tile.Width, tile.Height, tile.Margin) = (_look.Design == BoxDesign.Facet ? 48 : 44, 44, new(0, 3, 0, 3));
        tile.ToolTip = app.Name;
        tile.MouseRightButtonUp += (_, e) => { e.Handled = true; HiddenMenu(app); };
        return tile;
    }

    /// <summary>What a click on such an icon nearly always does: the program comes to the front. One that has nothing to open shows its menu.</summary>
    private async Task Use(HiddenApp app)
    {
        if (Pretend) return;
        var open = OpenApps.Read([]).FirstOrDefault(a => a.Windows.Any(w => OpenApps.Stable(w.Path).Equals(OpenApps.Stable(app.Path), StringComparison.OrdinalIgnoreCase)));
        if (open is not null) { _boxes.Close(); OpenApps.Activate(open.Windows[0].Handle); return; }
        if (await WayIn(app) is { } way) { if (!_ending) Open(new("", "", way)); }
        else if (!_ending) HiddenMenu(app);
    }

    /// <summary>What to start for it. Null for parts of Windows and of drivers without a window of their own.</summary>
    internal static async Task<string?> WayIn(HiddenApp app)
    {
        string file = System.IO.Path.GetFileName(app.Path);
        if (file.Equals("SecurityHealthSystray.exe", StringComparison.OrdinalIgnoreCase)) return "windowsdefender:";
        if (OpenApps.PackageOf(app.Process) is { } id) return @"shell:AppsFolder\" + id;
        if (!IsPart(app)) return app.Path;
        if (!file.StartsWith("nv", StringComparison.OrdinalIgnoreCase)) return null;
        // The icon belongs to NVIDIA's driver. Its app is another program.
        var apps = await BoxData.Apps();
        return (apps.Find(a => a.Name.Equals("NVIDIA App", StringComparison.OrdinalIgnoreCase)) ?? apps.Find(a => a.Name.Equals("NVIDIA Control Panel", StringComparison.OrdinalIgnoreCase)))?.Open;
    }

    /// <summary>Part of Windows or of a driver: started by itself it does nothing.</summary>
    private static bool IsPart(HiddenApp app)
    {
        string file = System.IO.Path.GetFileName(app.Path);
        return app.Path.StartsWith(Environment.GetFolderPath(Environment.SpecialFolder.Windows) + @"\", StringComparison.OrdinalIgnoreCase)
            || file.Contains("container", StringComparison.OrdinalIgnoreCase) || file.Contains("tray", StringComparison.OrdinalIgnoreCase);
    }

    private void HiddenMenu(HiddenApp app)
    {
        var items = new List<(string, Action?)> { ("Open", () => _ = Use(app)) };
        if (OpenApps.PackageOf(app.Process) is null) items.Add(("Open file location", () => { _boxes.Close(); if (!Pretend) OpenApps.ShowFile(app.Path); }));
        if (!IsPart(app))
        {
            string pin = OpenApps.PinFor(app);
            var pins = _settings.TaskbarPins ?? [];
            items.Add(pins.Contains(pin) ? ("Unpin from the bar", () => _settings.TaskbarPins = pins.Where(p => p != pin).ToList()) : ("Pin to the bar", () => _settings.TaskbarPins = [.. pins, pin]));
        }
        if (!Windows10.Here && _boxes.OwnMenu is { } own)
            items.Add(("App's own menu", async () =>
            {
                if (!Pretend) await OwnMenu(app, own);
            }));
        items.Add(("", null));
        items.Add(("End task", async () =>
        {
            if (Pretend) return;
            bool ended = await OpenApps.End(app);
            if (_ending) return;
            if (ended) { Build(); Place(); UpdateLayout(); PlaceGlass(); }
            else Menu(($"Windows doesn't let Divi end {app.Name}", null));
        }));
        Menu([.. items]);
    }

    /// <summary>The box stays below the program's menu, as in Windows, until something in the menu opens a window.</summary>
    private async Task OwnMenu(HiddenApp app, Func<HiddenApp, Task<MenuEnd>> own)
    {
        var before = Windows().Where(w => !OpenApps.IsAway(w.Handle)).Select(w => w.Handle).ToHashSet();
        Waiting = true;
        MenuEnd end;
        try
        {
            end = await own(app);
            if (_ending) return;
            for (int i = 0; i < 15 && end.Chosen; i++)
            {
                var front = Native.GetForegroundWindow();
                if (Windows().Find(w => w.Handle == front) is { } window && (!before.Contains(front) || front != end.Front && Same(window.Path))) { _boxes.Close(); return; }
                await Task.Delay(100);
                if (_ending) return;
            }
        }
        finally { Waiting = false; }
        if (MenuOpen) return; // The next icon has its turn already.
        _boxes.Return(this);
        if (!end.Came) Menu(($"{app.Name} shows no menu", null));

        static List<OpenWindow> Windows() => OpenApps.Read([]).SelectMany(a => a.Windows).ToList();
        bool Same(string path) => OpenApps.Stable(path).Equals(OpenApps.Stable(app.Path), StringComparison.OrdinalIgnoreCase);
    }

    // ---- Quick settings -----------------------------------------------------

    private Radio? _wifi, _bluetooth;

    private List<FrameworkElement> QuickParts()
    {
        var parts = new List<FrameworkElement>();
        if (_boxes.Media.Track is not null) parts.Add(MusicPart());
        var switches = new UniformGrid { Columns = 3 };
        parts.Add(switches);
        parts.Add(Levels());
        parts.Add(MixerPart());
        parts.Add(Foot());
        FillSwitches(switches);
        if (!_demo) _ = Radios();
        return parts;

        async Task Radios()
        {
            (_wifi, _bluetooth) = (await QuickControls.FindRadio(RadioKind.WiFi), await QuickControls.FindRadio(RadioKind.Bluetooth));
            if (_ending) return;
            FillSwitches(switches);
            if (_bluetooth?.State != RadioState.On) return;
            _devices = await NearbyDevices.Connected();
            if (!_ending) FillSwitches(switches);
        }
    }

    private IReadOnlyList<NearbyDevice> _devices = [];
    /// <summary>What comes back after airplane mode.</summary>
    private static (bool Wifi, bool Bluetooth) _landing = (true, true);

    private void FillSwitches(Panel all)
    {
        all.Children.Clear();
        bool wifi = _demo || _wifi?.State == RadioState.On, bluetooth = _bluetooth?.State == RadioState.On;
        bool? muted = _demo ? false : _boxes.Audio.MicMuted;
        Add(wifi ? "wifi-high" : "wifi-slash", _demo ? "Example Wi-Fi" : wifi ? QuickControls.Wifi()?.Name ?? "Wi-Fi" : "Wi-Fi", "Wi-Fi", wifi, () => Radio(_wifi, "ms-settings:network-wifi"), "ms-settings:network-wifi");
        Add(bluetooth ? "bluetooth" : "bluetooth-slash", _devices.Count > 0 ? _devices[0].Name : "Bluetooth", "Bluetooth", bluetooth, () => Radio(_bluetooth, "ms-settings:bluetooth"), "ms-settings:bluetooth");
        bool plane = !_demo && (_wifi ?? _bluetooth) is not null && !wifi && !bluetooth;
        Add("airplane-tilt", "Airplane mode", "Airplane mode", plane, () => Airplane(!plane), "ms-settings:network-airplanemode");
        Add(muted == true ? "microphone-slash" : "microphone", "Microphone", "Microphone", muted == false, () => { _boxes.Audio.ToggleMic(); FillSwitches(all); }, "ms-settings:sound");
        bool dark = _demo || QuickControls.DarkMode;
        Add("circle-half", "Dark mode", "Dark mode", dark, () => { QuickControls.DarkMode = !dark; FillSwitches(all); }, "ms-settings:colors");
        Add("coffee", "Stay awake", "Stay awake", QuickControls.KeepAwake, () => { QuickControls.KeepAwake = !QuickControls.KeepAwake; FillSwitches(all); }, "ms-settings:powersleep");

        async void Radio(Radio? radio, string page)
        {
            // Windows can refuse apps control of radios. Its own page always works.
            if (radio is null || !await QuickControls.Toggle(radio)) { Go(page); return; }
            await Task.Delay(120);
            if (!_ending) FillSwitches(all);
        }

        // Wi-Fi and Bluetooth off, and later on again as far as they were on.
        async void Airplane(bool on)
        {
            bool done = (_wifi ?? _bluetooth) is not null;
            var before = _landing;
            if (on) _landing = (wifi, bluetooth);
            if (_wifi is not null && (on ? wifi : before.Wifi)) done &= await QuickControls.Toggle(_wifi);
            if (_bluetooth is not null && (on ? bluetooth : before.Bluetooth)) done &= await QuickControls.Toggle(_bluetooth);
            if (!done) { Go("ms-settings:network-airplanemode"); return; }
            await Task.Delay(120);
            if (!_ending) FillSwitches(all);
        }

        void Add(string icon, string text, string name, bool on, Action click, string page)
        {
            void Click() { if (!_demo) click(); }
            FrameworkElement cell;
            Button button;
            {
                bool round = _look.Design is BoxDesign.Notch or BoxDesign.Facet;
                button = round ? _look.Round(icon, Click, name, 56, on) : _look.Tap(new Icon(icon, 21), Click, name, on: on);
                if (!round) (button.Height, button.Margin) = (52, new(4, 0, 4, 0));
                var words = _look.Text(text, 11.5, dim: !on);
                (words.TextAlignment, words.Margin) = (TextAlignment.Center, new(4, 6, 4, 0));
                cell = new StackPanel { Margin = new(0, 0, 0, all.Children.Count < 3 ? 12 : 0), Children = { button, words } };
            }
            AutomationProperties.SetName(button, $"{name}, {(on ? "on" : "off")}");
            button.ToolTip = $"{name}. Right click for its settings.";
            button.MouseRightButtonUp += (_, e) => { e.Handled = true; Go(page); };
            all.Children.Add(cell);
        }
    }

    private void Go(string page) => Open(new("", "", page));

    private FrameworkElement MusicPart()
    {
        var media = _boxes.Media;
        var cover = new Border { Width = 60, Height = 60, CornerRadius = new(12) };
        var title = _look.Text("", 14.5, strong: true);
        var artist = _look.Text("", 12.5, dim: true);
        artist.Margin = new(0, 2, 0, 0);
        var pause = new Icon("pause", 20);
        var play = _look.Tap(pause, () => _ = media.PlayPause(), "Play or pause", bare: true, radius: 20, shape: _look.Design == BoxDesign.Facet ? PlateShape.Hexagon : PlateShape.Round);
        (play.Width, play.Height) = (40, 40);
        var back = _look.Round("skip-back", () => _ = media.Previous(), "Previous", 36, bare: true);
        var next = _look.Round("skip-forward", () => _ = media.Next(), "Next", 36, bare: true);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Children = { back, play, next } };
        var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new(14, 0, 8, 0), Children = { title, artist } };
        var top = new DockPanel { Children = { cover } };
        DockPanel.SetDock(buttons, Dock.Right);
        top.Children.Add(buttons);
        top.Children.Add(words);
        var bar = new SongBar { Height = 20, Thickness = 4 };
        var elapsed = _look.Text("", 11, dim: true);
        var left = _look.Text("", 11, dim: true);
        elapsed.Width = left.Width = 40;
        left.TextAlignment = TextAlignment.Right;
        DockPanel.SetDock(left, Dock.Right);
        var time = new DockPanel { Margin = new(0, 8, 0, 0), Children = { elapsed, left, bar } };

        Track? shown = null;
        void Song()
        {
            if (media.Track is { } track && track != shown)
            {
                shown = track;
                (title.Text, artist.Text) = (track.Title, track.Artist);
                cover.Background = track.Art is { } art ? CoverArt.Brush(art) : _look.Tile;
            }
            pause.Kind = media.IsPlaying ? "pause" : "play";
            Time();
        }
        void Time()
        {
            var at = bar.Follow(media);
            time.Visibility = media.Duration > TimeSpan.Zero ? Visibility.Visible : Visibility.Collapsed;
            (elapsed.Text, left.Text) = (Clock(at), Clock(media.Duration));
        }
        static string Clock(TimeSpan t) => t.TotalHours >= 1 ? $"{(int)t.TotalHours}:{t:mm\\:ss}" : $"{(int)t.TotalMinutes}:{t:ss}";
        var tick = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        tick.Tick += (_, _) => Time();
        tick.Start();
        media.Changed += Song;
        bar.Moved += Time;
        _leave.Add(() => { tick.Stop(); media.Changed -= Song; });
        Song();
        return new StackPanel { Children = { top, time } };
    }

    private FrameworkElement Levels()
    {
        var all = new StackPanel();
        var audio = _boxes.Audio;
        if (_demo || _boxes.Brightness is { Available: true })
        {
            var bright = new LevelBar { Height = 26, Value = _demo ? 0.8 : _boxes.Brightness!.Level };
            all.Children.Add(Line(new Icon("sun", 19), bright, null, "Brightness"));
            if (_boxes.Brightness is { } screen && !_demo)
            {
                void Show() => bright.Value = screen.Level;
                bright.Moved += screen.Set;
                screen.Changed += Show;
                _leave.Add(() => screen.Changed -= Show);
            }
        }
        var icon = new Icon("speaker-high", 19);
        var loud = new LevelBar { Height = 26, Value = _demo ? 0.45 : 0 };
        var sound = new StackPanel { Background = Brushes.Transparent, Children = { Line(icon, loud, () => { if (!_demo) audio.ToggleMute(); }, "Volume"), MixerRow() } };
        // Scrolling down here brings the mixer up. On the slider itself the wheel still turns the volume.
        sound.MouseWheel += (_, e) => { e.Handled = true; _openMixer!(e.Delta < 0); };
        all.Children.Add(sound);
        if (_demo) return all;
        void Sound()
        {
            loud.Value = audio.Muted ? 0 : audio.Volume;
            icon.Kind = audio.Muted || audio.Volume <= 0 ? "speaker-slash" : audio.Volume < 0.5 ? "speaker-low" : "speaker-high";
        }
        loud.Moved += audio.SetVolume;
        audio.VolumeChanged += Sound;
        _leave.Add(() => audio.VolumeChanged -= Sound);
        Sound();
        return all;

        FrameworkElement Line(Icon sign, LevelBar level, Action? click, string name)
        {
            level.Thickness = _look.Design switch { BoxDesign.Notch => 14, BoxDesign.Facet => 5, _ => 7 };
            AutomationProperties.SetName(level, name);
            FrameworkElement first = click is null ? new Border { Width = 34, Height = 34, Child = sign } : _look.Tap(sign, click, "Mute", bare: true, radius: 17, shape: PlateShape.Round);
            (first.Width, first.Height) = (34, 34);
            sign.HorizontalAlignment = HorizontalAlignment.Center;
            sign.VerticalAlignment = VerticalAlignment.Center;
            level.Margin = new(12, 0, 4, 0);
            return new DockPanel { Height = 40, Children = { first, level } };
        }
    }

    private Icon _mixerArrow = new();

    private FrameworkElement MixerRow()
    {
        _mixerArrow = new Icon("caret-down", 13) { Margin = new(8, 1, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        var row = _look.Tap(new StackPanel { Orientation = Orientation.Horizontal, Children = { _look.Text("Sound mixer", 12.5), _mixerArrow } }, () => _openMixer!(!Mixer), "Sound mixer", new(14, 6, 14, 6), bare: true, radius: 14);
        row.HorizontalAlignment = HorizontalAlignment.Center;
        row.Margin = new(0, 4, 0, 0);
        return row;
    }

    /// <summary>A part of its own under the volume: system sounds and every app that uses sound, each with its own level.</summary>
    private Fold MixerPart()
    {
        const double rowHigh = 52, most = rowHigh * 3.5; // Half a row says that there is more below.
        var list = new StackPanel();
        var scroll = Scroll(list, double.NaN, () => _openMixer!(false));
        scroll.MaxHeight = most;
        var part = new Fold { Child = scroll };
        var rows = new Dictionary<string, (LevelBar Level, Action<AppSound> Show)>(StringComparer.OrdinalIgnoreCase);
        string shown = "\n";
        bool reading = false;
        var tick = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(900) };
        tick.Tick += (_, _) => _ = Read();
        _leave.Add(tick.Stop);
        _openMixer = open => { if (open != Mixer) _ = Open(open, now: !SystemParameters.ClientAreaAnimation); };
        _ = Open(Mixer, now: true);
        return part;

        async Task Open(bool open, bool now)
        {
            Mixer = open;
            _mixerArrow.Kind = open ? "caret-up" : "caret-down";
            tick.IsEnabled = open && !_demo;
            if (open) await Read(); // Filled first, so it slides open in one go.
            if (Mixer == open && !_ending) part.Slide(open, now);
        }

        async Task Read()
        {
            if (reading) return;
            reading = true;
            try
            {
                var apps = await SoundMixer.Read();
                if (_ending || !Mixer) return;
                // Only built anew when an app comes or goes, so nothing jumps under the mouse.
                string now = string.Join("\n", apps.Select(a => a.Key));
                if (now != shown)
                {
                    if (rows.Values.Any(r => r.Level.IsMouseCaptured)) return;
                    shown = now;
                    rows.Clear();
                    list.Children.Clear();
                    foreach (var app in apps) list.Children.Add(Row(app));
                    if (apps.Count == 0) list.Children.Add(new Border { Height = 40, Child = _look.Text("No app uses sound right now", 12.5, dim: true) });
                }
                foreach (var app in apps) if (rows.TryGetValue(app.Key, out var row) && !row.Level.IsMouseCaptured) row.Show(app);
            }
            finally { reading = false; }
        }

        FrameworkElement Row(AppSound app)
        {
            bool muted = app.Muted;
            var level = new LevelBar { Height = 22, Thickness = _look.Design == BoxDesign.Notch ? 8 : 5, Value = app.Volume };
            FrameworkElement picture = app.Picture == "" ? new Icon("bell", 19) { Width = 24, Height = 24 } : BoxLook.Picture(app.Picture, 24);
            var off = new Icon("speaker-slash", 13) { HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, Margin = new(0, 0, 1, 1) };
            var mute = _look.Tap(new Grid { Width = 34, Height = 34, Children = { picture, off } }, () => { Quiet(!muted); _ = SoundMixer.SetMuted(app.Key, muted); }, $"Mute {app.Name}", bare: true, radius: 12, shape: PlateShape.Round);
            mute.ToolTip = $"Mute {app.Name}";
            mute.VerticalAlignment = VerticalAlignment.Center;
            AutomationProperties.SetName(level, $"Volume of {app.Name}");
            var percent = _look.Text("", 11.5, dim: true);
            (percent.Width, percent.TextAlignment, percent.Margin) = (40, TextAlignment.Right, new(0, 0, 4, 0));
            level.Moved += to =>
            {
                Quiet(false);
                percent.Text = $"{to:P0}";
                _ = SoundMixer.SetVolume(app.Key, to);
            };
            DockPanel.SetDock(percent, Dock.Right);
            var top = new DockPanel { Children = { percent, _look.Text(app.Name, 12.5) } };
            var line = new DockPanel { Height = rowHigh, Children = { mute, new StackPanel { Margin = new(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, Children = { top, level } } } };
            level.Margin = new(0, 0, 4, 0);
            void Quiet(bool on)
            {
                muted = on;
                off.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
                picture.Opacity = on ? 0.4 : 1;
                level.Opacity = on ? 0.45 : 1;
            }
            void Show(AppSound now)
            {
                level.Value = now.Volume;
                percent.Text = $"{now.Volume:P0}";
                Quiet(now.Muted);
            }
            rows[app.Key] = (level, Show);
            Show(app);
            return line;
        }
    }

    private FrameworkElement Foot()
    {
        var line = new DockPanel { Height = 38, LastChildFill = false };
        if ((_demo ? (76, false) : SystemInfo.Battery()) is var (percent, plugged))
        {
            var battery = new BatteryIcon(27) { VerticalAlignment = VerticalAlignment.Center };
            battery.Show(percent, plugged);
            var words = _look.Text($"{percent}%", 13, strong: true);
            words.Margin = new(9, 0, 0, 0);
            line.Children.Add(_look.Tap(new StackPanel { Orientation = Orientation.Horizontal, Children = { battery, words } }, () => Go("ms-settings:powersleep"), "Battery", new(6, 6, 10, 6), bare: true, radius: 14));
        }
        var gear = _look.Round("gear", () => Go("ms-settings:"), "Settings", 36);
        var locked = _look.Round("lock-key", () => { if (_demo) return; _boxes.Close(); Native.LockWorkStation(); }, "Lock", 36);
        locked.Margin = new(0, 0, 8, 0);
        DockPanel.SetDock(gear, Dock.Right);
        DockPanel.SetDock(locked, Dock.Right);
        line.Children.Add(gear);
        line.Children.Add(locked);
        return line;
    }

    // ---- Notifications and calendar -----------------------------------------

    /// <summary>For messages of programs without a logo.</summary>
    private static readonly ImageSource Bell = new DrawingImage(new GeometryDrawing(Brushes.White, null, Icons.Get("bell")));

    private List<FrameworkElement> NewsParts()
    {
        var list = new StackPanel();
        var holder = Scroll(list, 60);
        var all = new StackPanel { Children = { _look.Heading("Notifications", "Clear all", () => { BoxData.Forget(null); Show([]); }), holder } };
        _ = Fill();
        return [all, CalendarPart()];

        async Task Fill()
        {
            var news = await BoxData.Notifications();
            if (!_ending) Show(news);
        }

        void Show(List<News>? news)
        {
            list.Children.Clear();
            if (news is null) list.Children.Add(_look.Tap(_look.Text("Allow Divi to show notifications", 12.5), () => Go("ms-settings:privacy-notifications"), "Allow", new(12, 8, 12, 8)));
            else if (news.Count == 0) list.Children.Add(new Border { Height = 48, Child = Middle(_look.Text("No new notifications", 13, dim: true)) });
            else foreach (var one in news) list.Children.Add(Card(one, news));
            holder.Height = double.NaN;
            holder.MaxHeight = 244;
        }

        static TextBlock Middle(TextBlock text) { text.HorizontalAlignment = HorizontalAlignment.Center; return text; }

        FrameworkElement Card(News one, List<News> news)
        {
            var line = new DockPanel();
            FrameworkElement picture = one.Picture is null && one.AppId == "" ? new Icon("bell", 18) { Width = 28 } : BoxLook.Picture(one.AppId == "" ? "" : @"shell:AppsFolder\" + one.AppId, 28, one.Picture ?? Bell);
            picture.VerticalAlignment = VerticalAlignment.Top;
            picture.Margin = new(0, 2, 12, 0);
            var away = _look.Round("x", () => { BoxData.Forget(one.Id); news.Remove(one); Show(news); }, "Remove", 26, bare: true);
            away.VerticalAlignment = VerticalAlignment.Top;
            DockPanel.SetDock(away, Dock.Right);
            var words = new StackPanel { Children = { _look.Text($"{one.App}  ·  {BoxData.Ago(one.When.LocalDateTime)}", 11.5, dim: true), _look.Text(one.Title, 13.5, strong: true) } };
            if (one.Text != "")
            {
                var text = _look.Text(one.Text, 12.5, dim: true);
                (text.TextWrapping, text.MaxHeight) = (TextWrapping.Wrap, 35);
                words.Children.Add(text);
            }
            line.Children.Add(picture);
            line.Children.Add(away);
            line.Children.Add(words);
            var card = _look.Tap(line, () => { if (one.AppId != "") Open(new("", "", @"shell:AppsFolder\" + one.AppId)); }, one.Title, new(14, 11, 8, 11), radius: Math.Min(_look.TileRadius, 18), fill: HorizontalAlignment.Stretch);
            card.Margin = new(0, 0, 0, 8);
            return card;
        }
    }

    private FrameworkElement CalendarPart()
    {
        var month = new MonthGrid { Accent = _look.Accent };
        month.Open(DateTime.Today, DateTime.Today);
        var name = _look.Text("", 15, strong: true);
        // Six rows always, so the arrows stay under the mouse.
        month.Height = MonthGrid.HeightOf(6, 1);
        void Name() => name.Text = month.Month.ToString("MMMM yyyy", CultureInfo.InvariantCulture);
        month.Changed += Name;
        month.Picked += day => month.Open(day, DateTime.Today);
        Name();
        var next = _look.Round("caret-right", () => month.Turn(1), "Next month", 32, bare: true);
        var back = _look.Round("caret-left", () => month.Turn(-1), "Month before", 32, bare: true);
        DockPanel.SetDock(next, Dock.Right);
        DockPanel.SetDock(back, Dock.Right);
        var head = new DockPanel { Height = 34, Margin = new(0, 0, 0, 8), Children = { next, back, name } };
        month.MouseWheel += (_, e) => { e.Handled = true; month.Turn(e.Delta > 0 ? -1 : 1); };
        return new StackPanel { Children = { head, month } };
    }
}
