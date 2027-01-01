using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;

namespace Divi;

/// <summary>Messages with buttons, which wait until they can be seen: reminders, the focus timer and light mode's one question.</summary>
public partial class MainWindow
{
    /// <param name="Shown">Called when it is on the screen.</param>
    private sealed record Ask(Alert Alert, double Seconds, Action? Shown);

    /// <summary>How long a message with buttons stays if nobody answers.</summary>
    private const double AskSeconds = 60;

    private readonly List<Ask> _waiting = [];
    private Ask? _asked;
    private readonly HashSet<Reminder> _announced = [];
    private readonly DateTime _startedAt = DateTime.Now;
    private DateTime _lookedAt = DateTime.Now;

    /// <summary>Shown as soon as the island is free: not under an open page, and not lost behind a game.</summary>
    private void ShowAsk(UIElement icon, string title, string text, Color color, (string Name, Action Do)[] buttons, double seconds = AskSeconds, Action? shown = null, bool chime = false)
    {
        if (chime && _settings.TimerSound && !IsDemo) Countdown.PlayChime();
        if (IslandOff && !_screenInFront)
        {
            // There is only the taskbar. Windows shows it next to the clock, without buttons.
            TrayMessage?.Invoke(title, text);
            shown?.Invoke();
            return;
        }
        _waiting.Add(new(new(icon, title, text, color, null, false, buttons), seconds, shown));
        ShowNextAsk();
    }

    /// <summary>Four times a second.</summary>
    private void ShowNextAsk()
    {
        if (_waiting.Count == 0 || _alert is not null || _open || _scene || _gone || IslandOff || !IsVisible) return;
        _asked = _waiting[0];
        _waiting.RemoveAt(0);
        Put(_asked.Alert, _asked.Seconds);
        _asked.Shown?.Invoke();
    }

    /// <summary>Something else is shown on top of it. It comes back afterwards.</summary>
    private void PutAskBack()
    {
        if (_asked is not { } asked) return;
        _asked = null;
        _waiting.Insert(0, asked with { Shown = null });
    }

    private void Put(Alert alert, double seconds)
    {
        _alert = alert;
        SizeAlert();
        _alertOver.Stop();
        _alertOver.Interval = TimeSpan.FromSeconds(seconds);
        _alertOver.Start();
        Refresh();
        if (_view == AlertView) AimAt(AlertView); // From one message straight to another of a different width.
    }

    /// <summary>With buttons it is as wide as an open page.</summary>
    private void SizeAlert()
    {
        double extra = _settings.TextSize - 1;
        int buttons = _alert?.Buttons?.Length ?? 0;
        var shape = _shapes[AlertView] = Sized(buttons > 1 ? 396 + 80 * extra : buttons == 1 ? 366 + 80 * extra : 330 + 70 * extra, 66 + 30 * extra, 1);
        (AlertView.Width, AlertView.Height) = (shape.Width, shape.Height);
    }

    private void ShowAlertButtons(Alert alert)
    {
        if (ReferenceEquals(AlertButtons.Tag, alert)) return;
        AlertButtons.Tag = alert;
        AlertButtons.Children.Clear();
        var all = alert.Buttons ?? [];
        for (int i = 0; i < all.Length; i++)
        {
            var (name, act) = all[i];
            var button = new Button { Style = (Style)FindResource("TextButton"), Content = name, Padding = new(13, 0, 13, 0), Margin = new(i == 0 ? 10 : 7, 0, 0, 0) };
            // The last one is what most people want.
            if (i == all.Length - 1) (button.Background, button.Foreground) = (Brushes.White, Brushes.Black);
            button.Click += (_, _) =>
            {
                _alertOver.Stop();
                _alert = null;
                _asked = null;
                Refresh();
                act();
            };
            AlertButtons.Children.Add(button);
        }
    }

    // ---- Light mode ---------------------------------------------------------

    private void UpdateLight() => LightMode.Set(_settings.LightMode, _battery is { PluggedIn: false });

    private void LightChanged()
    {
        Backdrop.Moving = false; // UpdateLook starts it again if it may.
        PaceClocks();
        UpdateLook();
        foreach (var button in new[] { LyricsButton, LettersButton, FullButton }) if (button.Content is UIElement icon) icon.Effect = null;
        ShowLyrics();
        Refresh();
    }

    private void PaceClocks()
    {
        _clock.Interval = TimeSpan.FromMilliseconds(LightMode.Wait(250, 500));
        _statTimer.Interval = TimeSpan.FromMilliseconds(LightMode.Wait(1000, 2000));
        _linkTimer.Interval = TimeSpan.FromMilliseconds(LightMode.Wait(4000, 8000));
        _barTimer.Interval = TimeSpan.FromMilliseconds(LightMode.Wait(33, 66));
    }

