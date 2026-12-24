using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Divi;

/// <summary>The cards for the window animations. Each plays the real thing, small, with an example window.</summary>
public partial class SettingsWindow
{
    private static readonly (string Name, string Note, double Still)[] AnimationInfo =
    [
        ("Off", "Windows' own animation.", 0),
        ("Glide", "Shrinks smoothly into the icon. The quickest one.", 0.5),
        ("Genie", "Pulled into the icon, bottom first.", 0.5),
        ("Pill", "Becomes a small island, then drops in.", 0.5),
        ("Spring", "Pops out with a small bounce.", 0.45),
        ("Dust", "Breaks into tiny pieces that stream into the icon.", 0.5),
        ("TV off", "Squashes into a bright line, then a glowing dot jumps in.", 0.36),
        ("Black hole", "Twists and swirls into the icon.", 0.42),
        ("Droplet", "Melts into a drop, falls and makes a ripple.", 0.64),
        ("Fold", "Folds twice like paper, then drops in.", 0.47),
        ("Paper plane", "Folds into a plane and glides in on a curve.", 0.55),
        ("Throw", "Hops up and drops in, and the icon squashes.", 0.6),
    ];

    private const double CardWidth = 122, CardHeight = 62;
    private readonly List<AnimationCard> _animations = [];
    private AnimationCard? _playing;
    private TimeSpan _lastPlayed;
    private Painter? _painter;
    private Painter.Picture? _example, _exampleLabel;
    private readonly Mesh _mesh = new();
    private int _exampleTone;
    private float _exampleName;
    private bool _noPainter;

    private sealed class AnimationCard(WindowAnimation style)
    {
        public readonly WindowAnimation Style = style;
        public readonly Image Picture = new() { Width = CardWidth, Height = CardHeight, IsHitTestVisible = false };
        public WriteableBitmap? Bitmap;
        public Motion Motion = new(style, 0, 1);
        public double Rest;
    }

