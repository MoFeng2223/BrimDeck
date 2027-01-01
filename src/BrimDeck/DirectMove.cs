using System.Windows;
using BrimDeck.Core;

namespace BrimDeck;

// Where the dragged island should go, in the same monitor-relative screen DIPs and with the same snapping rules as the old
// ghost overlay (CollapsedMove). No visuals of its own: MainWindow.Move.cs applies the result directly to the island's window.
internal sealed class DirectMove
{
    private MoveStart _start;
    private readonly double _grabX, _grabY, _grabAlong;
    private bool _moved;
    private ScreenEdge _pointerEdge;
    private EdgeAnchor? _anchor;

    // Screen (monitor-relative DIP) centre guide positions for the current pointer: the capsule's vertical and horizontal
    // guides, or the middle of the docked surface's edge when it is held there.
    public double? GuideX { get; private set; }
    public double? GuideY { get; private set; }
    public double? GuideAlong { get; private set; }

    public DirectMove(MoveStart start, bool centreGrab = false)
    {
        _start = start;
        _pointerEdge = start.Edge;
        _anchor = start.SavedAnchor;
        _moved = centreGrab;
        var s = start.Surface;
        if (start.Style == CompactStyle.Capsule)
        {
            // A centre grab holds the capsule's centre on the pointer, so its top-left corner starts half a capsule away.
            _grabX = centreGrab ? -s.Width / 2 : s.X - start.Grab.X;
            _grabY = centreGrab ? -s.Height / 2 : s.Y - start.Grab.Y;
        }
        else if (!centreGrab)
        {
            double along = CollapsedMove.Along(start.Edge, s.X + s.Width / 2, s.Y + s.Height / 2);
            _grabAlong = along - CollapsedMove.Along(start.Edge, start.Grab.X, start.Grab.Y);
        }
    }

    // A change of edge rebuilds the island's layout for the new edge, so its length and depth along that edge are new too.
    public void Rebase(MoveStart start)
    {
        _start = start;
        _pointerEdge = start.Edge;
        _anchor = start.SavedAnchor;
        _moved = true;
    }

    // fixedEdge holds the surface on the edge it is sinking into while a cross-edge handoff plays.
    public (MovePlacement Place, bool Over) At(Point pointer, ScreenEdge? fixedEdge = null)
    {
        if (_start.Style == CompactStyle.Capsule)
        {
            var s = _start.Surface;
            var (x, y, guideX, guideY) = CollapsedMove.Capsule(pointer.X + _grabX, pointer.Y + _grabY, s.Width, s.Height,
                _start.ScreenWidth, _start.ScreenHeight, _start.Work);
            GuideX = guideX; GuideY = guideY; GuideAlong = null;
            return (new MovePlacement(_start.Edge, 0, x, y, null), false);
        }
        var edge = fixedEdge ?? CollapsedMove.NearestEdge(pointer.X, pointer.Y, _start.ScreenWidth, _start.ScreenHeight, _pointerEdge);
        _pointerEdge = edge;
        var anchor = CollapsedMove.AnchorAt(edge, pointer.X, pointer.Y, _start.ScreenWidth, _start.ScreenHeight, _start.Work);
        if (anchor is not null) _anchor = anchor;
        bool over = DeckSettings.Anchor(_start.Style, edge, anchor ?? _start.SavedAnchor) == EdgeAnchor.Screen;
        var (from, to) = CollapsedMove.AlongRange(_start.Style, edge, over, _start.ScreenWidth, _start.ScreenHeight, _start.Work);
        double wanted = CollapsedMove.Along(edge, pointer.X, pointer.Y) + (_moved ? 0 : _grabAlong);
        var (centre, held) = CollapsedMove.AlongIn(wanted, _start.Length, from, to);
        GuideAlong = held ? (from + to) / 2 : null;
        GuideX = GuideY = null;
        return (new MovePlacement(edge, CollapsedMove.Offset(centre, from, to), 0, 0, anchor), over);
    }
}
