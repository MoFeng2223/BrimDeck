using BrimDeck.Core;

namespace BrimDeck;

// Clock.
public sealed partial class SettingsWindow
{
    private PageSpec ClockPage() => new()
    {
        Id = SettingsPage.Clock, Title = Loc.T("时间", "Clock"), Group = FeaturesGroup,
        Icon = "M8 1.5A6.5 6.5 0 1 1 7.99 1.5M8 4.5V8L10.5 9.5",
        Feature = SettingsPage.Clock,
        Sections =
        [

        ]
    };
}