    /// <summary>On a PC that light mode suits, once ever. It is never switched on without a yes.</summary>
    private void SuggestLight()
    {
        if (_settings.LightSuggested || IsDemo || !CanTell) return;
        if (_settings.LightMode != LightChoice.Off || !LightMode.Suits()) { _settings.LightSuggested = true; return; }
        AskLight();
    }

    internal void AskLight()
    {
        ShowAsk(new Icon("leaf", 28), "Try light mode?", IslandOff ? "Less work for this PC. It is in Divi's settings." : "Less work for this PC", Green,
            [("No thanks", () => { }), ("Turn on", () => _settings.LightMode = LightChoice.On)], 30, () => _settings.LightSuggested = true);
    }

    // ---- Reminders ----------------------------------------------------------

    private string WhenText(Reminder reminder) => $"{Reminders.DayName(reminder.When, DateTime.Now)}, {Clock(reminder.When)}";

    private void BuildReminders()
    {
        Reminders.Changed += ShowReminders;
        Reminders.Added += SayReminder;
        Closed += (_, _) => { Reminders.Changed -= ShowReminders; Reminders.Added -= SayReminder; };
        ShowReminders();
    }

    private void SayReminder(Reminder reminder)
    {
        string day = Reminders.DayName(reminder.When, DateTime.Now);
        if (day is "Today" or "Tomorrow") day = day.ToLowerInvariant();
        string text = $"{reminder.Text}, {day} {Clock(reminder.When)}";
        if (IslandOff) TrayMessage?.Invoke("Reminder set", text);
        else ShowAlert(new Icon("bell", 28), "Reminder set", text, Orange, 3.5);
    }

    /// <summary>Four times a second.</summary>
    private void CheckReminders(DateTime now)
    {
        // Asleep in between: this runs all the time otherwise.
        bool slept = now - _lookedAt > TimeSpan.FromSeconds(90);
        _lookedAt = now;
        if (Reminders.All.Count == 0 || !IsLoaded || now - _startedAt < TimeSpan.FromSeconds(IsDemo ? 0 : 5)) return;
        foreach (var due in Reminders.All.Where(r => !r.Told && r.When <= now && !_announced.Contains(r)).ToList())
        {
            _announced.Add(due);
            bool off = due.When < _startedAt.AddSeconds(-1), missed = off || slept && now - due.When > TimeSpan.FromMinutes(1);
            if (missed)
                ShowAsk(new Icon("clock-counter-clockwise", 28), $"Missed: {due.Text}", $"{WhenText(due)}, while the PC was {(off ? "off" : "asleep")}", Orange, [("Done", () => Reminders.Remove(due))], shown: () => Reminders.Told(due));
            else
                ShowAsk(new Icon("bell", 28), due.Text, Clock(due.When), Orange,
                [
                    ("10 more min", () => { Reminders.Remove(due); Reminders.Add(new(due.Text, DateTime.Now.AddMinutes(10)), say: false); }),
                    ("Done", () => Reminders.Remove(due)),
                ], shown: () => Reminders.Told(due), chime: true);
        }
    }

    private const int ReminderRows = 3;
    private double RowHeight => 32 * _settings.TextSize;

