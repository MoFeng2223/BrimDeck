using BrimDeck.Core;

namespace BrimDeck;

// Controls.
public sealed partial class SettingsWindow
{
    private PageSpec ControlsPage() => new()
    {
        Id = SettingsPage.Controls, Title = Loc.T("操作方式", "Controls"), Group = BasicsGroup,
        Icon = "M1 3H15V13H1ZM4 6V6.1M7 6V6.1M10 6V6.1M13 6V6.1M4 10H12",
        Sections =
        [
            Legacy("open", Loc.T("展开", "Expanding"), Interaction),
            Legacy("show", Loc.T("快捷键", "Shortcuts"), HotkeysSettings),
        ]
    };
}
