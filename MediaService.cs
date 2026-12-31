using System.IO;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Windows.Media.Control;
using Session = Windows.Media.Control.GlobalSystemMediaTransportControlsSession;
using SessionManager = Windows.Media.Control.GlobalSystemMediaTransportControlsSessionManager;
using PlaybackStatus = Windows.Media.Control.GlobalSystemMediaTransportControlsSessionPlaybackStatus;

namespace Divi;

public sealed record Track(string Title, string Artist, BitmapSource? Art);

/// <summary>
/// Follows whatever Windows considers the current media session (Spotify,
/// browsers, most players). Event driven; <see cref="Changed"/> is always
/// raised on the UI thread.
/// </summary>
public sealed class MediaService(Dispatcher ui)
{
    private SessionManager? _manager;
    private Session? _session;
    private int _trackRequest;

    private TimeSpan _position;
    private DateTimeOffset _positionAt;
    private DateTimeOffset _playingSince;
    private double _rate = 1;

    public event Action? Changed;

    public Track? Track { get; private set; }
    public bool IsPlaying { get; private set; }
    public TimeSpan Duration { get; private set; }

    /// <summary>Players report position only now and then, so fill in the gaps.</summary>
    public TimeSpan Position
    {
        get
        {
            var now = _position;
            if (IsPlaying) now += (DateTimeOffset.Now - _positionAt) * _rate;
            if (now < TimeSpan.Zero) return TimeSpan.Zero;
            return Duration > TimeSpan.Zero && now > Duration ? Duration : now;
        }
    }

    public async Task StartAsync()
    {
        _manager = await SessionManager.RequestAsync();
        _manager.CurrentSessionChanged += (_, _) => ui.BeginInvoke(FollowCurrent);
        FollowCurrent();
    }

    public Task PlayPause() => Send(s => s.TryTogglePlayPauseAsync().AsTask());
    public Task Next() => Send(s => s.TrySkipNextAsync().AsTask());
    public Task Previous() => Send(s => s.TrySkipPreviousAsync().AsTask());

    public async Task Seek(TimeSpan to)
    {
#if DEBUG
        if (DemoSeeks is { } seeks)
        {
            seeks.Add(to);
            await Task.Delay(120); // As long as a player takes to answer.
        }
        else
#endif
        if (!await Send(s => s.TryChangePlaybackPositionAsync(to.Ticks).AsTask())) return;
        // Players can take seconds to report the new position, so show it right away.
        _position = to;
        _positionAt = DateTimeOffset.Now;
        Changed?.Invoke();
    }

    private async Task<bool> Send(Func<Session, Task<bool>> command)
    {
        if (_session is not { } session) return false;
        try { return await command(session); }
        catch (Exception) { return false; /* The player closed between the click and the call. */ }
    }

    private void FollowCurrent()
    {
        if (_session is { } old)
        {
            old.MediaPropertiesChanged -= OnProperties;
            old.PlaybackInfoChanged -= OnPlayback;
            old.TimelinePropertiesChanged -= OnTimeline;
        }

        _session = _manager?.GetCurrentSession();
        if (_session is null)
        {
            _trackRequest++;
            Track = null;
            IsPlaying = false;
            Duration = TimeSpan.Zero;
            Changed?.Invoke();
            return;
        }

        _session.MediaPropertiesChanged += OnProperties;
        _session.PlaybackInfoChanged += OnPlayback;
        _session.TimelinePropertiesChanged += OnTimeline;
        _playingSince = DateTimeOffset.MinValue;
        ReadTimeline();
        ReadPlayback();
        // Switching to a player that is already playing is not a resume.
        _playingSince = DateTimeOffset.MinValue;
        _ = ReadTrack();
    }

    private void OnProperties(Session s, MediaPropertiesChangedEventArgs e) => ui.BeginInvoke(() => { _ = ReadTrack(); });
    private void OnPlayback(Session s, PlaybackInfoChangedEventArgs e) => ui.BeginInvoke(ReadPlayback);
    private void OnTimeline(Session s, TimelinePropertiesChangedEventArgs e) => ui.BeginInvoke(ReadTimeline);

