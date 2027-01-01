using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Divi;

/// <summary>The Trio design: a dot on each side of the island. They slip into it while it is open or says something.</summary>
public partial class MainWindow
{
    private const double DotGap = 8;

    /// <summary>0 inside the island, 1 out beside it.</summary>
    private readonly Spring _dots = new(0, 0.32, 0.22);
    private readonly SystemInfo _dotSystem = new();
    private (double Cpu, double Used, double Total) _load;
    private long _loadAt, _dotUsageAt;
    private UsageNumbers? _lastUsage;
    private IslandDot? _hoverDot;
    private (BitmapSource Picture, Brush Brush)? _dotArt;

    private bool Trio => _settings.Design == IslandDesign.Trio;
    private bool HasDot(DotKind kind) => Trio && (_settings.LeftDot == kind && !Lent(DotLeft) || _settings.RightDot == kind && !Lent(DotRight));

    /// <summary>What the dots add to each side of the island, the way they are heading.</summary>
    private double DotRoom => Trio && _dots.Target > 0 && ((_settings.LeftDot, _settings.RightDot) != (DotKind.None, DotKind.None) || ShelfHasDot || FocusHasDot) ? DotGap + DotLeft.Width : 0;

    private void BuildDots()
    {
        foreach (var dot in new[] { DotLeft, DotRight })
        {
            dot.ContextMenu = Pill.ContextMenu;
            dot.MouseLeftButtonUp += (_, _) => OpenDot(dot);
            dot.MouseEnter += (_, _) =>
            {
                _collapse.Stop();
                if (!_settings.OpenOnHover || _open || _scene || IsDemo) return;
                _hoverDot = dot;
                StartHoverWait();
            };
            dot.MouseLeave += (_, _) =>
            {
                if (_hoverDot != dot) return;
                _hoverDot = null;
                _hoverOpen.Stop();
            };
        }
    }

    internal void OpenDot(IslandDot dot)
    {
        _hoverDot = null;
        if (_open || _scene) return;
        if (Lent(dot))
        {
            if (ShelfHasDot) { OpenShelf(); return; }
            _focusTab = true;
            UpdateFocus();
            GoTo(Page.Timer);
            SetOpen(true);
            return;
        }
        if (dot.Kind == DotKind.Timer) { _focusTab = false; UpdateFocus(); }
        GoTo(dot.Kind switch
        {
            DotKind.Calendar => Page.Calendar,
            DotKind.Timer => Page.Timer,
            DotKind.Battery => Page.Controls,
            DotKind.Processor or DotKind.Memory => Page.System,
            DotKind.Claude or DotKind.Codex => Page.Usage,
            _ => Page.Now,
        });
        SetOpen(true);
    }

    private void SetDots()
    {
        double size = _shapes[IdleView].Height;
        foreach (var (dot, kind) in new[] { (DotLeft, _settings.LeftDot), (DotRight, _settings.RightDot) })
        {
            dot.Kind = Trio ? kind : DotKind.None;
            dot.SetSize(size);
        }
        if (!Trio) _dots.SnapTo(0);
        UpdateDots();
    }

    private void AimDots(FrameworkElement view) => _dots.Target = Trio && !_scene && (view == IdleView || view == CompactView) ? 1 : 0;

    /// <summary>Follows the island's sides and height, frame by frame.</summary>
    private void PlaceDots(double width, double height, double top)
    {
        double size = DotLeft.Width, amount = _dots.Value;
        // Inside, the dots sit just within the island's ends; outside, they stand clear of them.
        double away = width / 2 - size / 2 + (DotGap + size) * amount, y = top + Math.Min(height, _shapes[CompactView].Height) / 2;
        DotLeft.Place(Stage.Width / 2 - away, y, amount);
        DotRight.Place(Stage.Width / 2 + away, y, amount);
    }

    /// <summary>Four times a second. A dot is only drawn again when what it shows has changed.</summary>
    private void UpdateDots()
    {
        if (!Trio || _gone || IslandOff) return;
        long now = Environment.TickCount64;
        if ((HasDot(DotKind.Processor) || HasDot(DotKind.Memory)) && !IsDemo && (_loadAt == 0 || now - _loadAt > LightMode.Wait(2000, 5000)))
        {
            _loadAt = now;
            _load = _dotSystem.ReadLoad();
        }
        if ((HasDot(DotKind.Claude) || HasDot(DotKind.Codex)) && !IsDemo && IsLoaded && (_dotUsageAt == 0 || now - _dotUsageAt > 300_000))
        {
            _dotUsageAt = now;
            UpdateUsage();
        }
        foreach (var dot in new[] { DotLeft, DotRight })
        {
            dot.Lent = Lent(dot);
            dot.Show(dot.Lent ? LentFace(dot) : FaceOf(dot));
        }
    }

