using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Divi;

/// <summary>The timer page's second half: work and breaks in turn.</summary>
public partial class MainWindow
{
    private static readonly Color BreakGreen = Color.FromRgb(0x6F, 0xDC, 0x9A);

    private readonly FocusTimer _focus = new();
    private bool _focusTab;

    internal FocusPart FocusNow => _focus.Part;

    private Color FocusColor => _focus.Part is FocusPart.Break or FocusPart.BreakOver ? BreakGreen : Orange;
    private string FocusIcon => _focus.Part is FocusPart.Break or FocusPart.BreakOver ? "coffee" : "target";

    internal void ShowFocusTab(bool focus)
    {
        _focusTab = focus;
        StopTyping();
        UpdateFocus();
    }

    private void TimerTab_Click(object sender, RoutedEventArgs e) => ShowFocusTab(false);
    private void FocusTab_Click(object sender, RoutedEventArgs e) => ShowFocusTab(true);

    private void FocusStep_Click(object sender, RoutedEventArgs e)
    {
        if (sender == WorkLess) _settings.FocusWork -= 5;
        else if (sender == WorkMore) _settings.FocusWork += 5;
        else if (sender == BreakLess) _settings.FocusBreak -= 5;
        else _settings.FocusBreak += 5;
    }

    private void FocusStart_Click(object sender, RoutedEventArgs e) => StartWork();
    internal void StartWork() => StartFocus(FocusPart.Work, _settings.FocusWork);
    internal void StartBreak() => StartFocus(FocusPart.Break, _settings.FocusBreak);

    private void StartFocus(FocusPart part, int minutes)
    {
        ForgetFocusAsk();
        _focusTab = true;
        _focus.Start(part, TimeSpan.FromMinutes(minutes));
        UpdateFocus();
        Refresh();
    }

    internal void StopFocus()
    {
        ForgetFocusAsk();
        _focus.Stop();
        UpdateFocus();
        Refresh();
    }

    private void FocusStop_Click(object sender, RoutedEventArgs e) => StopFocus();

    private void FocusPause_Click(object sender, RoutedEventArgs e)
    {
        if (_focus.Part == FocusPart.WorkOver) StartBreak();
        else if (_focus.Part == FocusPart.BreakOver) StartWork();
        else { _focus.Clock.TogglePause(); UpdateFocus(); Refresh(); }
    }

    private Alert? _focusAsk;

    /// <summary>Answered on the page instead of in the message.</summary>
    private void ForgetFocusAsk()
    {
        if (_focusAsk is null) return;
        _waiting.RemoveAll(a => a.Alert.Title == _focusAsk.Title);
        if (_alert is { Buttons: not null } shown && shown.Title == _focusAsk.Title) { _alertOver.Stop(); _alert = null; _asked = null; }
        _focusAsk = null;
    }

    /// <summary>Four times a second.</summary>
    private void CheckFocus()
    {
        if (_focus.TakeFinished())
        {
            bool work = _focus.Part == FocusPart.WorkOver;
            int minutes = (int)Math.Round(_focus.Clock.Length.TotalMinutes);
            string title = work ? "Time for a break" : "Break is over";
            _focusAsk = new(new Icon(work ? "coffee" : "target", 28), title, "", FocusColor, null, false);
            if (work) ShowAsk(new Icon("coffee", 28), title, $"You worked {minutes} minutes", BreakGreen, [("Skip", StartWork), ("Start break", StartBreak)], chime: true);
            else ShowAsk(new Icon("target", 28), title, "Ready for more?", Orange, [("Stop", StopFocus), ("Start work", StartWork)], chime: true);
            UpdateFocus();
        }
        if (_focus.Running && _view == TimerView) ShowFocusTime();
    }

    private void ShowFocusTime()
    {
        FocusText.Text = _focus.Clock.Text;
        double wide = Math.Round(FocusTrack.ActualWidth * (1 - _focus.Left));
        if (FocusDone.Width != wide) FocusDone.Width = wide;
    }

    private void UpdateFocus()
    {
        void Tab(Button tab, bool on) => (tab.Background, tab.Foreground) = on ? (Brushes.White, Brushes.Black) : ((Brush)FindResource("Tile"), Brushes.White);
        Tab(TimerTab, !_focusTab);
        Tab(FocusTab, _focusTab);
        TimerPanel.Visibility = _focusTab ? Visibility.Collapsed : Visibility.Visible;
        FocusPanel.Visibility = _focusTab ? Visibility.Visible : Visibility.Collapsed;

        var part = _focus.Part;
        FocusSetup.Visibility = part == FocusPart.Off ? Visibility.Visible : Visibility.Collapsed;
        FocusRunning.Visibility = part == FocusPart.Off ? Visibility.Collapsed : Visibility.Visible;
        FocusTrack.Visibility = _focus.Running ? Visibility.Visible : Visibility.Collapsed;
        WorkText.Text = $"{_settings.FocusWork}";
        BreakText.Text = $"{_settings.FocusBreak}";
        (WorkLess.IsEnabled, WorkMore.IsEnabled) = (_settings.FocusWork > 5, _settings.FocusWork < 90);
        (BreakLess.IsEnabled, BreakMore.IsEnabled) = (_settings.FocusBreak > 5, _settings.FocusBreak < 30);
        FocusText.Foreground = FocusDone.Background = Frozen(FocusColor);
        FocusPause.Content = part switch { FocusPart.WorkOver => "Start break", FocusPart.BreakOver => "Start work", _ => _focus.Clock.Paused ? "Go on" : "Pause" };
        FocusNote.Text = part switch
        {
            FocusPart.WorkOver => $"You worked {_focus.Clock.Length.TotalMinutes:F0} minutes",
            FocusPart.BreakOver => "Break is over",
            _ when _focus.Clock.Paused => "Paused",
            FocusPart.Break => "Break, then work",
            _ => $"Work, then {_settings.FocusBreak} min break",
        };
        if (_focus.Running) ShowFocusTime();
        else FocusText.Text = part == FocusPart.WorkOver ? "Break?" : "Ready?";
    }
}
