using BrimDeck.Core;

namespace BrimDeck;

// Device batteries.
public sealed partial class SettingsWindow
{
    private PageSpec DevicesPage() => new()
    {
        Id = SettingsPage.Devices, Title = Loc.T("设备电量", "Device batteries"), Group = FeaturesGroup,
        Icon = "M3 4.5H11.5A1.5 1.5 0 0 1 13 6V10A1.5 1.5 0 0 1 11.5 11.5H3A1.5 1.5 0 0 1 1.5 10V6A1.5 1.5 0 0 1 3 4.5ZM14.8 7V9M4.5 7V9M7 7V9",
        Feature = SettingsPage.Devices,
        Sections =
        [
            Legacy("list", Loc.T("设备", "Devices"), DevicesSettings),
            PanelSize(DeckPage.Devices),
        ]
    };
}
