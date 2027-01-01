using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace Divi;

/// <summary>Start and Search. Both have the same field, and typing in either finds the same things.</summary>
internal sealed partial class BoxWindow
{
    private const double MiddleHigh = 428;

    private TextBox? _input;
    private readonly List<(Button Row, Found What)> _rows = [];
    private int _chosen = -1, _asked;
    private bool _allApps;
    /// <summary>What changes while typing: the apps, or what was found.</summary>
    private Grid _middle = new();
    private FrameworkElement? _home;

    private List<FrameworkElement> StartParts()
    {
        _allApps = false;
        var pins = new UniformGrid { Columns = 6, VerticalAlignment = VerticalAlignment.Top };
        var files = new UniformGrid { Columns = 2 };
        _ = FillPins(pins);
        _ = FillFiles(files, 6);
        var pinned = new StackPanel { Children = { _look.Heading("Pinned", "All apps", () => ShowAll(true)), Scroll(pins, 246) } };
        var recent = new StackPanel { Children = { _look.Heading("Recent"), files } };
        return Middle([pinned, recent], [Field("Search apps, settings and files"), PersonRow()]);
    }

    private List<FrameworkElement> SearchParts()
    {
        var pins = new UniformGrid { Columns = 6, VerticalAlignment = VerticalAlignment.Top };
        var files = new StackPanel();
        _ = FillPins(pins, 6);
        _ = FillFiles(files, 6);
        var apps = new StackPanel { Children = { _look.Heading("Top apps"), pins } };
        var recent = new StackPanel { Children = { _look.Heading("Recent files"), files } };
        return Middle([apps, recent], [Field("Type to search")]);
    }

    /// <summary>The field, then what is there before anything is typed, with the results in the same place.</summary>
    private List<FrameworkElement> Middle(FrameworkElement[] home, FrameworkElement[] around)
    {
        var parts = new List<FrameworkElement> { around[0] };
        _middle = new Grid();
        if (_look.Split)
        {
            // Two islands, which become one while there are results.
            var both = new StackPanel();
            foreach (var part in home) both.Children.Add(part);
            _home = both;
            ((FrameworkElement)both.Children[1]).Margin = new(0, 14, 0, 0);
        }
        else
        {
            var both = new StackPanel();
            both.Children.Add(home[0]);
            both.Children.Add(_look.Divider());
            both.Children.Add(home[1]);
            _home = both;
        }
        _middle.Children.Add(_home);
        parts.Add(_middle);
        parts.AddRange(around[1..]);
        return parts;
    }

    // ---- The field ----------------------------------------------------------

