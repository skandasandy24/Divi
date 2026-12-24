using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace Divi;

/// <summary>
/// Small live pictures of an app's windows, side by side above its icon. Windows itself draws the pictures
/// into this window, on top of everything else in it; Divi never gets to see or keep them.
/// </summary>
internal sealed class WindowPreviews : Window
{
    private const double MaxWidthOf = 232, MaxHeightOf = 136, Least = 0.62, Pad = 10, Between = 6, Inside = 8, Head = 30, Margins = 10;
    private const int WaitToOpen = 380, WaitToClose = 260, WaitToSwitch = 110;

    private readonly Func<double> _barTop;
    private readonly Func<IntPtr, int> _age;
    private readonly Action<AppButton, IntPtr> _use;
    private readonly DispatcherTimer _open = new() { Interval = TimeSpan.FromMilliseconds(WaitToOpen) }, _close = new() { Interval = TimeSpan.FromMilliseconds(WaitToClose) };
    private readonly Canvas _room = new();
    private readonly Border _panel;
    private readonly StackPanel _row = new() { Orientation = Orientation.Horizontal };
    private readonly List<Card> _cards = [];
    private AppButton? _button, _next;
    private List<OpenWindow> _windows = [];
    private IntPtr _handle;
    private int _first;

    private sealed class Card(OpenWindow window)
    {
        public OpenWindow Window = window;
        public Border Face = new();
        public Border Picture = new();
        public TextBlock Title = new();
        public IntPtr Thumb;
        public bool Away;
        public Size Source;
    }

    /// <summary>How visible it all is, for what WPF draws and for the pictures from Windows alike.</summary>
    private static readonly DependencyProperty ShownProperty = DependencyProperty.Register("Shown", typeof(double), typeof(WindowPreviews),
        new(0.0, (d, e) => { var p = (WindowPreviews)d; p._panel.Opacity = (double)e.NewValue; p.PlacePictures(); }));

    /// <param name="barTop">Where the bar begins, in WPF units from the top of the screen.</param>
    /// <param name="use">Goes to one window of the app.</param>
    /// <param name="age">A number for each window, lower for the ones that were there first.</param>
    public WindowPreviews(Func<double> barTop, Func<IntPtr, int> age, Action<AppButton, IntPtr> use)
    {
        (_barTop, _age, _use) = (barTop, age, use);
        Title = "Divi previews";
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true;
        Background = null;
        Foreground = Brushes.White;
        Topmost = true;
        ShowInTaskbar = ShowActivated = false;
        UseLayoutRounding = true;
        FontFamily = new("Segoe UI Variable Text, Segoe UI");
        _panel = new Border
        {
            CornerRadius = new(18), Padding = new(Pad), Child = _row, Opacity = 0,
            Background = new SolidColorBrush(Color.FromArgb(0xF2, 0x12, 0x13, 0x16)), BorderBrush = new SolidColorBrush(Color.FromArgb(0x2C, 0xFF, 0xFF, 0xFF)), BorderThickness = new(1),
        };
        _room.Children.Add(_panel);
        Content = _room;
        SourceInitialized += (_, _) => { _handle = new WindowInteropHelper(this).Handle; Native.MakeOverlay(this); };
        Closed += (_, _) => { _open.Stop(); _close.Stop(); Clear(); };
        _open.Tick += (_, _) => { _open.Stop(); if (_next is { } next && next.IsMouseOver) Open(next); };
        _close.Tick += (_, _) => { if (_panel.IsMouseOver || _button?.IsMouseOver == true) { _close.Stop(); return; } Leave(); };
        _panel.MouseEnter += (_, _) => { _close.Stop(); _open.Stop(); };
        _panel.MouseLeave += (_, _) => _close.Start();
        _panel.PreviewMouseWheel += (_, e) => { Turn(e.Delta < 0 ? 1 : -1); e.Handled = true; };
        _panel.SizeChanged += (_, _) => Place();
        LayoutUpdated += (_, _) => PlacePictures();
    }

    /// <summary>Something of it is on the screen, or about to be.</summary>
    public bool Busy => _button is not null;

    /// <summary>The mouse came onto an icon.</summary>
    public void Point(AppButton button)
    {
        _next = button;
        _close.Stop();
        _open.Stop();
        if (button == _button) return;
        if (button.Entry.Windows.Count == 0) { if (_button is not null) _close.Start(); return; }
        // Already looking around: hardly a wait, just enough to pass over an icon on the way to a picture.
        _open.Interval = TimeSpan.FromMilliseconds(_button is null ? WaitToOpen : WaitToSwitch);
        _open.Start();
    }

