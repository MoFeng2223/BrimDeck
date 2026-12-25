using BrimDeck.Core;

namespace BrimDeck;

// General.
public sealed partial class SettingsWindow
{
    private PageSpec GeneralPage() => new()
    {
        Id = SettingsPage.General, Title = Loc.T("常规", "General"), Group = BasicsGroup,
        Icon = "M1 4H15M1 12H15M5 1.5V6.5M11 9.5V14.5",
        Sections =
        [
            Legacy("start", Loc.T("启动", "Startup"), General),
        ]
    };
}
