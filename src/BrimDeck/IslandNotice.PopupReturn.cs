using System.Windows;
using System.Windows.Media;
using BrimDeck.Core;
using BrimDeck.Core.Notices;

namespace BrimDeck;

internal sealed partial class IslandNotice
{
    // The normal spring returns to a row of the same height. A temporary popup
    // has no such row: return its whole outline to the indicator in one motion, or
    // into the edge where the panel is hidden (MainWindow.NoticeReturnPlace).
    private Layer? _popupReturn;
    private Rect _returnFrom, _returnTo;
    private bool _returnsToLine;
    // The same place as the panel gave it, to tell whether it still holds (Refresh).
    private (DipRect Place, bool Line) _returnPlace;
    // The time of a rebound's entrance (StepReboundFrame).
    private double _popupT;
    // _returnBegan: how far along (0 to 1) the motion set off, when it took over from one broken off.
    private double _returnStarted, _returnDuration, _returnProgress, _returnBegan;
    // Where the next notice's entrance sets off (PopupNow).
    private double _popupFrom = 1;
    private double _returnWords, _returnButtons;
    // How far the outline last drawn is from its place at rest, away from the edge or towards it.
    private double _returnShift;
    // The width last drawn, and how much wider than its own way a motion set off that took over from another notice's. The
    // difference is gone when it arrives.
    private double _returnWidth, _returnExtra;
    private bool _holdingLine, _popupEntering;

    // When a capsule leaves its place (NoticeReturn.ReleaseAt); one far from the edge sets off early (PopupTravels).
    private double PopupRelease => _returnsToLine ? NoticeReturn.Release
        : NoticeReturn.ReleaseAt(Math.Max(_returnFrom.Y - _returnTo.Bottom, _returnTo.Y - _returnFrom.Bottom), _returnFrom.Height);
    private bool PopupTravels => _shape.Style == CompactStyle.Capsule && PopupRelease < NoticeReturn.Release;
    // The words stay where the notice rests: they show only while the outline is about there.
    private double WordsInPlace => PopupTravels ? Math.Clamp(1 - _returnShift / (.15 * _returnFrom.Height), 0, 1) : 1;

    // How far back the popup in sight is: 0 shown whole, 1 gone, as it is with none.
    private double PopupNow() => !IsVisible || !_deck.TemporaryNotice || _item is null && !_leaving ? 1
        : _popupReturn?.Visibility == Visibility.Visible ? _returnProgress : 0;

    // Install the initial outline before Show can present the first frame. A rebound
    // supplies its own width on the spring clock, with the height changing alongside.
    private void PreparePopupEntrance()
    {
        _popupEntering = true;
        _reboundBackdrop.Opacity = 0;
        SetLiquidLayersActive(false);
        StopFades(_content, _buttons);
        _content.Opacity = _buttons.Opacity = 0;
        _buttons.IsHitTestVisible = false;
        PreparePopupTransition(_popupFrom);
    }

    private void OpenPopupFrame(double elapsed)
    {
        double t = Math.Clamp(_returnBegan + elapsed, 0, 1);
        if (t < 1)
        {
            _returnProgress = NoticeReturn.Progress(1 - t);
            _popupReturn!.DrawNow();
            if (!_reboundUsed)
                _content.Opacity = _buttons.Opacity = Math.Clamp((t - .55) / .45, 0, 1) * WordsInPlace;
            return;
        }
        ClearPopupReturn();
        if (_reboundUsed) return;
        _content.Opacity = _buttons.Opacity = 1;
        _buttons.IsHitTestVisible = true;
        StartMotion();
    }

    private void StartPopupReturn()
    {
        // Ended while it was still opening: it turns round where it is.
        double from = _popupEntering ? _returnProgress : 0;
        _popupEntering = false;
        _returnWords = _content.Opacity;
        _returnButtons = _buttons.Opacity;
        StopMotion(resetRebound: false);
        // Finish must not bring back the full liquid backdrop, even briefly while
        // the other window is arranging the indicator.
        _keepBackdrop = false;
        ClearReboundFades();
        ClearReturnSnapshot();
        _buttons.IsHitTestVisible = false;
        SetLiquidLayersActive(false);
        _reboundBackdrop.Visibility = Visibility.Collapsed;
        PreparePopupTransition(from);
        NoticeFrameClock.Start(_popupReturn!, StepPopupTransition);
    }