    /// <summary>The mouse left an icon.</summary>
    public void Away(AppButton button)
    {
        if (_next == button) { _next = null; _open.Stop(); }
        if (_button is not null) _close.Start();
    }

    /// <summary>Gone at once, for a click, a menu, a drag or a bar that leaves.</summary>
    public void Leave(bool now = false)
    {
        _open.Stop();
        _close.Stop();
        _next = null;
        if (_button is null) return;
        _button = null;
        _panel.IsHitTestVisible = false;
        if (now || !SystemParameters.ClientAreaAnimation) { End(); return; }
        var fade = new DoubleAnimation(0, TimeSpan.FromMilliseconds(110));
        fade.Completed += (_, _) => { if (_button is null) End(); };
        BeginAnimation(ShownProperty, fade);

        void End() { BeginAnimation(ShownProperty, null); SetValue(ShownProperty, 0.0); Clear(); Hide(); }
    }

    /// <summary>Windows opened, closed or changed their names while the previews are there.</summary>
    /// <param name="buttons">The icons that are still on the bar.</param>
    public void Refresh(IEnumerable<AppButton> buttons)
    {
        if (_button is null) return;
        if (!buttons.Contains(_button) || _button.Entry.Windows.Count == 0) { Leave(); return; }
        // In the places they have: using one must not move it.
        var now = _button.Entry.Windows;
        var next = _windows.Select(w => now.FirstOrDefault(n => n.Handle == w.Handle)).OfType<OpenWindow>().ToList();
        next.AddRange(now.Where(n => next.All(w => w.Handle != n.Handle)));
        bool same = next.Select(w => w.Handle).SequenceEqual(_windows.Select(w => w.Handle)) && _cards.All(c => c.Away == OpenApps.IsAway(c.Window.Handle));
        _windows = next;
        if (!same) { Build(); return; }
        foreach (var card in _cards)
            if (next.Find(w => w.Handle == card.Window.Handle) is { } window && window.Title != card.Window.Title) (card.Window, card.Title.Text) = (window, window.Title);
        if (_cards.Any(c => Measured(c) != c.Source)) Build(); // Resized.
    }

