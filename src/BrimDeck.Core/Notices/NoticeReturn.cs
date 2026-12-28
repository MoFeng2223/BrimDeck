namespace BrimDeck.Core.Notices;

// Where a notice that shows on a hidden panel comes from and goes back to: a strip of no depth on the edge the panel hangs from.
// With an indicator the notice turns into the indicator instead, on the same path (IslandNotice.PopupReturn.cs). Rectangles are in
// DIPs from the monitor's top-left corner (the screen's frame).
public static class NoticeReturn
{
    // The strip on this edge, centred on the surface along it.
    public static DipRect Strip(EdgeFrame edge, DipRect surface, double length)
    {
        var framed = edge.FromScreen(surface);
        double width = double.IsFinite(length) ? Math.Clamp(length, 0, Math.Max(0, framed.Width)) : 0;
        return edge.ToScreen(new(framed.X + (framed.Width - width) / 2, 0, width, 0));
    }

    // The top or the bottom, whichever is nearer to a capsule. A taskbar there counts as the edge, unless the capsule lies over it.
    public static EdgeFrame Nearest(DipRect capsule, double screenWidth, double screenHeight, DipRect work)
    {
        var top = EdgeFrame.For(ScreenEdge.Top, screenWidth, screenHeight, work, capsule.Y < work.Y - .5);
        var bottom = EdgeFrame.For(ScreenEdge.Bottom, screenWidth, screenHeight, work, capsule.Bottom > work.Bottom + .5);
        return bottom.Line - capsule.Bottom < capsule.Y - top.Line ? bottom : top;
    }

    // How much of the way (0 to 1) a capsule keeps its height and its place before it moves to an edge this far away. Next to the
    // edge that is as with the indicator; the further it is, the earlier it sets off, so that it does not cross the screen in the
    // last few frames.
    public const double Release = .65;
    public static double ReleaseAt(double distance, double height)
        => distance > height && height > 0 ? Math.Max(0, 1 - (1 - Release) * distance / height) : Release;

    // The way back and the way in are the same path, eased at both ends; Time is the moment (0 to 1) at which Progress is at p, so
    // that either turns round where the other was broken off.
    public static double Progress(double t) => t * t * (3 - 2 * t);
    public static double Time(double p) => .5 - Math.Sin(Math.Asin(Math.Clamp(1 - 2 * p, -1, 1)) / 3);
}
