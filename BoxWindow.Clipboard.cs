using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Divi;

/// <summary>What was copied lately. A click copies it again.</summary>
internal sealed partial class BoxWindow
{
    private Copied? _copiedAgain;

    private List<FrameworkElement> ClipboardParts()
    {
        var pinned = new StackPanel();
        var lately = new StackPanel();
        var pins = new StackPanel { Children = { _look.Heading("Pinned"), Scroll(pinned, 60) } };
        var rest = new StackPanel { Children = { _look.Heading("Copied lately", "Clear", () => _boxes.Copies?.Forget()), Scroll(lately, 60) } };
        // Folded away while nothing is pinned, with everything around it.
        var fold = new Fold { Child = pins };
        var history = _boxes.Copies;
        if (history is not null)
        {
            history.Changed += Show;
            _leave.Add(() => history.Changed -= Show);
        }
        Show();
        return [fold, rest];

        void Show()
        {
            if (_ending) return;
            var all = history?.All ?? [];
            Fill(pinned, [.. all.Where(c => c.Pinned)], 190);
            Fill(lately, [.. all.Where(c => !c.Pinned)], 330);
            fold.Slide(pinned.Children.Count > 0, now: true);
        }

        void Fill(StackPanel list, List<Copied> items, double most)
        {
            list.Children.Clear();
            foreach (var item in items) list.Children.Add(CopiedRow(item));
            if (items.Count == 0 && list == lately) list.Children.Add(new Border { Height = 48, Child = Empty("Things you copy show up here") });
            var holder = (ScrollViewer)list.Parent;
            holder.Height = double.NaN;
            holder.MaxHeight = most;
        }
    }

    private TextBlock Empty(string text) { var words = _look.Text(text, 13, dim: true); words.HorizontalAlignment = HorizontalAlignment.Center; return words; }

    private FrameworkElement CopiedRow(Copied item)
    {
        bool facet = _look.TileShape == PlateShape.Cut;
        var face = new Plate { Width = 38, Height = 38, Radius = facet ? 7 : 11, Shape = _look.TileShape, Fill = _look.Tile, Margin = new(0, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center };
        if (item.Small is { } small)
        {
            var picture = new ImageBrush(small) { Stretch = Stretch.UniformToFill };
            RenderOptions.SetBitmapScalingMode(picture, BitmapScalingMode.HighQuality);
            face.Fill = picture;
        }
        else if (item.Kind == CopiedKind.Colour) face.Fill = new SolidColorBrush(item.Colour);
        else face.Child = new Grid { Children = { new Icon(item.Kind == CopiedKind.Link ? "globe" : "quotes", 17) { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } } };

        bool again = _copiedAgain == item;
        var note = _look.Text(again ? "Copied. Paste it with Ctrl+V" : item.Note(DateTime.Now), 11.5, dim: !again);
        if (again) note.Foreground = _look.AccentBrush;
        var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new(0, 0, 72, 0), Children = { _look.Text(item.Title, 13.5), note } };
        var line = new DockPanel { Height = 50, Children = { face, words } };
        var row = _look.Tap(line, () => CopyAgain(item), $"Copy {(item.Kind == CopiedKind.Picture ? "picture" : item.Title)}", new(8, 0, 8, 0), bare: true, radius: Math.Min(_look.TileRadius, 14), fill: HorizontalAlignment.Stretch);

        var pin = _look.Round(item.Pinned ? "push-pin-slash" : "push-pin", () => _boxes.Copies?.Pin(item, !item.Pinned), item.Pinned ? "Unpin" : "Pin", 30);
        var gone = _look.Round("x", () => _boxes.Copies?.Remove(item), "Remove", 30);
        pin.Margin = new(0, 0, 6, 0);
        var more = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center, Margin = new(0, 0, 8, 0), Opacity = 0, Children = { pin, gone } };
        var all = new Grid { Background = Brushes.Transparent, Children = { row, more } };
        all.MouseEnter += (_, _) => more.Opacity = 1;
        all.MouseLeave += (_, _) => more.Opacity = 0;
        return all;
    }

    private async void CopyAgain(Copied item)
    {
        if (_boxes.Copies is not { } history) return;
        if (!_demo && !await history.Copy(item)) return;
        _copiedAgain = item;
        history.Say();
    }
}
