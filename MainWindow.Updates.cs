using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;

namespace Divi;

/// <summary>Looks for new versions after the start and then once a day and says so, once per version.</summary>
public partial class MainWindow
{
    private readonly DispatcherTimer _updates = new() { Interval = TimeSpan.FromSeconds(8) };
    /// <summary>For the icon next to the clock, when there is no island to show it.</summary>
    internal event Action<string, string>? TrayMessage;

    private void WatchUpdates()
    {
        _updates.Tick += async (_, _) =>
        {
            _updates.Interval = TimeSpan.FromMinutes(1);
            TellInstalled();
            SuggestLight();
            if (!_settings.UpdateAlerts) return;
            // After a failed look, for example offline, it waits an hour.
            if (DateTime.UtcNow - Updater.Memory.LastCheck is var since && (since > TimeSpan.FromDays(1) || since < TimeSpan.Zero || Updater.Releases.Count == 0)
                && Environment.TickCount64 >= _nextLook)
            {
                _nextLook = Environment.TickCount64 + 3_600_000;
                await Updater.Check();
            }
            if (Updater.News is { } news && Updater.Installing is null && news.Key != Updater.Memory.Told) TellNews(news);
        };
        _updates.Start();
        Closed += (_, _) => _updates.Stop();
        _ = Updater.CleanUp();
    }

    private long _nextLook;

    /// <summary>Not during games, fullscreen apps or another message. It is tried again a minute later.</summary>
    private bool CanTell => IslandOff ? !_screenInFront : !_gone && !_scene && !_open && _alert is null && _fullApp is null;

    internal void TellNews(DiviRelease news)
    {
        if (!CanTell) return;
        Updater.Memory.Told = news.Key;
        Updater.Save();
        string title = news.Version > Updater.Running ? $"Divi {news.Version} is available" : $"Divi {news.Version} was improved";
        Tell(title, "Click to see what's new");
    }

    private void TellInstalled()
    {
        var memory = Updater.Memory;
        if (memory.Installed == "" && memory.Failed == "" || !CanTell) return;
        if (memory.Failed != "") Tell($"Divi {memory.Failed} didn't start", $"{Updater.Running} is back. Nothing is lost.");
        else if (memory.Installed == Updater.Running.ToString()) Tell($"Divi {Updater.Running} is installed", "Click to see what's new");
        memory.Installed = memory.Failed = "";
        Updater.Save();
    }

    private void Tell(string title, string text)
    {
        if (IslandOff) TrayMessage?.Invoke(title, text);
        else ShowAlert(new Icon("arrows-clockwise", 30), title, text, Colors.White, 8, OpenUpdates);
    }

    internal void OpenUpdates()
    {
        OpenSettings();
        _settingsWindow?.ShowUpdates();
    }

    /// <summary>Downloads a version and closes this one when it is ready. The new one opens by itself.</summary>
    internal async Task InstallVersion(DiviRelease release)
    {
        if (!await Updater.Install(release)) return;
        Close();
        Application.Current.Shutdown();
    }
}
