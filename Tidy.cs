using System.Windows.Threading;

namespace Divi;

/// <summary>
/// Closed windows keep their pictures on the graphics card until .NET cleans up, and with little going on it sees no
/// reason to for hours. So Divi asks for it a few seconds after something was closed. It runs beside everything else.
/// </summary>
internal static class Tidy
{
    private static DispatcherTimer? _wait;
    private static int _busy;

    /// <summary>Something was closed. Only from the thread that draws the island.</summary>
    public static void Soon()
    {
        if (_wait is null)
        {
            _wait = new(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(8) };
            _wait.Tick += (_, _) => { _wait.Stop(); Task.Run(Now); };
        }
        _wait.Stop(); // Counted from the last one.
        _wait.Start();
    }

    private static void Now()
    {
        if (Interlocked.Exchange(ref _busy, 1) == 1) return;
        try
        {
            // Twice: what the first round lets go of can hold other things.
            for (int round = 0; round < 2; round++)
            {
                GC.Collect(2, GCCollectionMode.Forced, blocking: false);
                Thread.Sleep(1000); // It cleans up beside Divi's own work, and doesn't say when it is done.
                GC.WaitForPendingFinalizers();
            }
        }
        finally { _busy = 0; }
    }
}
