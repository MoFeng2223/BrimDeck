using BrimDeck.Core;

namespace BrimDeck;

// Agents.
public sealed partial class SettingsWindow
{
    private PageSpec AgentsPage() => new()
    {
        Id = SettingsPage.Agents, Title = Loc.T("Agent", "Agents"), Group = FeaturesGroup,
        Icon = "M8 4.5V1.8H5.3M3.8 4.5H12.2A1.8 1.8 0 0 1 14 6.3V12.2A1.8 1.8 0 0 1 12.2 14H3.8A1.8 1.8 0 0 1 2 12.2V6.3A1.8 1.8 0 0 1 3.8 4.5ZM.9 9.5H2M14 9.5H15.1M6 8.3V10.3M10 8.3V10.3",
        Feature = SettingsPage.Notices,
        Sections =
        [
            Legacy("tools", Loc.T("本机的工具", "Tools on this PC"), ()=>AgentsSettings(null)),
        ]
    };
}
