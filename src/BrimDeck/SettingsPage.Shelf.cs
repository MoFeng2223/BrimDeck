using BrimDeck.Core;

namespace BrimDeck;

// Shelf.
public sealed partial class SettingsWindow
{
    private PageSpec ShelfPage() => new()
    {
        Id = SettingsPage.Shelf, Title = Loc.T("中转站", "Shelf"), Group = FeaturesGroup,
        Icon = "M3 2.5H13V15H3ZM6 1H10V4H6ZM5.5 8H10.5M5.5 11H10.5",
        Feature = SettingsPage.Shelf,
        Sections =
        [
            Legacy("layout", Loc.T("布局", "Layout"), ShelfLayoutSettings),
            Legacy("clip", Loc.T("剪贴板", "Clipboard"), ClipboardSettings),
            Legacy("files", Loc.T("文件中转", "File transfer"), TransferSettings),
            Legacy("sync", Loc.T("剪贴板同步", "Clipboard sync"), ClipboardSyncSettings),
            PanelSize(DeckPage.Clipboard),
        ]
    };
}
