using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Divi;

/// <param name="Told">It was shown, but nobody answered it.</param>
internal sealed record Reminder(string Text, DateTime When, bool Told = false);

/// <summary>Reminders, kept in %APPDATA%\Divi\reminders.json so that they are still there after a restart.</summary>
internal static partial class Reminders
{
    private static string? _file = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Divi", "reminders.json");
    private static List<Reminder>? _all;

    /// <summary>The next one first.</summary>
    public static IReadOnlyList<Reminder> All => Read();
    public static event Action? Changed;
    /// <summary>Somebody just wrote this one.</summary>
    public static event Action<Reminder>? Added;

    private static List<Reminder> Read()
    {
        if (_all is not null) return _all;
        _all = [];
        try
        {
            if (_file is not null && File.Exists(_file)) _all = (JsonSerializer.Deserialize<List<Reminder>>(File.ReadAllText(_file)) ?? []).Where(r => r is { Text: not null }).ToList();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { }
        // Shown long ago and never answered.
        _all.RemoveAll(r => r.Told && r.When < DateTime.Now.AddDays(-2));
        _all.Sort((a, b) => a.When.CompareTo(b.When));
        return _all;
    }

    private static void Keep()
    {
        Read().Sort((a, b) => a.When.CompareTo(b.When));
        try
        {
            if (_file is not null)
            {
                // Written beside it first: a PC that goes off in the middle doesn't lose them.
                Directory.CreateDirectory(Path.GetDirectoryName(_file)!);
                File.WriteAllText(_file + ".new", JsonSerializer.Serialize(_all));
                File.Move(_file + ".new", _file, overwrite: true);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* Still there until Divi closes. */ }
        Changed?.Invoke();
    }

    public static void Add(Reminder reminder, bool say = true)
    {
        if (!Read().Contains(reminder)) { _all!.Add(reminder); Keep(); }
        if (say) Added?.Invoke(reminder);
    }

    public static void Remove(Reminder reminder)
    {
        if (Read().RemoveAll(r => r.Text == reminder.Text && r.When == reminder.When) > 0) Keep();
    }

    /// <summary>It was shown. It stays in the list until it is answered.</summary>
    public static void Told(Reminder reminder)
    {
        int at = Read().IndexOf(reminder);
        if (at < 0) return;
        _all![at] = reminder with { Told = true };
        Keep();
    }

    /// <summary>For tests and pictures. Null keeps them in memory only.</summary>
    internal static void UseFile(string? file) { _file = file; _all = null; }

    // ---- Understanding a sentence -------------------------------------------

    private const string Days = "monday|tuesday|wednesday|thursday|friday|saturday|sunday|mon|tue|tues|wed|thu|thur|thurs|fri|sat|sun";
    private const string Day = $@"(?:(?:on|this|next)\s+)?(?<day>today|tonight|tomorrow|tmrw|{Days})";

    [GeneratedRegex(@"^\s*(?:please\s+)?remind\s+me\s+(?:to\s+|about\s+|of\s+)?|^\s*reminder\s*:?\s+", RegexOptions.IgnoreCase)]
    private static partial Regex Opening();
    [GeneratedRegex(@"\bin\s+(?:(?<half>half\s+an?\s+hour)|(?<one>an?)\s+(?<unit>hour|minute)|(?<n>\d+(?:\.\d+)?)\s*(?<unit>minutes?|mins?|m|hours?|hrs?|h|days?)(?:\s*(?:and\s+)?(?<n2>\d+)\s*(?:minutes?|mins?|m))?)(?![\w])", RegexOptions.IgnoreCase)]
    private static partial Regex After();
    [GeneratedRegex(@"(?:\b" + Day + @",?\s+)?(?:\b(?:at|by)\s+|(?<!\S))(?:(?<h>\d{1,2})(?:[:.](?<m>\d{2}))?\s*(?<half>am|pm|a\.m\.|p\.m\.)|(?<h>\d{1,2}):(?<m>\d{2})|(?<noon>noon|midnight))(?![\w:])(?:\s+" + Day + @"\b)?", RegexOptions.IgnoreCase)]
    private static partial Regex Clock();
    /// <summary>"at 5" alone: only where the rest already says that it is a reminder.</summary>
    [GeneratedRegex(@"(?:\b" + Day + @",?\s+)?\b(?:at|by)\s+(?<h>\d{1,2})(?![\w:.%])(?:\s+" + Day + @"\b)?", RegexOptions.IgnoreCase)]
    private static partial Regex Bare();
    [GeneratedRegex(@"\s{2,}")]
    private static partial Regex Spaces();

    /// <summary>"call mom 6pm", "meeting tomorrow 10am", "tea in 20 minutes". Null without a time or without words for it.</summary>
    /// <param name="clock24">How the user reads "6:30": as that time of the day, or as the next 6:30 that comes.</param>
    public static Reminder? Parse(string typed, DateTime now, bool clock24 = false)
    {
        if (typed.Length > 200) return null;
        string text = Opening().Replace(typed, "", 1).Trim();
        DateTime when;
        Match found;
        if ((found = After().Match(text)).Success)
        {
            double minutes = 0;
            if (found.Groups["half"].Success) minutes = 30;
            else
            {
                double number = found.Groups["one"].Success ? 1 : double.Parse(found.Groups["n"].Value, CultureInfo.InvariantCulture);
                minutes = number * char.ToLowerInvariant(found.Groups["unit"].Value[0]) switch { 'h' => 60, 'd' => 1440, _ => 1 };
                if (found.Groups["n2"].Success) minutes += int.Parse(found.Groups["n2"].Value, CultureInfo.InvariantCulture);
            }
            if (minutes is <= 0 or > 1440 * 366) return null;
            when = now.AddMinutes(minutes);
            when = when.AddTicks(-(when.Ticks % TimeSpan.TicksPerSecond));
        }
        else if ((found = Clock().Match(text)).Success || (found = Bare().Match(text)).Success && (text.Length != typed.Trim().Length || found.Groups["day"].Success))
        {
            int hour, minute = found.Groups["m"].Success ? int.Parse(found.Groups["m"].Value, CultureInfo.InvariantCulture) : 0;
            bool either = false;
            if (found.Groups["noon"].Success) hour = found.Groups["noon"].Value.Equals("noon", StringComparison.OrdinalIgnoreCase) ? 12 : 0;
            else
            {
                hour = int.Parse(found.Groups["h"].Value, CultureInfo.InvariantCulture);
                if (found.Groups["half"].Success)
                {
                    if (hour is < 1 or > 12) return null;
                    hour = hour % 12 + (char.ToLowerInvariant(found.Groups["half"].Value[0]) == 'p' ? 12 : 0);
                }
                else either = !clock24 && hour is >= 1 and <= 12; // Without am or pm it can be both.
            }
            if (hour > 23 || minute > 59) return null;
            string day = found.Groups["day"].Value.ToLowerInvariant();
            var date = now.Date;
            if (day is "tomorrow" or "tmrw") date = date.AddDays(1);
            else if (day is not ("" or "today" or "tonight"))
            {
                int wanted = Array.FindIndex(["sun", "mon", "tue", "wed", "thu", "fri", "sat"], d => day.StartsWith(d));
                date = date.AddDays((wanted - (int)date.DayOfWeek + 7) % 7);
            }
            when = date.AddHours(hour).AddMinutes(minute);
            if (either)
            {
                int morning = hour % 12;
                var early = date.AddHours(morning).AddMinutes(minute);
                when = day == "tonight" || early <= now ? early.AddHours(12) : early;
            }
            // Already over today: the next time that comes. "Today 9am" at noon can't be meant, but it is better than nothing.
            if (when <= now) when = when.AddDays(day is "" or "today" or "tonight" ? 1 : 7);
        }
        else return null;

        text = Spaces().Replace(text.Remove(found.Index, found.Length), " ").Trim(' ', ',', '.', '-', ':', ';');
        foreach (string left in new[] { " at", " on", " by" }) if (text.EndsWith(left, StringComparison.OrdinalIgnoreCase)) text = text[..^left.Length].TrimEnd();
        if (text.Length == 0 || !text.Any(char.IsLetter)) return null;
        return new(char.ToUpper(text[0], CultureInfo.CurrentCulture) + text[1..], when);
    }

    /// <summary>"Today", "Tomorrow", "Friday" or "12 Jan".</summary>
    public static string DayName(DateTime when, DateTime now) => (when.Date - now.Date).Days switch
    {
        0 => "Today",
        1 => "Tomorrow",
        -1 => "Yesterday",
        > 1 and < 7 => when.ToString("dddd", CultureInfo.InvariantCulture),
        _ => when.ToString("d MMM", CultureInfo.InvariantCulture),
    };
}
