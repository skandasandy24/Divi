using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace Divi;

/// <summary>The Discord row under Alerts & apps, with its guide that opens one step at a time.</summary>
public partial class SettingsWindow
{
    private const string DiscordApps = "https://discord.com/developers/applications";
    private const int ShownFor = 10;
    private static readonly Brush Blurple = new SolidColorBrush(Color.FromRgb(0x7C, 0x87, 0xFF)), Ring = new SolidColorBrush(Color.FromRgb(0x8A, 0x8D, 0x95));

    private readonly DispatcherTimer _hideId = new() { Interval = TimeSpan.FromSeconds(1) }, _copied = new() { Interval = TimeSpan.FromSeconds(2) };
    private int _step = 1, _idSeconds;
    private bool _guideOpen;

    private void BuildDiscordGuide()
    {
        RedirectBox.Text = DiscordVoice.Redirect;
        DiscordIdBox.Password = _settings.DiscordAppId;
        EyeButton.IsEnabled = _settings.DiscordAppId != "";
        _step = _settings.DiscordAppId == "" ? 1 : 4;
        _hideId.Tick += (_, _) => { if (--_idSeconds > 0) SayId($"Hides in {_idSeconds} {(_idSeconds == 1 ? "second" : "seconds")}"); else HideId(); };
        _copied.Tick += (_, _) => { _copied.Stop(); CopyButton.Content = "Copy"; };
        Closed += (_, _) => { _hideId.Stop(); _copied.Stop(); };
        ShowDiscord();
    }

    private void ShowDiscord()
    {
        var state = _island.Discord.State;
        // Once it is connected, the guide has done its work.
        if (state == DiscordLink.On && _guideOpen && _step == 4 && ConnectButton.Tag is true) _guideOpen = false;
        if (state is DiscordLink.On or DiscordLink.Refused) ConnectButton.Tag = null;

        DiscordBox.Tag = state switch
        {
            DiscordLink.NeedsId => $"Setup: step {_step} of 4",
            DiscordLink.NoDiscord => "Waiting for Discord to open",
            DiscordLink.Connecting => "Connecting…",
            DiscordLink.Asking => "Discord is asking if this is OK. Say yes there.",
            DiscordLink.On => "Connected. Says who joins and leaves the call you are in.",
            DiscordLink.Refused => "Discord said no. Check the steps, then connect again.",
            _ => "Who joins and leaves the call you are in",
        };

        DiscordGuide.Visibility = _guideOpen ? Visibility.Visible : Visibility.Collapsed;
        DiscordBox.Resources["RowCorners"] = _guideOpen ? new CornerRadius(8, 8, 0, 0) : new CornerRadius(8);
        GuideArrow.Angle = _guideOpen ? 90 : -90;

        bool on = state == DiscordLink.On;
        var parts = new (DockPanel Step, Border Badge, TextBlock Number, TextBlock Title, StackPanel Body)[]
        {
            (Step1, Badge1, Number1, Title1, Body1), (Step2, Badge2, Number2, Title2, Body2),
            (Step3, Badge3, Number3, Title3, Body3), (Step4, Badge4, Number4, Title4, Body4),
        };
        for (int i = 0; i < parts.Length; i++)
        {
            var (step, badge, number, title, body) = parts[i];
            bool now = i + 1 == _step, done = i + 1 < _step || on;
            number.Text = done ? "✓" : $"{i + 1}";
            number.Foreground = done || now ? Brushes.Black : Brushes.White;
            badge.Background = done ? Brushes.White : now ? Blurple : Brushes.Transparent;
            badge.BorderBrush = done ? Brushes.White : now ? Blurple : Ring;
            title.FontWeight = now ? FontWeights.SemiBold : FontWeights.Normal;
            body.Visibility = now ? Visibility.Visible : Visibility.Collapsed;
            step.Opacity = now || done ? 1 : 0.5;
        }
        ConnectButton.Content = on ? "Connect again" : "Connect";
        ConnectNote.Text = state switch
        {
            DiscordLink.On => "Discord is connected. There is nothing more to do.",
            DiscordLink.Asking => "Look at Discord now. It asks if this is OK: choose Authorize.",
            DiscordLink.Refused => "Discord said no. Check the ID in step 2 and the return address in step 3, then try again.",
            DiscordLink.NoDiscord => "Open the Discord app first, then connect. It asks if this is OK: choose Authorize.",
            _ => "Keep the Discord app open. It asks if this is OK: choose Authorize.",
        };
    }

    private void GoToStep(int step)
    {
        HideId();
        _step = Math.Clamp(step, 1, 4);
        ShowDiscord();
    }

