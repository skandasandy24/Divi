using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace Divi;

/// <summary>
/// Leaving for a game and coming back. The island pulls away from the roof like a
/// drop, pops free, says something and shoots off. Later it falls back in and melts into the roof again.
/// For other fullscreen apps it pops off, says something, and goes back to its place.
/// </summary>
public partial class MainWindow
{
    private const double Hang = 30, Ball = 42, Outside = -130, Breaks = 26, Joins = 20;

    /// <summary>How far the island hangs below its usual place.</summary>
    private readonly Spring _drop = new(0, 0.42, 0.34);
    /// <summary>What stays on the roof after the pop, 1 to 0.</summary>
    private readonly Spring _leftover = new(0, 0.30, 0.45);
    private bool _scene, _loose, _joined;
    private int _sceneNumber;

    private FullApp? _fullApp;
    private bool _gone;
    private int _changedFor;
    private long _goneAt, _backAt;
    private string _lastGone = "", _lastSaid = "";
    private long _saidAt;

    /// <summary>Four times a second: has an app taken over the screen, or given it back?</summary>
    private void WatchApps()
    {
        if (!IsLoaded || IsDemo || IslandOff) return;
        bool hide = _settings.HideInFullscreen && !_settings.IslandAlways;
        // Always present: above fullscreen apps too. Games that take the screen for themselves can still cover it.
        if (_settings.IslandAlways && _fullApp is not null && IsVisible) Native.PutOnTop(new WindowInteropHelper(this).Handle);
        var now = hide || _settings.Greetings ? AppWatch.Find(_fullApp, hide && _settings.HideWindowedGames) : null;
        bool game = now?.Kind == AppKind.Game;
        // A starting game often closes one window and opens another. It's still the same game.
        if (now?.Window == _fullApp?.Window || _gone && game)
        {
            _fullApp = now;
            _changedFor = 0;
            return;
        }
        // Wait a moment, so window switches and flashes don't count, and longer while a game starts.
        bool starting = _gone && Environment.TickCount64 - _goneAt < 20_000;
        if (++_changedFor < (starting ? 8 : now is null ? 3 : 2)) return;
        _changedFor = 0;

        if (_gone) _ = ComeBack();
        else if (now is null) _fullApp = null;
        else if (game && hide) _ = Leave(now);
        else
        {
            _fullApp = now;
            _ = Comment(now);
        }
    }

    internal async Task Leave(FullApp game)
    {
        int scene = ++_sceneNumber;
        long now = Environment.TickCount64;
        bool again = game.Name == _lastGone && now - _backAt < 60_000;
        (_gone, _fullApp, _goneAt, _lastGone) = (true, game, now, game.Name);

        // The island shouldn't follow the mouse or open from here on.
        _mouse.Stop();
        _collapse.Stop();
        _brightnessLevel.Leave();
        _volumeLevel.Leave();
        SetOpen(false);
        SetHover(false);

        if (!_settings.Greetings)
        {
            _slide.Target = -_shapes[_view!].Height - 20;
            Animate();
            await Task.Delay(220);
            if (scene != _sceneNumber) return;
        }
        else if (SystemParameters.ClientAreaAnimation && IsVisible)
        {
            Say("game-controller", "Enjoy your game, GGs!", game.Name);
            PullOff();
            if (!again)
            {
                if (!await Hold(scene, Reading)) return;
            }
            // Gather into a ball, dip, and go.
            Squeeze();
            _drop.Target = Hang + 16;
            await Task.Delay(230);
            if (scene != _sceneNumber) return;
            _drop.Target = Outside;
            _drop.Kick(-900);
            Animate();
            await Task.Delay(380);
            if (scene != _sceneNumber) return;
        }
        Visibility = Visibility.Hidden;
        (_scene, _loose) = (false, false);
        _drop.SnapTo(0);
        UpdateBars();
    }

