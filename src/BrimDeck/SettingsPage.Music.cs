using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using BrimDeck.Core;

namespace BrimDeck;

// "音乐": what shows of the music on the collapsed island and in the expanded panel, lyrics, the equalizer, the players
// (SettingsPage.Music.Players.cs) and the gestures on the music page. Below it: the local lyrics (SettingsLocalLyrics.cs) and a page
// for each player.
public sealed partial class SettingsWindow
{
    private PageSpec MusicPage()
    {
        string collapsed = Loc.T("收起时", "Collapsed"), expanded = Loc.T("展开时", "Expanded"), equalizer = Loc.T("律动条", "Equalizer");
        RowSpec Bar(RowSpec row) => NeedsBar(row, CompactPart.Music);
        RowSpec Panel(RowSpec row) => NeedsPanel(row, DeckPage.Music);
        // The room follows the words only where the island's own width does (CompactAutoWidth), under the row of the style in use.
        RowSpec Follows(string id, CompactMusicText text, string title, Func<DeckSettings, bool> get, Action<DeckSettings, bool> set)
        {
            static bool Fits(DeckSettings s) => s.NotchAutoWidth || s.CapsuleAutoWidth;
            string first = Loc.T("需要先为刘海或胶囊开启“自适应宽度”", "Turn on Fit width to content for the notch or the capsule first");
            return Bar(SwitchRow(id, title, get, set)).Under().Demo("fit").ShowIf(s => s.MusicText == text, "mText")
                .Need(s => s.Style == CompactStyle.Capsule || Fits(s), "nAuto", first).Need(s => s.Style != CompactStyle.Capsule || Fits(s), "cAuto", first);
        }
        RowSpec Gesture(string id, string title, Func<DeckSettings, MusicGestureAction> get, Action<DeckSettings, MusicGestureAction> set)
            => Panel(ListRow(id, title, [.. Enum.GetValues<MusicGestureAction>().Select(action => (action, GestureName(action)))], get, set));
        ClockColor[] colors = [ClockColor.White, ClockColor.Amber, ClockColor.Cyan, ClockColor.Pink, ClockColor.Lime, ClockColor.Cover, ClockColor.Custom];
        return new()
        {
            Id = SettingsPage.Music, Title = Loc.T("音乐", "Music"), Group = FeaturesGroup,
            Icon = "M6 12.5V3L14 1.5V11M6 12.5A2 2 0 1 1 2 12.5A2 2 0 1 1 6 12.5M14 11A2 2 0 1 1 10 11A2 2 0 1 1 14 11",
            Words = ["歌词", "播放器", "网易云", "QQ 音乐", "律动", "播放", "lyrics", "players", "equalizer"],
            Feature = SettingsPage.Music, Keeps = Loc.T("恢复默认不会移除本地歌词文件夹。", "Restoring the defaults does not remove the local lyric folders."),
            Entered = MusicEntered, Left = MusicLeft,
            Sections =
            [
                new()
                {
                    Id = "compact", Title = collapsed, Words = ["刘海", "胶囊", "收起外观", "notch", "capsule"],
                    Rows =
                    [
                        Bar(ChoiceRow("mText", Loc.T("显示文字", "Text"), [(CompactMusicText.None, Loc.T("不显示", "None")), (CompactMusicText.Title, Loc.T("歌名", "Title")), (CompactMusicText.Lyrics, Loc.T("歌词", "Lyrics"))],
                            s => s.MusicText, (s, v) => s.MusicText = v)).Words("中间文字", "灵动岛歌词", "刘海歌词", "middle text"),
                        Follows("mFitTitle", CompactMusicText.Title, Loc.T("宽度随歌名变化", "Width follows the title"), s => s.MusicTitleAutoWidth, (s, v) => s.MusicTitleAutoWidth = v)
                            .Words("歌名区域随歌名长度变化", "title area follows the title length"),
                        Follows("mFitLyrics", CompactMusicText.Lyrics, Loc.T("宽度随歌词变化", "Width follows the lyrics"), s => s.MusicLyricAutoWidth, (s, v) => s.MusicLyricAutoWidth = v)
                            .Words("歌词区域随歌词长度变化", "lyric area follows the line length"),
                        Bar(SwitchRow("mInstrumental", Loc.T("纯音乐时显示歌名", "Show the title for instrumentals"), s => s.MusicInstrumentalTitle, (s, v) => s.MusicInstrumentalTitle = v)).Refresh(DeckRefresh.InstrumentalTitle).Under()
                            .Need(s => s.MusicText == CompactMusicText.Lyrics, "mText", Loc.T("只在显示歌词时有效", "Only while lyrics are shown"))
                            .Help(Loc.T("根据歌词内容推断是否为纯音乐，可能判断错误。", "Whether a song is an instrumental is inferred from its lyrics and can be wrong.")),
                        Bar(SwitchRow("mCover", Loc.T("显示封面", "Show cover"), s => s.MusicCompactCover, (s, v) => s.MusicCompactCover = v)).Kind(collapsed),
                        Bar(BackdropRow("mBack", inPanel: false, s => s.MusicCompactBackdrop, (s, v) => s.MusicCompactBackdrop = v)).Kind(collapsed),
                        Bar(ChoiceRow("mPaused", Loc.T("暂停时隐藏", "Hide while paused"), [(PausedMusicHide.None, Loc.T("不隐藏", "Nothing")), (PausedMusicHide.Text, Loc.T("文字", "Text")), (PausedMusicHide.Cover, Loc.T("封面", "Cover")), (PausedMusicHide.Both, Loc.T("全部", "Both"))],
                            s => s.MusicPausedHide, (s, v) => s.MusicPausedHide = v))
                            .Help(Loc.T("“全部”指文字和封面，不包括律动条。恢复播放后重新显示。", "“Both” means the text and the cover, not the equalizer. They come back when playback resumes.")),
                        SwitchRow("mNotice", Loc.T("切歌时短暂显示歌名", "Briefly show the title on a track change"), s => s.MusicTrackNotice, (s, v) => s.MusicTrackNotice = v).Refresh(DeckRefresh.None).Words("切歌提示", "track change notice")
                            .Help(Loc.T("切歌时，歌名和歌手像通知一样显示在岛上。指示条形态不显示文字。", "On a track change the title and artist show on the island, as a notice does. The indicator shows no words.")),
                        ChoiceRow("mNoticePart", Loc.T("切歌提示的位置", "Track change shows in"), [(false, Loc.T("整个岛", "Whole island")), (true, Loc.T("音乐区域", "Music area"))], s => s.MusicTrackNoticeInPart, (s, v) => s.MusicTrackNoticeInPart = v)
                            .Refresh(DeckRefresh.None).Under().Need(s => s.MusicTrackNotice, "mNotice").Demo("track").Words("切歌提示位置")
                            .Help(Loc.T("选择“音乐区域”时，即使没有显示文字，切歌时也会在音乐区域显示几秒歌名和歌手，随后恢复原样。收起时没有显示音乐，提示会显示在整个岛上。",
                                "With Music area, the title and artist show there for a few seconds even while no text is shown. If music does not show while collapsed, the notice uses the whole island."))
                    ]
                },
                new()
                {
                    Id = "expanded", Title = expanded, Words = ["音乐页", "music page"],
                    Rows =
                    [
                        Panel(SwitchRow("mpCover", Loc.T("显示封面", "Show cover"), s => s.MusicPageCover, (s, v) => s.MusicPageCover = v)).Refresh(DeckRefresh.MusicPage).Kind(expanded),
                        Panel(SwitchRow("mpLyrics", Loc.T("显示歌词", "Show lyrics"), s => s.LyricsEnabled, (s, v) => s.LyricsEnabled = v)).Refresh(DeckRefresh.MusicPage),
                        Panel(LayoutRow()),
                        Panel(ColorRow("mLyricColor", Loc.T("当前歌词颜色", "Current lyric color"), colors, () => UI.Brush(PanelTheme.Hex("textPrimary")), s => s.MusicLyricColor, (s, v) => s.MusicLyricColor = v,
                            s => s.MusicLyricCustomColor, (s, v) => s.MusicLyricCustomColor = v)).Refresh(DeckRefresh.MusicPage).Need(s => s.LyricsEnabled, "mpLyrics"),
                        Panel(BackdropRow("mpBack", inPanel: true, s => s.MusicBackdrop, (s, v) => s.MusicBackdrop = v)).Refresh(DeckRefresh.MusicPage).Kind(expanded)
                    ]
                },
                new()
                {
                    Id = "lyrics", Title = Loc.T("歌词", "Lyrics"), Words = ["逐字", "卡拉 OK", "翻译", "karaoke"],
                    Rows =
                    [
                        SwitchRow("karaoke", Loc.T("模拟逐字高亮", "Simulate word highlighting"), s => s.MusicSimulatedKaraoke, (s, v) => s.MusicSimulatedKaraoke = v).Refresh(DeckRefresh.MusicPage).Demo("karaoke")
                            .Help(Loc.T("歌词没有逐字时间时，估算进度让歌词逐字亮起，可能与演唱不同步。展开和收起时都适用。", "Lights up lyrics without word timings word by word, from an estimate that may not match the vocals. Applies when expanded and collapsed.")),
                        ChoiceRow("caption", Loc.T("歌名顺序", "Title order"), [(MusicCaptionOrder.TitleArtist, Loc.T("歌名 · 歌手", "Title · Artist")), (MusicCaptionOrder.ArtistTitle, Loc.T("歌手 · 歌名", "Artist · Title"))],
                            s => s.MusicCaptionOrder, (s, v) => s.MusicCaptionOrder = v).Words("歌名与歌手顺序", "title and artist order"),
                        OpenRow("localLyrics", Loc.T("本地歌词", "Local lyrics"), () => new(SettingsPage.Music, "lyrics", LocalLyricsSub), LyricFoldersText).Words("lrc", "krc", "qrc", "ttml", "歌词文件夹", "lyric folders")
                    ]
                },
                new()
                {
                    Id = "eq", Title = equalizer, Words = ["频谱", "跳动", "音频条", "spectrum", "bars"],
                    Rows =
                    [
                        NeedsBar(ChoiceRow("eqAlways", Loc.T("收起时何时显示", "Shown while collapsed"), [(false, Loc.T("播放音乐时", "While music plays")), (true, Loc.T("始终显示", "Always"))], s => s.EqualizerAlways, (s, v) => s.EqualizerAlways = v), CompactPart.Equalizer)
                            .Words("收起时律动条显示时机").Help(Loc.T("始终显示时，没有音乐播放也会显示，读取系统的全部声音。", "When always shown, it also shows while no music plays, reading all system sound.")),
                        NeedsBar(ScaleRow("eqBars", Loc.T("收起时的条数", "Bars while collapsed"), s => s.EqualizerBars, (s, v) => s.EqualizerBars = (int)v, CompactMusicLayout.MinimumBars, CompactMusicLayout.MaximumBars, 1, Loc.T("根", "bars")), CompactPart.Equalizer)
                            .Words("收起时律动条长度", "collapsed equalizer length"),
                        Panel(ScaleRow("eqBarsPage", Loc.T("展开时的条数", "Bars while expanded"), s => s.MusicEqualizerBars, (s, v) => s.MusicEqualizerBars = (int)v, CompactMusicLayout.MinimumBars, CompactMusicLayout.MaximumBars, 1, Loc.T("根", "bars")))
                            .Refresh(DeckRefresh.MusicPage).Words("展开时律动条长度", "expanded equalizer length"),
                        ChoiceRow("eqMode", Loc.T("律动方式", "Movement"), [(EqualizerMode.Flow, Loc.T("流动", "Flow")), (EqualizerMode.Spectrum, Loc.T("频谱", "Spectrum"))], s => s.EqualizerMode, (s, v) => s.EqualizerMode = v).Demo("eq").Words("equalizer mode")
                            .Help(Loc.T("流动：声音的起伏从左流到右。\n频谱：每根条显示一段音高，左低右高。", "Flow: the rise and fall of the sound runs from left to right.\nSpectrum: each bar shows a range of pitch, low on the left.")),
                        ColorRow("eqColor", Loc.T("颜色", "Color"), colors, () => UI.Brush(PanelTheme.Hex("equalizer")), s => s.EqualizerColor, (s, v) => s.EqualizerColor = v, s => s.EqualizerCustomColor, (s, v) => s.EqualizerCustomColor = v)
                            .Kind(equalizer).Words("律动条颜色", "灰色", "equalizer color")
                    ]
                },
                PlayersSection(),
                new()
                {
                    Id = "gestures", Title = Loc.T("手势", "Gestures"), Words = ["快捷操作", "鼠标拖动", "触控板", "切歌", "quick actions", "drag", "touchpad"],
                    Help = () => Loc.T("在展开后的音乐页面上，按住鼠标左键拖动，或在触控板上用两根手指左右滑动。左右拨动鼠标滚轮也会触发滑动的操作。",
                        "On the expanded music page, drag with the left button, or swipe sideways with two fingers on a touchpad. Tilting the mouse wheel sideways does what a swipe does."),
                    Rows =
                    [
                        Gesture("gLeft", Loc.T("向左拖动", "Drag left"), s => s.MusicDragLeft, (s, v) => s.MusicDragLeft = v),
                        Gesture("gRight", Loc.T("向右拖动", "Drag right"), s => s.MusicDragRight, (s, v) => s.MusicDragRight = v),
                        Gesture("gUp", Loc.T("向上拖动", "Drag up"), s => s.MusicDragUp, (s, v) => s.MusicDragUp = v),
                        Gesture("gDown", Loc.T("向下拖动", "Drag down"), s => s.MusicDragDown, (s, v) => s.MusicDragDown = v),
                        Gesture("sLeft", Loc.T("触控板双指左滑", "Two-finger swipe left"), s => s.MusicSwipeLeft, (s, v) => s.MusicSwipeLeft = v),
                        Gesture("sRight", Loc.T("触控板双指右滑", "Two-finger swipe right"), s => s.MusicSwipeRight, (s, v) => s.MusicSwipeRight = v)
                    ]
                },
                PanelSize(DeckPage.Music)
            ],
            Subs = [LocalLyricsPage(), .. PlayerKinds.Select(PlayerPage)],
            MakeSub = AddedPlayerPage, MadeSubs = () => S.LyricPlayers.Select(player => (AddedPlayerSub(player.AppId), PlayerName(player)))
        };
    }

