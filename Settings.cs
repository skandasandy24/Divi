using System.ComponentModel;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Divi;

public enum IslandDesign { Floating, Notch, Facet, Thread }

/// <summary>
/// User choices, kept in %APPDATA%\Divi\settings.json. Every value limits itself to its
/// allowed range. Sizes are multipliers, 1 = normal.
/// </summary>
public sealed class Settings : INotifyPropertyChanged
{
    public const double MinPill = 0.9, MaxPill = 1.25;
    public const double MinText = 0.9, MaxText = 1.2;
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
    public IslandDesign Design { get; set => Set(ref field, Enum.IsDefined(value) ? value : default); }
    public double PillSize { get; set => Set(ref field, Math.Clamp(value, MinPill, MaxPill)); } = 1;
    public double TextSize { get; set => Set(ref field, Math.Clamp(value, MinText, MaxText)); } = 1;
    public double Transparency { get; set => Set(ref field, Math.Clamp(value, 0, MaxTransparency)); }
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

    // Side sliders
    public bool VolumeSlider { get; set => Set(ref field, value); } = true;
    public bool BrightnessSlider { get; set => Set(ref field, value); } = true;
    /// <summary>At the left and right screen edges instead of beside the island.</summary>
    public bool SlidersAtEdges { get; set => Set(ref field, value); }

    // General
    public bool AutoHide { get; set => Set(ref field, value); }
    /// <summary>While hidden, a thin edge of the island stays in view.</summary>
    public bool HidePeek { get; set => Set(ref field, value); }
    /// <summary>Leave while a game fills the screen. Other fullscreen apps keep the island.</summary>
    public bool HideInFullscreen { get; set => Set(ref field, value); } = true;
    /// <summary>Also leave for a game that runs in a window.</summary>
    public bool HideWindowedGames { get; set => Set(ref field, value); }
    /// <summary>Say something when a game or fullscreen app opens, and after a game.</summary>
    public bool Greetings { get; set => Set(ref field, value); } = true;

    public static Settings Load()
    {
        try { return JsonSerializer.Deserialize<Settings>(File.ReadAllText(FilePath), Json) ?? new(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { return new(); }
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(this, Json));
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
