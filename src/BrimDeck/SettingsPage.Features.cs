using BrimDeck.Core;

namespace BrimDeck;

// Features.
public sealed partial class SettingsWindow
{
    private PageSpec FeaturesPage() => new()
    {
        Id = SettingsPage.Features, Title = Loc.T("功能开关", "Features"), 
        Sections =
        [
            Legacy("list", Loc.T("功能", "Features"), Expanded),
        ]
    };
}
