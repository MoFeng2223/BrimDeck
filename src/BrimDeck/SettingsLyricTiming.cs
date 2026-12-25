using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using BrimDeck.Core;

namespace BrimDeck;

// How far a player's lyrics are moved (LyricLeads), on the player's page: the seconds, and under them the lines the panel shows now
// while this player's song plays, so a change is seen at once.
public sealed partial class SettingsWindow
{
    private static string LeadText(double seconds)
    {
        string amount = Math.Abs(seconds).ToString("0.##", CultureInfo.InvariantCulture);
        return seconds > 0 ? Loc.T($"提前 {amount} 秒", $"{amount} s earlier") : seconds < 0 ? Loc.T($"延后 {amount} 秒", $"{amount} s later") : Loc.T("0 秒", "0 s");
    }

    // The rows whose player reports no progress to time lyrics by (LyricLive).
    private readonly HashSet<string> _untimedLeads = [];
    // name: the player's. plays: whether a song is this player's.
    private RowSpec LeadRow(string id, string name, Func<DeckSettings, double> get, Action<DeckSettings, double> set, Func<MediaTrack, bool> plays)
    {
        string title = Loc.T("歌词时间", "Lyrics timing");
        LyricLive? live = null;
        return new RowSpec(id, title)
        {
            Value = Bind(get, (s, seconds) => set(s, LyricLeads.Clamp(seconds))), OptionText = now => LeadText((double)now!),
            Control = row =>
            {
                var control = ScaleControl(title, -LyricLeads.Limit, LyricLeads.Limit, LyricLeads.Step, Loc.T("秒", "s"), () => get(S), now => { SetRow(row, now); live?.Update(); });
                // The mark of 0 stands out past the knob, which would cover it at a few tenths of a second.
                if (((Panel)control.Element).Children.OfType<Slider>().First() is { } slider) slider.Loaded += (_, _) => { if (slider.Template?.FindName("CenterTick", slider) is FrameworkElement tick) tick.Height = 18; };
                return control;
            }
        }
            .Help(Loc.T("正数让歌词提前出现，负数让歌词延后出现。对这个播放器的所有歌曲生效，不改变播放进度。", "Positive numbers show the lyrics earlier, negative numbers later. It applies to every song of this player and does not move the playback."))
            .Refresh(DeckRefresh.LyricLead).NotSearched()
            .Need(s => s.MusicPage || s.ShowsMusic(s.Style) && s.MusicText == CompactMusicText.Lyrics, InPanel(DeckPage.Music), Loc.T("展开和收起时都没有显示歌词", "Lyrics show neither when expanded nor when collapsed"))
            .Need(_ => !_untimedLeads.Contains(id), null, Loc.T("这个播放器没有提供播放进度，歌词不能随歌曲滚动，调整后不会生效。", "This player does not report its progress, so its lyrics cannot follow the song and this setting has no effect."))
            .Body(() => live = new LyricLive(this, name, plays, untimed => { if (untimed ? _untimedLeads.Add(id) : _untimedLeads.Remove(id)) RefreshRows(); }), ofValue: false);
    }

    // The players' songs as they are now. The rendering of this page for checking puts its own in their place.
    internal Func<IReadOnlyList<MediaTrack>>? PlayingTracks;
    // Whether lyrics show anywhere: on the music page or in the collapsed row.
    private bool LyricsShown => S.MusicPage && S.LyricsEnabled || S.ShowsMusic(S.Style) && S.MusicText == CompactMusicText.Lyrics;

    // The line of this player's song as it is now, with its sweep, between the ones before and after it, and how far the song is. While
    // the panel shows this player it is the panel's own line (MainWindow.CurrentLyricNow), so it is what the setting changes. Several
    // players may play at once and the panel shows one of them; the others' lyrics are looked up here.
    private sealed class LyricLive : Border
    {
        private readonly SettingsWindow _window;
        private readonly Func<MediaTrack, bool> _plays;
        private readonly Action<bool> _untimedChanged;
        private readonly MusicMarquee _line;
        private readonly TextBlock _song, _previous, _next, _hint;
        private readonly FrameworkElement _lines;
        private readonly ColumnDefinition _played = new(), _rest = new();
        private readonly string _none;
        private bool _untimed;
        // Since when this song has had no line to show: a new song's lyrics take a moment to be found.
        private (string Song, long At) _without;
        // The lyrics looked up here: for which song, since when it is known, and when to look again (none yet: the player may
        // still write its own, or the PC is offline).
        private Lyrics _lyrics = Lyrics.Empty;
        private LyricHold _hold = new();
        private string _key = "";
        private MediaTrack? _track;
        private double _lead;
        private DateTimeOffset _since, _again = DateTimeOffset.MaxValue;
        private CancellationTokenSource? _request;