    private DotFace FaceOf(IslandDot dot)
    {
        switch (dot.Kind)
        {
            case DotKind.Media:
                if (!_settings.Music || Media.Track is not { } track) { dot.ToolTip = "Nothing is playing"; return new("music-notes"); }
                dot.ToolTip = track.Artist == "" ? track.Title : $"{track.Title}, {track.Artist}";
                // The ring moves in steps too small to see, so it isn't drawn four times a second.
                double part = Media.Duration > TimeSpan.Zero ? Math.Round(Media.Position / Media.Duration * 180) / 180 : -1;
                if (track.Art is not { } art) return new("music-notes", Ring: part, Ink: _accent);
                if (_dotArt?.Picture != art) _dotArt = (art, CoverArt.Brush(art));
                return new("", Ring: part, Ink: _accent, Art: _dotArt?.Brush, Dim: !Media.IsPlaying);

            case DotKind.Calendar:
                dot.ToolTip = DateTime.Now.ToString("dddd, d MMMM", CultureInfo.InvariantCulture);
                return new("", DateTime.Now.Day.ToString(CultureInfo.InvariantCulture));

            case DotKind.Battery:
                if (_battery is not { } b) { dot.ToolTip = "No battery on this PC"; return new("plugs-connected"); }
                dot.ToolTip = $"Battery {b.Percent}%{(b.PluggedIn ? ", plugged in" : "")}";
                return new("", $"{b.Percent}", b.Percent / 100.0, b.PluggedIn ? DotGreen : b.Percent <= 20 ? DotRed : Brushes.White);

            case DotKind.Timer:
                if (!_timer.Active) { dot.ToolTip = "Timer"; return new("timer"); }
                dot.ToolTip = $"{_timer.Text} left{(_timer.Paused ? ", paused" : "")}";
                double hours = _timer.Remaining.TotalHours;
                return new("", hours >= 1 ? $"{Math.Ceiling(_timer.Remaining.TotalMinutes):F0}m" : _timer.Text, Math.Round(_timer.Remaining / _timer.Length * 180) / 180, DotOrange);

            case DotKind.Processor:
                dot.ToolTip = $"Processor {_load.Cpu:P0}";
                return new("", $"{_load.Cpu * 100:F0}", Math.Round(_load.Cpu, 2), _load.Cpu >= 0.9 ? DotOrange : Brushes.White);

            case DotKind.Memory:
                double full = _load.Total > 0 ? _load.Used / _load.Total : 0;
                dot.ToolTip = $"RAM: {_load.Used:F1} of {_load.Total:F0} GB in use";
                return new("", $"{full * 100:F0}", Math.Round(full, 2), full >= 0.9 ? DotOrange : Brushes.White);

            case DotKind.Claude or DotKind.Codex:
                bool claude = dot.Kind == DotKind.Claude;
                string name = claude ? "Claude" : "Codex";
                var limit = claude ? _lastUsage?.Claude.FirstOrDefault(c => c.Minutes < 1440) : _lastUsage?.Codex.ElementAtOrDefault(0);
                if (limit is null || limit.Resets < DateTime.Now) { dot.ToolTip = $"{name}: no limit known right now"; return new(claude ? "claude" : "codex-white"); }
                dot.ToolTip = $"{name}: {Math.Floor(limit.Used):F0}% of the {limit.Period} limit used";
                return new("", $"{Math.Floor(limit.Used):F0}", Math.Round(limit.Used / 100, 2), limit.Used >= 90 ? DotOrange : claude ? DotClaude : Brushes.White);
        }
        return new("");
    }

    // Made when first used: the colours are in another file of this class, which may be set up later than this one.
    private static Brush? _green, _red, _orange, _claude;
    private static Brush DotGreen => _green ??= Frozen(Green);
    private static Brush DotRed => _red ??= Frozen(Red);
    private static Brush DotOrange => _orange ??= Frozen(Orange);
    private static Brush DotClaude => _claude ??= Frozen(Color.FromRgb(0xD9, 0x77, 0x57));

#if DEBUG
    internal void PretendLoad(double cpu, double used, double total) => _load = (cpu, used, total);
    internal void PretendTimer(TimeSpan length) => _timer.Start(length);
    internal void StopTimer() => _timer.Cancel();
    internal (double Brightness, double Volume) PretendLevels()
    {
        ShowLevel(_brightnessLevel);
        ShowLevel(_volumeLevel);
        return (_brightnessLevel.Left + _brightnessLevel.Width, _volumeLevel.Left);
    }
    internal double DotsNow => _dots.Value;
#endif
}
