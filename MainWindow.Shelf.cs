using System.Runtime.InteropServices;
using IDataObject = System.Runtime.InteropServices.ComTypes.IDataObject;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;

namespace Divi;

/// <summary>Files dragged to the island wait on its shelf until they are dragged out again.</summary>
public partial class MainWindow
{
    private const double FileWidth = 88, FileHeight = 90;

    private readonly Shelf _shelf = new();
    /// <summary>Files from somewhere else are over the island.</summary>
    private bool _dropping;
    /// <summary>Files from the shelf are on their way out.</summary>
    private bool _carrying;
    private Point _pressedAt;
    private object? _pressed;
    private Brush? _shelfInk;

    internal Shelf Files => _shelf;

    private void BuildShelf() => _shelf.Changed += ShowShelf;

    // ---- Dragging in --------------------------------------------------------

    private void Files_Over(object sender, DragEventArgs e)
    {
        e.Handled = true;
        e.Effects = DragDropEffects.None;
        if (!_settings.Shelf || _carrying || _scene || _gone || !e.Data.GetDataPresent(DataFormats.FileDrop)) return;
        // A link is all that is wanted. "Move" would tell the other program that it may delete its own.
        e.Effects = (e.AllowedEffects & DragDropEffects.Link) != 0 ? DragDropEffects.Link : e.AllowedEffects & DragDropEffects.Copy;
        if (e.Effects == DragDropEffects.None || _dropping) return;
        _dropping = true;
        _hoverOpen.Stop();
        Refresh();
    }

    private void Files_Drop(object sender, DragEventArgs e)
    {
        Files_Over(sender, e);
        if (e.Effects == DragDropEffects.None) return;
        string[]? files = null;
        try { files = e.Data.GetData(DataFormats.FileDrop) as string[]; }
        catch (Exception ex) when (ex is COMException or ExternalException) { }
        EndDrop();
        if (files is not null) _shelf.Add(files);
    }

    /// <summary>Windows says when something is dragged away from a part of the island, not from the island. So the mouse is watched.</summary>
    private void WatchDrop(bool pressed, bool atTop, bool over)
    {
        // Between the edge of the screen and the island there is nothing, and the mouse is at the very edge when it is moved up quickly.
        bool wanted = pressed && atTop && _settings.Shelf && !_carrying && !_open;
        if (DropCatch.IsVisible != wanted)
        {
            double gap = IslandShape.TopGap(_settings.Design);
            DropCatch.Width = Math.Min(Stage.Width, _width.Target + 100);
            DropCatch.Height = gap + _height.Target;
            DropCatch.Visibility = wanted ? Visibility.Visible : Visibility.Collapsed;
        }
        if (_dropping && (!pressed || !over)) EndDrop();
    }

    internal void EndDrop()
    {
        if (!_dropping) return;
        _dropping = false;
        _leftTopAt = Environment.TickCount64 + 1500; // The number of files is seen before the island hides again.
        Refresh();
    }

#if DEBUG
    internal int PageCount => AvailablePages().Count;
    internal void PretendFocus(FocusPart part, TimeSpan length) { ForgetFocusAsk(); _focus.Start(part, length); UpdateFocus(); Refresh(); }
    internal void PretendDrop() { _dropping = true; Refresh(); }
#endif

    // ---- What waits there ---------------------------------------------------

    private void ShelfMark_Click(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        OpenShelf();
    }

    internal void OpenShelf()
    {
        if (_open || _scene) return;
        _shelf.Look();
        GoTo(Page.Shelf);
        SetOpen(true);
    }

