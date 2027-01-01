using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Divi;

/// <summary>
/// One box above the taskbar: its window, its place and its movement. What is in it is in the files beside this one.
/// The window is as high as the screen above the bar, and clicks go through where nothing is drawn.
/// </summary>
internal sealed partial class BoxWindow : Window
{
    private const double Side = 34, Gap = 12;

    private readonly Boxes _boxes;
    private readonly Settings _settings;
    private readonly TranslateTransform _shift = new();
    private readonly List<Action> _leave = [];
    private BoxLook _look;
    private FrameworkElement _body = new();
    private FrameworkElement _all = new();
    private GlassPane? _glass;
    private IntPtr _handle;
    private bool _ending, _demo;
    private Action<bool>? _openMixer;

    public BoxKind Kind { get; }
    /// <summary>Whether the sounds of the single apps are shown.</summary>
    public bool Mixer { get; private set; }
    public bool MenuOpen { get; private set; }
    /// <summary>A program shows the menu of its hidden icon: the box waits below it, although the keyboard is there.</summary>
    public bool Waiting { get; private set; }
    private ContextMenu? _menu;
    internal FrameworkElement Body => _body;
    internal BoxLook Look => _look;

    public BoxWindow(Boxes boxes, BoxKind kind, bool demo = false)
    {
        (_boxes, _settings, Kind, _demo) = (boxes, boxes.Settings, kind, demo);
        Title = "Divi box";
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true;
        Background = null;
        Foreground = Brushes.White;
        Topmost = true;
        ShowInTaskbar = false;
        ShowActivated = !demo;
        UseLayoutRounding = true;
        FontFamily = new("Segoe UI Variable Text, Segoe UI");
        _look = MakeLook();
        Build();
        Place();
        _settings.PropertyChanged += OnSetting;
        Deactivated += (_, _) => { if (!_demo && !_ending && !MenuOpen && !Waiting) _boxes.Left(this); };
        SourceInitialized += (_, _) => _handle = new WindowInteropHelper(this).Handle;
        Closed += (_, _) => { _settings.PropertyChanged -= OnSetting; LightMode.Changed -= UseGlass; LeaveAll(); CompositionTarget.Rendering -= OnFrame; _glass?.Dispose(); _glass = null; };
        LayoutUpdated += (_, _) => PlaceGlass();
        LightMode.Changed += UseGlass;
    }

    private BoxLook MakeLook() => new(_settings);

    private double Wide => Kind switch { BoxKind.Start or BoxKind.Search => 620, BoxKind.Hidden => 306, BoxKind.Quick => 384, BoxKind.Clipboard => 420, _ => 392 };

    private void Build()
    {
        LeaveAll();
        var parts = Kind switch { BoxKind.Start => StartParts(), BoxKind.Search => SearchParts(), BoxKind.Hidden => HiddenParts(), BoxKind.Quick => QuickParts(), BoxKind.Clipboard => ClipboardParts(), _ => NewsParts() };
        _body = _look.Assemble(parts, Wide);
        _body.HorizontalAlignment = HorizontalAlignment.Center;
        _body.VerticalAlignment = VerticalAlignment.Bottom;
        _body.Margin = new(0, 0, 0, _look.Attached ? 0 : Gap);
        _body.RenderTransform = _shift;
        // Never higher than the screen.
        Content = _all = new Viewbox { Child = _body, Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly, VerticalAlignment = VerticalAlignment.Bottom };
    }

    private void OnSetting(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        // The theme of the bar, its colour, and how see-through it is, are those of the box.
        if (_ending || e.PropertyName is not (nameof(Settings.TaskbarTransparency) or nameof(Settings.TaskbarLook) or nameof(Settings.TaskbarFull) or nameof(Settings.TaskbarBackground))) return;
        _look = MakeLook();
        Build();
        Place();
        UpdateLayout();
        if (_demo) return;
        UseGlass();
    }

    private void LeaveAll()
    {
        foreach (var leave in _leave) leave();
        _leave.Clear();
    }

    // ---- Place and movement -------------------------------------------------

    private void Place()
    {
        double screen = SystemParameters.PrimaryScreenWidth;
        var spot = _boxes.Spot(Kind);
        Width = Wide + Side * 2 + (_look.Attached ? Plate.FlareWide * 2 : 0);
        Height = Math.Max(200, _boxes.BarTop() - 8);
        Top = 8;
        double edge = _look.Attached ? 0 : 14; // From the drawn body to the edge of the screen.
        Left = Math.Clamp(spot.X + spot.Width / 2 - Width / 2, edge - Side, screen - Width + Side - edge);
    }