    // What the page follows while it is open: the lyric folders, whose number a row tells, and the players.
    private void MusicEntered() { WatchLocalLyrics(); if (_at.Sub != LocalLyricsSub) WatchPlayers(); }
    private void MusicLeft() { LeaveLocalLyrics(); LeavePlayers(); }

    // ---- Choices shown as pictures ----
    // Cards of one width in a line under the row's title. cards is asked again on each refresh and the cards are made anew only
    // when key changes, so a choice moves the mark alone.
    private sealed record PictureCard(object Value, string Name, Func<FrameworkElement> Picture);
    private RowControl PictureCards(string title, Func<object?> key, Func<IReadOnlyList<PictureCard>> cards, Func<object?> now, Action<object> choose)
    {
        const double wide = 152, gap = 12;
        var line = new StackPanel { Orientation = Orientation.Horizontal }; var shown = new List<(object Value, RadioButton Card)>();
        string group = "p" + Guid.NewGuid().ToString("N"); object? built = null; bool made = false, filling = false;
        return new(line, () =>
        {
            var wanted = key();
            if (!made || !Equals(built, wanted))
            {
                made = true; built = wanted; shown.Clear(); line.Children.Clear();
                foreach (var (value, name, picture) in cards())
                {
                    // The row dims what cannot be used as a whole; the card's own dimming would come on top of it.
                    var card = new RadioButton { Style = (Style)FindResource("SettingsChoice"), Content = picture(), Tag = name, GroupName = group, Width = wide, Margin = new Thickness(shown.Count == 0 ? 0 : gap, 0, 0, 0), Opacity = 1 };
                    AutomationProperties.SetName(card, title + " · " + name);
                    card.Checked += (_, _) => { if (!filling) choose(value); };
                    shown.Add((value, card)); line.Children.Add(card);
                }
            }
            filling = true; var chosen = now(); foreach (var (value, card) in shown) card.IsChecked = Equals(value, chosen); filling = false;
        });
    }