    private void ReadPlayback()
    {
        try
        {
            // Freeze the estimated position before the play state flips.
            _position = Position;
            _positionAt = DateTimeOffset.Now;

            var info = _session?.GetPlaybackInfo();
            bool was = IsPlaying;
            IsPlaying = info?.PlaybackStatus == PlaybackStatus.Playing;
            if (IsPlaying && !was) _playingSince = _positionAt;
            _rate = info?.PlaybackRate ?? 1;
        }
        catch (Exception) { IsPlaying = false; }
        Changed?.Invoke();
    }

    private void ReadTimeline()
    {
        try
        {
            if (_session?.GetTimelineProperties() is not { } t) return;
            Duration = t.EndTime - t.StartTime;
            _position = t.Position - t.StartTime;
            // Some players never fill this in; fall back to "just now".
            var now = DateTimeOffset.Now;
            var at = t.LastUpdatedTime.Year > 2000 && t.LastUpdatedTime <= now ? t.LastUpdatedTime : now;
            // After a resume, Spotify can resend the position it paused at, stamped with
            // the moment it paused. The song didn't move while paused, so count from the resume.
            if (IsPlaying && at < _playingSince) at = _playingSince;
            _positionAt = at;
        }
        catch (Exception) { Duration = TimeSpan.Zero; }
        Changed?.Invoke();
    }

    private async Task ReadTrack()
    {
        int request = ++_trackRequest;
        Track? track = null;
        try
        {
            if (_session is { } session && await session.TryGetMediaPropertiesAsync() is { } p
                && !string.IsNullOrWhiteSpace(p.Title))
            {
                track = new Track(p.Title, p.Artist ?? "", await LoadArt(p));
            }
        }
        catch (Exception) { /* Session went away while reading; treat as no track. */ }

        // A newer song change overtook this one while its artwork was loading.
        if (request != _trackRequest) return;
        bool hd = HdCoversOn?.Invoke() == true;
        // The same song read again keeps the sharp cover it already has, without a flash of the small one.
        if (hd && track is not null && _sharp is { } sharp && sharp.Title == track.Title && sharp.Artist == track.Artist && HdCovers.Wanted(track.Art))
            track = sharp;
        Track = track;
        Changed?.Invoke();
        if (hd && track is not null && !ReferenceEquals(track, _sharp) && HdCovers.Wanted(track.Art)) await Sharpen(track, request);
    }

    private static async Task<BitmapSource?> LoadArt(GlobalSystemMediaTransportControlsSessionMediaProperties p)
    {
        if (p.Thumbnail is null) return null;
        try
        {
            using var source = await p.Thumbnail.OpenReadAsync();
            using var copy = new MemoryStream();
            await source.AsStreamForRead().CopyToAsync(copy);
            // At the size the player gives: the full-screen lyrics show the cover 520 pixels wide.
            return HdCovers.Picture(copy.ToArray());
        }
        catch (Exception) { return null; }
    }

    /// <summary>Whether to look for sharper covers online. Set by the island from its settings.</summary>
    public Func<bool>? HdCoversOn { get; set; }
    private Track? _sharp;

    /// <summary>Reads the song again, after the HD covers switch changed.</summary>
    public void Refresh() => _ = ReadTrack();

    private async Task Sharpen(Track track, int request)
    {
        var art = await Task.Run(() => HdCovers.Find(track.Title, track.Artist));
        if (art is null || request != _trackRequest) return;
        _sharp = track with { Art = art };
        Track = _sharp;
        Changed?.Invoke();
    }

#if DEBUG
    /// <summary>For tests: jumps of the example song are noted here, and no player is asked.</summary>
    internal List<TimeSpan>? DemoSeeks;

    public void ClearDemo()
    {
        Track = null;
        IsPlaying = false;
        Duration = TimeSpan.Zero;
        Changed?.Invoke();
    }

    /// <summary>Example data for screenshots, so real listening is never captured.</summary>
    public void LoadDemo(BitmapSource? art, string title = "Example Song", string artist = "Example Artist", double seconds = 204)
    {
        Track = new Track(title, artist, art);
        IsPlaying = true;
        Duration = TimeSpan.FromSeconds(seconds);
        _position = TimeSpan.FromSeconds(78);
        _positionAt = DateTimeOffset.Now;
        Changed?.Invoke();
    }

    /// <summary>For tests: the example song pauses or plays.</summary>
    public void DemoPlaying(bool playing)
    {
        _position = Position;
        _positionAt = DateTimeOffset.Now;
        IsPlaying = playing;
        Changed?.Invoke();
    }
#endif
}