    /// <summary>The list on the calendar page, the next one first.</summary>
    private void ShowReminders()
    {
        ReminderList.Children.Clear();
        ReminderPanel.Visibility = _settings.Reminders ? Visibility.Visible : Visibility.Collapsed;
        foreach (var reminder in Reminders.All)
        {
            var line = new DockPanel { Height = RowHeight, Margin = new(6, 0, 0, 0) };
            var bell = new Icon("bell", 16) { Foreground = Frozen(Orange), Margin = new(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center };
            var gone = new Button { Style = (Style)FindResource("IconButton"), Width = 30, Height = 28, Content = new Icon("x", 11), ToolTip = "Remove" };
            System.Windows.Automation.AutomationProperties.SetName(gone, $"Remove {reminder.Text}");
            gone.Click += (_, _) => Reminders.Remove(reminder);
            var when = new TextBlock { Text = (reminder.Told ? "Missed, " : "") + WhenText(reminder), Foreground = (Brush)FindResource("Muted"), VerticalAlignment = VerticalAlignment.Center, Margin = new(10, 0, 2, 0) };
            when.SetResourceReference(TextBlock.FontSizeProperty, "TimeFont");
            var words = new TextBlock { Text = reminder.Text, ToolTip = reminder.Text, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
            words.SetResourceReference(TextBlock.FontSizeProperty, "BodyFont");
            DockPanel.SetDock(gone, Dock.Right);
            DockPanel.SetDock(when, Dock.Right);
            foreach (UIElement part in new UIElement[] { bell, gone, when, words }) line.Children.Add(part);
            ReminderList.Children.Add(line);
        }
        SizeCalendar();
    }

    private double CalendarHeight(int rows) => 46 + 108 + 2 + 22 * _settings.TextSize + 14 + (_settings.Reminders ? 12 + Math.Max(32, 20 * _settings.TextSize) + rows * RowHeight : 0);

    private void SizeCalendar()
    {
        if (!_shapes.TryGetValue(CalendarView, out var shape)) return; // Still starting.
        int rows = Math.Min(ReminderRows, Reminders.All.Count);
        ReminderScroll.Height = rows * RowHeight;
        _shapes[CalendarView] = shape = Sized(shape.Width, CalendarHeight(rows), 34);
        CalendarView.Height = shape.Height;
        if (_view == CalendarView) AimAt(CalendarView);
    }

    private void Reminders_Wheel(object sender, MouseWheelEventArgs e) => Scroll(ReminderScroll, RowHeight, e);

    /// <summary>One row for every step of the wheel. With nothing to scroll, the wheel turns the pages as everywhere.</summary>
    private static void Scroll(ScrollViewer list, double step, MouseWheelEventArgs e)
    {
        if (list.ScrollableHeight < 1) return;
        e.Handled = true;
        list.ScrollToVerticalOffset(list.VerticalOffset - Math.Sign(e.Delta) * step);
    }

    /// <summary>One was just added and nothing new is typed: the field no longer holds the island open.</summary>
    private bool _reminderDone;
    private bool TypingReminder => ReminderField.IsKeyboardFocused && !_reminderDone && HasKeyboard;

    private const string ReminderExample = "New reminder, like: water plants 7pm";

    private void ReminderAdd_Click(object sender, RoutedEventArgs e) => AddReminder();

    internal void AddReminder()
    {
        if (Reminders.Parse(ReminderField.Text, DateTime.Now, _settings.Clock24) is not { } reminder)
        {
            // The words stay: only the time is missing.
            ReminderField.Text = ReminderField.Text.Trim() is { Length: > 0 } typed ? typed + " " : "";
            ReminderField.CaretIndex = ReminderField.Text.Length;
            ReminderHint.Text = "Add a time, like 7pm or in 20 minutes";
            ReminderAdd.ToolTip = ReminderHint.Text;
            if (ReminderField.Text != "") ShowFieldHelp(true);
            return;
        }
        ReminderField.Text = "";
        ReminderHint.Text = ReminderExample;
        ReminderAdd.ToolTip = null;
        ShowFieldHelp(false);
        Reminders.Add(reminder, say: false); // It shows up right above.
        _reminderDone = true;
    }

    /// <summary>What is missing, in the place of the month's name while there are words in the field.</summary>
    private void ShowFieldHelp(bool show)
    {
        if (show) { DayNote.Text = "Add a time, like 7pm or in 20 minutes"; DayNote.Foreground = Frozen(Orange); }
        else { DayNote.Foreground = (Brush)FindResource("Muted"); ShowDay(); }
    }

    private void ReminderField_Changed(object sender, TextChangedEventArgs e)
    {
        if (ReminderField.Text != "") _reminderDone = false;
        ReminderHint.Visibility = ReminderField.Text == "" ? Visibility.Visible : Visibility.Collapsed;
        if (IsLoaded) ShowFieldHelp(false);
    }

    private void ReminderField_Key(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) AddReminder();
        else if (e.Key == Key.Escape)
        {
            if (ReminderField.Text != "") ReminderField.Text = ""; else LeaveField();
        }
        else return;
        e.Handled = true;
    }

    private void ReminderField_Wanted(object sender, MouseButtonEventArgs e)
    {
        _reminderDone = false;
        if (ReminderField.IsKeyboardFocused && HasKeyboard) return;
        BorrowKeyboard();
        ReminderField.Focus();
        Keyboard.Focus(ReminderField);
    }

    private void ReminderField_Left(object sender, KeyboardFocusChangedEventArgs e) => ReturnKeyboard();

    private void LeaveField()
    {
        if (!ReminderField.IsKeyboardFocusWithin) return;
        FocusManager.SetFocusedElement(FocusManager.GetFocusScope(ReminderField), null);
        Keyboard.ClearFocus();
    }

    // ---- The keyboard -------------------------------------------------------

    /// <summary>Divi never takes the keyboard, except while something is typed into the island. The app from before gets it back.</summary>
    private void BorrowKeyboard()
    {
        if (IsDemo) return;
        var own = new WindowInteropHelper(this).Handle;
        if (Native.GetForegroundWindow() is var front && front != own) _typedBefore = front;
        Native.SetForegroundWindow(own);
    }

    /// <summary>Not after switching to another app with words still in the field.</summary>
    private bool HasKeyboard => IsDemo || Native.GetForegroundWindow() == new WindowInteropHelper(this).Handle;

    private void ReturnKeyboard()
    {
        if (!IsDemo && Native.GetForegroundWindow() == new WindowInteropHelper(this).Handle) Native.SetForegroundWindow(_typedBefore);
    }

    private void StopTyping()
    {
        TimerWheel.StopTyping();
        LeaveField();
    }
}
