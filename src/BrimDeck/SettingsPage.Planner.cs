using BrimDeck.Core;

namespace BrimDeck;

// Planner.
public sealed partial class SettingsWindow
{
    private PageSpec PlannerPage() => new()
    {
        Id = SettingsPage.Planner, Title = Loc.T("计划", "Planner"), Group = FeaturesGroup,
        Icon = "M5.3 1.7V4M10.7 1.7V4M3.3 3H12.7A1.3 1.3 0 0 1 14 4.3V13A1.3 1.3 0 0 1 12.7 14.3H3.3A1.3 1.3 0 0 1 2 13V4.3A1.3 1.3 0 0 1 3.3 3ZM2 6.7H14M6 10.3L7.3 11.7 10 9",
        Feature = SettingsPage.Planner,
        Sections =
        [
            Legacy("bar", Loc.T("收起时", "Collapsed"), AgendaSettings),
            PanelSize(DeckPage.Agenda),
        ]
    };
}
