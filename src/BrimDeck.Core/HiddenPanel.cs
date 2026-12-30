namespace BrimDeck.Core;

// What calls for a panel to be hidden; several can hold at once.
//   User     the hide hotkey or the tray menu
//   Window   a window rule (WindowBehavior.Hide), the general one or an app's own
//   Idle     the panel has not been used for a while (DeckSettings.Idle)
//   NoPanel  a profile rule that leaves no display with a panel; there is then no panel for a hotkey to open
[Flags]
public enum PanelHiding { None = 0, User = 1, Window = 2, NoPanel = 4, Idle = 8 }

// Whether a panel is hidden, and the panel opened all the same (by a hotkey, or from a notice). Such a panel shows over what hid it
// as it opened, for as long as that goes on without a break: anything that calls for hiding later hides it, as it hides any open
// panel. Once it closes, it is hidden again. It is told what calls for hiding now by the window, which lays the panel out.
public sealed class HiddenPanel
{
    private PanelHiding _over;

    public bool Hides(PanelHiding now) => (now & ~_over) != 0;

    // The panel is about to open. True when it was hidden and is now to be shown first.
    public bool Open(PanelHiding now)
    {
        if (!Hides(now) || (now & PanelHiding.NoPanel) != 0) return false;
        _over = now; return true;
    }

    // Read again, as after another window has come to the front: what has ended counts as new when it comes back.
    public void Update(PanelHiding now) => _over &= now;

    // The panel has closed. True when it showed only because it was open, and is now to be hidden again.
    public bool Close(PanelHiding now)
    {
        bool shown = now != 0 && !Hides(now);
        _over = 0; return shown;
    }
}
