using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Threading;

namespace Divi;

/// <summary>Lyrics on the music page, in place of the cover, the names and the buttons.</summary>
public partial class MainWindow
{
    private enum LyricsState { Unknown, Looking, Found, None, NoConnection }

    /// <summary>Lines change a little early, so that they can be read in time.</summary>
    private static readonly TimeSpan Early = TimeSpan.FromSeconds(0.25);

    private readonly LyricsFinder _finder = new();
    private readonly DispatcherTimer _lyricsTimer = new(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(60) };
    private LyricsState _lyricsState;
    private string _lyricsFor = "";
    private bool _askLyrics, _lyricsInView;
    private SongLyrics? _lyrics;
    /// <summary>Lets a test look songs up although its music is made up.</summary>
    internal bool DemoOnline { get; set; }

    private void BuildLyrics()
    {
        _lyricsTimer.Tick += (_, _) => Words.Follow(Media.Position + Early);
        // A moment after the line starts, or its neighbour would still be the one that is sung.
        Words.Picked += async at => { await Media.Seek(at + TimeSpan.FromMilliseconds(20)); Words.Follow(Media.Position + Early); };
    }

    /// <summary>Called whenever anything about the song or the open page changed.</summary>
    private void UpdateLyrics()
    {
        bool here = (_open && _view == PlayerView || _screen is not null) && Media.Track is not null;
        if (_settings.Lyrics && here && (!IsDemo || DemoOnline)) _ = LookUp(Media.Track!);
        if (!_settings.Lyrics) (_lyricsState, _lyricsFor) = (LyricsState.Unknown, "");
        if (!here) _askLyrics = false;
        ShowLyrics();
    }

    private async Task LookUp(Track track)
    {
        string song = $"{track.Title}\n{track.Artist}\n{Media.Duration.TotalSeconds:F0}";
        if (song == _lyricsFor) return;
        _lyricsFor = song;
        _lyricsState = LyricsState.Looking;
        // A player tells the new name and the new length one after the other, and songs get skipped.
        await Task.Delay(500);
        if (song != _lyricsFor) return;
        LyricsState state;
        try
        {
            var found = await _finder.Find(track.Title, track.Artist, Media.Duration);
            if (song != _lyricsFor) return;
            if (found is not null) ShowWords(found);
            state = found is null ? LyricsState.None : LyricsState.Found;
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException or InvalidOperationException) { state = LyricsState.NoConnection; }
        if (song != _lyricsFor) return;
        _lyricsState = state;
        ShowLyrics();
    }

    private void ShowWords(SongLyrics lyrics)
    {
        _lyrics = lyrics;
        Words.Show(lyrics.Original is { } own && _settings.LyricsOriginal ? own : lyrics.Lines, lyrics.Timed);
        Words.Follow(Media.Position + Early, jump: true);
        _screen?.ShowWords(lyrics.Original is { } shown && _settings.LyricsOriginal ? shown : lyrics.Lines, lyrics.Timed);
    }

    private void ShowLyrics()
    {
        bool words = _settings.Lyrics && _settings.LyricsShown && _lyricsState == LyricsState.Found, instead = words || _askLyrics;
        _lyricsTimer.IsEnabled = words && _open && _view == PlayerView;
        if (_lyricsTimer.IsEnabled && !_lyricsInView) Words.Follow(Media.Position + Early, jump: true);
        _lyricsInView = _lyricsTimer.IsEnabled;

        Swap(SongSide, !instead);
        Swap(Words, words && !_askLyrics);
        Swap(LyricsAsk, _askLyrics);
        bool letters = words && !_askLyrics && _lyrics?.Original is not null;
        Swap(LettersButton, letters);
        Swap(FullButton, words && !_askLyrics);
        FullButton.Margin = new(0, letters ? 76 : 38, 0, 0);
        _screen?.Say(!_settings.Lyrics ? "Lyrics are turned off. Turn them on with the lyrics button in the island." : _lyricsState switch
        {
            LyricsState.Found => null,
            LyricsState.None => "No lyrics for this song",
            LyricsState.NoConnection => "Lyrics are not reachable right now",
            _ => Media.Track is null ? "Nothing is playing" : "Looking for lyrics…",
        });
        _screen?.ShowLetters(_settings.Lyrics && _lyricsState == LyricsState.Found && _lyrics?.Original is not null, _settings.LyricsOriginal);
        LettersButton.ToolTip = _settings.LyricsOriginal ? "Show in English letters" : "Show the original letters";

        LyricsButton.IsEnabled = instead || _lyricsState is not (LyricsState.None or LyricsState.Looking);
        Light(LyricsButton, words && !_askLyrics);
        Light(LettersButton, !_settings.LyricsOriginal);
        LyricsButton.ToolTip = instead ? "Back to the buttons" : _lyricsState switch
        {
            LyricsState.Looking => "Looking for lyrics",
            LyricsState.None => "No lyrics for this song",
            LyricsState.NoConnection => "Lyrics are not reachable. Click to try again.",
            _ => "Lyrics",
        };
    }