    private void Open(AppButton button)
    {
        bool fresh = _button is null;
        (_button, _first) = (button, 0);
        _windows = [.. button.Entry.Windows.OrderBy(w => _age(w.Handle))]; // Not by last use: each keeps its place.
        var wide = SystemParameters.PrimaryScreenWidth;
        (Left, Width) = (0, wide);
        Height = Head + MaxHeightOf + (Pad + Inside + Margins) * 2 + 24;
        Top = _barTop() - Height;
        _panel.IsHitTestVisible = true;
        if (!IsVisible) Show();
        Native.PutOnTop(_handle);
        Build();
        if (SystemParameters.ClientAreaAnimation) BeginAnimation(ShownProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(fresh ? 140 : 60)));
        else { BeginAnimation(ShownProperty, null); SetValue(ShownProperty, 1.0); }
    }

    /// <summary>The next or the previous windows, when there are more than fit.</summary>
    private void Turn(int by)
    {
        int to = Math.Clamp(_first + by, 0, Math.Max(0, _windows.Count - _cards.Count));
        if (to == _first || _button is null) return;
        _first = to;
        Build();
    }

    // ---- The cards ----------------------------------------------------------

    private void Clear()
    {
        foreach (var card in _cards) if (card.Thumb != IntPtr.Zero) DwmUnregisterThumbnail(card.Thumb);
        _cards.Clear();
        _row.Children.Clear();
    }

    private void Build()
    {
        Clear();
        if (_button is null) return;
        var all = _windows.Select(w => { var c = new Card(w); Register(c); return c; }).ToList();

        // Smaller when they don't fit, down to a point. Then only as many as fit, with arrows for the rest.
        double room = SystemParameters.PrimaryScreenWidth - 16 - Pad * 2 - 2, scale = 1;
        double Wide(IEnumerable<Card> cards) { var list = cards.ToList(); return list.Sum(c => SizeOf(c, scale).Width + Inside * 2) + Between * Math.Max(0, list.Count - 1); }
        while (Wide(all) > room && scale > Least) scale = Math.Max(Least, scale - 0.04);
        int count = all.Count;
        bool more = Wide(all) > room;
        if (more)
        {
            room -= 2 * (28 + Between);
            // Counted from the end as well, so the last page is a full one.
            for (count = 0; count < all.Count && Wide(all.Skip(_first).Take(count + 1)) <= room; count++) { }
            count = Math.Max(1, count);
            while (_first > 0 && _first + count >= all.Count && Wide(all.Skip(_first - 1).Take(all.Count - _first + 1)) <= room) { _first--; count++; }
        }
        else _first = 0;
        count = Math.Min(count, all.Count - _first);

        for (int i = 0; i < all.Count; i++)
        {
            var card = all[i];
            if (i >= _first && i < _first + count) { Draw(card, SizeOf(card, scale)); _cards.Add(card); _row.Children.Add(card.Face); }
            else if (card.Thumb != IntPtr.Zero) DwmUnregisterThumbnail(card.Thumb);
        }
        for (int i = 1; i < _cards.Count; i++) _cards[i].Face.Margin = new(Between, 0, 0, 0);
        if (more)
        {
            _row.Children.Insert(0, Arrow("‹", "Earlier windows", -1, _first > 0));
            _row.Children.Add(Arrow("›", "More windows", 1, _first + count < all.Count));
        }
        UpdateLayout();
        Place();
        PlacePictures();
    }

    private void Register(Card card)
    {
        card.Away = OpenApps.IsAway(card.Window.Handle);
        // Of a window that was put away, Windows only has its title left.
        if (!card.Away && DwmRegisterThumbnail(_handle, card.Window.Handle, out card.Thumb) != 0) card.Thumb = IntPtr.Zero;
        card.Source = Measured(card);
    }

    private static Size Measured(Card card) =>
        card.Thumb != IntPtr.Zero && DwmQueryThumbnailSourceSize(card.Thumb, out var size) == 0 && size is { X: > 0, Y: > 0 } ? new(size.X, size.Y) : default;

    /// <summary>The room for its picture: the window's own shape, as large as it may be.</summary>
    private static Size SizeOf(Card card, double scale)
    {
        double high = MaxHeightOf * scale, most = MaxWidthOf * scale;
        if (card.Source.Width == 0) return new(most * 0.72, high);
        double wide = card.Source.Width / card.Source.Height * high;
        return new(Math.Clamp(wide, most * 0.6, most), high); // Very narrow and very wide ones get some space around them.
    }

    private void Draw(Card card, Size size)
    {
        card.Title = new TextBlock { Text = card.Window.Title, FontSize = 12.5, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center, Margin = new(7, 0, 4, 0) };
        var close = new Button
        {
            Style = BarButtons.Plain, Width = 24, Height = 24, Cursor = Cursors.Hand, Background = Brushes.Transparent, Foreground = Brushes.White,
            Content = new TextBlock { Text = "\uE8BB", FontFamily = new("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 10 },
        };
        AutomationProperties.SetName(close, "Close " + card.Window.Title);
        close.MouseEnter += (_, _) => close.Background = new SolidColorBrush(Color.FromRgb(0xC4, 0x2B, 0x1C));
        close.MouseLeave += (_, _) => close.Background = Brushes.Transparent;
        close.Click += (_, _) => OpenApps.Close(card.Window.Handle);

        var icon = Picture(16);
        DockPanel.SetDock(icon, Dock.Left);
        DockPanel.SetDock(close, Dock.Right);
        var head = new DockPanel { Height = Head, Children = { icon, close, card.Title } };
        card.Picture = new Border { Width = size.Width, Height = size.Height, Background = new SolidColorBrush(Color.FromArgb(0x12, 0xFF, 0xFF, 0xFF)) };
        if (card.Source.Width == 0) card.Picture.Child = Picture(44); // Put away, or Windows has no picture of it.
        else card.Picture.Background = Brushes.Transparent;
        DockPanel.SetDock(head, Dock.Top);
        card.Face = new Border
        {
            CornerRadius = new(11), Padding = new(Inside, 0, Inside, Inside), Background = Brushes.Transparent, Width = size.Width + Inside * 2, Cursor = Cursors.Hand,
            Child = new StackPanel { Children = { head, card.Picture } },
        };
        AutomationProperties.SetName(card.Face, card.Window.Title);
        card.Face.MouseEnter += (_, _) => card.Face.Background = new SolidColorBrush(Color.FromArgb(0x24, 0xFF, 0xFF, 0xFF));
        card.Face.MouseLeave += (_, _) => card.Face.Background = Brushes.Transparent;
        card.Face.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            if (_button is not { } button) return;
            Leave(now: true);
            _use(button, card.Window.Handle);
        };

        Image Picture(double side)
        {
            var image = new Image { Source = _button?.PictureNow, Width = side, Height = side, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
            RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
            return image;
        }
    }

    private Button Arrow(string sign, string name, int by, bool on)
    {
        var arrow = new Button
        {
            Style = BarButtons.Plain, Width = 28, Background = Brushes.Transparent, Foreground = Brushes.White, IsEnabled = on, Opacity = on ? 0.9 : 0.2, Cursor = Cursors.Hand,
            Margin = by < 0 ? new(0, 0, Between, 0) : new(Between, 0, 0, 0), Content = new TextBlock { Text = sign, FontSize = 24, Margin = new(0, 0, 0, 4) },
        };
        AutomationProperties.SetName(arrow, name);
        arrow.Click += (_, _) => Turn(by);
        return arrow;
    }

    // ---- Places -------------------------------------------------------------

    /// <summary>Over the middle of the icon, but always whole on the screen.</summary>
    private void Place()
    {
        if (_button is null || PresentationSource.FromVisual(_button) is null) return;
        var dpi = VisualTreeHelper.GetDpi(this);
        double middle = _button.PointToScreen(new(_button.ActualWidth / 2, 0)).X / dpi.DpiScaleX;
        Canvas.SetLeft(_panel, Math.Round(Math.Clamp(middle - _panel.ActualWidth / 2, 8, Math.Max(8, Width - _panel.ActualWidth - 8))));
        Canvas.SetTop(_panel, Math.Round(Height - _panel.ActualHeight - Margins));
    }

    /// <summary>Tells Windows where the pictures go, in pixels of this window.</summary>
    private void PlacePictures()
    {
        if (_handle == IntPtr.Zero || !IsVisible) return;
        var dpi = VisualTreeHelper.GetDpi(this);
        byte clear = (byte)Math.Round(255 * Math.Clamp(_panel.Opacity, 0, 1));
        foreach (var card in _cards)
        {
            if (card.Thumb == IntPtr.Zero || card.Source.Width == 0 || !card.Picture.IsDescendantOf(this)) continue;
            var box = card.Picture.TransformToAncestor(this).TransformBounds(new(0, 0, card.Picture.ActualWidth, card.Picture.ActualHeight));
            box.Scale(dpi.DpiScaleX, dpi.DpiScaleY);
            double fit = Math.Min(box.Width / card.Source.Width, box.Height / card.Source.Height), w = card.Source.Width * fit, h = card.Source.Height * fit;
            int left = (int)Math.Round(box.X + (box.Width - w) / 2), top = (int)Math.Round(box.Y + (box.Height - h) / 2);
            var how = new How { What = 1 | 4 | 8, To = new() { Left = left, Top = top, Right = left + (int)Math.Round(w), Bottom = top + (int)Math.Round(h) }, Opacity = clear, Visible = 1 };
            DwmUpdateThumbnailProperties(card.Thumb, ref how);
        }
    }

#if DEBUG
    internal (string Title, Rect Card, Rect Picture, bool Live, FrameworkElement Face)[] CardsNow => [.. _cards.Select(c => (c.Window.Title, On(c.Face), On(c.Picture), c.Thumb != IntPtr.Zero && c.Source.Width > 0, (FrameworkElement)c.Face))];
    internal Rect PanelNow => On(_panel);
    internal int FirstNow => _first;
    internal void TurnNow(int by) => Turn(by);
    private static Rect On(FrameworkElement part) => new(part.PointToScreen(new(0, 0)), part.PointToScreen(new(part.ActualWidth, part.ActualHeight)));
#endif

    [StructLayout(LayoutKind.Sequential)] private struct Place4 { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] private struct Pair { public int X, Y; }
    [StructLayout(LayoutKind.Sequential, Pack = 1)] private struct How { public int What; public Place4 To, From; public byte Opacity; public int Visible, InsideOnly; }
    [DllImport("dwmapi.dll")] private static extern int DwmRegisterThumbnail(IntPtr on, IntPtr of, out IntPtr thumb);
    [DllImport("dwmapi.dll")] private static extern int DwmUnregisterThumbnail(IntPtr thumb);
    [DllImport("dwmapi.dll")] private static extern int DwmQueryThumbnailSourceSize(IntPtr thumb, out Pair size);
    [DllImport("dwmapi.dll")] private static extern int DwmUpdateThumbnailProperties(IntPtr thumb, ref How how);
}