    internal async Task ComeBack()
    {
        int scene = ++_sceneNumber;
        var game = _fullApp;
        long now = Environment.TickCount64;
        var away = TimeSpan.FromMilliseconds(now - _goneAt);
        (_gone, _fullApp, _backAt) = (false, null, now);
        _mouse.IsEnabled = !IsDemo;

        if (game is not null && _settings.Greetings && SystemParameters.ClientAreaAnimation)
        {
            bool words = away.TotalSeconds >= 20;
            if (!IsVisible)
            {
                _drop.SnapTo(Outside);
                _slide.SnapTo(0);
                _joined = false;
                _leftover.SnapTo(0);
            }
            _scene = _loose = true;
            if (words)
            {
                Say("game-controller", "Hey, you're back! GGs", away.TotalMinutes >= 1 ? $"{(int)away.TotalMinutes} min in {game.Name}" : "Good to see you");
            }
            Show(SceneView);
            Squeeze();
            if (!IsVisible)
            {
                _width.Snap();
                _height.Snap();
                _radius.Snap();
                ApplyShape();
            }
            Visibility = Visibility.Visible;
            _drop.Target = Hang;
            Animate();
            await Task.Delay(330);
            if (scene != _sceneNumber) return;
            if (words)
            {
                AimAt(SceneView);
                _width.Kick(500);
                if (!await Hold(scene, Reading)) return;
            }
            Land();
        }
        else if (!IsVisible)
        {
            _slide.SnapTo(-_shapes[_view!].Height - 20);
            ApplyShape();
            _slide.Target = 0;
            _leftTopAt = now + 900;
            Animate();
        }
        Visibility = Visibility.Visible;
        Refresh();
    }

    /// <summary>An app that isn't a game: a few words, and the island stays.</summary>
    internal async Task Comment(FullApp app)
    {
        long now = Environment.TickCount64;
        bool said = app.Name == _lastSaid && now - _saidAt < 300_000;
        if (app.Kind == AppKind.Presentation || said || _open || !_settings.Greetings || !IsVisible || !SystemParameters.ClientAreaAnimation) return;
        (_lastSaid, _saidAt) = (app.Name, now);

        int scene = ++_sceneNumber;
        var (icon, title) = app.Kind switch
        {
            AppKind.Game => ("game-controller", "Enjoy your game, GGs!"),
            AppKind.Show => ("film-slate", "Enjoy the show!"),
            AppKind.Video => ("play-circle", "Enjoy the video!"),
            AppKind.Code => ("code", "Happy coding!"),
            AppKind.Browser => ("globe", "Happy browsing!"),
            _ => ("hand-waving", "Have fun!"),
        };
        Say(icon, title, app.Name);
        PullOff();
        if (await Hold(scene, Reading)) Land();
    }

    /// <summary>Off the roof, from wherever the island is now.</summary>
    private void PullOff()
    {
        _drop.SnapTo(_drop.Value + _slide.Value);
        _slide.SnapTo(0);
        if (!_loose) _joined = true;
        _scene = _loose = true;
        Show(SceneView);
        _drop.Target = Hang;
        Animate();
    }

    /// <summary>Float up and melt into the roof.</summary>
    private void Land()
    {
        _leftTopAt = Environment.TickCount64 + 900;
        _scene = false;
        _drop.Target = 0;
        Refresh();
        Animate();
    }

    internal string StateNow => $"scene {_scene}, loose {_loose}, gone {_gone}, away {_away}, animating {_animating}, shown {IsVisible}, view {_view?.Name}, slide {_slide.Value:F0}>{_slide.Target:F0}, drop {_drop.Value:F0}>{_drop.Target:F0}, size {_width.Value:F0}x{_height.Value:F0}";
#if DEBUG
    internal bool InPlace => !_scene && !_loose && IsVisible && Math.Abs(_slide.Value) < 1 && Math.Abs(_drop.Value) < 1 && _height.Value > 20;
    internal void PretendAway(TimeSpan time) => _goneAt = Environment.TickCount64 - (long)time.TotalMilliseconds;
#endif

    /// <summary>Time for the words, after the island has come to rest.</summary>
    private const int Reading = 4800;

    /// <summary>Waits, staying above a game that is still opening its window. False if something else began.</summary>
    private async Task<bool> Hold(int scene, int milliseconds)
    {
        for (int waited = 0; waited < milliseconds; waited += 200)
        {
            if (scene != _sceneNumber) return false;
            Native.PutOnTop(new WindowInteropHelper(this).Handle);
            await Task.Delay(200);
        }
        return scene == _sceneNumber;
    }

    private void Say(string icon, string title, string text)
    {
        SceneIcon.Kind = icon;
        SceneTitle.Text = title;
        SceneText.Text = text;
    }