    /// <summary>White light around the icon while it is on, dim while it is off.</summary>
    private static void Light(Button button, bool on)
    {
        var icon = (UIElement)button.Content;
        button.Tag = on;
        if (WithoutGlow(icon, on, button)) return;
        if (icon.Effect is not DropShadowEffect glow) icon.Effect = glow = new() { Color = Colors.White, ShadowDepth = 0, BlurRadius = 14, Opacity = 0 };
        var time = TimeSpan.FromMilliseconds(180);
        glow.BeginAnimation(DropShadowEffect.OpacityProperty, new DoubleAnimation(on ? 1 : 0, time));
        icon.BeginAnimation(OpacityProperty, new DoubleAnimation(on ? 1 : !button.IsEnabled ? 0.22 : button.IsMouseOver ? 0.85 : 0.55, time));
    }

    /// <summary>In light mode it is only brighter, without the light around it.</summary>
    private static bool WithoutGlow(UIElement icon, bool on, Button button)
    {
        if (!LightMode.Now) return false;
        icon.BeginAnimation(OpacityProperty, null);
        icon.Opacity = on ? 1 : !button.IsEnabled ? 0.22 : button.IsMouseOver ? 0.85 : 0.55;
        return true;
    }

    private void Light_Mouse(object sender, System.Windows.Input.MouseEventArgs e) => Light((Button)sender, ((Button)sender).Tag is true);

    private static void Swap(UIElement element, bool show)
    {
        if (element.IsHitTestVisible == show && (element.Visibility == Visibility.Visible) == show) return;
        Fade(element, show ? 1 : 0, show ? 220 : 110, show ? 80 : 0);
    }

    private void Lyrics_Click(object sender, RoutedEventArgs e)
    {
        if (_askLyrics) _askLyrics = false;
        else if (!_settings.Lyrics) _askLyrics = true;
        else if (_lyricsState == LyricsState.NoConnection)
        {
            _settings.LyricsShown = true;
            _lyricsFor = "";
            UpdateLyrics();
            return;
        }
        else _settings.LyricsShown = !_settings.LyricsShown;
        ShowLyrics();
    }

    // ---- Full screen ---------------------------------------------------------

    private LyricsScreen? _screen;

    /// <summary>The full-screen lyrics are in front: the island steps aside, as for a fullscreen app.</summary>
    private bool _screenInFront;

    private void FullLyrics_Click(object sender, RoutedEventArgs e) => OpenLyricsScreen();

    internal void OpenLyricsScreen()
    {
        if (_screen is not null) { _screen.Activate(); return; }
        var screen = _screen = new LyricsScreen(Media);
        screen.Front += front =>
        {
            _screenInFront = front;
            UpdateIsland();
        };
        screen.OtherLetters += SwapLetters;
        screen.Closed += (_, _) =>
        {
            if (_screen != screen) return;
            _screen = null;
            _screenInFront = false;
            Tidy.Soon();
            UpdateIsland();
            UpdateLyrics();
        };
        SetOpen(false);
        if (_lyrics is { } lyrics && _lyricsState == LyricsState.Found)
            screen.ShowWords(lyrics.Original is { } own && _settings.LyricsOriginal ? own : lyrics.Lines, lyrics.Timed);
        screen.Show();
        UpdateLyrics();
    }

    private void Letters_Click(object sender, RoutedEventArgs e) => SwapLetters();

    private void SwapLetters()
    {
        _settings.LyricsOriginal = !_settings.LyricsOriginal;
        if (_lyrics is { } lyrics) ShowWords(lyrics);
        ShowLyrics();
    }

    private void LyricsYes_Click(object sender, RoutedEventArgs e)
    {
        _askLyrics = false;
        _settings.LyricsShown = true;
        _settings.Lyrics = true; // Saving and looking follow from the setting.
        UpdateLyrics();
    }

    private void LyricsNo_Click(object sender, RoutedEventArgs e)
    {
        _askLyrics = false;
        ShowLyrics();
    }

#if DEBUG
    internal LyricsScreen? Screen => _screen;

    internal string LyricsNow => $"{_lyricsState}, {(_askLyrics ? "question" : _lyricsInView ? "lyrics" : "buttons")}, song side {SongSide.Visibility}, words {Words.Visibility}, button {(LyricsButton.IsEnabled ? "on" : "off")}, Aa {(LettersButton.IsHitTestVisible ? Words.EnglishPart > 0.9 ? "English letters" : "original" : "hidden")}";

    /// <summary>Example lines for pictures. Nothing is looked up in demos.</summary>
    internal void DemoLyrics(SongLyrics? lyrics, bool ask = false)
    {
        (_settings.Lyrics, _settings.LyricsShown, _askLyrics) = (!ask, true, ask);
        if (lyrics is not null) ShowWords(lyrics);
        _lyricsState = lyrics is null ? LyricsState.None : LyricsState.Found;
        ShowLyrics();
    }
#endif
}
