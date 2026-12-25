using BrimDeck.Core;

namespace BrimDeck;

// System monitor.
public sealed partial class SettingsWindow
{
    private PageSpec MonitorPage() => new()
    {
        Id = SettingsPage.Monitor, Title = Loc.T("系统监控", "System monitor"), Group = FeaturesGroup,
        Icon = "M1 9H4L6 4 9 13 11 7 12 9H15",
        Feature = SettingsPage.Monitor,
        Sections =
        [
            Legacy("bar", Loc.T("收起时", "Collapsed"), MonitorSettings),
            Legacy("sensors", Loc.T("增强传感器", "Enhanced sensors"), SensorsSettings),
            PanelSize(DeckPage.Monitor),
        ]
    };
}