    private void PreparePopupTransition(double progress)
    {
        _returnFrom = _reboundUsed ? ReboundRect(LiveReboundWidth()) : _island;
        if (_popupReturn is null)
        {
            _popupReturn = new Layer { Draw = DrawPopupReturn };
            _stage.Children.Insert(_stage.Children.IndexOf(_reboundContentSlot), _popupReturn);
        }
        _popupReturn.Width = _stageRect.Width;
        _popupReturn.Height = _stageRect.Height;
        _popupReturn.Visibility = Visibility.Visible;
        _returnDuration = Math.Clamp(_deck.PanelSettings.AnimationDuration / 1000d, .10, .26);
        _returnStarted = Eased.Now;
        _returnProgress = progress;
        _returnExtra = 0;
        if (progress is > 0 and < 1) _returnExtra = _returnWidth - PopupWidth(progress);
        _returnBegan = _popupEntering ? 1 - NoticeReturn.Time(progress) : NoticeReturn.Time(progress);
        _popupReturn.DrawNow();
    }

    private bool StepPopupTransition(double now)
    {
        if (_popupReturn?.Visibility != Visibility.Visible) return false;
        double elapsed = Math.Max(0, (now - _returnStarted) / _returnDuration), t = Math.Min(1, _returnBegan + elapsed);
        if (_popupEntering)
        {
            if (_reboundUsed || _item is null) return false;
            OpenPopupFrame(elapsed);
            return _popupEntering;
        }
        if (!_leaving) return false;
        _returnProgress = NoticeReturn.Progress(t);
        // Keep the words at their original size. They leave before the edges reach them.
        double fade = Math.Max(0, 1 - 3 * (t - _returnBegan));
        _popupReturn.DrawNow();
        fade *= fade * WordsInPlace;
        _content.Opacity = _returnWords * fade;
        _buttons.Opacity = _returnButtons * fade;
        if (t < 1) return true;

        // Leave the final line over the host until its own first frame is ready.
        _holdingLine = _returnsToLine;
        Finish(reveal: true);
        return false;
    }

    // Blend into the running spring so its initial speed cannot pull the
    // indicator wide before the notch docks or the capsule gains height.
    private double PopupWidth(double p)
    {
        double width = (_popupEntering && _reboundUsed ? LiveReboundWidth() : _returnFrom.Width) * (1 - p) + _returnTo.Width * p;
        if (_returnExtra == 0) return width;
        double began = NoticeReturn.Progress(_popupEntering ? 1 - _returnBegan : _returnBegan);
        return width + _returnExtra * (_popupEntering ? p / began : (1 - p) / (1 - began));
    }