    private RowSpec BackdropRow(string id, bool inPanel, Func<DeckSettings, MusicBackdrop> get, Action<DeckSettings, MusicBackdrop> set)
    {
        string title = Loc.T("背景", "Backdrop");
        static string Name(MusicBackdrop backdrop) => backdrop switch { MusicBackdrop.Cover => Loc.T("模糊封面", "Blurred cover"), MusicBackdrop.Glow => Loc.T("封面色晕", "Cover glow"), _ => Loc.T("无", "None") };
        MusicBackdrop[] all = [MusicBackdrop.None, MusicBackdrop.Cover, MusicBackdrop.Glow];
        return new RowSpec(id, title)
        {
            Value = Bind(get, set), OptionText = now => Name((MusicBackdrop)now!), OptionWords = [.. all.Select(Name)],
            Control = row => PictureCards(title, () => null, () => [.. all.Select(backdrop => new PictureCard(backdrop, Name(backdrop), () => BackdropPicture(backdrop, inPanel)))], () => ValueOf(row), picked => SetRow(row, picked))
        }.Stacked();
    }
    // The island at the top of a screen, or the open panel, with a cover, words and the backdrop.
    private FrameworkElement BackdropPicture(MusicBackdrop backdrop, bool inPanel)
    {
        static LinearGradientBrush Cover(double opacity) => new() { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1), Opacity = opacity, GradientStops =
            [new(Color.FromRgb(0x2F, 0x2A, 0x5A), 0), new(Color.FromRgb(0x8A, 0x53, 0x77), .45), new(Color.FromRgb(0xE0, 0x9A, 0x68), .64), new(Color.FromRgb(0x26, 0x3A, 0x66), 1)] };
        double width = inPanel ? 112 : 108, height = inPanel ? 52 : 26, art = inPanel ? 28 : 16;
        var corners = inPanel ? new CornerRadius(9) : new CornerRadius(0, 0, 9, 9);
        var island = new Grid { Width = width, Height = height, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = inPanel ? VerticalAlignment.Center : VerticalAlignment.Top };
        island.Children.Add(new Border { CornerRadius = corners, Background = Brushes.Black });
        if (backdrop != MusicBackdrop.None) island.Children.Add(new Border { CornerRadius = corners, Background = backdrop == MusicBackdrop.Cover ? Cover(.5) : MusicVisuals.CoverGlow(Color.FromRgb(0xE0, 0x78, 0xC8), dark: true, compact: !inPanel) });
        if (backdrop == MusicBackdrop.Glow) island.Children.Add(new Border { CornerRadius = corners, Background = MusicVisuals.CoverGlow(Color.FromRgb(0xE0, 0x78, 0xC8), dark: true, compact: !inPanel) });
        var line = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = inPanel ? HorizontalAlignment.Left : HorizontalAlignment.Center, Margin = new Thickness(inPanel ? 12 : 0, 0, 0, 0) };
        line.Children.Add(new Border { Width = art, Height = art, CornerRadius = new CornerRadius(inPanel ? 5 : 4), Background = Cover(1) });
        Rectangle Words(double length, double opacity) => new() { Width = length, Height = 4, RadiusX = 2, RadiusY = 2, Fill = Brushes.White, Opacity = opacity, HorizontalAlignment = HorizontalAlignment.Left };
        var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(9, 0, 0, 0) }; words.Children.Add(Words(inPanel ? 38 : 42, .85));
        if (inPanel) { var artist = Words(24, .45); artist.Margin = new Thickness(0, 9, 0, 0); words.Children.Add(artist); }
        line.Children.Add(words); island.Children.Add(line);
        return new Border { Height = 70, CornerRadius = new CornerRadius(9), Background = UI.Brush(Inset), Child = island, IsHitTestVisible = false };
    }

    // The open page's layout. The choices follow what the page shows: with the cover, stacked or in columns; with the lyrics alone, the
    // stacked one at the page's left or in its middle. With neither the page has only the titles, and there is nothing to choose.
    internal sealed record MusicPageLayout(MusicLyricsLayout Layout, MusicLyricsAlign Align);
    private RowSpec LayoutRow()
    {
        string title = Loc.T("布局", "Layout");
        // Where the words stand counts only without the cover and the columns.
        static MusicPageLayout Layout(DeckSettings s) => new(s.MusicLyricsLayout, s.MusicPageCover || s.MusicLyricsLayout == MusicLyricsLayout.Columns ? MusicLyricsAlign.Left : s.MusicLyricsAlign);
        string Name(MusicPageLayout layout) => layout.Layout == MusicLyricsLayout.Columns ? Loc.T("分栏", "Columns") : S.MusicPageCover ? Loc.T("堆叠", "Stacked") : layout.Align == MusicLyricsAlign.Center ? Loc.T("居中", "Center") : Loc.T("居左", "Left");
        MusicPageLayout stacked = new(MusicLyricsLayout.Stacked, MusicLyricsAlign.Left), centered = new(MusicLyricsLayout.Stacked, MusicLyricsAlign.Center), columns = new(MusicLyricsLayout.Columns, MusicLyricsAlign.Left);
        return new RowSpec("mLayout", title)
        {
            Value = Bind<MusicPageLayout>(Layout, (s, v) => { s.MusicLyricsLayout = v.Layout; if (v.Layout == MusicLyricsLayout.Stacked && !s.MusicPageCover) s.MusicLyricsAlign = v.Align; }), OptionText = now => Name((MusicPageLayout)now!),
            OptionWords = [Loc.T("堆叠", "Stacked"), Loc.T("居左", "Left"), Loc.T("居中", "Center"), Loc.T("分栏", "Columns")],
            Control = row => PictureCards(title, () => (S.MusicPageCover, S.LyricsEnabled), () => [.. (!S.MusicPageCover && !S.LyricsEnabled ? [] : S.MusicPageCover ? new[] { stacked, columns } : [stacked, centered, columns])
                .Select(layout => new PictureCard(layout, Name(layout), () => MusicLyricsPreview.Create(_palette, layout.Layout, layout.Align, S.MusicPageCover, S.LyricsEnabled)))], () => ValueOf(row), picked => SetRow(row, picked))
        }.Stacked().Refresh(DeckRefresh.MusicPage).Need(s => s.MusicPageCover || s.LyricsEnabled, "mpCover", Loc.T("封面和歌词都未显示，没有可选的布局", "Neither the cover nor the lyrics are shown, so there is no layout to choose"));
    }
}
