using System.ComponentModel;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Divi;

public enum IslandDesign { Floating, Notch, Facet, Trio }
public enum TaskbarLook { Glass, Notch, Facet, Trio }
public enum TaskbarSize { Small, Normal, Large }

/// <summary>How long the mouse rests on the island before it opens by itself.</summary>
public enum HoverWait { Quick, Normal, Slow }
public enum TaskbarBackground { Opaque, Translucent, Transparent }

/// <summary>
/// User choices, kept in %APPDATA%\Divi\settings.json. Every value limits itself to its
/// allowed range. Sizes are multipliers, 1 = normal.
/// </summary>
public sealed class Settings : INotifyPropertyChanged
{
    public const double MinPill = 0.9, MaxPill = 1.25;
    public const double MinText = 0.9, MaxText = 1.2;
    /// <summary>For the island and the taskbar alike: as far as white words can be read without a shadow, whatever is behind them.</summary>
    public const double MaxTransparency = 0.5;

    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };
    private static readonly string FilePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Divi", "settings.json");

    public event PropertyChangedEventHandler? PropertyChanged;

    // Look
    /// <summary>
    /// Saved as two values: an unknown word would make a version without Trio, or this one with the Thread
    /// design of before 0.16.1, throw all settings away. Both see Floating instead.
    /// </summary>
    [JsonPropertyName("Design"), JsonPropertyOrder(-2)]
    public string SavedDesign
    {
        get => (Design == IslandDesign.Trio ? IslandDesign.Floating : Design).ToString();
        set => Design = Enum.TryParse<IslandDesign>(value, out var known) ? known : IslandDesign.Floating;
    }
    [JsonPropertyOrder(-1)]
    public bool TrioIsland { get => Design == IslandDesign.Trio; set { if (value) Design = IslandDesign.Trio; } }
    /// <summary>The dots beside the island in the Trio design.</summary>
    public DotKind LeftDot { get; set => Set(ref field, Enum.IsDefined(value) ? value : DotKind.Media); } = DotKind.Media;
    public DotKind RightDot { get; set => Set(ref field, Enum.IsDefined(value) ? value : DotKind.Calendar); } = DotKind.Calendar;

    [JsonIgnore]
    public IslandDesign Design { get; set => Set(ref field, Enum.IsDefined(value) ? value : default); }
    public double PillSize { get; set => Set(ref field, Math.Clamp(value, MinPill, MaxPill)); } = 1;
    public double TextSize { get; set => Set(ref field, Math.Clamp(value, MinText, MaxText)); } = 1;
    public double Transparency
    {
        get;
        set
        {
            Set(ref field, Math.Clamp(value, 0, MaxTransparency));
            if (SameTransparency && TaskbarTransparency != field) TaskbarTransparency = field;
        }
    }
    /// <summary>The island and the taskbar move together: setting one sets the other. Whoever turns this on makes them equal first.</summary>
    public bool SameTransparency { get; set => Set(ref field, value); }
    public bool Outline { get; set => Set(ref field, value); } = true;
    public double OutlineWidth { get; set => Set(ref field, Math.Clamp(value, 0.5, 2)); } = 1;
    public bool OutlineFromAlbum { get; set => Set(ref field, value); }
    public bool AlbumTint { get; set => Set(ref field, value); } = true;

    /// <summary>24 hour clock. Starts out the way Windows is set.</summary>
    public bool Clock24 { get; set => Set(ref field, value); } = System.Globalization.CultureInfo.CurrentCulture.DateTimeFormat.ShortTimePattern.Contains('H');

    // Features
    public bool Music { get; set => Set(ref field, value); } = true;
    public bool SongPeek { get; set => Set(ref field, value); } = true;
    public bool SoundBars { get; set => Set(ref field, value); } = true;
    /// <summary>Look songs up on lrclib.net. Off until the user agrees, because it goes online.</summary>
    public bool Lyrics { get; set => Set(ref field, value); }
    /// <summary>Sharper covers from Apple's iTunes search when the player's own is small. Off until the user agrees, because it goes online.</summary>
    public bool HdCovers { get; set => Set(ref field, value); }
    /// <summary>Whether the music page shows lyrics or buttons, as it was left.</summary>
    public bool LyricsShown { get; set => Set(ref field, value); }
    /// <summary>Lyrics in the song's own script instead of English letters.</summary>
    public bool LyricsOriginal { get; set => Set(ref field, value); }
    public bool Calendar { get; set => Set(ref field, value); } = true;
    public bool Timer { get; set => Set(ref field, value); } = true;
    public bool TimerSound { get; set => Set(ref field, value); } = true;
    public bool Controls { get; set => Set(ref field, value); } = true;
    public bool SystemStats { get; set => Set(ref field, value); } = true;
    /// <summary>The page with Claude and Codex usage.</summary>
    public bool UsagePage { get; set => Set(ref field, value); } = true;
    public bool BatteryAlerts { get; set => Set(ref field, value); } = true;
    public bool DeviceAlerts { get; set => Set(ref field, value); } = true;
    public bool UsbAlerts { get; set => Set(ref field, value); } = true;

    // Integrations. The coding apps' switches live in those apps' own settings, see Connections.
    public bool WhatsApp { get; set => Set(ref field, value); }
    public bool Discord { get; set => Set(ref field, value); }
    /// <summary>The user's own app on Discord's developer page. Digits only, not a secret.</summary>
    public string DiscordAppId { get; set => Set(ref field, new string((value ?? "").Where(char.IsAsciiDigit).Take(24).ToArray())); } = "";

    /// <summary>Files dragged to the island wait there until they are needed.</summary>
    public bool Shelf { get; set => Set(ref field, value); } = true;
    /// <summary>The list and the field on the calendar page. Reminders written in Search work without it too.</summary>
    public bool Reminders { get; set => Set(ref field, value); } = true;
    /// <summary>In minutes.</summary>
    public int FocusWork { get; set => Set(ref field, Math.Clamp(value, 5, 90)); } = 25;
    public int FocusBreak { get; set => Set(ref field, Math.Clamp(value, 5, 30)); } = 5;

    // Side sliders
    public bool VolumeSlider { get; set => Set(ref field, value); } = true;
    public bool BrightnessSlider { get; set => Set(ref field, value); } = true;
    /// <summary>At the left and right screen edges instead of beside the island.</summary>
    public bool SlidersAtEdges { get; set => Set(ref field, value); }

    // Taskbar
    /// <summary>Divi's own taskbar instead of the one from Windows.</summary>
    public bool Taskbar { get; set => Set(ref field, value); }
    /// <summary>The island at the top. It is only ever off while Divi's taskbar is on, so Divi never disappears.</summary>
    public bool Island { get; set => Set(ref field, value); } = true;
    public TaskbarLook TaskbarLook { get; set => Set(ref field, Enum.IsDefined(value) ? value : default); }
    /// <summary>Pinned apps in order, see <see cref="BarApp"/>. Null until they are taken over from Windows.</summary>
    public List<string>? TaskbarPins { get; set => Set(ref field, value); }
    /// <summary>Pins that open their window from another program, with that program.</summary>
    public Dictionary<string, string>? TaskbarPrograms { get; set => Set(ref field, value); }
    /// <summary>Apps at the left instead of in the middle.</summary>
    public bool TaskbarLeft { get; set => Set(ref field, value); }
    /// <summary>The bar slides away and comes back when the mouse touches the bottom of the screen.</summary>
    public bool TaskbarAutoHide { get; set => Set(ref field, value); }
    /// <summary>A click in the far right corner of the screen puts every window away.</summary>
    public bool TaskbarShowDesktop { get; set => Set(ref field, value); } = true;
    /// <summary>An orange mark under an app that wants attention.</summary>
    public bool TaskbarFlash { get; set => Set(ref field, value); } = true;
    /// <summary>Small live pictures of an app's windows while the mouse is on its icon.</summary>
    public bool TaskbarPreviews { get; set => Set(ref field, value); } = true;
    public bool TaskbarMusic { get; set => Set(ref field, value); } = true;
    public bool TaskbarSeconds { get; set => Set(ref field, value); }
    /// <summary>The time and the date on the bar. With both off the clock goes away.</summary>
    public bool TaskbarTime { get; set => Set(ref field, value); } = true;
    public bool TaskbarDate { get; set => Set(ref field, value); } = true;
    /// <summary>Names next to open apps, while there is room for them.</summary>
    public bool TaskbarNames { get; set => Set(ref field, value); }
    public TaskbarSize TaskbarSize { get; set => Set(ref field, Enum.IsDefined(value) ? value : TaskbarSize.Normal); } = TaskbarSize.Normal;
    /// <summary>One flat strip from the left edge of the screen to the right, like the Windows taskbar.</summary>
    public bool TaskbarFull { get; set => Set(ref field, value); }
    /// <summary>How a window goes into its icon and comes back when the icon is clicked. Off is Windows' own way.</summary>
    public WindowAnimation WindowAnimation { get; set => Set(ref field, Enum.IsDefined(value) ? value : WindowAnimation.Glide); } = WindowAnimation.Glide;
    /// <summary>The battery right of the sound. Only on a PC that has one.</summary>
    public bool TaskbarBattery { get; set => Set(ref field, value); } = true;
    public BatteryStyle TaskbarBatteryStyle { get; set => Set(ref field, Enum.IsDefined(value) ? value : BatteryStyle.Outside); } = BatteryStyle.Outside;
    /// <summary>How much shows through the bar. Null until it is chosen: every look then has its own, see TaskbarWindow.SeeThrough.</summary>
    public double? TaskbarTransparency
    {
        get;
        set
        {
            Set(ref field, value is { } v ? Math.Clamp(v, 0, MaxTransparency) : null);
            if (SameTransparency && field is { } now && Transparency != now) Transparency = now;
        }
    }
    /// <summary>What the full-width strip is made of.</summary>
    public TaskbarBackground TaskbarBackground { get; set => Set(ref field, Enum.IsDefined(value) ? value : TaskbarBackground.Translucent); } = TaskbarBackground.Translucent;

    // Boxes: Start, Search, hidden icons, quick settings and notifications
    /// <summary>Divi's own boxes instead of the ones from Windows.</summary>
    public bool DiviBoxes { get; set => Set(ref field, value); } = true;
    /// <summary>The clipboard button on the bar, with the last things that were copied. Kept in memory only.</summary>
    public bool ClipboardHistory { get; set => Set(ref field, value); } = true;
    /// <summary>Apps pinned in Divi's Start. Null while Windows' own pins are used.</summary>
    public List<string>? StartPins { get; set => Set(ref field, value); }

    // General
    /// <summary>Look for a new version on GitHub once a day, and say so.</summary>
    public bool UpdateAlerts { get; set => Set(ref field, value); } = true;
    /// <summary>Less to draw and less to ask, see LightMode.</summary>
    public LightChoice LightMode { get; set => Set(ref field, Enum.IsDefined(value) ? value : default); }
    /// <summary>Light mode was suggested on a PC that it suits. That is done only once.</summary>
    public bool LightSuggested { get; set => Set(ref field, value); }
    public bool AutoHide { get; set => Set(ref field, value); }
    /// <summary>The island never goes away: no auto-hide, and it stays during games and fullscreen apps.</summary>
    public bool IslandAlways { get; set => Set(ref field, value); }
    /// <summary>Resting the mouse on the island opens it, without a click.</summary>
    public bool OpenOnHover { get; set => Set(ref field, value); }
    public HoverWait HoverWait { get; set => Set(ref field, Enum.IsDefined(value) ? value : HoverWait.Normal); } = HoverWait.Normal;
    /// <summary>While hidden, a thin edge of the island stays in view.</summary>
    public bool HidePeek { get; set => Set(ref field, value); }
    /// <summary>Leave while a game fills the screen. Other fullscreen apps keep the island.</summary>
    public bool HideInFullscreen { get; set => Set(ref field, value); } = true;
    /// <summary>Also leave for a game that runs in a window.</summary>
    public bool HideWindowedGames { get; set => Set(ref field, value); }
    /// <summary>Say something when a game or fullscreen app opens, and after a game.</summary>
    public bool Greetings { get; set => Set(ref field, value); } = true;

    internal static Settings Read(string json)
    {
        var read = JsonSerializer.Deserialize<Settings>(json, Json) ?? new();
        // Before 0.16.4 most looks of the bar followed the island until they had their own. They keep what they had.
        if (!json.Contains($"\"{nameof(SameTransparency)}\"") && read is { TaskbarTransparency: null, TaskbarFull: false, Transparency: > 0 } && read.TaskbarLook != TaskbarLook.Glass)
            read.TaskbarTransparency = read.Transparency;
        return read;
    }
    internal string Written() => JsonSerializer.Serialize(this, Json);

    public static Settings Load()
    {
        try { return Read(File.ReadAllText(FilePath)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { return new(); }
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.WriteAllText(FilePath, Written());
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* Keeps working, just not remembered. */ }
    }

    private void Set<T>(ref T field, T value, [CallerMemberName] string name = "")
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return;
        field = value;
        PropertyChanged?.Invoke(this, new(name));
    }
}