    private void ShowShelf()
    {
        int count = _shelf.Count;
        ShelfFiles.Children.Clear();
        foreach (string file in _shelf.Files) ShelfFiles.Children.Add(FileTile(file));
        ShelfEmpty.Visibility = count == 0 ? Visibility.Visible : Visibility.Collapsed;
        ShelfNote.Text = count == 0 ? "" : $"{count} {(count == 1 ? "file" : "files")}. Your originals stay where they are";
        ShelfAll.Visibility = count > 1 ? Visibility.Visible : Visibility.Collapsed;
        ShelfClear.Visibility = count > 0 ? Visibility.Visible : Visibility.Collapsed;
        IdleShelfCount.Text = CompactShelfCount.Text = $"{count}";
        IdleShelf.Visibility = CompactShelf.Visibility = count > 0 && !Trio ? Visibility.Visible : Visibility.Collapsed;
        _shelfInk = null;
        SizeShelf();
        ShowPageIcon();
        Refresh();
        ApplyShape(); // A dot may have come where there was none.
    }

    private double ShelfHeight(int rows) => 46 + 14 + 8 + Math.Max(32, 32 * _settings.TextSize) + rows * FileHeight;

    private void SizeShelf()
    {
        if (!_shapes.TryGetValue(ShelfView, out var shape)) return;
        int across = Math.Max(1, (int)((shape.Width - 36) / FileWidth));
        int rows = Math.Clamp((_shelf.Count + across - 1) / across, 1, 2);
        _shapes[ShelfView] = shape = Sized(shape.Width, ShelfHeight(rows), 34);
        ShelfView.Height = shape.Height;
        if (_view == ShelfView) AimAt(ShelfView);
    }

    private FrameworkElement FileTile(string file)
    {
        string name = System.IO.Path.GetFileName(file.TrimEnd('\\'));
        if (name == "") name = file;
        var picture = BoxLook.Picture(file, 44);
        var words = new TextBlock { Text = name, TextAlignment = TextAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new(3, 6, 3, 0) };
        words.SetResourceReference(TextBlock.FontSizeProperty, "TimeFont");
        var off = new Button { Style = (Style)FindResource("IconButton"), Width = 22, Height = 22, Content = new Icon("x", 9), Background = Frozen(Color.FromRgb(0x3A, 0x3A, 0x40)), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new(0, 0, 8, 0), Opacity = 0, ToolTip = "Take it off the shelf" };
        System.Windows.Automation.AutomationProperties.SetName(off, $"Take {name} off the shelf");
        off.Click += (_, _) => _shelf.Remove([file]);
        var tile = new Grid { Width = FileWidth, Height = FileHeight, Background = Brushes.Transparent, Tag = file, ToolTip = name, Cursor = Cursors.Hand };
        tile.Children.Add(new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { picture, words } });
        tile.Children.Add(off);
        tile.MouseEnter += (_, _) => off.Opacity = 1;
        tile.MouseLeave += (_, _) => off.Opacity = 0;
        tile.MouseLeftButtonDown += Shelf_Down;
        tile.MouseMove += Shelf_Move;
        return tile;
    }

    private void ShelfClear_Click(object sender, RoutedEventArgs e) => _shelf.Clear();
    private void Shelf_Wheel(object sender, MouseWheelEventArgs e) => Scroll(ShelfScroll, FileHeight, e);

    // ---- The dot in the Trio design -----------------------------------------

    /// <summary>The dot that makes room for something more urgent. Music keeps its place.</summary>
    private IslandDot SpareDot => _settings.RightDot != DotKind.Media || _settings.LeftDot == DotKind.Media ? DotRight : DotLeft;
    private bool ShelfHasDot => Trio && _shelf.Count > 0;
    private bool FocusHasDot => Trio && _focus.Running && !ShelfHasDot;
    /// <summary>Whether this dot shows the shelf or the focus timer for now.</summary>
    private bool Lent(IslandDot dot) => (ShelfHasDot || FocusHasDot) && dot == SpareDot;

    private DotFace LentFace(IslandDot dot)
    {
        if (ShelfHasDot)
        {
            dot.ToolTip = $"{_shelf.Count} {(_shelf.Count == 1 ? "file" : "files")} on the shelf";
            return new("tray", Ink: _shelfInk ??= new BoxLook(_settings).AccentBrush, Badge: $"{_shelf.Count}");
        }
        dot.ToolTip = $"{(_focus.Part == FocusPart.Break ? "Break" : "Work")}, {_focus.Clock.Text} left{(_focus.Clock.Paused ? ", paused" : "")}";
        return new(FocusIcon, Ring: Math.Round(_focus.Left * 180) / 180, Ink: _focus.Part == FocusPart.Break ? DotBreak : DotOrange);
    }

    private static Brush? _breakInk;
    private static Brush DotBreak => _breakInk ??= Frozen(BreakGreen);

    // ---- Dragging out -------------------------------------------------------

    private void Shelf_Down(object sender, MouseButtonEventArgs e) => (_pressed, _pressedAt) = (sender, e.GetPosition(this));

    private void Shelf_Move(object sender, MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed || _pressed != sender || _carrying) { if (e.LeftButton != MouseButtonState.Pressed) _pressed = null; return; }
        var way = e.GetPosition(this) - _pressedAt;
        if (Math.Abs(way.X) < SystemParameters.MinimumHorizontalDragDistance && Math.Abs(way.Y) < SystemParameters.MinimumVerticalDragDistance) return;
        _pressed = null;
        var files = ((FrameworkElement)sender).Tag is string one ? [one] : _shelf.Files.ToList();
        Carry(files);
    }

    private void Carry(List<string> files)
    {
        _shelf.Look();
        files.RemoveAll(f => !_shelf.Files.Contains(f));
        if (files.Count == 0) return;
        _carrying = true;
        bool taken;
        try { taken = FileDrag.Start(this, new WindowInteropHelper(this).Handle, files); }
        finally { _carrying = false; }
        if (taken) _shelf.Remove(files);
        if (_shelf.Count == 0 && _open) SetOpen(false);
        else if (!Pill.IsMouseOver) _collapse.Start();
    }
}

