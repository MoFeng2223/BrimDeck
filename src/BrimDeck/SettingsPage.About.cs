using BrimDeck.Core;

namespace BrimDeck;

// About.
public sealed partial class SettingsWindow
{
    private PageSpec AboutPage() => new()
    {
        Id = SettingsPage.About, Title = Loc.T("关于", "About"), Group = OtherGroup,
        Icon = "M8 1A7 7 0 1 1 7.99 1M8 7V12M8 4V4.2",
        Sections =
        [
            Legacy("update", Loc.T("软件更新", "Software update"), About),
        ]
    };
}