    private FrameworkElement Field(string hint)
    {
        _input = new TextBox
        {
            Style = Bare, FontSize = 15, Foreground = Brushes.White, CaretBrush = _look.AccentBrush,
            SelectionBrush = _look.AccentBrush, VerticalAlignment = VerticalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center,
        };
        AutomationProperties.SetName(_input, "Search");
        var shown = _look.Text(hint, _input.FontSize, dim: true);
        shown.IsHitTestVisible = false;
        shown.Margin = new(3, 0, 0, 0);
        _input.TextChanged += (_, _) => { shown.Visibility = _input.Text == "" ? Visibility.Visible : Visibility.Hidden; _ = Find(_input.Text.Trim()); };
        var line = new DockPanel();
        var glass = new Icon("magnifying-glass", 18) { Margin = new(0, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center };
        glass.Foreground = _look.AccentBrush;
        line.Children.Add(glass);
        line.Children.Add(new Grid { Children = { shown, _input } });
        if (_look.Split) return new Border { Height = 30, Child = line };
        return new Plate { Height = 46, Fill = _look.Tile, Edge = _look.TileEdge, Shape = _look.TileShape, Radius = _look.TileShape == PlateShape.Round ? 23 : 14, Room = new(18, 0, 18, 0), Child = line };
    }

    private static readonly Style Bare = MakeBare();
    private static Style MakeBare()
    {
        var style = new Style(typeof(TextBox));
        style.Setters.Add(new Setter(FocusVisualStyleProperty, null));
        style.Setters.Add(new Setter(TemplateProperty, System.Windows.Markup.XamlReader.Parse(
            "<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='TextBox'>" +
            "<Border Background='Transparent'><ScrollViewer x:Name='PART_ContentHost' Focusable='False' HorizontalScrollBarVisibility='Hidden' VerticalScrollBarVisibility='Hidden' /></Border></ControlTemplate>")));
        style.Seal();
        return style;
    }

    // ---- Finding ------------------------------------------------------------

    private async Task Find(string text)
    {
        int mine = ++_asked;
        _copied = false;
        if (text == "") { ShowInMiddle(null); return; }
        var apps = await BoxData.FindApps(text);
        if (mine != _asked || _ending) return;
        var pages = BoxData.SettingsFor(text).Take(3).ToList();
        ShowFound(text, apps, pages, []);
        await Task.Delay(140); // Not for every letter.
        if (mine != _asked || _ending) return;
        var files = await BoxData.FindFiles(text);
        if (mine == _asked && !_ending && files.Count > 0) ShowFound(text, apps, pages, files);
    }

    private void ShowFound(string text, List<Found> apps, List<Found> pages, List<Found> files)
    {
        int was = _chosen;
        var list = new StackPanel();
        _rows.Clear();
        void Group(string name, IEnumerable<Found> found)
        {
            var some = found.ToList();
            if (some.Count == 0) return;
            var heading = _look.Heading(name);
            if (list.Children.Count > 0) heading.Margin = new(0, 12, 0, 4);
            list.Children.Add(heading);
            foreach (var one in some) { var row = Row(one); _rows.Add((row, one)); list.Children.Add(row); }
        }
        if (Calculator.Of(text) is { } answer)
        {
            list.Children.Add(_look.Heading("Answer"));
            var (row, copy) = AnswerRow(answer);
            _rows.Add((row, new(answer.Text, "", "", Do: copy)));
            list.Children.Add(row);
        }
        if (Reminders.Parse(text, DateTime.Now, _settings.Clock24) is { } reminder)
        {
            string when = $"{Reminders.DayName(reminder.When, DateTime.Now)}, {reminder.When.ToString(_settings.Clock24 ? "HH:mm" : "h:mm tt", System.Globalization.CultureInfo.InvariantCulture)}";
            var found = new Found(reminder.Text, when, "", "bell", () => { _boxes.Close(back: true); Reminders.Add(reminder); });
            var heading = _look.Heading("Reminder");
            if (list.Children.Count > 0) heading.Margin = new(0, 12, 0, 4);
            list.Children.Add(heading);
            var row = Row(found, menu: false, hint: "Enter sets it");
            _rows.Add((row, found));
            list.Children.Add(row);
        }
        Group("Apps", apps.Take(5));
        Group("Settings", pages);
        Group("Files", files);
        Group("Web", [BoxData.Web(text)]);
        ShowInMiddle(Scroll(list, MiddleHigh));
        _chosen = -1;
        Choose(Math.Clamp(was, 0, _rows.Count - 1));
    }

    private void ShowInMiddle(FrameworkElement? instead)
    {
        if (instead is null) { _rows.Clear(); _chosen = -1; }
        // As high as before, so the box doesn't jump while typing.
        if (_home!.ActualHeight > 0) _middle.MinHeight = Math.Max(_middle.MinHeight, _middle.ActualHeight);
        _middle.Children.Clear();
        _middle.Children.Add(instead ?? _home);
        if (instead is not null) instead.Height = Math.Max(_middle.MinHeight, 200);
    }

    private void Choose(int which)
    {
        if (_rows.Count == 0) return;
        if (_chosen >= 0 && _chosen < _rows.Count) ((Plate)_rows[_chosen].Row.Content).Fill = Brushes.Transparent;
        _chosen = (which + _rows.Count) % _rows.Count;
        ((Plate)_rows[_chosen].Row.Content).Fill = _look.Hover;
        var row = _rows[_chosen].Row;
        row.BringIntoView(new(0, -28, Math.Max(1, row.ActualWidth), row.ActualHeight + 56)); // Clear of the soft edges.
    }

    /// <summary>Stays true while more is found for the same words, so the answer keeps saying that it was copied.</summary>
    private bool _copied;

    /// <summary>The result of a sum, large. Enter or a click copies it.</summary>
    private (Button Row, Action Copy) AnswerRow(Answer answer)
    {
        var sum = new Icon("calculator", 26) { Foreground = _look.AccentBrush, Margin = new(0, 0, 16, 0), VerticalAlignment = VerticalAlignment.Center };
        var number = _look.Text(answer.Text, 26, strong: true);
        var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { _look.Text(answer.Asked, 12.5, dim: true), number } };
        var chip = Chip(_copied ? "Copied" : "Enter copies", out var said);
        var line = new DockPanel { Height = 66 };
        DockPanel.SetDock(chip, Dock.Right);
        line.Children.Add(sum);
        line.Children.Add(chip);
        line.Children.Add(words);
        async void Copy()
        {
            if (!_demo && !await ClipboardHistory.Put(() => new DataObject(DataFormats.UnicodeText, answer.Plain))) { said.Text = "Try again"; return; }
            _copied = true;
            said.Text = "Copied";
        }
        return (_look.Tap(line, Copy, $"{answer.Asked} {answer.Text}", new(14, 0, 12, 0), bare: true, radius: Math.Min(_look.TileRadius, 14), fill: HorizontalAlignment.Stretch), Copy);
    }