/// <summary>Hands files to whatever they are dropped on, with the pictures Windows itself shows while files are dragged.</summary>
internal static class FileDrag
{
    /// <summary>Copy or link, never move: the originals stay where they are.</summary>
    private const int Allowed = 1 | 4;

    /// <summary>Returns when the mouse is let go. True if something took them.</summary>
    public static bool Start(DependencyObject from, IntPtr window, List<string> files)
    {
        var items = new List<IntPtr>();
        try
        {
            foreach (string file in files) if (SHParseDisplayName(file, 0, out var item, 0, out _) == 0) items.Add(item);
            // Folders take files packed like this, also from different places. SHCreateDataObject with whole paths they refuse.
            if (items.Count == files.Count && SHCreateShellItemArrayFromIDLists(items.Count, [.. items], out var list) == 0)
            {
                Guid pack = new("B8C0BD9F-ED24-455C-83E6-D5390C4FE8C4"), kind = typeof(IDataObject).GUID;
                var data = (IDataObject)list.BindToHandler(0, ref pack, ref kind);
                int result = SHDoDragDrop(window, data, 0, Allowed, out int effect);
                Marshal.ReleaseComObject(data);
                return result == 0x40100 && effect != 0; // Dropped, not given up.
            }
        }
        catch (Exception e) when (e is COMException or InvalidCastException) { }
        finally { foreach (var item in items) Marshal.FreeCoTaskMem(item); }
        var plain = new DataObject(DataFormats.FileDrop, files.ToArray());
        return DragDrop.DoDragDrop(from, plain, DragDropEffects.Copy | DragDropEffects.Link) != DragDropEffects.None;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern int SHParseDisplayName(string name, IntPtr context, out IntPtr item, uint ask, out uint told);
    [DllImport("shell32.dll")] private static extern int SHCreateShellItemArrayFromIDLists(int count, IntPtr[] items, out IItemList list);
    [DllImport("shell32.dll")] private static extern int SHDoDragDrop(IntPtr window, IDataObject data, IntPtr source, int allowed, out int effect);

    [ComImport, Guid("B63EA76D-1F85-456F-A19C-48159EFA858B"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IItemList
    {
        [return: MarshalAs(UnmanagedType.IUnknown)] object BindToHandler(IntPtr context, ref Guid handler, ref Guid kind);
    }
}
