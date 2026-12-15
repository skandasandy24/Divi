using System.Windows.Threading;
using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;
using NAudio.Dsp;
using NAudio.Wave;

namespace Divi;

/// <summary>
/// System volume, microphone mute, speakers and headphones coming and going, and live sound
/// levels for the bars. Sound is only measured in memory and never stored.
/// Events are raised on the UI thread.
/// </summary>
public sealed class AudioService(Dispatcher ui) : IMMNotificationClient, IDisposable
{
    private const int FftPower = 10, FftSize = 1 << FftPower;
    // Edges between the five bars, in Hz.
    private static readonly double[] Edges = [40, 140, 400, 1200, 4000, 12000];

    private readonly MMDeviceEnumerator _devices = new();
    private readonly float[] _samples = new float[FftSize];
    private readonly float[] _peaks = [0.001f, 0.001f, 0.001f, 0.001f, 0.001f];
    private readonly float[] _levels = new float[5];
    private int _sampleCount;
    private long _levelsAt;

    private MMDevice? _output;
    private WasapiLoopbackCapture? _capture;
    private bool _listening;

    public event Action? VolumeChanged;
    /// <summary>Device name, and whether it was connected (true) or removed (false).</summary>
    public event Action<string, bool>? DeviceChanged;

    public double Volume { get; private set; }
    public bool Muted { get; private set; }

    public void Start()
    {
        _devices.RegisterEndpointNotificationCallback(this);
        UseDefaultOutput();
    }

    public void SetVolume(double volume)
    {
        if (_output is null) return;
        try
        {
            var endpoint = _output.AudioEndpointVolume;
            endpoint.MasterVolumeLevelScalar = (float)Math.Clamp(volume, 0, 1);
            if (volume > 0 && endpoint.Mute) endpoint.Mute = false;
        }
        catch (Exception) { /* The device was just unplugged; a new default follows. */ }
    }

    public void ToggleMute()
    {
        try { if (_output is not null) _output.AudioEndpointVolume.Mute = !_output.AudioEndpointVolume.Mute; }
        catch (Exception) { }
    }

    /// <summary>Null when there is no microphone.</summary>
    public bool? MicMuted
    {
        get
        {
            try
            {
                using var mic = _devices.GetDefaultAudioEndpoint(DataFlow.Capture, Role.Communications);
                return mic.AudioEndpointVolume.Mute;
            }
            catch (Exception) { return null; }
        }
    }

    public void ToggleMic()
    {
        try
        {
            using var mic = _devices.GetDefaultAudioEndpoint(DataFlow.Capture, Role.Communications);
            mic.AudioEndpointVolume.Mute = !mic.AudioEndpointVolume.Mute;
        }
        catch (Exception) { }
    }

    // ---- Sound levels -------------------------------------------------------

    /// <summary>Only listens while the bars are on screen.</summary>
    public bool Listening
    {
        get => _listening;
        set
        {
            if (_listening == value) return;
            _listening = value;
            if (value) StartCapture(); else StopCapture();
        }
    }

    /// <summary>Level of one bar, 0 to 1. Falls to 0 when the sound stops.</summary>
    public double Level(int bar) => Environment.TickCount64 - Interlocked.Read(ref _levelsAt) > 200 ? 0 : _levels[bar];

    private void StartCapture()
    {
        try
        {
            _sampleCount = 0;
            _capture = _output is null ? new() : new(_output);
            _capture.DataAvailable += OnSound;
            _capture.StartRecording();
        }
        catch (Exception) { StopCapture(); }
    }

    private void StopCapture()
    {
        if (_capture is not { } capture) return;
        _capture = null;
        capture.DataAvailable -= OnSound;
        try { capture.StopRecording(); capture.Dispose(); }
        catch (Exception) { /* Its device is already gone. */ }
    }

    private void OnSound(object? sender, WaveInEventArgs e)
    {
        var format = ((WasapiLoopbackCapture)sender!).WaveFormat;
        if (format.BitsPerSample != 32) return; // Windows mixes in 32-bit float.
        int frame = format.BlockAlign;
        for (int at = 0; at + frame <= e.BytesRecorded; at += frame)
        {
            float sum = 0;
            for (int c = 0; c < format.Channels; c++) sum += BitConverter.ToSingle(e.Buffer, at + c * 4);
            _samples[_sampleCount++] = sum / format.Channels;
            if (_sampleCount < FftSize) continue;
            _sampleCount = 0;
            Measure(format.SampleRate);
        }
    }

    private void Measure(int rate)
    {
        var bins = new Complex[FftSize];
        for (int i = 0; i < FftSize; i++) bins[i].X = (float)(_samples[i] * FastFourierTransform.HannWindow(i, FftSize));
        FastFourierTransform.FFT(true, FftPower, bins);

        for (int bar = 0; bar < _levels.Length; bar++)
        {
            int from = Math.Max(1, (int)(Edges[bar] * FftSize / rate));
            int to = Math.Min(FftSize / 2, Math.Max(from + 1, (int)(Edges[bar + 1] * FftSize / rate)));
            float loudest = 0;
            for (int i = from; i < to; i++)
                loudest = Math.Max(loudest, MathF.Sqrt(bins[i].X * bins[i].X + bins[i].Y * bins[i].Y));

            // Each bar is scaled to its own recent loudest moment, so quiet songs move too.
            _peaks[bar] = Math.Max(Math.Max(loudest, _peaks[bar] * 0.995f), 0.0005f);
            _levels[bar] = MathF.Pow(loudest / _peaks[bar], 0.7f);
        }
        Interlocked.Exchange(ref _levelsAt, Environment.TickCount64);
    }

    // ---- Devices ------------------------------------------------------------

    private void UseDefaultOutput()
    {
        StopCapture();
        if (_output is not null)
        {
            try { _output.AudioEndpointVolume.OnVolumeNotification -= OnVolume; _output.Dispose(); }
            catch (Exception) { }
            _output = null;
        }
        try
        {
            _output = _devices.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
            var endpoint = _output.AudioEndpointVolume;
            Volume = endpoint.MasterVolumeLevelScalar;
            Muted = endpoint.Mute;
            endpoint.OnVolumeNotification += OnVolume;
        }
        catch (Exception) { _output = null; /* No speakers at all. */ }
        if (_listening) StartCapture();
    }

    private void OnVolume(AudioVolumeNotificationData data) => ui.BeginInvoke(() =>
    {
        if (Math.Abs(Volume - data.MasterVolume) < 0.002 && Muted == data.Muted) return;
        Volume = data.MasterVolume;
        Muted = data.Muted;
        VolumeChanged?.Invoke();
    });

    void IMMNotificationClient.OnDefaultDeviceChanged(DataFlow flow, Role role, string id)
    {
        if (flow == DataFlow.Render && role == Role.Multimedia) ui.BeginInvoke(UseDefaultOutput);
    }

    void IMMNotificationClient.OnDeviceStateChanged(string id, DeviceState state) => ui.BeginInvoke(() =>
    {
        try
        {
            using var device = _devices.GetDevice(id);
            if (device.DataFlow == DataFlow.Render) DeviceChanged?.Invoke(device.FriendlyName, state == DeviceState.Active);
        }
        catch (Exception) { /* Removed before its name could be read. */ }
    });

    void IMMNotificationClient.OnDeviceAdded(string id) { }
    void IMMNotificationClient.OnDeviceRemoved(string id) { }
    void IMMNotificationClient.OnPropertyValueChanged(string id, PropertyKey key) { }

    public void Dispose()
    {
        StopCapture();
        try { _devices.UnregisterEndpointNotificationCallback(this); } catch (Exception) { }
    }
}
