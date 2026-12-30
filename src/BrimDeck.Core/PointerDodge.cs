namespace BrimDeck.Core;

// The collapsed notch or capsule that turns into the indicator as the pointer comes onto it (DeckSettings.PointerOver), so that what
// it covered can be clicked. Whether the pointer has left goes by the place the surface takes in its own style, kept from when it
// turned: judged by the smaller indicator, it would turn back at once and then again.
//   Active    the surface shows as the indicator because of the pointer
//   Resting   the surface keeps its own style until the pointer has left it (it is being moved or resized by a shortcut)
// It holds no timers: the window asks it on each of its pointer checks (MainWindow.PointerDodge.cs). Every place is in the same
// coordinates, device pixels on the screen.
public sealed class PointerDodge
{
    // How long the pointer is away before the surface turns back, in milliseconds, and how far past the surface's edge it still
    // counts as on it, in DIPs: passing over an edge and back changes nothing.
    public const int LeaveDelay = 300;
    public const double Margin = 6;
    // The pointer is on its way to the indicator while each check finds it nearer by at least this much, in device pixels.
    private const double Nearer = 1;

    public bool Active { get; private set; }
    public bool Resting { get; private set; }
    // The place of the surface in its own style, as it was when it turned.
    public DipRect Own { get; private set; }
    private long? _away;
    private double _nearest;

    // One pointer check. area: where the surface shown now senses the pointer (its own style's, or the indicator's while Active);
    // on: the pointer is there and no other window lies over it; mayBegin: nothing keeps the surface as it is. Returns whether
    // Active changed.
    public bool Check(double x, double y, DipRect area, bool on, bool mayBegin, double scale, long now)
    {
        if (!Active)
        {
            if (Resting) { Resting = on; return false; }
            return on && mayBegin && Begin(area);
        }
        if (on || Holds(x, y, scale)) { _away = null; return false; }
        double distance = Distance(x, y, area);
        // The indicator may stand elsewhere: the way to it is not leaving, for as long as the pointer keeps coming nearer.
        if (_away is null || distance <= _nearest - Nearer) { _away = now; _nearest = distance; return false; }
        return now - _away >= LeaveDelay && End();
    }

    // The panel is closing: it closes to the indicator while the pointer is still on the surface's own place, however the panel was
    // opened, and to the surface's own style otherwise. The arguments and the result are Check's.
    public bool Closing(double x, double y, DipRect area, bool on, bool mayBegin, double scale)
    {
        if (Active) return !on && !Holds(x, y, scale) && End();
        return on && mayBegin && Begin(area);
    }

    // The pointer has come to a panel that had gone unused (IdleRest): it shows as the indicator at once, without its own style first.
    // own: the place the surface takes in its own style.
    public void Take(DipRect own) => Begin(own);

    // Back to the surface's own style, which it keeps until the pointer has left it. Returns whether Active changed.
    public bool Rest() { bool was = End(); Resting = true; return was; }
    // The rule does not apply now (the setting, the style, another rule, mouse pass-through, a preview). Returns whether Active changed.
    public bool Reset() { Resting = false; return End(); }

    private bool Begin(DipRect own) { Active = true; Resting = false; Own = own; _away = null; return true; }
    private bool End() { _away = null; if (!Active) return false; Active = false; return true; }

    // Whether a place is on the surface's own place, with the room around it.
    public bool Holds(double x, double y, double scale)
    {
        double room = Margin * (scale > 0 && double.IsFinite(scale) ? scale : 1);
        return x >= Own.X - room && x <= Own.Right + room && y >= Own.Y - room && y <= Own.Bottom + room;
    }
    // Whether a place is on the surface's own place itself.
    public bool Covers(double x, double y) => x >= Own.X && x <= Own.Right && y >= Own.Y && y <= Own.Bottom;
    private static double Distance(double x, double y, DipRect r)
    {
        double dx = Math.Max(0, Math.Max(r.X - x, x - r.Right)), dy = Math.Max(0, Math.Max(r.Y - y, y - r.Bottom));
        return Math.Sqrt(dx * dx + dy * dy);
    }
}