    private void DrawPopupReturn(DrawingContext dc)
    {
        double p = _returnProgress, remaining = 1 - p;
        double Mix(double from, double to) => from * remaining + to * p;
        double width = _returnWidth = PopupWidth(p);
        // Y is the distance from the dock. Both directions use the same path:
        // the notch docks first and detaches last. A capsule reaches its full
        // height before most of its horizontal travel.
        bool notch = _shape.Style == CompactStyle.Notch;
        double release = notch ? .85 : PopupRelease;
        double u = Math.Max(0, (p - release) / (1 - release));
        double lift = u * u * (2 - u);
        // Into the edge the capsule closes the gap ahead of its height, so that it is gone at the edge and not short of it.
        bool intoEdge = !_returnsToLine && _returnTo.Height <= 0, below = intoEdge && _returnTo.Y > _returnFrom.Y;
        double near = intoEdge ? lift * (2 - lift) : lift;
        double y = _returnFrom.Y + (_returnTo.Y - _returnFrom.Y) * near;
        double height = notch ? Mix(_returnFrom.Bottom, _returnTo.Bottom) - y : _returnFrom.Height + (_returnTo.Height - _returnFrom.Height) * lift;
        if (below) y = _returnFrom.Bottom + (_returnTo.Y - _returnFrom.Bottom) * near - height;
        _returnShift = Math.Abs(y + height / 2 - _returnFrom.Y - _returnFrom.Height / 2);
        double shoulder = notch ? _shape.Shoulder * Math.Max(0, 1 - p / release) : 0;
        // Going into the edge the notch never leaves it, so its top stays square.
        double roundTop = !notch ? 1 : _returnsToLine ? lift : 0;
        if (width <= 0 || height <= 0) return;

        double radius = Math.Min(width, height) / 2;
        double top = radius * roundTop;
        double bottom = Math.Min(radius, Mix(_shape.BottomRadius, radius));
        double cx = Mix(_returnFrom.X + _returnFrom.Width / 2, _returnTo.X + _returnTo.Width / 2);
        var corners = new CornerRadius(top, top, bottom, bottom);
        (Geometry Light, Geometry TopLight, Geometry Shade)? bevel = null;
        Geometry outline;
        if (_pixel)
        {
            // Stepped on whole device pixels at every size on the way. The notch stands inside its shoulders, whose steps are
            // left out: its sides move from where they are at rest to where the shoulders have gone.
            double dpi = _dpi > 0 ? _dpi : 1, stands = PixelInset, share = _shape.Shoulder > 0 ? shoulder / _shape.Shoulder : 0;
            width = Math.Max(1, width - 2 * stands * share);
            double left = Math.Round((cx - width / 2) * dpi) / dpi, right = Math.Round((cx + width / 2) * dpi) / dpi, foot = Math.Round((y + height) * dpi) / dpi;
            y = Math.Round(y * dpi) / dpi;
            (width, height, cx) = (Math.Max(1 / dpi, right - left), Math.Max(1 / dpi, foot - y), (left + right) / 2);
            (outline, bevel) = IslandBorder.SteppedBody(width, height, shoulder, (IslandBorder.StepSide(_shape.Shoulder, _restIsland.Width, _restIsland.Height, dpi) - stands) * share, corners, _deck.Look.Current.Effects.Pixel, _look.RimWidth, dpi);
        }
        else outline = IslandBorder.BuildOutline(width, height, shoulder, corners);
        dc.PushTransform(new TranslateTransform(cx - width / 2, y));
        dc.PushOpacity(_surfaceOpacity);
        // Use the popup's material from the first opening frame. Only tint the
        // last part of the return, when the outline is already close to the line.
        double tint = 0;
        if (!_popupEntering && _returnsToLine)
        {
            double distance = Math.Max(Math.Abs(width - _returnTo.Width), Math.Abs(height - _returnTo.Height));
            tint = Math.Max(0, 1 - Math.Max(remaining / .05, distance / (6 * _shape.Scale)));
        }
        Brush surface = Fill;
        if (tint > 0)
        {
            var indicator = _deck.Look.ColorOf("indicator");
            surface = new SolidColorBrush(_look.Surface + (indicator - _look.Surface) * (float)tint);
        }
        dc.DrawGeometry(surface, null, outline);
        dc.PushOpacity(1 - tint);
        if (_look.Gradient is { } gradient) dc.DrawGeometry(gradient, null, outline);
        if (_look.Pattern is { } pattern) dc.DrawGeometry(_pixel ? Grain(pattern, _restIsland.X - (cx - width / 2)) : pattern, null, outline);
        // The notch has no rim along its top edge while that lies against the screen's edge, as at rest (RestRim). It comes in
        // over the first two DIPs away from there.
        double topRim = _shape.Shoulder > 0 ? Math.Clamp(Math.Abs(y - _returnFrom.Y) / (2 * _k), 0, 1) : 1;
        if (bevel is { } sides)
        {
            // The rim has an opacity of its own, as on the island: it does not take the surface's too.
            dc.Pop();
            dc.Pop();
            dc.PushOpacity(1 - tint);
            dc.DrawGeometry(Rim, null, sides.Light);
            dc.PushOpacity(topRim);
            dc.DrawGeometry(Rim, null, sides.TopLight);
            dc.Pop();
            dc.DrawGeometry(_deck.Look.BevelBrush() is { } shade ? Freeze(RimAt(shade.Clone(), _rimOpacity)) : Rim, null, sides.Shade);
        }
        else if (_look.RimWidth > 0)
        {
            dc.PushClip(outline);
            if (topRim >= 1) dc.DrawGeometry(null, RimPen(), outline);
            else
            {
                dc.DrawGeometry(null, RimPen(), IslandBorder.BuildOutline(width, height, shoulder, corners, openTop: true));
                dc.PushOpacity(topRim);
                dc.DrawGeometry(null, RimPen(), IslandBorder.BuildTopEdge(width, height, shoulder, corners, 0));
                dc.Pop();
            }
            dc.Pop();
        }
        if (bevel is null) dc.Pop();
        dc.Pop();
        dc.Pop();
    }

    // The theme's grain with its tiles counted from across, where the island at rest starts: it lies still as the sides move.
    private static Brush Grain(Brush pattern, double across)
    {
        if (pattern is not DrawingBrush { ViewportUnits: BrushMappingMode.Absolute, Viewport: { Width: > 0 } port } tiles) return pattern;
        return new DrawingBrush(tiles.Drawing)
        {
            Viewport = new Rect(port.X + across % port.Width, port.Y, port.Width, port.Height), ViewportUnits = BrushMappingMode.Absolute,
            Viewbox = tiles.Viewbox, ViewboxUnits = tiles.ViewboxUnits, TileMode = tiles.TileMode, Stretch = tiles.Stretch, Opacity = tiles.Opacity
        };
    }

    private void ClearPopupReturn()
    {
        _holdingLine = false;
        if (_popupEntering && !_reboundUsed) SetLiquidLayersActive(true);
        _popupEntering = false;
        _reboundBackdrop.Opacity = 1;
        if (_popupReturn is not null) _popupReturn.Visibility = Visibility.Collapsed;
    }
}
