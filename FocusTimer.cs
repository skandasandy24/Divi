namespace Divi;

/// <summary>What the focus timer is doing. The two "over" states wait for the user.</summary>
internal enum FocusPart { Off, Work, WorkOver, Break, BreakOver }

/// <summary>Work, then a break, again and again until it is stopped.</summary>
internal sealed class FocusTimer
{
    public Countdown Clock { get; } = new();
    public FocusPart Part { get; private set; }
    public bool Running => Part is FocusPart.Work or FocusPart.Break;
    /// <summary>1 at the start, 0 at the end.</summary>
    public double Left => Clock.Length > TimeSpan.Zero ? Clock.Remaining / Clock.Length : 0;

    public void Start(FocusPart part, TimeSpan length)
    {
        Part = part;
        Clock.Start(length);
    }

    public void Stop()
    {
        Part = FocusPart.Off;
        Clock.Cancel();
    }

    /// <summary>True once, when the work or the break is over.</summary>
    public bool TakeFinished()
    {
        if (!Clock.TakeFinished()) return false;
        Part = Part == FocusPart.Work ? FocusPart.WorkOver : FocusPart.BreakOver;
        return true;
    }
}
