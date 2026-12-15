using System.Diagnostics;
using Microsoft.Win32;
using Windows.Devices.Radios;
using Windows.Networking.Connectivity;

namespace Divi;

/// <summary>Windows switches used by the controls page.</summary>
public static class QuickControls
{
    // ---- Wi-Fi and Bluetooth ------------------------------------------------

    public static async Task<Radio?> FindRadio(RadioKind kind)
    {
        try { return (await Radio.GetRadiosAsync()).FirstOrDefault(r => r.Kind == kind); }
        catch (Exception) { return null; }
    }

    public static async Task<bool> Toggle(Radio radio)
    {
        try
        {
            if (await Radio.RequestAccessAsync() != RadioAccessStatus.Allowed) return false;
            return await radio.SetStateAsync(radio.State == RadioState.On ? RadioState.Off : RadioState.On) == RadioAccessStatus.Allowed;
        }
        catch (Exception) { return false; }
    }

    public static string? WifiName()
    {
        try { return NetworkInformation.GetInternetConnectionProfile() is { IsWlanConnectionProfile: true } p ? p.ProfileName : null; }
        catch (Exception) { return null; }
    }

    // ---- Second screen ------------------------------------------------------

    public enum Project : uint { PcOnly = 1, Duplicate = 2, Extend = 4, SecondOnly = 8 }
    private const uint Validate = 0x40, Apply = 0x80;

    /// <summary>False when that layout isn't possible, usually because no second screen is connected.</summary>
    public static bool CanProject(Project layout) =>
        Native.SetDisplayConfig(0, IntPtr.Zero, 0, IntPtr.Zero, Validate | (uint)layout) == 0;

    public static bool SetProject(Project layout) => CanProject(layout)
        && Native.SetDisplayConfig(0, IntPtr.Zero, 0, IntPtr.Zero, Apply | (uint)layout) == 0;

    // ---- Dark mode ----------------------------------------------------------

    private const string ThemeKey = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";

    public static bool DarkMode
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(ThemeKey);
            return key?.GetValue("AppsUseLightTheme") is 0;
        }
        set
        {
            using (var key = Registry.CurrentUser.CreateSubKey(ThemeKey))
            {
                key.SetValue("AppsUseLightTheme", value ? 0 : 1, RegistryValueKind.DWord);
                key.SetValue("SystemUsesLightTheme", value ? 0 : 1, RegistryValueKind.DWord);
            }
            // Tell running apps, without waiting on any that are stuck. Off the UI thread: it can take a moment.
            Task.Run(() => Native.SendMessageTimeout(0xFFFF, 0x001A, 0, "ImmersiveColorSet", 2, 200, out _));
        }
    }

    // ---- Keep awake ---------------------------------------------------------

    private static bool _awake;

    /// <summary>Stops the screen from sleeping while Divi runs. Windows forgets this when Divi closes.</summary>
    public static bool KeepAwake
    {
        get => _awake;
        set
        {
            _awake = value;
            Native.SetThreadExecutionState(value ? 0x80000003 : 0x80000000);
        }
    }

    // ---- Start with Windows -------------------------------------------------

    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

    public static bool StartWithWindows
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey);
            return key?.GetValue("Divi") is string;
        }
        set
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKey);
            if (value) key.SetValue("Divi", $"\"{Environment.ProcessPath}\"");
            else key.DeleteValue("Divi", throwOnMissingValue: false);
        }
    }

    /// <summary>Opens a Windows page or tool such as ms-settings:bluetooth.</summary>
    public static void Open(string address)
    {
        try { Process.Start(new ProcessStartInfo(address) { UseShellExecute = true })?.Dispose(); }
        catch (Exception) { }
    }
}