    private void UseGlass()
    {
        if (_look.Blurred && !LightMode.Now) { _glass ??= GlassPane.Create(); PlaceGlass(); }
        else { _glass?.Dispose(); _glass = null; }
    }

    private void PlaceGlass()
    {
        if (_glass is null || _body.ActualWidth <= 0 || !_body.IsDescendantOf(this)) return;
        var dpi = VisualTreeHelper.GetDpi(this);
        var spots = new List<GlassPane.Spot>();
        foreach (var back in _look.Backs)
        {
            if (!back.IsVisible || back.ActualWidth <= 0 || !back.IsDescendantOf(this)) continue;
            var box = back.TransformToAncestor(this).TransformBounds(new(0, 0, back.ActualWidth, back.ActualHeight));
            // Only as much of it as has slid open.
            for (DependencyObject? at = back; at is not null && at != this; at = VisualTreeHelper.GetParent(at))
                if (at is Fold fold) box.Height = Math.Max(0, Math.Min(box.Bottom, fold.TransformToAncestor(this).TransformBounds(new(fold.RenderSize)).Bottom) - box.Y);
            double seen = 1;
            for (DependencyObject? at = back; at is not null; at = VisualTreeHelper.GetParent(at)) if (at is UIElement part) seen *= part.Opacity;
            double shrunk = box.Width / back.ActualWidth, radius = _look.Radius * shrunk;
            // It stands on the bar: only its upper corners are round, the lower ones lie below the window.
            if (_look.Attached) box = new(box.X + Plate.FlareWide * shrunk, box.Y, Math.Max(0, box.Width - Plate.FlareWide * 2 * shrunk), box.Height + radius + 8);
            box.Scale(dpi.DpiScaleX, dpi.DpiScaleY);
            spots.Add(new(box, radius * dpi.DpiScaleX, _look.Shape == PlateShape.Cut, seen));
        }
        _glass.Place(_handle, new((int)(Left * dpi.DpiScaleX), (int)(Top * dpi.DpiScaleY), (int)(Width * dpi.DpiScaleX), (int)(Height * dpi.DpiScaleY)), spots);
    }

    /// <summary>The glass is a window of its own and has to be taken along while the box moves.</summary>
    private void FollowGlass()
    {
        if (_glass is null) return;
        CompositionTarget.Rendering -= OnFrame;
        CompositionTarget.Rendering += OnFrame;
        _followUntil = Environment.TickCount64 + 700;
    }

    private long _followUntil;
    private void OnFrame(object? sender, EventArgs e)
    {
        PlaceGlass();
        if (Environment.TickCount64 > _followUntil) CompositionTarget.Rendering -= OnFrame;
    }

    /// <summary>
    /// Called before the window is shown. Windows may draw it before its movement has begun: the whole box would be
    /// there for a moment, go, and come again.
    /// </summary>
    public void Prepare()
    {
        if (LightMode.Moves) _all.Opacity = 0;
    }

    public void Begin()
    {
        UseGlass();
        Focus1();
        if (!LightMode.Moves) return;
        // Drawn once unseen, so that the movement does not begin with a jump over the time that took.
        int drawn = 0;
        TimeSpan last = default;
        CompositionTarget.Rendering += Ready;
        void Ready(object? sender, EventArgs e)
        {
            if (((RenderingEventArgs)e).RenderingTime is var now && now == last) return;
            last = now;
            if (++drawn < 2 && !_ending) return;
            CompositionTarget.Rendering -= Ready;
            if (!_ending) Enter();
        }
    }