    private void Squeeze()
    {
        _width.Target = _height.Target = Ball;
        _radius.Target = Ball / 2;
        Animate();
    }

    /// <summary>The island while it hangs free, with the stretching neck that joins it to the roof.</summary>
    private void ApplyLooseShape()
    {
        double w = Math.Max(8, _width.Value), h = Math.Max(8, _height.Value);
        double top = IslandShape.TopGap(_settings.Design) + _slide.Value + _drop.Value, middle = Stage.Width / 2;
        Geometry shape = IslandShape.Build(IslandDesign.Floating, new Rect(middle - w / 2, top, w, h), Math.Min(h / 2, _radius.Value + 10));

        // A floating island was never attached, so it has no neck.
        bool attaches = !IslandShape.Floats(_settings.Design);
        if (attaches && _joined && top >= Breaks)
        {
            // Pop: the neck snaps back to the roof and the island wobbles.
            _joined = false;
            _leftover.SnapTo(1);
            _leftover.Target = 0;
            _height.Kick(-320);
            _width.Kick(520);
        }
        else if (attaches && !_joined && !_scene && top > 0 && top < Joins) _joined = true;

        if (attaches && _joined) shape = Geometry.Combine(shape, Neck(middle, w, h, Math.Max(0, top)), GeometryCombineMode.Union, null);
        Pill.Clip = Backdrop.Shape = shape;
        if (_leftover.Value > 0.02) shape = new GeometryGroup { FillRule = FillRule.Nonzero, Children = { shape, Leftover(middle, w, _leftover.Value) } };
        Body.Draw(shape, _fill, _outline);

        _viewsShift.Y = top - IslandShape.TopGap(_settings.Design) + (h - SceneView.Height) / 2;
        if (_view != SceneView) _viewsShift.Y = top - IslandShape.TopGap(_settings.Design);
        PlaceDots(w, h, top);
        // The words only show while there is room for them.
        SceneWords.Opacity = Math.Clamp((w / SceneView.Width - 0.72) / 0.22, 0, 1);

        // Back in place: take the real design again before the last tiny wobble, so the change isn't seen.
        if (!_scene && _drop.Target == 0 && Math.Abs(_drop.Value) < 0.6 && _leftover.Value < 0.05)
        {
            _drop.SnapTo(0);
            _loose = false;
        }
    }

    private static Geometry Neck(double middle, double w, double h, double top)
    {
        double pulled = Math.Clamp(top / Breaks, 0, 1), half = w / 2;
        double roof = half * (1 - 0.72 * pulled) + 8, waist = half * Math.Pow(1 - pulled, 1.6), base_ = half * (1 - 0.45 * pulled);
        double at = top / 2, end = top + h * 0.45;
        var neck = new StreamGeometry();
        using (var g = neck.Open())
        {
            g.BeginFigure(new(middle - roof, -3), true, true);
            g.LineTo(new(middle + roof, -3), true, false);
            g.BezierTo(new(middle + roof - 8, 0), new(middle + waist, at * 0.5), new(middle + waist, at), true, false);
            g.BezierTo(new(middle + waist, at + top * 0.3), new(middle + base_, top), new(middle + base_, end), true, false);
            g.LineTo(new(middle - base_, end), true, false);
            g.BezierTo(new(middle - base_, top), new(middle - waist, at + top * 0.3), new(middle - waist, at), true, false);
            g.BezierTo(new(middle - waist, at * 0.5), new(middle - roof + 8, 0), new(middle - roof, -3), true, false);
        }
        neck.Freeze();
        return neck;
    }

    private static Geometry Leftover(double middle, double w, double amount)
    {
        double half = w / 4 * (0.5 + amount / 2), deep = Breaks * 0.5 * amount;
        var drip = new StreamGeometry();
        using (var g = drip.Open())
        {
            g.BeginFigure(new(middle - half, -3), true, true);
            g.BezierTo(new(middle - half * 0.4, 0), new(middle - 3, deep * 0.6), new(middle, deep), true, true);
            g.BezierTo(new(middle + 3, deep * 0.6), new(middle + half * 0.4, 0), new(middle + half, -3), true, true);
        }
        drip.Freeze();
        return drip;
    }
}