    private void Guide_Click(object sender, RoutedEventArgs e)
    {
        _guideOpen = !_guideOpen;
        GoToStep(_step);
    }

    private void Discord_Click(object sender, RoutedEventArgs e)
    {
        _settings.Discord = DiscordBox.IsChecked == true;
        if (_settings.Discord && _settings.DiscordAppId == "") _guideOpen = true;
        ShowDiscord();
    }

    private void StepBack_Click(object sender, RoutedEventArgs e) => GoToStep(_step - 1);

    private void StepNext_Click(object sender, RoutedEventArgs e)
    {
        if (_step != 2 || IsId(DiscordIdBox.Password)) GoToStep(_step + 1);
        else SayId("That is not an Application ID. It is a number with 17 to 20 digits.");
    }

    private void DiscordApps_Click(object sender, RoutedEventArgs e) => QuickControls.Open(DiscordApps);

    private void DiscordOAuth_Click(object sender, RoutedEventArgs e) => QuickControls.Open($"{DiscordApps}/{DiscordIdBox.Password.Trim()}/oauth2");

    private void DiscordConnect_Click(object sender, RoutedEventArgs e)
    {
        if (!IsId(DiscordIdBox.Password))
        {
            GoToStep(2);
            SayId("The Application ID is missing here.");
            return;
        }
        _settings.DiscordAppId = DiscordIdBox.Password;
        _settings.Discord = true;
        DiscordBox.IsChecked = true;
        ConnectButton.Tag = true;
        _island.Discord.Restart(ask: true);
    }

    private void DiscordCopy_Click(object sender, RoutedEventArgs e)
    {
        try { Clipboard.SetDataObject(DiscordVoice.Redirect, true); CopyButton.Content = "Copied"; }
        catch (ExternalException) { CopyButton.Content = "Try again"; } // Another app is using the clipboard.
        _copied.Stop();
        _copied.Start();
    }

    // ---- The ID, hidden until it is asked for -------------------------------

    private static bool IsId(string text) => text.Trim() is { Length: >= 17 and <= 20 } id && id.All(char.IsAsciiDigit);

    private void SayId(string? words)
    {
        DiscordIdNote.Text = words ?? "";
        DiscordIdNote.Visibility = words is null ? Visibility.Collapsed : Visibility.Visible;
    }

    private void DiscordId_Changed(object sender, RoutedEventArgs e)
    {
        EyeButton.IsEnabled = DiscordIdBox.Password != "";
        HideId();
    }

    private void DiscordPaste_Click(object sender, RoutedEventArgs e)
    {
        string text;
        try { text = Clipboard.ContainsText() ? Clipboard.GetText().Trim() : ""; }
        catch (ExternalException) { SayId("The clipboard is busy. Try again."); return; }
        if (!IsId(text)) { SayId("What you copied is not an Application ID. It is a number with 17 to 20 digits."); return; }
        DiscordIdBox.Password = text;
        HideId();
    }

    private void Eye_Click(object sender, RoutedEventArgs e)
    {
        if (DiscordIdShown.Visibility == Visibility.Visible) { HideId(); return; }
        ShowIdAlert.Visibility = Visibility.Visible;
        ShowIdCancel.Focus();
    }

    private void ShowIdYes_Click(object sender, RoutedEventArgs e)
    {
        CloseIdAlert();
        DiscordIdShown.Text = DiscordIdBox.Password;
        DiscordIdShown.Visibility = Visibility.Visible;
        DiscordIdBox.Visibility = Visibility.Hidden;
        EyeIcon.Kind = "eye-slash";
        EyeButton.ToolTip = "Hide the ID";
        _idSeconds = ShownFor;
        SayId($"Hides in {ShownFor} seconds");
        _hideId.Start();
    }

    private void ShowIdCancel_Click(object sender, RoutedEventArgs e) => CloseIdAlert();

    private void ShowIdAlert_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape) return;
        CloseIdAlert();
        e.Handled = true;
    }

    private void CloseIdAlert()
    {
        ShowIdAlert.Visibility = Visibility.Collapsed;
        EyeButton.Focus();
    }

    private void HideId()
    {
        _hideId.Stop();
        if (DiscordIdShown is null) return; // Still loading.
        DiscordIdShown.Text = "";
        DiscordIdShown.Visibility = Visibility.Collapsed;
        DiscordIdBox.Visibility = Visibility.Visible;
        EyeIcon.Kind = "eye";
        EyeButton.ToolTip = "Show the ID";
        SayId(null);
    }
}