    /// <summary>Every design has its own way in.</summary>
    private void Enter()
    {
        FollowGlass();
        var soft = new CubicEase { EasingMode = EasingMode.EaseOut };
        switch (_look.Design)
        {
            case BoxDesign.Aurora: _body.Opacity = 0; Fade(_body, 0, 1, 160); break;
            case BoxDesign.Islands when _body is Panel stack:
                for (int i = 0; i < stack.Children.Count; i++)
                {
                    // One island after the other, the lowest first.
                    var island = (FrameworkElement)stack.Children[i];
                    var rise = new TranslateTransform(0, 46);
                    island.RenderTransform = rise;
                    var wait = TimeSpan.FromMilliseconds((stack.Children.Count - 1 - i) * 38);
                    rise.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(46, 0, TimeSpan.FromMilliseconds(300)) { BeginTime = wait, EasingFunction = new BackEase { Amplitude = 0.35, EasingMode = EasingMode.EaseOut } });
                    island.Opacity = 0;
                    island.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(170)) { BeginTime = wait });
                }
                break;
            case BoxDesign.Notch: _shift.Y = Math.Max(_body.ActualHeight, 200); _shift.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(Math.Max(_body.ActualHeight, 200), 0, TimeSpan.FromMilliseconds(330)) { EasingFunction = new QuinticEase { EasingMode = EasingMode.EaseOut } }); break;
            default:
                _body.Opacity = 0;
                _shift.Y = 34;
                Fade(_body, 0, 1, 140);
                _shift.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(34, 0, TimeSpan.FromMilliseconds(220)) { EasingFunction = soft });
                break;
        }
        _all.Opacity = 1;
    }

    public void End(bool now)
    {
        _ending = true;
        if (_menu is not null) _menu.IsOpen = false;
        IsHitTestVisible = false;
        if (now || !LightMode.Moves) { Close(); return; }
        FollowGlass(); // It goes together with the box.
        if (_look.Attached)
        {
            var down = new DoubleAnimation(_body.ActualHeight, TimeSpan.FromMilliseconds(170)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn } };
            down.Completed += (_, _) => Close();
            _shift.BeginAnimation(TranslateTransform.YProperty, down);
            return;
        }
        var fade = new DoubleAnimation(0, TimeSpan.FromMilliseconds(100));
        fade.Completed += (_, _) => Close();
        BeginAnimation(OpacityProperty, fade);
    }

    private static void Fade(UIElement what, double from, double to, int time) => what.BeginAnimation(OpacityProperty, new DoubleAnimation(from, to, TimeSpan.FromMilliseconds(time)));

    // ---- Keys and menus -----------------------------------------------------

    private void Focus1()
    {
        if (_input is not null) Keyboard.Focus(_input); else { Focusable = true; Keyboard.Focus(this); }
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            if (_input is { Text.Length: > 0 }) _input.Text = "";
            else if (_allApps) ShowAll(false);
            else _boxes.Close(back: true);
        }
        else if (_input is not null && e.Key is Key.Down or Key.Up && _rows.Count > 0) { e.Handled = true; Choose(_chosen + (e.Key == Key.Down ? 1 : -1)); }
        else if (_input is not null && e.Key == Key.Enter && _rows.Count > 0) { e.Handled = true; Open(_rows[Math.Max(0, _chosen)].What); }
    }

    /// <param name="items">Without something to do it is only a sentence. Without a name it is a line.</param>
    private void Menu(params (string Name, Action? Do)[] items)
    {
        var menu = new ContextMenu { Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint, PlacementTarget = _body };
        MenuLook.Dress(menu, _settings);
        foreach (var (name, act) in items)
        {
            if (name == "") { menu.Items.Add(new Separator()); continue; }
            var item = new MenuItem { Header = new TextBlock { Text = name }, IsEnabled = act is not null };
            item.Click += (_, _) => act?.Invoke();
            menu.Items.Add(item);
        }
        MenuOpen = true;
        _menu = menu;
        menu.Closed += (_, _) => { if (_menu == menu) MenuOpen = false; }; // Not when the next one is there already.
        menu.IsOpen = true;
    }

#if DEBUG
    internal string[] Found => [.. _rows.Select(r => r.What.Name)];
    internal Button? Row(string name)
    {
        return Look1(_body);
        Button? Look1(DependencyObject at)
        {
            if (at is Button b && System.Windows.Automation.AutomationProperties.GetName(b) == name) return b;
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(at); i++) if (Look1(VisualTreeHelper.GetChild(at, i)) is { } found) return found;
            return null;
        }
    }
    internal void Enter1() => Open(_rows[Math.Max(0, _chosen)].What);
    internal void OpenMixer() => _openMixer?.Invoke(true);
    internal void Type(string text) { if (_input is not null) _input.Text = text; }
#endif

    private void Open(Found what)
    {
        if (what.Do is { } act) { act(); return; }
        _boxes.Close();
        if (!_demo && !BoxData.Demo) OpenApps.Start(what.Open, what.Name);
    }
}
