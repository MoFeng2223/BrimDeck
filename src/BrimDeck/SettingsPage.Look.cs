using BrimDeck.Core;

namespace BrimDeck;

// Appearance.
public sealed partial class SettingsWindow
{
    private PageSpec LookPage() => new()
    {
        Id = SettingsPage.Look, Title = Loc.T("外观", "Appearance"), Group = BasicsGroup,
        Icon = "M8 1C4 1 1 4 1 8 1 12 4 15 8 15 9.4 15 9.6 13.6 8.8 12.8 8 12 8.6 10.5 10 10.5H12C13.7 10.5 15 9.2 15 7.5 15 4 12 1 8 1ZM4.6 8V8.1M6 4.8V4.9M9.6 4.4V4.5M12 6.8V6.9",
        Sections =
        [
            Legacy("style", Loc.T("样式", "Style"), Compact),
            Legacy("theme", Loc.T("主题", "Theme"), ThemesPage),
        ]
    };
}
