using System.Runtime.CompilerServices;

namespace Divi;

internal static class Program
{
    /// <summary>The helper that waits for Divi to end needs no windows, so nothing for drawing them is loaded for it.</summary>
    [STAThread]
    private static void Main(string[] args)
    {
        if (!RealTaskbar.Guard(args)) Run();
    }

    // Of its own: .NET loads what a method mentions before running it.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Run()
    {
        var app = new App();
        app.InitializeComponent();
        app.Run();
    }
}
