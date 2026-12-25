using BrimDeck.Core;

namespace BrimDeck;

// Music.
public sealed partial class SettingsWindow
{
    private PageSpec MusicPage() => new()
    {
        Id = SettingsPage.Music, Title = Loc.T("音乐", "Music"), Group = FeaturesGroup,
        Icon = "M6 12.5V3L14 1.5V11M6 12.5A2 2 0 1 1 2 12.5A2 2 0 1 1 6 12.5M14 11A2 2 0 1 1 10 11A2 2 0 1 1 14 11",
        Feature = SettingsPage.Music,
        Sections =
        [
            Legacy("bar", Loc.T("收起时", "Collapsed"), MusicStyle),
            Legacy("players", Loc.T("播放器", "Players"), Players),
            Legacy("local", Loc.T("本地歌词", "Local lyrics"), LocalLyricsSettings),
            Legacy("gestures", Loc.T("手势", "Gestures"), MusicGesturesSettings),
            PanelSize(DeckPage.Music),
        ]
    };
}
