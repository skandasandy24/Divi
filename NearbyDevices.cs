using Windows.Devices.Bluetooth;
using Windows.Devices.Enumeration;

namespace Divi;

/// <param name="Battery">In percent, for the devices that tell Windows.</param>
public sealed record NearbyDevice(string Name, int? Battery);

/// <summary>The Bluetooth devices that are connected right now.</summary>
public static class NearbyDevices
{
    private const string Container = "System.Devices.Aep.ContainerId";
    /// <summary>Where Windows keeps the battery level that its own Bluetooth page shows. It has no name.</summary>
    private const string BatteryLevel = "{104EA319-6EE2-4701-BD47-8DDBF425BBE5} 2";

    public static async Task<IReadOnlyList<NearbyDevice>> Connected()
    {
        var names = new Dictionary<Guid, string>();
        foreach (string selector in new[]
        {
            BluetoothDevice.GetDeviceSelectorFromConnectionStatus(BluetoothConnectionStatus.Connected),
            BluetoothLEDevice.GetDeviceSelectorFromConnectionStatus(BluetoothConnectionStatus.Connected),
        })
        {
            try
            {
                foreach (var device in await DeviceInformation.FindAllAsync(selector, [Container]))
                {
                    if (string.IsNullOrWhiteSpace(device.Name)) continue;
                    // Many devices show up in both lists. They share a container.
                    var id = device.Properties.TryGetValue(Container, out var value) && value is Guid guid ? guid : Guid.NewGuid();
                    names.TryAdd(id, device.Name.Trim());
                }
            }
            catch (Exception) { /* Bluetooth was switched off meanwhile. */ }
        }

        var found = new List<NearbyDevice>();
        foreach (var (id, name) in names) found.Add(new(name, await Battery(id)));
        return [.. found.OrderByDescending(d => d.Battery is not null).ThenBy(d => d.Name)];
    }

#if DEBUG
    /// <summary>Asks for one Bluetooth part of this PC in the same way, to see that Windows understands the question.</summary>
    internal static async Task<string> Check()
    {
        const string container = "System.Devices.ContainerId";
        var all = await DeviceInformation.FindAllAsync("", [container, BatteryLevel], DeviceInformationKind.Device);
        var groups = all.Where(d => d.Properties.TryGetValue(container, out var v) && v is Guid).GroupBy(d => (Guid)d.Properties[container]!).ToList();
        var pick = groups.Where(g => g.Any(d => d.Id.StartsWith("BTH", StringComparison.OrdinalIgnoreCase))).OrderBy(g => g.Count()).FirstOrDefault() ?? groups[0];
        var same = await DeviceInformation.FindAllAsync($"System.Devices.ContainerId:=\"{pick.Key:B}\"", [BatteryLevel], DeviceInformationKind.Device);
        int levels = all.Count(d => d.Properties.TryGetValue(BatteryLevel, out var v) && v is not null);
        return $"{all.Count} parts in {groups.Count} devices, {levels} with a battery level; asked for one with {pick.Count()} parts, got {same.Count}";
    }
#endif

    private static async Task<int?> Battery(Guid container)
    {
        try
        {
            var parts = await DeviceInformation.FindAllAsync($"System.Devices.ContainerId:=\"{container:B}\"", [BatteryLevel], DeviceInformationKind.Device);
            foreach (var part in parts)
                if (part.Properties.TryGetValue(BatteryLevel, out var level) && level is byte percent and <= 100) return percent;
        }
        catch (Exception) { /* Not all devices can be asked. */ }
        return null;
    }
}
