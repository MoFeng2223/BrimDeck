using BrimDeck.Core;

namespace BrimDeck;

// The rows of the pages as they were before the settings were arranged anew, until each has moved to its page (SettingsPage.*.cs).
public sealed partial class SettingsWindow
{
    // A page that is not shown cannot be previewed, so its sizes are only saved.
    private void Resize(Action<DeckSettings> edit, DeckPage page = DeckPage.Usage)
    { bool shown = DeckPages.Shown(S, page); Change(edit); if (!shown) return; _preview = true; _app.PreviewDeck.Preview(true); _app.PreviewDeck.SelectPage(page, remember: false); }
}
