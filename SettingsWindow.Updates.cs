using System.Windows;
using System.Windows.Input;

namespace Divi;

/// <summary>The Updates page: look for a version, install it, install this one again, or go back.</summary>
public partial class SettingsWindow
{
    internal void ShowUpdates() => GoTo("General", "Updates");

    private void StartUpdates()
    {
        Updater.Changed += ShowUpdateState;
        Closed += (_, _) => Updater.Changed -= ShowUpdateState;
        ShowUpdateState();
    }

    /// <summary>Opening the page looks by itself when the last look is a while ago. Otherwise only the button does.</summary>
    private void UpdatesOpened()
    {
        if (_ready && !_island.IsDemo && _settings.UpdateAlerts && Updater.Releases.Count == 0) _ = Updater.Check();
    }

    private void ShowUpdateState()
    {
        var newer = Updater.Newer;
        bool busy = Updater.Checking || Updater.Installing is not null, changed = Updater.SameChanged;
        UpdateNote.Text = Updater.Installing is { } now ? Updater.Downloading == 0 ? "Looking what is new…" : Updater.Progress < 1 ? $"Downloading {now.Version}, {Updater.Progress:P0} of {Size(Updater.Downloading)}" : $"Installing {now.Version}. Divi closes and opens again."
            : Updater.Checking ? "Looking for updates…"
            : Updater.Problem != "" ? Updater.Problem
            : Updater.NothingNew ? $"You already have the latest {Updater.Running}. There was nothing to download."
            : newer is not null ? $"Divi {newer.Version} is available, from {newer.Published.ToLocalTime():d MMM yyyy}."
            : changed ? $"{Updater.Running} was improved after you installed it. Reinstall to get the changes."
            : Updater.Releases.Count > 0 ? $"You have the newest version. Last checked {Updater.Memory.LastCheck.ToLocalTime():d MMM, HH:mm}."
            : "Look for a new version on Divi's GitHub page.";

        UpdateBar.Visibility = CancelUpdate.Visibility = Seen(Updater.Installing is not null);
        UpdateBar.Value = Updater.Progress;
        CancelUpdate.IsEnabled = Updater.Progress < 1;
        CheckButton.Visibility = Seen(Updater.Installing is null);
        CheckButton.IsEnabled = !busy;
        UpdateButton.Visibility = Seen(newer is not null && Updater.Installing is null);
        UpdateButton.Content = $"Update to {newer?.Version}";
        ReinstallButton.Visibility = Seen(Updater.Same is not null && Updater.Installing is null);
        ReinstallButton.Content = $"Reinstall {Updater.Running}";
        UpdateButton.IsEnabled = ReinstallButton.IsEnabled = !busy;

        NewerCard.Visibility = Seen(newer is { Notes: not "" });
        NewerTitle.Text = $"New in {newer?.Version}";
        NewerNotes.Text = newer?.Notes;

        var older = Updater.Older.ToArray();
        OlderCard.Visibility = Seen(older.Length > 0);
        if (!older.SequenceEqual(OlderList.Items.Cast<DiviRelease>()))
        {
            OlderList.ItemsSource = older;
            OlderList.SelectedIndex = 0;
        }
        OlderList.IsEnabled = OlderButton.IsEnabled = !busy;

        static string Size(long bytes) => bytes < 10_000_000 ? $"{Math.Max(0.1, bytes / 1e6):0.0} MB" : $"{bytes / 1_000_000} MB";
        static Visibility Seen(bool yes) => yes ? Visibility.Visible : Visibility.Collapsed;
    }

    private async void Check_Click(object sender, RoutedEventArgs e) => await Updater.Check();
    private void CancelUpdate_Click(object sender, RoutedEventArgs e) => Updater.Cancel();
    private void ReleasePage_Click(object sender, RoutedEventArgs e) => QuickControls.Open(Updater.Page);

    private async void Update_Click(object sender, RoutedEventArgs e)
    {
        if (Updater.Newer is { } release) await _island.InstallVersion(release);
    }

    private async void Reinstall_Click(object sender, RoutedEventArgs e)
    {
        if (Updater.Same is { } release) await _island.InstallVersion(release);
    }

    private void Older_Click(object sender, RoutedEventArgs e)
    {
        if (OlderList.SelectedItem is not DiviRelease release) return;
        OlderTitle.Text = $"Go back to {release.Version}?";
        OlderText.Text = "Divi closes and opens again as the older version. Your settings stay, but newer features go away."
            + (release.Version < Updater.First ? $" {release.Version} has no update button yet: to come forward again, download the newest ZIP from Divi's GitHub page." : "");
        OlderAlert.Visibility = Visibility.Visible;
        OlderCancel.Focus();
    }

    private void OlderCancel_Click(object sender, RoutedEventArgs e) => OlderAlert.Visibility = Visibility.Collapsed;

    private void OlderAlert_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape) return;
        OlderAlert.Visibility = Visibility.Collapsed;
        e.Handled = true;
    }

    private async void OlderYes_Click(object sender, RoutedEventArgs e)
    {
        OlderAlert.Visibility = Visibility.Collapsed;
        if (OlderList.SelectedItem is DiviRelease release) await _island.InstallVersion(release);
    }
}