    private void AddAnimations(WindowAnimation chosen)
    {
        foreach (var style in Enum.GetValues<WindowAnimation>())
        {
            var card = new AnimationCard(style);
            _animations.Add(card);
            var bar = new System.Windows.Shapes.Path { Data = new RectangleGeometry(new(31, 51, 60, 11), 4, 4), Fill = Brushes.Black };
            var dots = new GeometryGroup { Children = { new EllipseGeometry(new(48, 56.5), 2.4, 2.4), new EllipseGeometry(new(74, 56.5), 2.4, 2.4) } };
            var screen = new Grid
            {
                Width = CardWidth, Height = CardHeight, ClipToBounds = true,
                Background = new LinearGradientBrush(Color.FromRgb(0x6F, 0xA8, 0xCF), Color.FromRgb(0x3F, 0x66, 0x8F), 90),
                Clip = new RectangleGeometry(new Rect(0, 0, CardWidth, CardHeight), 7, 7),
                Children = { bar, new System.Windows.Shapes.Path { Data = dots, Fill = Brushes.White }, new System.Windows.Shapes.Path { Data = new RectangleGeometry(new(57, 52.5, 8, 8), 2, 2), Fill = Gold }, card.Picture },
            };
            var face = new StackPanel
            {
                Margin = new Thickness(8, 10, 8, 9), Background = Brushes.Transparent,
                Children = { screen, new TextBlock { Text = AnimationInfo[(int)style].Name, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 8, 0, 0) } },
            };
            var item = new ListBoxItem { Content = face };
            System.Windows.Automation.AutomationProperties.SetName(item, AnimationInfo[(int)style].Name);
            item.MouseEnter += (_, _) => Play(card);
            Animations.Items.Add(item);
        }
        Animations.SelectedIndex = (int)chosen;
        AnimationNote.Text = AnimationInfo[(int)chosen].Note;
        // Drawn when they are first looked at.
        Animations.IsVisibleChanged += (_, _) => { if (Animations.IsVisible) Dispatcher.BeginInvoke(DrawStills, System.Windows.Threading.DispatcherPriority.Background); };
    }

    private static readonly SolidColorBrush Gold = new(Color.FromRgb(0xFF, 0xD3, 0x5C));

    private void Animation_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!_ready || Animations.SelectedIndex < 0) return;
        _settings.WindowAnimation = (WindowAnimation)Animations.SelectedIndex;
        AnimationNote.Text = AnimationInfo[Animations.SelectedIndex].Note;
        if (_playing != _animations[Animations.SelectedIndex]) Play(_animations[Animations.SelectedIndex]);
    }

    private void DrawStills()
    {
        if (_noPainter || _animations[0].Bitmap is not null) return;
        foreach (var card in _animations) Draw(card, AnimationInfo[(int)card.Style].Still);
    }

    private void Play(AnimationCard card)
    {
        if (_noPainter || card.Style == WindowAnimation.Off || !SystemParameters.ClientAreaAnimation) return;
        if (_playing == card) return;
        if (_playing is { } other) Draw(other, AnimationInfo[(int)other.Style].Still);
        else CompositionTarget.Rendering += PlayFrame;
        _playing = card;
        _lastPlayed = TimeSpan.Zero;
        (card.Motion, card.Rest) = (new(card.Style, 0, 1), 0.25);
    }

    /// <summary>Into the icon, a short rest, out again, and then the still picture. While the mouse stays, once more.</summary>
    private void PlayFrame(object? sender, EventArgs e)
    {
        var now = ((RenderingEventArgs)e).RenderingTime;
        if (now == _lastPlayed || _playing is not { } card) return;
        double seconds = _lastPlayed == TimeSpan.Zero ? 0 : Math.Min((now - _lastPlayed).TotalSeconds, 0.04);
        _lastPlayed = now;
        if (card.Rest > 0) { card.Rest -= seconds; if (card.Rest > 0) { Draw(card, card.Motion.At); return; } }
        card.Motion.Step(seconds);
        Draw(card, card.Motion.At);
        if (!card.Motion.Resting) return;
        if (card.Motion.Goal == 1) { card.Motion.Goal = 0; card.Rest = 0.4; return; }
        if (((ListBoxItem)Animations.Items[(int)card.Style]).IsMouseOver && IsVisible) { card.Motion.Goal = 1; card.Rest = 0.7; return; }
        Draw(card, AnimationInfo[(int)card.Style].Still);
        CompositionTarget.Rendering -= PlayFrame;
        _playing = null;
    }

    private void Draw(AnimationCard card, double at)
    {
        try
        {
            // Twice as fine as the screen: the pictures are small.
            float z = (float)VisualTreeHelper.GetDpi(this).DpiScaleX * 2;
            int width = (int)(CardWidth * z), height = (int)(CardHeight * z);
            _painter ??= new();
            if (_example is null)
            {
                var (pixels, w, h) = ExampleWindow();
                long r = 0, g = 0, b = 0;
                for (int i = 0; i < pixels.Length; i += 4) { b += pixels[i]; g += pixels[i + 1]; r += pixels[i + 2]; }
                int count = pixels.Length / 4;
                _exampleTone = (int)(r / count) << 16 | (int)(g / count) << 8 | (int)(b / count);
                _example = _painter.Load(pixels, w, h);
                var icon = new DrawingImage(new GeometryDrawing(Gold, null, new RectangleGeometry(new(0, 0, 40, 40), 9, 9)));
                var (label, name) = WindowAnimator.Label(icon, "Notes");
                _exampleLabel = _painter.Load(label, WindowArt.LabelWide, WindowArt.LabelHigh);
                _exampleName = name;
            }
            _painter.UseMemory(width, height);
            if (card.Bitmap is null || card.Bitmap.PixelWidth != width) card.Picture.Source = card.Bitmap = new(width, height, 96, 96, PixelFormats.Pbgra32, null);
            var scene = new Scene(new(26 * z, 5 * z, 70 * z, 41 * z), new(57 * z, 52.5f * z, 8 * z, 8 * z), 0.128f * z, _exampleTone, _exampleName, false);
            _mesh.Clear();
            WindowArt.Draw(_mesh, card.Style, (float)at, scene);
            _painter.Begin();
            _painter.Draw(_mesh, _example, _exampleLabel!);
            var picture = new byte[width * height * 4];
            _painter.Read(picture);
            card.Bitmap.WritePixels(new(0, 0, width, height), picture, width * 4, 0);
        }
        catch (Exception e) when (e is COMException or DllNotFoundException or EntryPointNotFoundException)
        {
            _noPainter = true; // The cards then only have their names.
            CrashLog.Note($"No pictures of the window animations: 0x{e.HResult:X8}");
        }
    }

    private void StopAnimations()
    {
        CompositionTarget.Rendering -= PlayFrame;
        _playing = null;
        _noPainter = true;
        _example?.Dispose();
        _exampleLabel?.Dispose();
        _painter?.Dispose();
    }

    /// <summary>A made-up notes window.</summary>
    internal static (byte[] Pixels, int Width, int Height) ExampleWindow(int width = 560, int height = 328)
    {
        var drawing = new DrawingVisual();
        using (var pen = drawing.RenderOpen())
        {
            pen.PushClip(new RectangleGeometry(new(0, 0, width, height), 20, 20));
            pen.DrawRectangle(new SolidColorBrush(Color.FromRgb(0xFF, 0xFD, 0xF4)), null, new(0, 0, width, height));
            pen.DrawRectangle(new SolidColorBrush(Color.FromRgb(0xF6, 0xE0, 0x9C)), null, new(0, 0, width, 44));
            pen.DrawRectangle(new SolidColorBrush(Color.FromRgb(0xFA, 0xEE, 0xC8)), null, new(0, 44, 160, height));
            var ink = new SolidColorBrush(Color.FromRgb(0x5A, 0x4C, 0x2A));
            foreach (int x in (int[])[width - 110, width - 72, width - 34]) pen.DrawEllipse(ink, null, new(x, 22), 7, 7);
            pen.DrawRoundedRectangle(new SolidColorBrush(Color.FromRgb(0xEF, 0xCF, 0x7C)), null, new(16, 62, 128, 44), 8, 8);
            for (int i = 1; i < 4; i++) pen.DrawRoundedRectangle(new SolidColorBrush(Color.FromRgb(0xE6, 0xD6, 0xA6)), null, new(28, 74 + i * 58, 96, 14), 7, 7);
            pen.DrawRoundedRectangle(ink, null, new(190, 70, 200, 26), 8, 8);
            for (int i = 0; i < 5 && 130 + i * 38 < height; i++)
            {
                pen.DrawRoundedRectangle(new SolidColorBrush(i < 2 ? Color.FromRgb(0xE3, 0xA4, 0x35) : Color.FromRgb(0xE9, 0xE1, 0xCB)), null, new(190, 126 + i * 38, 20, 20), 5, 5);
                pen.DrawRoundedRectangle(new SolidColorBrush(Color.FromRgb(0xB9, 0xB0, 0x98)), null, new(226, 129 + i * 38, 150 + i * 47 % 130, 13), 6, 6);
            }
        }
        var picture = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        picture.Render(drawing);
        var pixels = new byte[width * height * 4];
        picture.CopyPixels(pixels, width * 4, 0);
        return (pixels, width, height);
    }
}