    /// <summary>A few words in a small frame, at the right of a row.</summary>
    private FrameworkElement Chip(string text, out TextBlock words)
    {
        words = _look.Text(text, 11.5);
        return new Plate { Child = words, Fill = _look.Tile, Shape = _look.TileShape, Radius = _look.TileShape == PlateShape.Round ? 13 : 6, Room = new(11, 5, 11, 5), VerticalAlignment = VerticalAlignment.Center, Margin = new(12, 0, 0, 0) };
    }

    private Button Row(Found what, bool menu = true, string? hint = null)
    {
        var line = new DockPanel { Height = 44, LastChildFill = true };
        FrameworkElement picture = what.Icon is { } icon ? new Icon(icon, 20) { Width = 28 } : BoxLook.Picture(what.Open, 28);
        picture.Margin = new(0, 0, 12, 0);
        picture.VerticalAlignment = VerticalAlignment.Center;
        if (what.Do is not null && picture is Icon mark) mark.Foreground = _look.AccentBrush;
        line.Children.Add(picture);
        if (hint is not null)
        {
            var chip = Chip(hint, out _);
            DockPanel.SetDock(chip, Dock.Right);
            line.Children.Add(chip);
        }
        var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { _look.Text(what.Name, 13.5) } };
        if (what.Note != "") words.Children.Add(_look.Text(what.Note, 11.5, dim: true));
        line.Children.Add(words);
        var row = _look.Tap(line, () => Open(what), what.Name, new(10, 0, 10, 0), bare: true, radius: Math.Min(_look.TileRadius, 12), fill: HorizontalAlignment.Stretch);
        if (menu && what.Note == "App") row.MouseRightButtonUp += (_, e) => { e.Handled = true; AppMenu(what); };
        return row;
    }

    // ---- Apps and files -----------------------------------------------------

    private async Task FillPins(Panel grid, int most = 60)
    {
        var pins = await BoxData.Pinned(_settings);
        foreach (var pin in pins.Take(most)) grid.Children.Add(AppTile(pin));
    }

    private FrameworkElement AppTile(Found app)
    {
        Button tile;
        {
            var picture = BoxLook.Picture(app.Open, 36);
            FrameworkElement face = picture;
            if (_look.Design == BoxDesign.Facet) face = new Plate { Shape = PlateShape.Hexagon, Fill = _look.Tile, Edge = _look.TileEdge, Width = 58, Height = 50, Child = new Grid { Children = { picture } } };
            if (_look.Design == BoxDesign.Facet) picture.Width = picture.Height = 28;
            var name = _look.Text(app.Name, 11.5);
            name.TextAlignment = TextAlignment.Center;
            name.MaxWidth = 84;
            name.Margin = new(0, _look.Design == BoxDesign.Facet ? 3 : 7, 0, 0);
            tile = _look.Tap(new StackPanel { Children = { face, name } }, () => Open(app), app.Name, new(2), bare: true, radius: Math.Min(_look.TileRadius, 16));
            tile.Height = 78;
            tile.Margin = new(1, 0, 1, 4);
        }
        tile.ToolTip = app.Name;
        tile.MouseRightButtonUp += (_, e) => { e.Handled = true; AppMenu(app); };
        return tile;
    }

    private void AppMenu(Found app) => _ = AppMenuNow(app);

    private async Task AppMenuNow(Found app)
    {
        var pins = (await BoxData.Pinned(_settings)).Select(p => p.Open).ToList();
        string bar = app.Open.StartsWith(@"shell:AppsFolder\") ? "app:" + app.Open[17..] : app.Open;
        var onBar = _settings.TaskbarPins ?? [];
        Menu(("Open", () => Open(app)),
            pins.Contains(app.Open) ? ("Unpin from Start", () => Pins(pins.Where(p => p != app.Open))) : ("Pin to Start", () => Pins(pins.Append(app.Open))),
            onBar.Contains(bar) ? ("Unpin from the bar", () => _settings.TaskbarPins = onBar.Where(p => p != bar).ToList()) : ("Pin to the bar", () => _settings.TaskbarPins = [.. onBar, bar]));
    }

    private void Pins(IEnumerable<string> pins)
    {
        if (_demo) return;
        _settings.StartPins = pins.ToList();
        Build();
        Focus1();
    }

    private async Task FillFiles(Panel grid, int count)
    {
        List<Found> files;
        try { files = await BoxData.Recent(count); } catch (Exception) { return; }
        foreach (var file in files) grid.Children.Add(Row(file, menu: false));
        if (files.Count == 0) grid.Children.Add(_look.Text("Files you open show up here", 12.5, dim: true));
    }

    private void ShowAll(bool all)
    {
        _allApps = all;
        if (!all) { ShowInMiddle(null); Focus1(); return; }
        _ = Fill();
        async Task Fill()
        {
            var list = new StackPanel { Children = { _look.Heading("All apps", "Back", () => ShowAll(false)) } };
            List<Found> apps;
            try { apps = BoxData.Demo ? await BoxData.FindApps("") : await BoxData.Apps(); } catch (Exception) { apps = []; }
            if (!_allApps || _ending) return;
            foreach (var app in apps) list.Children.Add(Row(app with { Note = "" }));
            ShowInMiddle(Scroll(list, MiddleHigh));
        }
    }

    private static ScrollViewer Scroll(UIElement what, double high, Action? pastTop = null)
    {
        var scroll = new ScrollViewer { Content = what, Height = high, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false };
        _ = new SmoothScroll(scroll) { PastTop = pastTop };
        return scroll;
    }

    // ---- The person and the power button ------------------------------------

    private FrameworkElement PersonRow()
    {
        var face = new Plate { Width = 34, Height = 34, Radius = 17, Shape = _look.Design == BoxDesign.Facet ? PlateShape.Hexagon : PlateShape.Round, Fill = _look.Tile, Child = new Grid { Children = { new Icon("user", 17) { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } } } };
        var name = _look.Text("", 13.5, strong: true);
        name.Margin = new(12, 0, 0, 0);
        var who = _look.Tap(new StackPanel { Orientation = Orientation.Horizontal, Children = { face, name } }, () => Open(new("", "", "ms-settings:yourinfo")), "Your account", new(4, 3, 12, 3), bare: true);
        who.HorizontalAlignment = HorizontalAlignment.Left;
        _ = Fill();
        async Task Fill()
        {
            var (called, picture) = await BoxData.Person();
            name.Text = called;
            if (picture is null) return;
            face.Child = null;
            var photo = new ImageBrush(picture) { Stretch = Stretch.UniformToFill };
            RenderOptions.SetBitmapScalingMode(photo, BitmapScalingMode.HighQuality);
            face.Fill = photo;
        }
        var power = _look.Round("power", PowerMenu, "Power");
        var gear = _look.Round("gear", () => Open(new("", "", "ms-settings:")), "Settings");
        gear.Margin = new(0, 0, 8, 0);
        DockPanel.SetDock(power, Dock.Right);
        DockPanel.SetDock(gear, Dock.Right);
        return new DockPanel { Height = 42, Children = { power, gear, who } };
    }

    private void PowerMenu()
    {
        if (_demo) return;
        Menu(("Lock", () => { _boxes.Close(); Native.LockWorkStation(); }),
            ("Sleep", () => { _boxes.Close(); System.Windows.Forms.Application.SetSuspendState(System.Windows.Forms.PowerState.Suspend, false, false); }),
            ("Restart", () => Shut("/r")),
            ("Shut down", () => Shut("/s")));

        // Asks open apps to close first, so nothing unsaved is lost.
        static void Shut(string how) { try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("shutdown.exe", [how, "/t", "0"]) { CreateNoWindow = true, UseShellExecute = false })?.Dispose(); } catch (System.ComponentModel.Win32Exception) { } }
    }
}
