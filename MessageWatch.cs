using System.Windows.Threading;
using Windows.UI.Notifications;
using Windows.UI.Notifications.Management;

namespace Divi;

/// <param name="From">The person or group.</param>
/// <param name="What">What they did, such as "Sent a photo". Never the message itself.</param>
/// <param name="AppId">The app's id in Windows, for opening it.</param>
public sealed record ChatMessage(string From, string What, string AppId);

/// <summary>
/// Who sent something on WhatsApp and what kind of thing, taken from the notifications Windows shows.
/// Only looks while it is switched on, and saves nothing.
/// </summary>
public sealed class MessageWatch
{
    private readonly Settings _settings;
    private readonly DispatcherTimer _look;
    private HashSet<uint>? _seen;
    private bool _busy;

    public event Action<ChatMessage>? Received;

    public MessageWatch(Settings settings, Dispatcher ui)
    {
        _settings = settings;
        // Windows only announces new ones to apps from its Store, so this has to look by itself.
        _look = new(DispatcherPriority.Background, ui) { Interval = TimeSpan.FromSeconds(1) };
        _look.Tick += async (_, _) => await Look();
        settings.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(Settings.WhatsApp)) Update(); };
        Update();
    }

    public static async Task<bool> Allowed()
    {
        try { return await UserNotificationListener.Current.RequestAccessAsync() == UserNotificationListenerAccessStatus.Allowed; }
        catch (Exception) { return false; }
    }

    private void Update()
    {
        bool on = _settings.WhatsApp;
        if (on == _look.IsEnabled) return;
        _seen = null; // What is already there isn't new.
        _look.IsEnabled = on;
    }

    private async Task Look()
    {
        if (_busy) return;
        _busy = true;
        try
        {
            var listener = UserNotificationListener.Current;
            if (listener.GetAccessStatus() != UserNotificationListenerAccessStatus.Allowed) return;
            var now = await listener.GetNotificationsAsync(NotificationKinds.Toast);
            var before = _seen;
            _seen = [.. now.Select(n => n.Id)];
            if (before is null) return;
            ChatMessage? latest = null;
            foreach (var one in now.Where(n => !before.Contains(n.Id)).OrderBy(n => n.CreationTime)) latest = Read(one) ?? latest;
            if (latest is not null) Received?.Invoke(latest);
        }
        catch (Exception) { /* Notifications can vanish while being read. Looks again in a second. */ }
        finally { _busy = false; }
    }

    private static ChatMessage? Read(UserNotification one)
    {
        try
        {
            string id = one.AppInfo.AppUserModelId;
            if (!id.Contains("WhatsAppDesktop", StringComparison.OrdinalIgnoreCase)) return null;
            var words = one.Notification.Visual.GetBinding(KnownNotificationBindings.ToastGeneric)?.GetTextElements().Select(t => t.Text).ToList() ?? [];
            return new(words.FirstOrDefault() ?? "", Describe(string.Join(" ", words.Skip(1))), id);
        }
        catch (Exception) { return null; }
    }

    private static readonly (string[] Signs, string[] Words, string What)[] Kinds =
    [
        (["\U0001F4F7", "\U0001F4F8", "\U0001F5BC"], ["Photo", "Image"], "Sent a photo"),
        (["\U0001F3A5", "\U0001F4F9"], ["Video", "Video note"], "Sent a video"),
        (["\U0001F3A4", "\U0001F399"], ["Voice message"], "Sent a voice message"),
        (["\U0001F3B5"], ["Audio"], "Sent an audio file"),
        (["\U0001F4C4", "\U0001F4CE"], ["Document"], "Sent a document"),
        (["\U0001F49F"], ["Sticker"], "Sent a sticker"),
        (["\U0001F47E"], ["GIF"], "Sent a GIF"),
        (["\U0001F4CD"], ["Location", "Live location"], "Sent a location"),
        (["\U0001F464"], ["Contact"], "Sent a contact"),
        (["\U0001F4CA"], ["Poll"], "Sent a poll"),
    ];

    /// <summary>WhatsApp marks photos and the like with a small picture or a fixed word. Anything else is a message.</summary>
    internal static string Describe(string text)
    {
        text = text.Trim();
        if (text.StartsWith("Missed ", StringComparison.OrdinalIgnoreCase) && text.Contains("call", StringComparison.OrdinalIgnoreCase)) return "You missed a call";
        if (text.StartsWith("Incoming ", StringComparison.OrdinalIgnoreCase) && text.Contains("call", StringComparison.OrdinalIgnoreCase)) return "Is calling you";
        if (text.StartsWith("Reacted ", StringComparison.OrdinalIgnoreCase)) return "Reacted to a message";
        // In groups the sender comes first: "Name: Photo".
        int colon = text.IndexOf(": ", StringComparison.Ordinal);
        foreach (string part in colon is > 0 and < 60 ? new[] { text, text[(colon + 2)..].Trim() } : [text])
            foreach (var (signs, words, what) in Kinds)
                if (signs.Any(s => part.StartsWith(s, StringComparison.Ordinal)) || words.Contains(part, StringComparer.OrdinalIgnoreCase)) return what;
        return "Sent a message";
    }
}