        public LyricLive(SettingsWindow window, string player, Func<MediaTrack, bool> plays, Action<bool> untimedChanged)
        {
            _window = window; _plays = plays; _untimedChanged = untimedChanged;
            _none = Loc.T($"播放{(player[0] < 128 ? " " : "")}{player}{(player[^1] < 128 ? " " : "")}中的歌曲时，这里显示当前歌词，调整后立即变化。", $"While {player} plays a song, its lyrics show here and follow each change.");
            CornerRadius = new CornerRadius(8); Padding = new Thickness(14, 10, 14, 13); Margin = new Thickness(0, 6, 0, 6); Background = UI.Brush(window._palette.Inset);
            TextBlock Words(double size, string color) { var words = window.TextLine("", size, color); words.TextTrimming = TextTrimming.CharacterEllipsis; words.VerticalAlignment = VerticalAlignment.Center; return words; }
            var title = Words(12, window.TextSecondary); title.Text = Loc.T("正在播放的歌词", "Lyrics now");
            _song = Words(12, window.TextSecondary); _song.HorizontalAlignment = HorizontalAlignment.Right; _song.Margin = new Thickness(24, 0, 0, 0);
            var head = new Grid { Margin = new Thickness(0, 0, 0, 6) }; head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); head.ColumnDefinitions.Add(new ColumnDefinition());
            head.Children.Add(title); Grid.SetColumn(_song, 1); head.Children.Add(_song);
            _previous = Words(13, window.TextTertiary); _next = Words(13, window.TextTertiary);
            _line = new MusicMarquee { FontSize = 13, CenterWhenFits = false, ScrollAllowed = false, FontWeight = FontWeights.SemiBold, Backdrop = (Color)ColorConverter.ConvertFromString(window._palette.Inset), Foreground = UI.Brush(window.TextPrimary) };
            var lines = new Grid(); foreach (var part in new FrameworkElement[] { _previous, _line, _next }) { lines.RowDefinitions.Add(new RowDefinition { Height = new GridLength(24) }); Grid.SetRow(part, lines.Children.Count); lines.Children.Add(part); }
            _lines = lines;
            _hint = window.TextLine("", 12.5, window.TextSecondary); _hint.TextWrapping = TextWrapping.Wrap; _hint.VerticalAlignment = VerticalAlignment.Center;
            // The lines or the hint, in the same place: the box keeps its height.
            var middle = new Grid { Height = 72 }; middle.Children.Add(lines); middle.Children.Add(_hint);
            var bar = new Grid { Height = 3, Margin = new Thickness(0, 9, 0, 0) }; bar.ColumnDefinitions.Add(_played); bar.ColumnDefinitions.Add(_rest);
            var track = new Rectangle { RadiusX = 1.5, RadiusY = 1.5 }; track.SetResourceReference(Shape.FillProperty, "SettingsTrackBrush"); Grid.SetColumnSpan(track, 2); bar.Children.Add(track);
            var played = new Rectangle { RadiusX = 1.5, RadiusY = 1.5 }; played.SetResourceReference(Shape.FillProperty, "SettingsSliderAccent"); bar.Children.Add(played);
            var stack = new StackPanel(); stack.Children.Add(head); stack.Children.Add(middle); stack.Children.Add(bar); Child = stack;
            Show(null);
            Loaded += (_, _) => { window._app.MediaChanged -= Changed; window._app.MediaChanged += Changed; Update(); };
            Unloaded += (_, _) => { window._app.MediaChanged -= Changed; RowFrames.Stop(this); Forget(); if (_untimed) { _untimed = false; _untimedChanged(false); } };
        }
        // The panel takes a change of the media first: its handler may run after this one.
        private void Changed() => Dispatcher.BeginInvoke(Update);
        public void Update()
        {
            if (IsLoaded && Follow()) RowFrames.Start(this, _ => IsLoaded && Follow(), static _ => 30);
            else RowFrames.Stop(this);
        }
        // Takes the line as it is now; true while the song plays, when it goes on changing, and until it is known that it has none.
        private bool Follow()
        {
            var now = _window._app.Deck?.CurrentLyricNow();
            if (now is { } shownNow && _plays(shownNow.Track)) Forget(); else now = Own();
            bool untimed = now is { Untimed: true };
            Show(now);
            if (untimed != _untimed) { _untimed = untimed; _untimedChanged(untimed); }
            return now is { Track.State: Core.MediaState.Playing } || now is { Untimed: false, Line.Length: 0 } && _hint.Text.Length == 0;
        }
        private void Show(MainWindow.LyricNow? now)
        {
            // What stands in the way is said over it by the row itself.
            Visibility = now is { Untimed: true } ? Visibility.Collapsed : Visibility.Visible;
            string song = now?.Track.CaptionFor(_window.S.MusicCaptionOrder) ?? "";
            if (_song.Text != song) _song.Text = song;
            bool shown = now is { Line.Length: > 0 };
            _lines.Visibility = shown ? Visibility.Visible : Visibility.Collapsed;
            if (shown && now is { } lyric)
            {
                _without = default;
                _line.Text = lyric.Line; _line.Karaoke(lyric.Words, lyric.Sweep);
                if (_previous.Text != lyric.Previous) _previous.Text = lyric.Previous;
                if (_next.Text != lyric.Next) _next.Text = lyric.Next;
            }
            else if (now is not null && _without.Song != song) _without = (song, Environment.TickCount64);
            string hint = shown ? "" : now is null ? _none : Environment.TickCount64 - _without.At < 3000 ? "" : Loc.T("这首歌没有可以随播放进度滚动的歌词。", "This song has no lyrics that follow the playback.");
            if (_hint.Text != hint) _hint.Text = hint;
            double all = now?.Track.Duration.TotalSeconds ?? 0, part = all > 0 ? Math.Clamp(now!.Value.Position.TotalSeconds / all, 0, 1) : 0;
            _played.Width = new GridLength(part, GridUnitType.Star); _rest.Width = new GridLength(1 - part, GridUnitType.Star);
        }
        private void Forget()
        {
            _request?.Cancel(); _request?.Dispose(); _request = null;
            _lyrics = Lyrics.Empty; _key = ""; _again = DateTimeOffset.MaxValue;
        }
        // The song this player plays while the panel shows another player's, by the position the player reports.
        private MainWindow.LyricNow? Own()
        {
            var tracks = _window.PlayingTracks?.Invoke() ?? _window._app.Media?.Tracks ?? [];
            var track = tracks.Where(song => song.State != Core.MediaState.Stopped && _plays(song)).OrderByDescending(song => song.State == Core.MediaState.Playing).FirstOrDefault();
            if (track is null || !_window.LyricsShown) { Forget(); return null; }
            var now = DateTimeOffset.UtcNow;
            string key = string.Join("\n", track.Id, track.SongKey, track.SongId, track.EmbeddedLyrics);
            // An artist or album that comes later leaves the song's lyrics as they are.
            if (key != _key && _lyrics.Lines.Count > 0 && _track is { } known && MediaRouting.OnlyDetailsFilled(known, track)) _key = key;
            if (key != _key) { Forget(); _key = key; _since = now; LookUp(track); }
            else if (now >= _again) LookUp(track);
            _track = track;
            double lead = LyricLeads.For(_window.S, track);
            // As in the panel, a new lead starts a new hold (MainWindow.RefreshLyricLead).
            if (lead != _lead) { _lead = lead; _hold = new(); }
            // KuGou's estimated position is kept for the panel's song alone (KugouLyricClock), so without full control its line waits
            // until the panel shows it.
            bool untimed = !track.HasTimeline && !track.IsKugou && now - _since >= MusicTimelineHold.PendingHold;
            if (!_lyrics.CanSynchronize(track) || _lyrics.Lines.Count == 0 || _lyrics.QqPreview && track.IsQqMusic && _lyrics.QqPreviewStart is null)
                return new(track, untimed, "", null, default, track.Position(now));
            var (words, sweep) = _lyrics.Karaoke(track, now, _hold, _window.S.MusicSimulatedKaraoke, lead);
            var (previous, line, next) = _lyrics.At(track, now, _hold, lead);
            return new(track, false, line, words, sweep, track.Position(now), previous, next);
        }
        private async void LookUp(MediaTrack track)
        {
            _again = DateTimeOffset.MaxValue;
            _request?.Cancel(); _request?.Dispose();
            var request = _request = CancellationTokenSource.CreateLinkedTokenSource(_window._app.Lifetime.Token);
            Lyrics found;
            // Off the window's thread: the local lyrics may be busy reading a folder.
            try { found = await Task.Run(() => _window._app.Lyrics.FindAsync(track, true, request.Token)); }
            catch (OperationCanceledException) { return; }
            // Asked again as for a PC that is offline: the row is no place to tell a failed lookup.
            catch (Exception) { found = Lyrics.Empty with { Offline = true }; }
            if (!ReferenceEquals(request, _request)) return;
            _lyrics = found; _hold = new();
            if (found.Lines.Count == 0 && !found.Instrumental && (found.Offline || track.IsAppleMusic || track.IsKugou)) _again = DateTimeOffset.UtcNow.AddSeconds(10);
            Update();
        }
    }
}
