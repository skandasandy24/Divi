using System.IO;
using System.Media;

namespace Divi;

public sealed class Countdown
{
    private DateTime _endsAt;
    private TimeSpan _pausedWith;

    public bool Active { get; private set; }
    public bool Paused { get; private set; }
    public TimeSpan Length { get; private set; }

    public TimeSpan Remaining
    {
        get
        {
            if (!Active) return TimeSpan.Zero;
            var left = Paused ? _pausedWith : _endsAt - DateTime.UtcNow;
            return left > TimeSpan.Zero ? left : TimeSpan.Zero;
        }
    }

    /// <summary>Rounded up, so a fresh 5 minute timer reads 5:00 and it ends at 0:00.</summary>
    public string Text
    {
        get
        {
            var t = TimeSpan.FromSeconds(Math.Ceiling(Remaining.TotalSeconds));
            return t.TotalHours >= 1 ? $"{(int)t.TotalHours}:{t:mm\\:ss}" : $"{t.Minutes}:{t:ss}";
        }
    }

    public void Start(TimeSpan length)
    {
        Length = length;
        _endsAt = DateTime.UtcNow + length;
        Active = true;
        Paused = false;
    }

    public void TogglePause()
    {
        if (!Active) return;
        if (Paused) _endsAt = DateTime.UtcNow + _pausedWith; else _pausedWith = Remaining;
        Paused = !Paused;
    }

    public void Cancel() => Active = Paused = false;

    /// <summary>True once, when the time is up.</summary>
    public bool TakeFinished()
    {
        if (!Active || Paused || Remaining > TimeSpan.Zero) return false;
        Cancel();
        return true;
    }

    /// <summary>Three soft, fading notes.</summary>
    public static void PlayChime()
    {
        const int rate = 44100;
        double[] notes = [659.25, 783.99, 1046.5];
        int samples = (int)(rate * 1.9);
        var stream = new MemoryStream();
        using (var w = new BinaryWriter(stream, System.Text.Encoding.ASCII, leaveOpen: true))
        {
            w.Write("RIFF"u8); w.Write(36 + samples * 2); w.Write("WAVEfmt "u8); w.Write(16);
            w.Write((short)1); w.Write((short)1); w.Write(rate); w.Write(rate * 2); w.Write((short)2); w.Write((short)16);
            w.Write("data"u8); w.Write(samples * 2);
            for (int i = 0; i < samples; i++)
            {
                double t = (double)i / rate, v = 0;
                for (int n = 0; n < notes.Length; n++)
                {
                    double at = t - n * 0.22;
                    if (at > 0) v += Math.Sin(2 * Math.PI * notes[n] * at) * Math.Exp(-3.5 * at) * Math.Min(1, at * 200);
                }
                w.Write((short)(v * 0.13 * short.MaxValue));
            }
        }
        stream.Position = 0;
        new SoundPlayer(stream).Play();
    }
}
