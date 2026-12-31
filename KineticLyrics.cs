using System.Diagnostics;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Media3D;

namespace Divi;

/// <summary>How the lyrics on the whole screen look.</summary>
public enum LyricsEffect { None, WhiteOnBlack, BlackOnWhite }

/// <summary>
/// The lyrics word by word: big words that pop up on a wall of thin lines, seen through a round lens. The camera
/// swings to every word like a weight on a spring, a little too far and back, and whips on to the next line.
/// The user picked this from drawings and a clip. Everything follows from the time in the song alone, so it is
/// right at once after a jump in the song.
/// Lyrics only say when a line starts. The words are spread over the line by their length.
/// </summary>
internal sealed class KineticLyrics : Grid
{
    // The wall is measured in units: half the width of the screen, seen from 1.5 away.
    private const double Cell = 0.25, Lens = 0.98, Eye = 1.5, Below = 0.47, NextLine = 5, Rise = 1.5, Ahead = 0.13;
    /// <summary>Turn, nod and roll of the camera, and tilt and slant of the word. Again after five words.</summary>
    private static readonly (double Turn, double Nod, double Roll, double Tilt, double Slant)[] Ways =
        [(-14, 7, -3, -3, 0.26), (17, -9, 4, -8, 0), (-17, -8, -5, 12, 0.10), (18, 9, 3, 9, 0.05), (-13, 10, 4, -6, 0.24)];

    private readonly Func<TimeSpan> _position;
    private readonly Func<bool> _playing;
    private readonly Ink _ink;
    private readonly Smear _long = new(), _short = new();
    private readonly Border _outer, _inner;
    /// <summary>The lines come from the graphics card. Null where it cannot do that: then they are drawn like the words, which is slower.</summary>
    private readonly Lines? _lines;
    private List<Word> _words = [];
    private double _time = -1, _drawn = double.NaN;
    private TimeSpan _last;
    private bool _running;

    public KineticLyrics(Func<TimeSpan> position, Func<bool> playing)
    {
        (_position, _playing) = (position, playing);
        _ink = new(this);
        // Smeared twice, long and then short, a few samples become a smooth trail.
        var picture = new Grid();
        if (RenderCapability.Tier >> 16 >= 2 && RenderCapability.IsPixelShaderVersionSupported(3, 0))
            picture.Children.Add(new System.Windows.Shapes.Rectangle { Fill = Brushes.Black, Effect = _lines = new() });
        picture.Children.Add(_ink);
        _outer = new Border { Child = _inner = new Border { Child = picture } };
        ClipToBounds = true;
        Children.Add(_outer);
        SizeChanged += (_, _) => _drawn = double.NaN;
    }

    /// <summary>Only drawn while it can be seen.</summary>
    public bool Running
    {
        get => _running;
        set
        {
            if (_running == value) return;
            _running = value;
            _last = default;
            (_time, _drawn) = (-1, double.NaN);
            if (value) CompositionTarget.Rendering += OnFrame; else CompositionTarget.Rendering -= OnFrame;
        }
    }

    public bool Dark
    {
        get;
        set
        {
            field = value;
            Background = value ? Brushes.Black : Brushes.White;
            _drawn = double.NaN;
        }
    } = true;

    public void Show(IReadOnlyList<LyricLine> lines)
    {
        _words = Spread(lines);
        _drawn = double.NaN;
    }

    // ---- Words ------------------------------------------------------------------

    private sealed class Word(string text, double at, int way, bool left, double x, double y)
    {
        public string Text => text;
        public double At => at;
        public int Way => way;
        public double Y => y;
        /// <summary>Its outline around its middle, in units. Every point is bent on its own, so long edges have points in between.</summary>
        public List<Point[]> Shape { get { Read(); return _shape!; } }
        public double X { get { Read(); return _x; } }
        public bool IsRead => _shape is not null;
        public bool LineStart { get; init; }

        private List<Point[]>? _shape;
        private double _x;

