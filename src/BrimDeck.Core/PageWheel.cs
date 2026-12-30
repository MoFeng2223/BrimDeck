namespace BrimDeck.Core;

// The mouse turns pages vertically. On a touchpad only a horizontal swipe turns a page.
public sealed class PageWheel
{
    private HorizontalSwipe _swipe = new();
    private DateTimeOffset _verticalUntil;
    private bool _afterTurn;

    // Windows may send a down for each finger of the same gesture. Only the first
    // starts a new swipe. The wheel keeps arriving after the last finger lifts.
    private readonly HashSet<uint> _contacts = [];
    private DateTimeOffset _inertiaUntil;
    private bool _acted;

    public void Contact(uint id, bool down, DateTimeOffset now)
    {
        if (down)
        {
            if (!_contacts.Add(id) || _contacts.Count != 1) return;
            _swipe = new HorizontalSwipe();
            _acted = _afterTurn = false;
            _started = now;
            _anchor = null;
        }
        else if (_contacts.Remove(id))
        {
            _anchor = null;
            if (_contacts.Count == 0) _inertiaUntil = now + HorizontalSwipe.Quiet;
            if (_contacts.Count < 2 && Target != null) Lifted?.Invoke();
        }
    }

    private bool Touchpad(DateTimeOffset now) => _contacts.Count != 0 || now < _inertiaUntil;

    // Some drivers report the touchpad as a mouse. A partial notch marks a smooth scroll,
    // including any whole notches among its remaining messages.
    public void Vertical(int delta, bool touchpad, DateTimeOffset now)
    {
        _swipe.Vertical(now);
        if (touchpad || Touchpad(now) || delta % HorizontalSwipe.Threshold != 0 || now < _verticalUntil)
            _verticalUntil = now + HorizontalSwipe.Quiet;
    }

    public int MouseStep(int delta, DateTimeOffset now) => now < _verticalUntil ? 0 : -delta / HorizontalSwipe.Threshold;

    // For devices that send wheel messages alone, infer separate swipes from their timing.
    private static readonly TimeSpan PagePause = TimeSpan.FromMilliseconds(80);
    internal void PageTurned(int direction)
    {
        _afterTurn = true;
        _direction = direction;
    }

    // The tab moves independently of the page on screen. A reversal can return to
    // the starting tab without ever opening the pages passed along the way.
    public DeckPage? Target { get; private set; }
    public bool Held => _contacts.Count >= 2;
    public bool Preview(DeckSettings settings, DeckPage current, int direction)
    {
        if (DeckPages.Turn(settings, Target ?? current, direction) is not { } next) return false;
        PageTurned(direction);
        Target = next;
        return true;
    }

    public (DeckPage Page, int Direction)? Settle(DeckPage current)
    {
        if (Held) return null;
        var target = Target;
        Target = null;
        return target is { } page && page != current ? (page, _direction) : null;
    }

    public void Cancel()
    {
        Target = null;
        _afterTurn = false;
        _anchor = null;
    }

    // The first page comes from the ordinary swipe. Further pages follow the physical
    // midpoint of both fingers, independent of wheel acceleration and release inertia.
    // HIMETRIC units are hundredths of a millimetre.
    private const int Stride = 1400, Reverse = 600;
    private static readonly TimeSpan Flick = TimeSpan.FromMilliseconds(120);
    private DateTimeOffset _started;
    private int? _anchor;
    private int _direction, _extreme;
    public event Action<int>? Dragged;
    public event Action? Lifted;
    public bool Tracking(uint id) => _afterTurn && _contacts.Count == 2 && _contacts.Contains(id);

    public void Move(int x, DateTimeOffset now)
    {
        if (!_afterTurn || _contacts.Count != 2) return;
        if (_anchor is not int anchor || now - _started < Flick)
        {
            _anchor = _extreme = x;
            return;
        }
        // Reverse from the furthest point reached, even between two page boundaries.
        if ((x - _extreme) * _direction > 0) _extreme = x;
        if ((_extreme - x) * _direction >= Reverse) _direction = -_direction;
        else if ((x - anchor) * _direction < Stride) return;
        _anchor = _extreme = x;
        Dragged?.Invoke(_direction);
    }

    // Only a continuously scrolling row needs to be kept from taking the tail of the page swipe.
    public bool ContinuingTurn(DateTimeOffset now) => _afterTurn && (Touchpad(now) || _swipe.Continues(now, PagePause));

    public int Swipe(int delta, DateTimeOffset now)
    {
        if (Touchpad(now))
        {
            _inertiaUntil = now + HorizontalSwipe.Quiet;
            if (_acted) return 0;
            int movement = _swipe.Feed(delta, now);
            _acted = movement != 0;
            return movement;
        }
        bool continuing = ContinuingTurn(now);
        int step = _swipe.Feed(delta, now, _afterTurn ? PagePause : HorizontalSwipe.Quiet);
        _afterTurn = continuing && step == 0;
        return step;
    }

    // A swipe on the toolbar always turns the page. In the body only the configured
    // direction belongs to music, and only stacked columns have a shelf gesture.
    public static int SwipeStep(DeckSettings settings, DeckPage page, bool toolbar, GestureDirection fingers)
    {
        if (settings.MouseWheel != MouseWheelAction.Pages) return 0;
        if (!toolbar && page == DeckPage.Music && MusicGestures.Swipe(settings, fingers) != MusicGestureAction.None) return 0;
        if (!toolbar && page == DeckPage.Clipboard && settings.ShelfStacked() && settings.ShelfSwipeSwitch) return 0;
        return fingers switch { GestureDirection.Left => -1, GestureDirection.Right => 1, _ => 0 };
    }
}
