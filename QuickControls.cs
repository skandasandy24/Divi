using System.Diagnostics;
using Microsoft.Win32;
using Windows.Devices.Radios;
using Windows.Networking.Connectivity;

namespace Divi;

/// <param name="Bars">Signal strength, 0 to 5, if known.</param>
public sealed record WifiLink(string Name, byte? Bars, bool Internet);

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

    /// <summary>The Wi-Fi network this PC is connected to, also while a cable does the work.</summary>
    public static WifiLink? Wifi()
    {
        try
        {
            var profile = NetworkInformation.GetConnectionProfiles().FirstOrDefault(p => p.IsWlanConnectionProfile && p.GetNetworkConnectivityLevel() != NetworkConnectivityLevel.None);
            if (profile is null) return null;
            return new(profile.ProfileName, profile.GetSignalBars(), profile.GetNetworkConnectivityLevel() == NetworkConnectivityLevel.InternetAccess);
        }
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

    // Windows opens the programs in its startup list one after another, and some take half a minute each.
    // A task for the moment of signing in doesn't wait for them.

    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private static string TaskName => $"Divi for {Environment.UserName}";

    public static bool StartWithWindows
    {
        get => StartsFrom() is not null || InStartupList();
        set
        {
            bool done = false;
            try { done = value ? AddTask() : RemoveTask(); }
            catch (Exception) { /* Tasks are not allowed here: the startup list still works. */ }
            using var key = Registry.CurrentUser.CreateSubKey(RunKey);
            if (value && !done) key.SetValue("Divi", $"\"{Environment.ProcessPath}\" {StartArgument}");
            else key.DeleteValue("Divi", throwOnMissingValue: false);
        }
    }

    public const string StartArgument = "--startup";

    /// <summary>Moves older versions off the startup list, and follows Divi when its folder was moved.</summary>
    public static void KeepStartup()
    {
        if (InStartupList() || StartsFrom() is { } path && !System.IO.File.Exists(path)) StartWithWindows = true;
    }

    private static bool InStartupList()
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKey);
        return key?.GetValue("Divi") is string;
    }

    private static dynamic Tasks()
    {
        dynamic service = Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service")!)!;
        service.Connect();
        return service.GetFolder("\\");
    }

    /// <returns>The program that the task starts, or null if there is no task.</returns>
    private static string? StartsFrom()
    {
        try
        {
            dynamic task = Tasks().GetTask(TaskName);
            return task.Enabled ? (string)task.Definition.Actions[1].Path : null;
        }
        catch (Exception) { return null; }
    }

    private static bool AddTask()
    {
        string user = Safe($"{Environment.UserDomainName}\\{Environment.UserName}"), program = Safe(Environment.ProcessPath!);
        // Priority 4 is normal. The default for tasks is slower.
        string xml = $"""
            <Task version="1.2" xmlns="http://schemas.microsoft.com/windows/2004/02/mit/task">
              <RegistrationInfo><Description>Opens Divi when you sign in. Turn it off in Divi's settings.</Description></RegistrationInfo>
              <Triggers><LogonTrigger><UserId>{user}</UserId></LogonTrigger></Triggers>
              <Principals><Principal id="You"><UserId>{user}</UserId><LogonType>InteractiveToken</LogonType><RunLevel>LeastPrivilege</RunLevel></Principal></Principals>
              <Settings>
                <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy><DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries><StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>
                <IdleSettings><StopOnIdleEnd>false</StopOnIdleEnd></IdleSettings><ExecutionTimeLimit>PT0S</ExecutionTimeLimit><Priority>4</Priority>
              </Settings>
              <Actions Context="You"><Exec><Command>{program}</Command><Arguments>{StartArgument}</Arguments></Exec></Actions>
            </Task>
            """;
        Tasks().RegisterTask(TaskName, xml, 6, null, null, 3, null); // 6: create or replace, 3: as the user who is signed in.
        return true;

        static string Safe(string text) => System.Security.SecurityElement.Escape(text);
    }

    private static bool RemoveTask()
    {
        Tasks().DeleteTask(TaskName, 0);
        return true;
    }

    /// <summary>Opens a Windows page or tool such as ms-settings:bluetooth.</summary>
    public static void Open(string address)
    {
        try { Process.Start(new ProcessStartInfo(address) { UseShellExecute = true })?.Dispose(); }
        catch (Exception) { }
    }
}
