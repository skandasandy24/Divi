using System.Management;
using System.Windows.Threading;

namespace Divi;

/// <summary>
/// Brightness of a built-in laptop screen. External monitors don't offer this interface,
/// so <see cref="Available"/> stays false on most desktop PCs.
/// </summary>
public sealed class BrightnessService(Dispatcher ui) : IDisposable
{
    private const string Scope = @"root\wmi";
    private readonly CancellationTokenSource _stop = new();
    private ManagementEventWatcher? _watcher;
    private int _wanted = -1;
    private bool _writing;

    /// <summary>Raised on the UI thread.</summary>
    public event Action? Changed;

    public bool Available { get; private set; }
    public double Level { get; private set; }

    public async Task StartAsync()
    {
        if (await Task.Run(Read) is not { } level) return;
        Level = level;
        Available = true;
        try
        {
            await Task.Run(() =>
            {
                _watcher = new ManagementEventWatcher(Scope, "SELECT * FROM WmiMonitorBrightnessEvent");
                _watcher.EventArrived += (_, e) => Report(Convert.ToInt32(e.NewEvent["Brightness"]) / 100.0);
                _watcher.Start();
            });
        }
        catch (Exception e) when (e is ManagementException or UnauthorizedAccessException)
        {
            _ = Poll(); // Some PCs refuse the event; check now and then instead.
        }
    }

    public void Set(double level)
    {
        if (!Available) return;
        Level = Math.Clamp(level, 0, 1);
        _wanted = (int)Math.Round(Level * 100);
        if (!_writing) _ = Write();
    }

    /// <summary>Writing is slow, so a fast drag skips to the newest value.</summary>
    private async Task Write()
    {
        _writing = true;
        try
        {
            while (_wanted >= 0)
            {
                int value = _wanted;
                _wanted = -1;
                await Task.Run(() =>
                {
                    using var search = new ManagementObjectSearcher(Scope, "SELECT * FROM WmiMonitorBrightnessMethods WHERE Active = TRUE");
                    foreach (ManagementObject screen in search.Get())
                        using (screen) screen.InvokeMethod("WmiSetBrightness", [1u, (byte)value]);
                });
            }
        }
        catch (ManagementException) { /* The screen is off or was unplugged. */ }
        finally { _writing = false; }
    }

    private async Task Poll()
    {
        while (!_stop.IsCancellationRequested)
        {
            await Task.Delay(1000);
            if (await Task.Run(Read) is { } level) Report(level);
        }
    }

    private void Report(double level) => ui.BeginInvoke(() =>
    {
        // Ignore echoes of our own changes.
        if (_writing || Math.Abs(level - Level) < 0.006) return;
        Level = level;
        Changed?.Invoke();
    });

    private static double? Read()
    {
        try
        {
            using var search = new ManagementObjectSearcher(Scope, "SELECT CurrentBrightness FROM WmiMonitorBrightness WHERE Active = TRUE");
            foreach (ManagementObject screen in search.Get())
                using (screen) return Convert.ToInt32(screen["CurrentBrightness"]) / 100.0;
        }
        catch (ManagementException) { }
        return null;
    }

    public void Dispose()
    {
        _stop.Cancel();
        try { _watcher?.Stop(); _watcher?.Dispose(); } catch (Exception) { }
    }
}
