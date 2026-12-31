using System.IO;
using System.Runtime.InteropServices;
using NAudio.CoreAudioApi;

namespace Divi;

/// <param name="Key">The program's path, or empty for the sounds of Windows itself.</param>
/// <param name="Picture">Where its icon comes from.</param>
internal sealed record AppSound(string Key, string Name, string Picture, double Volume, bool Muted);

/// <summary>
/// How loud each app is, as in Windows' own volume mixer. Several sounds of one app count as one.
/// Everything here can take a moment and runs away from the UI thread, one after the other.
/// </summary>
internal static class SoundMixer
{
    private static readonly SemaphoreSlim Turn = new(1, 1);

    /// <summary>Apps that use sound now, by name, with the system sounds first.</summary>
    public static Task<List<AppSound>> Read() => BoxData.Demo ? Task.FromResult(Example) : Do(sessions =>
    {
        var found = new Dictionary<string, AppSound>(StringComparer.OrdinalIgnoreCase);
        foreach (var (key, session) in sessions)
        {
            var volume = session.SimpleAudioVolume;
            // The first one speaks for all of them.
            if (found.ContainsKey(key)) continue;
            var (name, picture) = key == "" ? ("System sounds", "") : OpenApps.Called(key, session.GetProcessID);
            found[key] = new(key, name, picture, volume.Volume, volume.Mute);
        }
        return found.Values.OrderBy(a => a.Key != "").ThenBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }, []);

    public static Task SetVolume(string key, double volume) => Change(key, v =>
    {
        v.Volume = (float)Math.Clamp(volume, 0, 1);
        if (volume > 0 && v.Mute) v.Mute = false;
    });

    public static Task SetMuted(string key, bool muted) => Change(key, v => v.Mute = muted);

    private static Task Change(string key, Action<SimpleAudioVolume> change)
    {
        if (BoxData.Demo) return Task.CompletedTask;
        return Do(sessions =>
        {
            foreach (var (of, session) in sessions) if (of.Equals(key, StringComparison.OrdinalIgnoreCase)) change(session.SimpleAudioVolume);
            return true;
        }, false);
    }

    private static Task<T> Do<T>(Func<IEnumerable<(string Key, AudioSessionControl Session)>, T> work, T otherwise) => Task.Run(async () =>
    {
        await Turn.WaitAsync();
        try
        {
            using var devices = new MMDeviceEnumerator();
            using var output = devices.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
            var all = output.AudioSessionManager.Sessions;
            var open = new List<(string, AudioSessionControl)>();
            try
            {
                for (int i = 0; i < all.Count; i++)
                {
                    var session = all[i];
                    if (session.State != NAudio.CoreAudioApi.Interfaces.AudioSessionState.AudioSessionStateExpired && KeyOf(session) is { } key) open.Add((key, session));
                    else session.Dispose();
                }
                return work(open);
            }
            finally { foreach (var (_, session) in open) session.Dispose(); }
        }
        catch (Exception e) when (e is COMException or InvalidOperationException or InvalidCastException or ArgumentException or NullReferenceException) { return otherwise; } // No speakers, or they were just unplugged.
        finally { Turn.Release(); }
    });

    private static string? KeyOf(AudioSessionControl session)
    {
        if (session.IsSystemSoundsSession) return "";
        uint process = session.GetProcessID;
        string path = AppWatch.PathOf(process);
        // Web pages inside another app, such as WhatsApp: that app is the one people know.
        for (int i = 0; i < 4 && Path.GetFileName(path).Equals("msedgewebview2.exe", StringComparison.OrdinalIgnoreCase); i++)
        {
            process = ParentOf(process);
            if (AppWatch.PathOf(process) is not { Length: > 0 } above) break;
            path = above;
        }
        return path == "" ? null : path;
    }

    private static uint ParentOf(uint process)
    {
        var handle = OpenProcess(0x1000, false, process);
        if (handle == IntPtr.Zero) return 0;
        try { return NtQueryInformationProcess(handle, 0, out var basics, Marshal.SizeOf<Basics>(), out _) == 0 ? (uint)basics.Parent : 0; }
        finally { CloseHandle(handle); }
    }

    private static readonly List<AppSound> Example =
    [
        new("", "System sounds", "", 0.6, false),
        .. new[] { ("Example Browser", "explorer.exe", 0.8, false), ("Example Game", "Taskmgr.exe", 0.35, false), ("Example Music", "notepad.exe", 1.0, false), ("Example Chat", "cmd.exe", 0.5, true), ("Example Video", "mspaint.exe", 0.7, false) }
            .Select(e => new AppSound(e.Item1, e.Item1, Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), e.Item2 == "explorer.exe" ? "" : "System32", e.Item2), e.Item3, e.Item4)),
    ];

    [StructLayout(LayoutKind.Sequential)] private struct Basics { public IntPtr Status, Block, Affinity, Priority, Id, Parent; }
    [DllImport("ntdll.dll")] private static extern int NtQueryInformationProcess(IntPtr process, int what, out Basics basics, int size, out int used);
    [DllImport("kernel32.dll")] private static extern IntPtr OpenProcess(uint access, bool inherit, uint process);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr handle);
}
