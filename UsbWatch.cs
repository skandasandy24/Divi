using System.IO;
using System.Windows.Threading;
using Windows.Devices.Enumeration;

namespace Divi;

/// <summary>Notices USB devices being plugged in and taken out. Everything runs on the UI thread.</summary>
public sealed class UsbWatch(Dispatcher ui) : IDisposable
{
    // Every plugged-in USB device, apart from hubs, shows up in Windows under this class.
    private const string Selector =
        "System.Devices.InterfaceClassGuid:=\"{A5DCBF10-6530-11D2-901F-00C04FB951ED}\" AND System.Devices.InterfaceEnabled:=System.StructuredQueryType.Boolean#True";
    private const string Container = "System.Devices.ContainerId";

    private readonly Dictionary<string, Guid> _parts = [];
    private readonly Dictionary<Guid, string> _names = [];
    /// <summary>Devices that changed in the last moment, and whether each was there before that.</summary>
    private readonly Dictionary<Guid, bool> _changed = [];
    private readonly DispatcherTimer _settle = new(DispatcherPriority.Background, ui) { Interval = TimeSpan.FromMilliseconds(800) };
    private DeviceWatcher? _watcher;
    private HashSet<string> _drives = [];
    private bool _ready;

    /// <summary>Device names, and whether they were connected (true) or removed (false).</summary>
    public event Action<IReadOnlyList<string>, bool>? Changed;
    /// <summary>A plugged-in drive is ready to use, such as "E:\".</summary>
    public event Action<string>? DriveReady;

    /// <summary>How many devices are plugged in now.</summary>
    internal int Count => _parts.Values.Distinct().Count();

    public void Start()
    {
        if (_watcher is not null) return;
        _drives = Drives();
        _settle.Tick += (_, _) => { _settle.Stop(); Report(); };
        _watcher = DeviceInformation.CreateWatcher(Selector, [Container]);
        _watcher.Added += (_, device) => ui.BeginInvoke(() => Added(device));
        _watcher.Removed += (_, device) => ui.BeginInvoke(() => Removed(device.Id));
        _watcher.Updated += (_, _) => { }; // Without this, Windows stops reporting after the first pass.
        _watcher.EnumerationCompleted += (_, _) => ui.BeginInvoke(() => _ready = true);
        _watcher.Start();
    }

    private async void Added(DeviceInformation device)
    {
        // One device can have several parts. They share a container.
        var id = device.Properties.TryGetValue(Container, out var value) && value is Guid guid ? guid : Guid.Empty;
        if (id == Guid.Empty) return;
        bool wasHere = _parts.ContainsValue(id);
        _parts[device.Id] = id;
        if (_ready) Note(id, wasHere);

        // The name is looked up now, because it can't be once the device is gone.
        if (_names.ContainsKey(id)) return;
        _names[id] = device.Name;
        try
        {
            var whole = await DeviceInformation.CreateFromIdAsync(id.ToString("B"), [], DeviceInformationKind.DeviceContainer);
            if (!string.IsNullOrWhiteSpace(whole.Name)) _names[id] = whole.Name;
        }
        catch (Exception) { /* Keeps the plainer name. */ }
    }

    private void Removed(string part)
    {
        if (!_parts.Remove(part, out var id)) return;
        if (_ready) Note(id, true);
    }

    private void Note(Guid id, bool wasHere)
    {
        _changed.TryAdd(id, wasHere);
        _settle.Stop();
        _settle.Start();
    }

    private void Report()
    {
        // Waking the PC, or a phone switching modes, drops a device and finds it again: nothing to say.
        var really = _changed.Where(c => _parts.ContainsValue(c.Key) != c.Value).ToList();
        _changed.Clear();
        var added = really.Where(c => !c.Value).Select(c => NameOf(c.Key)).ToList();
        var gone = really.Where(c => c.Value).Select(c => NameOf(c.Key)).ToList();
        if (added.Count > 0)
        {
            Changed?.Invoke(added, true);
            _ = LookForDrive();
            return;
        }
        if (gone.Count > 0) Changed?.Invoke(gone, false);
        _drives = Drives();
    }

    private string NameOf(Guid id) => _names.GetValueOrDefault(id) is { Length: > 0 } name ? name : "USB device";

    /// <summary>Windows needs a moment before a new drive gets its letter.</summary>
    private async Task LookForDrive()
    {
        for (int i = 0; i < 8; i++)
        {
            var now = Drives();
            var fresh = now.Except(_drives).FirstOrDefault();
            _drives = now;
            if (fresh is not null)
            {
                DriveReady?.Invoke(fresh);
                return;
            }
            await Task.Delay(500);
        }
    }

    private static HashSet<string> Drives()
    {
        try { return [.. DriveInfo.GetDrives().Where(d => d.DriveType is DriveType.Removable or DriveType.Fixed).Select(d => d.Name)]; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return []; }
    }

    public void Dispose()
    {
        _settle.Stop();
        try { _watcher?.Stop(); } catch (Exception) { }
    }
}
