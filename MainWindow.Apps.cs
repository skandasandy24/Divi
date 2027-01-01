using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Media;

namespace Divi;

/// <summary>Alerts about USB devices and from connected apps.</summary>
public partial class MainWindow
{
    private readonly CancellationTokenSource _closing = new();
    private UsbWatch? _usb;
    private MessageWatch? _messages;
    private DiscordVoice? _discord;
    internal DiscordVoice Discord => _discord ??= new(_settings, Dispatcher);
    private long _soundDeviceAt = -10_000;

    private static (string Name, string Icon, Color Color) AppLook(string app) => app switch
    {
        "whatsapp" => ("WhatsApp", "whatsapp-logo", Color.FromRgb(0x25, 0xD3, 0x66)),
        "discord" => ("Discord", "discord-logo", Color.FromRgb(0x8F, 0x5C, 0xFF)),
        "claude" => ("Claude", "claude", Color.FromRgb(0xD9, 0x77, 0x57)),
        "codex" => ("Codex", "codex", Color.FromRgb(0x6C, 0x7B, 0xFF)),
        "antigravity" => ("Antigravity", "rocket-launch", Color.FromRgb(0x8A, 0xB4, 0xF8)),
        _ => ("VS Code", "code", Color.FromRgb(0x3D, 0xA9, 0xFC)),
    };

    private void WatchOtherApps()
    {
        _usb = new(Dispatcher);
        _usb.Changed += (names, connected) =>
        {
            // A USB headset already got its headphone alert.
            if (_settings.DeviceAlerts && Environment.TickCount64 - _soundDeviceAt < 3000) return;
            if (_settings.UsbAlerts) UsbAlert(names, connected);
        };
        _usb.DriveReady += drive => { if (_settings.UsbAlerts) DriveAlert(drive); };
        try { _usb.Start(); }
        catch (Exception) { /* Everything else still works. */ }

        _messages = new(_settings, Dispatcher);
        _messages.Received += WhatsAppAlert;
        Discord.Moved += CallAlert;
        Discord.Restart(false);
        _ = AppEvents.Listen(Dispatcher, EventAlert, _closing.Token);
#if !DEBUG
        _ = Task.Run(Connections.FollowMove);
#endif
    }

    private void StopOtherApps()
    {
        _closing.Cancel();
        _usb?.Dispose();
        _discord?.Stop();
    }

    internal void UsbAlert(IReadOnlyList<string> names, bool connected) =>
        ShowAlert(new Icon("usb", 30), names.Count == 1 ? names[0] : $"{names.Count} USB devices", connected ? "Connected" : "Disconnected",
            connected ? Colors.White : CoverArt.DefaultAccent);

    internal void DriveAlert(string drive) =>
        ShowAlert(new Icon("hard-drive", 30), $"Drive {drive.TrimEnd('\\')} is ready", "Click to open it", Colors.White, 5, () => OpenApps.Start(drive, $"drive {drive.TrimEnd('\\')}"));

    internal void EventAlert(AppEvent message)
    {
        if (message.App is not ("claude" or "codex" or "vscode" or "antigravity")) return;
        var (name, icon, color) = AppLook(message.App);
        string text = (message.Text ?? "").ReplaceLineEndings(" ").Trim();
        if (text.Length > 100) text = text[..100];
        string note = message.Kind switch
        {
            "answered" => text == "" ? "answered" : $"answered, {text}",
            "limit" => text == "" ? "hit its limit" : text.StartsWith("Resets") ? $"hit its limit, r{text[1..]}" : $"hit its {char.ToLowerInvariant(text[0])}{text[1..]}",
            "ok" => $"{(text == "" ? "command" : text)} finished",
            "failed" => $"{(text == "" ? "command" : text)} failed",
            _ => "",
        };
        if (note == "") return;
        // A white logo with the app's colour as the light behind it.
        var logo = new Icon(icon == "codex" ? "codex-white" : icon, 32) { Foreground = Brushes.White };
        ShowAlert(logo, name, note, message.Kind switch { "failed" => Red, "limit" => Orange, _ => color }, message.Kind == "limit" ? 7 : 4.5, glow: true);
    }

    internal void WhatsAppAlert(ChatMessage message)
    {
        var (name, icon, color) = AppLook("whatsapp");
        ShowAlert(new Icon(icon, 30), message.From == "" ? name : message.From, message.What, color, 5,
            () => OpenApps.Start($@"shell:AppsFolder\{message.AppId}", name));
    }

    internal void CallAlert(string who, bool joined)
    {
        var (_, icon, color) = AppLook("discord");
        ShowAlert(new Icon(icon, 32) { Foreground = Brushes.White }, who, joined ? "joined the call" : "left the call", color, glow: true);
    }

    /// <summary>Unplugged or uninstalled meanwhile, or its game launcher is missing.</summary>
    private void CouldNotOpen(string name)
    {
        string title = $"Couldn't open {(name == "" ? "that" : name)}", text = "It may have been moved or removed";
        if (IslandOff) TrayMessage?.Invoke(title, text);
        else ShowAlert(new Icon("x", 28) { Foreground = Brushes.White }, title, text, Orange, 5);
    }
}
