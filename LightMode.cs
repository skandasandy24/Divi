using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;

namespace Divi;

public enum LightChoice { Off, Battery, On }

/// <summary>
/// Light mode: Divi without the things that only look good. No blur, no moving background, no glow, no long movements,
/// and it looks less often at what changes slowly. Every feature, theme and colour stays.
/// </summary>
internal static class LightMode
{
    /// <summary>Whether it is on at this moment.</summary>
    public static bool Now { get; private set; }
    public static event Action? Changed;

    /// <summary>Long movements: not in light mode, nor with "Animation effects" off in Windows settings.</summary>
    public static bool Moves => !Now && SystemParameters.ClientAreaAnimation;

    public static void Set(LightChoice choice, bool onBattery)
    {
        bool on = choice == LightChoice.On || choice == LightChoice.Battery && onBattery;
        if (Now == on) return;
        Now = on;
        CrashLog.Note($"Light mode {(on ? "on" : "off")}");
        Changed?.Invoke();
        Tidy.Soon(); // What was let go of leaves the memory too.
    }

    /// <summary>How long to wait between two looks.</summary>
    public static int Wait(int usual, int light) => Now ? light : usual;

    /// <summary>A PC that would feel the difference: little memory, few processor threads, or graphics that can't draw everything themselves.</summary>
    public static bool Suits()
    {
        var memory = new Native.MemoryStatus { Length = (uint)Marshal.SizeOf<Native.MemoryStatus>() };
        Native.GlobalMemoryStatusEx(ref memory);
        return Suits(memory.TotalPhysical / (1024.0 * 1024 * 1024), Environment.ProcessorCount, RenderCapability.Tier >> 16);
    }

    internal static bool Suits(double memoryGb, int threads, int graphics) => memoryGb is > 0 and < 6.5 || threads <= 2 || graphics < 2;
}
