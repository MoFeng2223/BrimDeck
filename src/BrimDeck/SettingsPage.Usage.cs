using BrimDeck.Core;

namespace BrimDeck;

// AI usage.
public sealed partial class SettingsWindow
{
    private PageSpec UsagePage() => new()
    {
        Id = SettingsPage.Usage, Title = Loc.T("AI 用量", "AI usage"), Group = FeaturesGroup,
        Icon = "M8 2A6 6 0 1 1 2 8M8 2V8H14",
        Feature = SettingsPage.Usage,
        Sections =
        [
            Legacy("apps", Loc.T("应用", "Apps"), Pages),
            Legacy("prices", Loc.T("模型价格", "Model prices"), ModelPrices),
            PanelSize(DeckPage.Usage),
        ]
    };
}
