using System.Windows;
using System.Windows.Threading;

namespace Divi;

/// <summary>Divi's own taskbar comes and goes with its switch.</summary>
public partial class MainWindow
{
    private TaskbarWindow? _taskbar;

    private void UpdateTaskbar()
    {
        if (_settings.Taskbar == _taskbar is not null) return;
        if (!_settings.Taskbar)
        {
            CloseTaskbar();
            return;
        }
        _taskbar = new TaskbarWindow(_settings, Media, Audio, OpenSettings) { OpenMusic = OpenMusic, Brightness = Brightness };
        _taskbar.Show();
    }

    /// <summary>
    /// Only the taskbar: the island is switched off, which needs the taskbar to be on. Also while the
    /// full-screen lyrics are in front.
    /// </summary>
    internal bool IslandOff => (!_settings.Island && _settings.Taskbar || _screenInFront) && !IsDemo && !_lent;

    /// <summary>Auto-hide, unless the island is always present.</summary>
    private bool AutoHiding => _settings.AutoHide && !_settings.IslandAlways;

    /// <summary>The island is out only for the music page, opened from the taskbar while it is switched off.</summary>
    private bool _lent;

    /// <summary>Opened from somewhere else: it closes again if the mouse never comes.</summary>
    private DispatcherTimer? _shownFor;

    /// <summary>The music page, opened from the music on the taskbar. A second click closes it.</summary>
    internal void OpenMusic()
    {
        if (_gone || _scene) return;
        if (_open && _page == MainWindow.Page.Now) { SetOpen(false); return; }
        if (IslandOff) { _lent = true; UpdateIsland(); }
        GoTo(MainWindow.Page.Now);
        SetOpen(true);
        _shownFor?.Stop();
        _shownFor = new DispatcherTimer { Interval = TimeSpan.FromSeconds(6) };
        _shownFor.Tick += (_, _) =>
        {
            _shownFor?.Stop();
            _shownFor = null;
            if (!Pill.IsMouseOver && !_keepOpen) SetOpen(false);
        };
        _shownFor.Start();
    }

    /// <summary>Lent out while switched off: away again once the music page is closed.</summary>
    private async void GiveBack()
    {
        if (!_lent) return;
        _lent = false;
        await Task.Delay(450); // Room for the closing movement.
        if (!_lent && !_open) UpdateIsland();
    }

    private void UpdateIsland()
    {
        if (!IsLoaded) return;
        if (IslandOff)
        {
            if (!IsVisible) return;
            // Whatever the island was doing stops, and nothing brings it back until it is switched on.
            _sceneNumber++;
            _scene = _loose = _joined = _gone = false;
            _fullApp = null;
            PutAskBack();
            _alert = null;
            _alertOver.Stop();
            SetOpen(false);
            SetHover(false);
            _brightnessLevel.Leave();
            _volumeLevel.Leave();
            _leftover.SnapTo(0);
            _drop.SnapTo(0);
            Visibility = Visibility.Hidden;
        }
        else if (!IsVisible && !_gone)
        {
            _mouse.IsEnabled = true;
            Visibility = Visibility.Visible;
            Native.PutOnTop(new System.Windows.Interop.WindowInteropHelper(this).Handle);
            _leftTopAt = Environment.TickCount64 + 900;
            Refresh();
            AimAt(_view!);
            ApplyShape();
        }
    }

    private void CloseTaskbar()
    {
        _taskbar?.Close();
        _taskbar = null;
    }
}