        private void Read()
        {
            if (_shape is not null) return;
            _shape = [];
            _x = x;
            if (text == "") return;
            const double em = 100;
            var flat = new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Face, em, Brushes.Black, 1).BuildGeometry(default).GetFlattenedPathGeometry(0.12, ToleranceType.Absolute);
            var box = flat.Bounds;
            if (box.IsEmpty || box.Width <= 0) return;
            // Long words are smaller, so that they fit on the screen.
            double size = Math.Min(text.Length < 7 ? 0.40 : 0.36, 1.35 * em / box.Width) / em, half = box.Width * size / 2;
            _x = x + (left ? -1 : 1) * Math.Min(0.17 + 0.10 * half, Math.Max(0, 1 - half));
            foreach (var figure in flat.Figures)
            {
                var points = new List<Point>();
                void To(Point p)
                {
                    var to = new Point((p.X - box.X - box.Width / 2) * size, (p.Y - box.Y - box.Height / 2) * size);
                    if (points.Count > 0)
                    {
                        var from = points[^1];
                        int parts = (int)((to - from).Length / 0.05);
                        for (int i = 1; i <= parts; i++) points.Add(from + (to - from) * i / (parts + 1));
                    }
                    points.Add(to);
                }
                To(figure.StartPoint);
                foreach (var part in figure.Segments)
                    if (part is PolyLineSegment many) foreach (var p in many.Points) To(p);
                    else if (part is LineSegment one) To(one.Point);
                To(figure.StartPoint);
                _shape.Add([.. points]);
            }
        }
    }

    /// <summary>Jost for Latin letters. Other scripts come from the fonts of Windows.</summary>
    private static readonly Typeface Face = new(new FontFamily(new Uri("pack://application:,,,/"), "./Assets/#Jost, Segoe UI, Nirmala UI, Yu Gothic UI, Malgun Gothic, Microsoft YaHei UI"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);

    private static List<Word> Spread(IReadOnlyList<LyricLine> lines)
    {
        var words = new List<Word>();
        int number = 0;
        bool empty = true; // Before the first word there is nothing to leave.
        for (int i = 0; i < lines.Count; i++)
        {
            double at = lines[i].At.TotalSeconds, until = i + 1 < lines.Count ? lines[i + 1].At.TotalSeconds : at + 5;
            var texts = Split(lines[i].Text);
            double x = number * NextLine, y = number * Rise;
            if (texts.Count == 0)
            {
                // Only music: on to an empty part of the wall.
                if (!empty) { words.Add(new("", at, number % Ways.Length, true, x, y) { LineStart = true }); number++; }
                empty = true;
                continue;
            }
            empty = false;
            // Sung over most of the time until the next line, but not slower than anybody sings.
            double span = Math.Min((until - at) * 0.85, texts.Sum(t => 0.30 + 0.12 * t.Length));
            // Never more words than the eye can follow: short neighbours come together.
            for (int most = Math.Max(1, (int)(span / 0.22)); texts.Count > most;)
            {
                int best = 0;
                for (int k = 1; k + 1 < texts.Count; k++) if (texts[k].Length + texts[k + 1].Length < texts[best].Length + texts[best + 1].Length) best = k;
                texts[best] += " " + texts[best + 1];
                texts.RemoveAt(best + 1);
            }
            double all = texts.Sum(t => 2.0 + t.Length), gone = 0;
            for (int k = 0; k < texts.Count; k++)
            {
                words.Add(new(texts[k], at + span * gone / all, (k + number) % Ways.Length, k % 2 == 0, x, y) { LineStart = k == 0 });
                gone += 2.0 + texts[k].Length;
                y += Below;
            }
            number++;
        }
        return words;
    }

    private static List<string> Split(string line)
    {
        var words = new List<string>();
        foreach (string part in line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
        {
            if (!part.Any(char.IsLetterOrDigit))
            {
                // A dash or a note on its own is not a word.
                if (words.Count > 0 && part.All(char.IsPunctuation) && part.Length < 3 && part is not ("-" or "–" or "—")) words[^1] += part;
                continue;
            }
            // Japanese and Chinese have no spaces.
            if (part.Length > 5 && part.Count(c => c >= 0x3040 && c <= 0x9FFF) > part.Length / 2)
                for (int i = 0; i < part.Length; i += 4) words.Add(part.Substring(i, Math.Min(4, part.Length - i)));
            else words.Add(part);
        }
        return words;
    }

    // ---- Camera -----------------------------------------------------------------

    /// <summary>A weight on a spring on its way from 0 to 1: starts softly, goes too far, comes back, settles.</summary>
    private static double Swing(double time, double speed, double brake)
    {
        if (time <= 0) return 0;
        double w = 2 * Math.PI * speed, d = w * Math.Sqrt(1 - brake * brake);
        return 1 - Math.Exp(-brake * w * time) * (Math.Cos(d * time) + brake * w / d * Math.Sin(d * time));
    }

    private readonly struct Camera
    {
        private readonly double _x, _y, _far, a, b, c, d, e, f, g, h, i;

        public Camera(double x, double y, double far, double turn, double nod, double roll)
        {
            (_x, _y, _far) = (x, y, far);
            const double deg = Math.PI / 180;
            var (sa, ca) = Math.SinCos(turn * deg);
            var (sb, cb) = Math.SinCos(nod * deg);
            var (sg, cg) = Math.SinCos(roll * deg);
            (a, b, c) = (ca * cg + sa * sb * sg, -ca * sg + sa * sb * cg, sa * cb);
            (d, e, f) = (cb * sg, cb * cg, -sb);
            (g, h, i) = (-sa * cg + ca * sb * sg, sa * sg + ca * sb * cg, ca * cb);
        }

        public Point At => new(_x, _y);
        public Point4D RowX => new(a, b, c, _x - Math.Floor(_x / Cell) * Cell);
        public Point4D RowY => new(d, e, f, _y - Math.Floor(_y / Cell) * Cell);
        public Point4D RowZ => new(g, h, i, _far);

        /// <summary>Where a point of the wall is seen, 1 being half the width of the screen, and how far it is.</summary>
        public Point See(double x, double y, out double far)
        {
            x -= _x; y -= _y;
            double u = a * x + d * y, v = b * x + e * y;
            far = c * x + f * y + _far;
            double out1 = Math.Sqrt(u * u + v * v);
            if (out1 < 1e-9) return default;
            // The lens: what is far out moves together, like on a globe.
            double seen = Math.Atan2(Lens * Eye * out1, far) / Lens / out1;
            return new(u * seen, v * seen);
        }
    }

    private Camera Look(double time)
    {
        Span<double> at = [0, 0, 1.6, 0, 0, 0];
        Span<double> next = stackalloc double[6], before = stackalloc double[6];
        if (_words.Count > 0)
        {
            // Springs that came to rest long ago are simply where they were going.
            int first = LastAt(time + Ahead - 4);
            if (first < 0) (at[0], at[1]) = (_words[0].X, _words[0].Y); else Near(first, at);
            at.CopyTo(before);
            for (int n = first + 1; n < _words.Count && _words[n].At - Ahead < time; n++)
            {
                Near(n, next);
                double gone = time - _words[n].At + Ahead;
                double go = _words[n].LineStart && n > 0 ? Swing(gone, 1.9, 0.78) : Swing(gone, 1.75, 0.52), turn = Swing(gone, 1.45, 0.42);
                for (int k = 0; k < 6; k++) at[k] += (next[k] - before[k]) * (k < 3 ? go : turn);
                next.CopyTo(before);
            }
        }
        // Never quite still.
        return new(at[0], at[1], at[2], at[3] + 1.6 * Math.Sin(time * 1.3), at[4] + 1.2 * Math.Cos(time * 1.1), at[5]);
    }

    private void Near(int n, Span<double> to)
    {
        var word = _words[n];
        double x = n > 0 && !word.LineStart ? word.X * 0.55 + _words[n - 1].X * 0.45 : word.X;
        var way = Ways[word.Way];
        (to[0], to[1], to[2], to[3], to[4], to[5]) = (x, word.Y - 0.10, 1.5, way.Turn, way.Nod, way.Roll);
    }

    /// <summary>The last word that has begun by then, or -1.</summary>
    private int LastAt(double time)
    {
        int low = 0, high = _words.Count;
        while (low < high) { int mid = (low + high) / 2; if (_words[mid].At <= time) low = mid + 1; else high = mid; }
        return low - 1;
    }

    // ---- Drawing ----------------------------------------------------------------

    private void OnFrame(object? sender, EventArgs e)
    {
        var now = ((System.Windows.Media.RenderingEventArgs)e).RenderingTime;
        if (now == _last || ActualWidth <= 0) return;
        double step = _last == default ? 0 : (now - _last).TotalSeconds, target = _position().TotalSeconds;
        _last = now;
        // The time of the player comes in small jumps. This one runs evenly and is only drawn towards it.
        if (_time < 0 || Math.Abs(target - _time) > 0.35 || step > 0.5) _time = target;
        else
        {
            if (_playing()) _time += step;
            _time += (target - _time) * Math.Min(1, step * 3);
        }
        // One word ahead at a time is read in, so that none has to be when it is its turn.
        for (int n = Math.Max(0, LastAt(_time) + 1); n < _words.Count && _words[n].At < _time + 6; n++) if (!_words[n].IsRead) { _ = _words[n].X; break; }
        if (Math.Abs(_time - _drawn) < 1e-4) return;
        _drawn = _time;
        Draw();
    }

    private double Half => Math.Min(ActualWidth, ActualHeight * 16 / 9) / 2;

    private void Draw()
    {
        // How far the picture moves while the "shutter" is open.
        var middle = Look(_time).At;
        var way = (Look(_time + 0.008).See(middle.X, middle.Y, out _) - Look(_time - 0.008).See(middle.X, middle.Y, out _)) * Half;
        if (way.Length > 240) way *= 240 / way.Length;
        bool fast = way.Length > 5;
        if (fast)
        {
            way *= VisualTreeHelper.GetDpi(this).DpiScaleX;
            _long.Along = (Point)(way / 13);
            _short.Along = (Point)(way / 169);
        }
        if (fast != _inner.Effect is not null) (_inner.Effect, _outer.Effect) = fast ? (_long, _short) : (null, null);
        _lines?.Set(Look(_time), new(ActualWidth / Half, ActualHeight / Half), 0.7 * VisualTreeHelper.GetDpi(this).DpiScaleX, (Dark ? 0x72 : 0x92) / 255.0);
        _ink.InvalidateVisual();
    }

    private static readonly Pen[][] Pens = [Fading(0x72), Fading(0x92)];
    private static Pen[] Fading(byte gray)
    {
        var pens = new Pen[6];
        for (int i = 0; i < pens.Length; i++)
        {
            var color = new SolidColorBrush(Color.FromArgb((byte)(255 * (pens.Length - i) / pens.Length), gray, gray, gray));
            pens[i] = new(color, 1.4);
            pens[i].Freeze();
        }
        return pens;
    }

    private void Paint(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight, half = Half;
        if (w <= 0 || h <= 0) return;
        var screen = new Rect(0, 0, w, h);
        dc.PushClip(new RectangleGeometry(screen));
        dc.DrawRectangle(Brushes.Transparent, null, screen); // The smear measures by it.
        var camera = Look(_time);

        if (_lines is null) PaintLines(dc, w, h, half, camera);

        var ink = Dark ? Brushes.White : Brushes.Black;
        for (int n = LastAt(_time); n >= 0; n--)
        {
            var word = _words[n];
            // Older ones are out of sight above, or on the line before.
            if (word.Y < camera.At.Y - 3.2) break;
            if (Math.Abs(word.X - camera.At.X) > 3.4) continue;
            var shape = new StreamGeometry { FillRule = FillRule.Nonzero };
            using (var pen = shape.Open())
                foreach (var points in Placed(word, camera, _time))
                {
                    pen.BeginFigure(points[0], true, true);
                    pen.PolyLineTo(points, false, false);
                }
            shape.Freeze();
            dc.DrawGeometry(ink, null, shape);
        }
        dc.Pop();
    }

    /// <summary>The lines, weaker the farther away. The same picture as in Lines.hlsl.</summary>
    private void PaintLines(DrawingContext dc, double w, double h, double half, Camera camera)
    {
        Point On(double x, double y, out double far) { var p = camera.See(x, y, out far); return new(w / 2 + p.X * half, h / 2 + p.Y * half); }
        var pens = Pens[Dark ? 0 : 1];
        var lines = new StreamGeometry[pens.Length];
        var draw = new StreamGeometryContext[pens.Length];
        for (int i = 0; i < pens.Length; i++) draw[i] = (lines[i] = new()).Open();
        const int reach = 14, fine = 3;
        int cx = (int)Math.Round(camera.At.X / Cell), cy = (int)Math.Round(camera.At.Y / Cell);
        for (int across = 0; across < 2; across++)
            for (int n = -reach; n <= reach; n++)
            {
                Point last = default;
                int lastPen = -1;
                for (int k = -reach * fine; k <= reach * fine; k++)
                {
                    double along = (double)k / fine;
                    var p = across == 0 ? On((cx + along) * Cell, (cy + n) * Cell, out double far) : On((cx + n) * Cell, (cy + along) * Cell, out far);
                    double out1 = Math.Sqrt(n * n + along * along) * Cell;
                    int pen = far < 0.1 ? -1 : (int)(Math.Max(0, Math.Max(out1 - 1.5, (far - 1.7) * 1.2)) / 0.32);
                    if (pen >= pens.Length || p.X < -80 || p.Y < -80 || p.X > w + 80 || p.Y > h + 80) pen = -1;
                    if (pen >= 0 && k > -reach * fine)
                    {
                        if (pen != lastPen) draw[pen].BeginFigure(last, false, false);
                        draw[pen].LineTo(p, true, true);
                    }
                    (last, lastPen) = (p, pen);
                }
            }
        for (int i = 0; i < pens.Length; i++)
        {
            draw[i].Close();
            lines[i].Freeze();
            dc.DrawGeometry(null, pens[i], lines[i]);
        }
    }

    /// <summary>The outline of a word on the screen: popped up, swung into its tilt, and bent by the lens, point by point.</summary>
    private IEnumerable<Point[]> Placed(Word word, Camera camera, double time)
    {
        double w = ActualWidth, h = ActualHeight, half = Half, gone = time - word.At, size = Math.Max(0.02, Swing(gone, 2.6, 0.42));
        var way = Ways[word.Way];
        var (sin, cos) = Math.SinCos((way.Tilt + (word.Way % 2 == 1 ? -16 : 16) * (1 - Swing(gone, 2.0, 0.34))) * Math.PI / 180);
        foreach (var points in word.Shape)
        {
            var on = new Point[points.Length];
            for (int i = 0; i < on.Length; i++)
            {
                double y = points[i].Y * size, x = points[i].X * size - y * way.Slant;
                var p = camera.See(word.X + x * cos - y * sin, word.Y + x * sin + y * cos, out _);
                on[i] = new(w / 2 + p.X * half, h / 2 + p.Y * half);
            }
            yield return on;
        }
    }

    private sealed class Ink(KineticLyrics of) : FrameworkElement
    {
        protected override void OnRender(DrawingContext dc)
        {
#if DEBUG
            long began = Stopwatch.GetTimestamp();
            of.Paint(dc);
            of.PaintTime += (Stopwatch.GetElapsedTime(began).TotalMilliseconds - of.PaintTime) * 0.02;
#else
            of.Paint(dc);
#endif
        }
    }

    /// <summary>The wall of lines, see Lines.hlsl.</summary>
    private sealed class Lines : ShaderEffect
    {
        private static readonly PixelShader Shader = new() { UriSource = new("pack://application:,,,/Assets/Lines.ps") };
        private static readonly DependencyProperty[] Parts = [.. Enumerable.Range(0, 4).Select(i => DependencyProperty.Register($"Part{i}", typeof(Point4D), typeof(Lines), new(default(Point4D), PixelShaderConstantCallback(i))))];

        public Lines()
        {
            PixelShader = Shader;
            foreach (var part in Parts) UpdateShaderValue(part);
        }

        public void Set(Camera camera, Size view, double thick, double gray)
        {
            SetValue(Parts[0], camera.RowX);
            SetValue(Parts[1], camera.RowY);
            SetValue(Parts[2], camera.RowZ);
            SetValue(Parts[3], new Point4D(view.Width, view.Height, thick, gray));
        }
    }

    /// <summary>Smears along a line, like a camera that moves while it takes the picture.</summary>
    private sealed class Smear : ShaderEffect
    {
        private static readonly PixelShader Shader = new() { UriSource = new("pack://application:,,,/Assets/Smear.ps") };
        private static readonly DependencyProperty InputProperty = RegisterPixelShaderSamplerProperty("Input", typeof(Smear), 0);
        private static readonly DependencyProperty AlongProperty = DependencyProperty.Register("Along", typeof(Point), typeof(Smear), new(default(Point), PixelShaderConstantCallback(0)));

        public Smear()
        {
            PixelShader = Shader;
            DdxUvDdyUvRegisterIndex = 1;
            UpdateShaderValue(InputProperty);
            UpdateShaderValue(AlongProperty);
        }

        /// <summary>From one sample to the next, in pixels.</summary>
        public Point Along { get => (Point)GetValue(AlongProperty); set => SetValue(AlongProperty, value); }
    }

#if DEBUG
    internal IReadOnlyList<(string Text, double At)> Plan => [.. _words.Select(w => (w.Text, w.At))];
    internal double PaintTime { get; private set; }
    internal double Clock => _time;
    internal Rect BoxOf(int n, double time)
    {
        var camera = Look(time);
        var box = Rect.Empty;
        foreach (var p in Placed(_words[n], camera, time).SelectMany(p => p)) box.Union(p);
        return box;
    }
#endif
}
