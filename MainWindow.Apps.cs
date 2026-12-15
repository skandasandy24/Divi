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
        "discord" => ("Discord", "discord-logo", Color.FromRgb(0x7C, 0x87, 0xFF)),
        "claude" => ("Claude", "sparkle", Color.FromRgb(0xD9, 0x77, 0x57)),
        "codex" => ("Codex", "robot", Colors.White),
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
        ShowAlert(new Icon("hard-drive", 30), $"Drive {drive.TrimEnd('\\')} is ready", "Click to open it", Colors.White, 5, () => Launch(drive));

    internal void EventAlert(AppEvent message)
    {
        if (message.App is not ("claude" or "codex" or "vscode" or "antigravity")) return;
        var (name, icon, color) = AppLook(message.App);
        string text = (message.Text ?? "").ReplaceLineEndings(" ").Trim();
        if (text.Length > 100) text = text[..100];
        (string title, string note) = message.Kind switch
        {
            "answered" => ($"{name} answered", text == "" ? "Ready for you" : text),
            "limit" => ($"{name} hit its limit", text == "" ? "Wait until it resets" : text),
            "ok" => (text == "" ? "Command finished" : $"{text} finished", name),
            "failed" => (text == "" ? "Command failed" : $"{text} failed", name),
            _ => ("", ""),
        };
        if (title == "") return;
        ShowAlert(new Icon(icon, 30), title, note, message.Kind switch { "failed" => Red, "limit" => Orange, _ => color }, message.Kind == "limit" ? 7 : 4.5);
    }

    internal void WhatsAppAlert(ChatMessage message)
    {
        var (name, icon, color) = AppLook("whatsapp");
        ShowAlert(new Icon(icon, 30), message.From == "" ? name : message.From, message.What, color, 5,
            () => Launch("explorer.exe", $@"shell:AppsFolder\{message.AppId}"));
    }

    internal void CallAlert(string who, bool joined)
    {
        var (_, icon, color) = AppLook("discord");
        ShowAlert(new Icon(icon, 30), who, joined ? "Joined the call" : "Left the call", joined ? color : CoverArt.DefaultAccent);
    }

    private static void Launch(string what, string arguments = "")
    {
        try { Process.Start(new ProcessStartInfo(what, arguments) { UseShellExecute = true }); }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or IOException) { /* Unplugged or uninstalled meanwhile. */ }
    }
}
