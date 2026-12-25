using BrimDeck.Core;

namespace BrimDeck;

// Weather.
public sealed partial class SettingsWindow
{
    private PageSpec WeatherPage() => new()
    {
        Id = SettingsPage.Weather, Title = Loc.T("天气", "Weather"), Group = FeaturesGroup,
        Icon = "M11.7 12.7H6A4.7 4.7 0 1 1 10.5 6.7H11.7A3 3 0 1 1 11.7 12.7Z",
        Feature = SettingsPage.Weather,
        Sections =
        [
            Legacy("cities", Loc.T("城市", "Cities"), WeatherSettings),
            PanelSize(DeckPage.Weather),
        ]
    };
}
