using BrimDeck.Core;

namespace BrimDeck;

// Profiles.
public sealed partial class SettingsWindow
{
    private PageSpec ProfilePage() => new()
    {
        Id = SettingsPage.Profiles, Title = Loc.T("配置方案", "Profiles"), Group = BasicsGroup,
        Icon = "M1 2.5H15V11.5H1ZM5.5 14.5H10.5M8 11.5V14.5",
        Sections =
        [
            Legacy("profiles", Loc.T("配置", "Profiles"), ProfilesSettings),
        ]
    };
}
