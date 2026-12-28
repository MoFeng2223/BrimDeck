using System.Text.Json;
using BrimDeck.Core;

// The notch or the capsule that turns into the indicator under the pointer (DeckSettings.PointerOver, PointerDodge).
internal static class PointerDodgeTests
{
    internal static void Run(Action<string, bool> check)
    {
        var saved = JsonSerializer.Deserialize<DeckSettings>(JsonSerializer.Serialize(new DeckSettings { PointerOver = WindowBehavior.Line }))!; saved.Normalize();
        var hide = new DeckSettings { PointerOver = WindowBehavior.Hide }; hide.Normalize();
        var plain = new DeckSettings { Style = CompactStyle.Notch, Maximized = WindowBehavior.Normal, Borderless = WindowBehavior.Normal, Occupied = WindowBehavior.Normal };
        var pointed = plain.Copy(); pointed.PointerOver = WindowBehavior.Line;
        check("PointerOver keeps the style unless chosen (older files too), survives save and copy, takes no other choice, and lets the indicator show",
            JsonSerializer.Deserialize<DeckSettings>("{}")!.PointerOver == WindowBehavior.Normal && saved.PointerOver == WindowBehavior.Line
            && hide.PointerOver == WindowBehavior.Normal && !plain.IndicatorMayShow && pointed.IndicatorMayShow);

        // A notch in the middle of a screen's top edge at 150 percent, and the indicator inside its place, both in device pixels.
        const double scale = 1.5, room = PointerDodge.Margin * scale;
        var own = new DipRect(1000, 0, 300, 48); var line = new DipRect(1060, 0, 180, 9);
        static bool In(DipRect r, double x, double y) => x >= r.X && x <= r.Right && y >= r.Y && y <= r.Bottom;
        bool At(PointerDodge dodge, double x, double y, long now, bool may = true, DipRect? indicator = null)
        { var area = dodge.Active ? indicator ?? line : own; return dodge.Check(x, y, area, In(area, x, y), may, scale, now); }

        var enters = new PointerDodge();
        bool outside = !At(enters, 1150, 49, 0) && !enters.Active;
        bool held = !At(enters, 1150, 48, 40, may: false) && !enters.Active;
        check("It turns as soon as the pointer is on it, and not while something keeps it as it is",
            outside && held && At(enters, 1150, 48, 80) && enters.Active && enters.Own == own);

        // On the surface's own place, off the smaller indicator, for as long as the pointer likes.
        bool stays = !At(enters, 1010, 40, 10_000) && !At(enters, 1150, 4, 20_000) && !At(enters, 1300 + room, 48 + room, 30_000) && !At(enters, 1010, 40, 40_000);
        check("The pointer anywhere on the surface's own place keeps the indicator, up to the room around it", stays && enters.Active);

        // Past the edge for less than the delay, and back: nothing changes and the delay starts anew.
        long gone = 50_000;
        bool brief = !At(enters, 1300 + room + 1, 20, gone) && !At(enters, 1310 + room, 20, gone + PointerDodge.LeaveDelay - 1) && !At(enters, 1299, 20, gone + PointerDodge.LeaveDelay)
            && !At(enters, 1310 + room, 20, gone + 1000) && !At(enters, 1320 + room, 20, gone + 1000 + PointerDodge.LeaveDelay - 1);
        check("Passing over the edge and back changes nothing, and it turns back once the pointer has been away for the delay",
            brief && enters.Active && At(enters, 1330 + room, 20, gone + 1000 + PointerDodge.LeaveDelay) && !enters.Active
            && !At(enters, 1330 + room, 20, gone + 2000) && At(enters, 1290, 20, gone + 3000));

        // An indicator with a place of its own at the top, and a capsule at the bottom.
        var top = new DipRect(1060, 0, 180, 9); own = new DipRect(1000, 1300, 300, 48);
        var far = new PointerDodge(); At(far, 1150, 1310, 0, indicator: top);
        bool onTheWay = true;
        for (int i = 1; i <= 20; i++) onTheWay &= !At(far, 1150, 1290 - i * 60, i * 200, indicator: top) && far.Active;
        bool there = !At(far, 1150, 4, 9_000, indicator: top) && !At(far, 1150, 4, 20_000, indicator: top) && far.Active;
        bool stops = !At(far, 1150, 600, 21_000, indicator: top) && At(far, 1150, 600, 21_000 + PointerDodge.LeaveDelay, indicator: top);
        check("The way to an indicator that stands elsewhere is not leaving; standing still on it is", onTheWay && there && stops);

        own = new DipRect(1000, 0, 300, 48);
        bool Closes(PointerDodge dodge, double x, double y, bool may = true) { var area = dodge.Active ? line : own; return dodge.Closing(x, y, area, In(area, x, y), may, scale); }
        var closing = new PointerDodge();
        // Opened by a hotkey from the notch, closed with the pointer on its place: to the indicator, which the same pointer then keeps.
        bool toLine = Closes(closing, 1100, 30) && closing.Active && !Closes(closing, 1100, 30) && closing.Active && !At(closing, 1100, 30, 5_000);
        bool toOwn = Closes(closing, 1100, 400) && !closing.Active;
        check("The closing panel goes to the indicator with the pointer still there, and to the surface's own style otherwise",
            toLine && toOwn && !Closes(closing, 1100, 400) && !Closes(closing, 1100, 30, may: false) && !closing.Active);

        // Moved or resized by a shortcut under the pointer.
        var rests = new PointerDodge(); At(rests, 1100, 30, 0);
        bool rested = rests.Rest() && !rests.Active && !At(rests, 1100, 30, 40) && rests.Resting && !rests.Rest();
        check("At rest it keeps its own style until the pointer has left it",
            rested && !At(rests, 1100, 200, 80) && !rests.Resting && At(rests, 1100, 30, 120));

        // Opened by a shortcut from there and closed again, it is the indicator and no longer at rest.
        rests.Rest(); bool again = Closes(rests, 1100, 30) && rests.Active && !rests.Resting;
        check("Closing to the indicator ends the rest", again);

        // Another rule, pass-through or a preview takes over.
        bool over = rests.Reset() && !rests.Active && !rests.Reset();
        rests.Rest(); rests.Reset();
        check("Where the rule stops applying nothing of it is left", over && !rests.Resting && At(rests, 1100, 30, 200));
    }
}
