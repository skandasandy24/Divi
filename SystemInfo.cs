using System.IO;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;

namespace Divi;

public sealed record Stats(double Cpu, double MemoryUsedGb, double MemoryTotalGb, double DiskFreeGb, double DiskTotalGb, double DownPerSecond, double UpPerSecond);

/// <summary>Processor, memory, storage and network figures. Each call measures since the previous one.</summary>
public sealed class SystemInfo
{
    private const double Gb = 1024.0 * 1024 * 1024;
    /// <summary>The drive that Windows is on, such as "C:".</summary>
    public static string Drive { get; } = Path.GetPathRoot(Environment.SystemDirectory)!.TrimEnd('\\');

    private long _idle, _total, _down, _up, _at;

    /// <summary>Only processor and memory, which cost next to nothing to ask.</summary>
    public (double Cpu, double UsedGb, double TotalGb) ReadLoad()
    {
        Native.GetSystemTimes(out long idle, out long kernel, out long user);
        long total = kernel + user; // Kernel time includes idle time.
        double cpu = total > _total && _total > 0 ? 1 - (double)(idle - _idle) / (total - _total) : 0;
        (_idle, _total) = (idle, total);

        var memory = new Native.MemoryStatus { Length = (uint)Marshal.SizeOf<Native.MemoryStatus>() };
        Native.GlobalMemoryStatusEx(ref memory);
        return (Math.Clamp(cpu, 0, 1), (memory.TotalPhysical - memory.AvailablePhysical) / Gb, memory.TotalPhysical / Gb);
    }

    public Stats Read()
    {
        var (cpu, used, all) = ReadLoad();
        var disk = new DriveInfo(Drive);

        long down = 0, up = 0;
        foreach (var card in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (card.OperationalStatus != OperationalStatus.Up
                || card.NetworkInterfaceType is not (NetworkInterfaceType.Wireless80211 or NetworkInterfaceType.Ethernet)) continue;
            var traffic = card.GetIPStatistics();
            down += traffic.BytesReceived;
            up += traffic.BytesSent;
        }
        long now = Environment.TickCount64;
        double seconds = Math.Max(0.1, (now - _at) / 1000.0);
        double downRate = _at == 0 ? 0 : Math.Max(0, down - _down) / seconds;
        double upRate = _at == 0 ? 0 : Math.Max(0, up - _up) / seconds;
        (_down, _up, _at) = (down, up, now);

        return new(cpu, used, all,
            disk.AvailableFreeSpace / Gb, disk.TotalSize / Gb, downRate, upRate);
    }

    /// <summary>Null when the PC has no battery.</summary>
    public static (int Percent, bool PluggedIn)? Battery()
    {
        if (!Native.GetSystemPowerStatus(out var s) || (s.BatteryFlag & 128) != 0 || s.BatteryPercent > 100) return null;
        return (s.BatteryPercent, s.AcLine == 1);
    }
}
