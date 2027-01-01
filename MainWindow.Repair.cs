using System.IO;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace Divi;

/// <summary>
/// The island must never stay away for good. Four times a second this looks for states that should
/// have ended long ago, and puts the island back in its place.
/// </summary>
public partial class MainWindow
{
    /// <summary>No goodbye or greeting takes this long.</summary>
    private const int LongestScene = 9_000;

    private long _frameAt, _sceneSince, _missingSince, _repairedAt;

    private void Repair()
    {
        if (!IsLoaded || _gone || IslandOff) { _sceneSince = _missingSince = 0; return; }
        long now = Environment.TickCount64;
        if (now - _repairedAt < 5000) return;

        if (!_scene) _sceneSince = 0;
        else if (_sceneSince == 0) _sceneSince = now;

        // Called for, but not to be seen on the screen.
        bool wanted = !_scene && !_away && (_open || _alert is not null || !AutoHiding || now - _leftTopAt < 100);
        if (!wanted || OnScreen()) _missingSince = 0;
        else if (_missingSince == 0) _missingSince = now;

        string? wrong = !IsVisible ? "hidden"
            : _sceneSince != 0 && now - _sceneSince > LongestScene ? "scene never ended"
            : _animating && now - _frameAt > 1500 ? "no frames"
            : !_mouse.IsEnabled && !IsDemo ? "mouse not watched"
            : _missingSince != 0 && now - _missingSince > 1200 ? "not on screen"
            : null;
        if (wrong is null) return;

        Note(wrong);
        _repairedAt = now;
        _sceneSince = _missingSince = 0;
        _sceneNumber++; // Whatever was still waiting must not go on.
        _scene = _loose = _joined = false;
        _leftover.SnapTo(0);
        _drop.SnapTo(0);
        _mouse.IsEnabled = !IsDemo;
        CompositionTarget.Rendering -= OnFrame;
        _animating = false;
        // A window that Windows no longer draws comes back when it is shown anew.
        Visibility = Visibility.Hidden;
        Visibility = Visibility.Visible;
        Native.PutOnTop(new WindowInteropHelper(this).Handle);
        _leftTopAt = now + 900;
        Refresh();
        AimAt(_view!);
        ApplyShape();
    }

    /// <summary>Also true where another window that is always on top covers it: that is how it should be.</summary>
    private bool OnScreen()
    {
        var handle = new WindowInteropHelper(this).Handle;
        var dpi = VisualTreeHelper.GetDpi(this);
        double middle = Left + Width / 2, half = _width.Target * _settings.PillSize / 2;
        double y = (IslandShape.TopGap(_settings.Design) + _height.Target / 2) * _settings.PillSize;
        return new[] { -0.8, -0.4, 0, 0.4, 0.8 }.Any(part =>
        {
            var there = Native.WindowAt((int)((middle + half * part) * dpi.DpiScaleX), (int)((Top + y) * dpi.DpiScaleY));
            return there == handle || Native.IsOnTop(there);
        });
    }

    /// <summary>Only what the island was doing. No names, songs or apps.</summary>
    private void Note(string wrong)
    {
        if (IsDemo) return;
        try
        {
            string file = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Divi", "repairs.log");
            if (File.Exists(file) && new FileInfo(file).Length > 50_000) File.Delete(file);
            File.AppendAllText(file, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {wrong}, {Where()}: {StateNow}{Environment.NewLine}");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>Tells a window in front of the island from an island that Windows does not draw.</summary>
    private string Where()
    {
        var handle = new WindowInteropHelper(this).Handle;
        var dpi = VisualTreeHelper.GetDpi(this);
        var there = Native.WindowAt((int)((Left + Width / 2) * dpi.DpiScaleX), (int)((Top + 20 * _settings.PillSize) * dpi.DpiScaleY));
        return $"{(there == handle ? "seen" : Native.IsCoveredBy(handle, there) ? "covered" : "not drawn")}, on top {Native.IsOnTop(handle)}, at {Left:F0},{Top:F0}";
    }

#if DEBUG
    internal long RepairedAt => _repairedAt;

    /// <summary>For tests: breaks the island in one of the ways that Repair must notice.</summary>
    internal void Break(int way)
    {
        if (way == 0) { _scene = _loose = true; _drop.SnapTo(Outside); Show(SceneView); }
        if (way == 1) { CompositionTarget.Rendering -= OnFrame; _animating = true; _frameAt = Environment.TickCount64; _slide.SnapTo(-60); ApplyShape(); }
        if (way == 2) Visibility = Visibility.Hidden;
        if (way == 3) { Pill.Clip = Backdrop.Shape = Geometry.Empty; Body.Draw(Geometry.Empty, _fill, null); }
    }
#endif
}
