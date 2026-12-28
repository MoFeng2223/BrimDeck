using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using BrimDeck;
using BrimDeck.Core;
using BrimDeck.Core.Notices;

namespace ReadmeMedia;

// The rule for the pointer on the collapsed panel (DeckSettings.PointerOver) on the real panel, off screen, with a pointer that is only
// told to it; the mouse of this PC is neither read nor moved. For the notch and the capsule on each edge they can stand on:
// - the pointer coming onto the surface turns it into the indicator without opening the panel, and clicks around the indicator pass;
// - the pointer still on the surface's place keeps the indicator, on the indicator it takes the mouse, and leaving gives the style back;
// - other rules, pass-through, a preview, a notice, a move by a shortcut and the panel's closing.
// - the panel's whole pointer check (TrackPointer) where the surface is between two shapes: on its way to another edge, a notice going
//   back into the indicator, the panel still closing to an indicator with an unread dot.
// Then the frames of the way there and back, one picture (pointer-dodge.png).
internal sealed partial class Renderer
{
    [DllImport("user32", EntryPoint = "GetWindowLongPtrW")] private static extern IntPtr WindowStyles(IntPtr window, int index);

    private async Task CheckPointerDodge()
    {
        _settings.Animations = false;
        _settings.Maximized = _settings.Borderless = _settings.Occupied = WindowBehavior.Normal; _settings.FullscreenRules = [];
        void Expect(bool holds, string what) { if (!holds) throw new InvalidOperationException(what); }
        // The app is not started, so no window drag is watched for.
        Program.SetProperty(app, "WindowDrags", System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(Type.GetType("BrimDeck.Native.WindowDrags, BrimDeck")!));
        CompactStyle Shown() => ((CollapsedShape)Program.GetProperty(_deck, "Collapsed")!).Style;
        var dodge = (PointerDodge)Program.Field(_deck, "_dodge")!;
        Rect Area() => (Rect)Program.Call(_deck, "CompactHoverScreenRect", [])!;
        bool Passes() => (WindowStyles(new WindowInteropHelper(_deck).Handle, -20).ToInt64() & 0x20) != 0;
        // As TrackPointer does on each of its checks, for a pointer at this place.
        bool Point(Point at)
        {
            // A button of this PC's mouse held just now would be a file on its way (DragArriving).
            while ((bool)Program.GetProperty(_deck, "DragArriving")!) System.Threading.Thread.Sleep(20);
            Program.Call(_deck, "PassAroundSurface", [typeof(bool)], !Area().Contains(at));
            return (bool)Program.Call(_deck, "TrackDodge", [typeof(Point), typeof(Rect), typeof(Func<bool>)], at, Area(), (Func<bool>)(() => false))!;
        }
        static Point Middle(Rect r) => new(r.X + r.Width / 2, r.Y + r.Height / 2);
        async Task Leave(Point away) { Point(away); await Task.Delay(PointerDodge.LeaveDelay + 60); Point(away); await Settle(); }

        foreach (var (style, edge) in new[] { (CompactStyle.Notch, ScreenEdge.Top), (CompactStyle.Notch, ScreenEdge.Bottom), (CompactStyle.Notch, ScreenEdge.Left), (CompactStyle.Notch, ScreenEdge.Right), (CompactStyle.Capsule, ScreenEdge.Top) })
        foreach (bool same in new[] { true, false })
        {
            string at = $"{style} {edge}, the indicator {(same ? "in its place" : "on another edge")}";
            _settings.PointerOver = WindowBehavior.Line; _settings.Style = style; _settings.NotchEdge = edge;
            _settings.LineEdge = same ? edge : edge == ScreenEdge.Bottom ? ScreenEdge.Top : ScreenEdge.Bottom;
            _deck.ApplySettings(); await Settle();
            var own = Area(); var away = new Point(own.X - 5000, own.Y - 5000);
            Expect(!Point(away) && Shown() == style, $"{at}: the pointer elsewhere changed it");
            // On the end of the surface, where the indicator is not.
            var end = _deck.Frame.Across ? new Point(own.X + own.Width / 2, own.Y + 3) : new Point(own.X + 3, own.Y + own.Height / 2);
            Expect(Point(end) && dodge.Active && !_deck.IsExpanded, $"{at}: the pointer on it did not turn it");
            // Another edge is moved to only once the surface has been cleared.
            await Settle(); await Task.Delay(120); await Settle();
            Expect(Shown() == CompactStyle.Line, $"{at}: it shows as {Shown()}");
            Expect(!Point(end) && dodge.Active && Passes(), $"{at}: clicks beside the indicator do not pass");
            var line = Area();
            Expect(!Point(Middle(line)) && dodge.Active && !Passes(), $"{at}: the indicator does not take the mouse");
            await Leave(away);
            await Task.Delay(120); await Settle();
            Expect(!dodge.Active && Shown() == style, $"{at}: it stayed the indicator");
            Expect(Math.Abs(Area().Width - own.Width) < 1 && Math.Abs(Area().Height - own.Height) < 1, $"{at}: it came back as {Area()} instead of {own}");
            // What the notch and the capsule show is back with them.
            var row = (FrameworkElement)Program.Field(_deck, "Compact")!; var parts = (FrameworkElement)Program.Field(_deck, "CompactRings")!;
            Expect(row.IsVisible && row.Opacity == 1 && Below(parts).OfType<FrameworkElement>().Any(part => part.IsVisible && part.ActualWidth > 0), $"{at}: it came back without its content");
            Console.WriteLine($"PASS {at}");
        }

        _settings.Style = CompactStyle.Notch; _settings.NotchEdge = _settings.LineEdge = ScreenEdge.Top; _deck.ApplySettings(); await Settle();
        var notch = Area(); var on = Middle(notch) with { X = notch.X + 4 }; var off = new Point(notch.X - 5000, notch.Y - 5000);
        void Turned(string when) { Point(on); Expect(dodge.Active && Shown() == CompactStyle.Line, when + ": it did not turn"); }

        // What comes first.
        _settings.PointerOver = WindowBehavior.Normal; Expect(!Point(on) && Shown() == CompactStyle.Notch, "switched off, it turned"); _settings.PointerOver = WindowBehavior.Line;
        Turned("before pass-through"); _settings.ClickThrough = true; Program.Call(_deck, "ClickThroughChanged", []);
        Expect(!dodge.Active && Shown() == CompactStyle.Notch && Passes(), "pass-through did not give the style back"); _settings.ClickThrough = false; Program.Call(_deck, "ClickThroughChanged", []);
        Turned("before a preview"); _deck.Preview(true, false, CompactStyle.Notch); Expect(!dodge.Active, "a preview kept it"); _deck.ResumeAfterPreview(); await Settle();
        Turned("before the style changes"); _settings.Style = CompactStyle.Line; _deck.ApplySettings(); Expect(!dodge.Active, "the indicator's own style kept it"); _settings.Style = CompactStyle.Notch; _deck.ApplySettings();
        Console.WriteLine("PASS the rule off, pass-through, a preview and the indicator's own style");

        // The shortcuts that move and resize it do so to the notch (KeepOwnStyle), which then stays until the pointer has left it.
        Turned("before a move"); Expect((bool)Program.Call(_deck, "KeepOwnStyle", [typeof(Action)], (Action?)null)! && dodge.Resting && Shown() == CompactStyle.Notch, "a move by a shortcut left the indicator");
        Expect(Point(on) && !dodge.Active && (bool)Program.Field(_deck, "_cursorInCompact")!, "the notch did not keep its style after the move"); Point(off); Expect(!dodge.Resting, "the pointer gone, it still rests");
        Console.WriteLine("PASS a move by a shortcut");

        // A notice while the pointer is at work beneath takes the usual shape, also a plain one, and the indicator is back after it.
        Turned("before a notice"); _settings.NoticePopupsEnabled = false;
        Expect(_deck.CanPresentNotice(NoticeLevel.Plain), "a notice would not show"); Program.Call(_deck, "BeginNoticePeek", []);
        Expect(Shown() == CompactStyle.Notch && dodge.Active && _deck.NoticeIgnoresPointer, "a notice does not show in the notch's shape");
        Program.Call(_deck, "TrackNoticeUnderDodge", [typeof(Point)], on); Expect(_deck.NoticeIgnoresPointer, "the pointer that stayed counts as resting on the notice");
        Program.Call(_deck, "TrackNoticeUnderDodge", [typeof(Point)], off); Expect(!_deck.NoticeIgnoresPointer, "the pointer that left is still ignored");
        Program.SetField(_deck, "_noticePopup", null); _deck.ApplySettings(); Expect(Shown() == CompactStyle.Line, "after the notice it is not the indicator");
        Console.WriteLine("PASS a notice");

        // The closing panel, opened from the indicator and from the notch.
        foreach (bool begun in new[] { true, false }) foreach (bool here in new[] { true, false })
        {
            await Leave(off); if (begun) Turned("before opening");
            _deck.SetExpanded(true, true); await Settle(); Expect(_deck.IsExpanded, "the panel did not open");
            Program.Call(_deck, "DodgeBeforeClosing", [typeof(Point)], here ? on : off); _deck.SetExpanded(false, true); await Settle();
            Expect(dodge.Active == here && Shown() == (here ? CompactStyle.Line : CompactStyle.Notch), $"opened from the {(begun ? "indicator" : "notch")}, the pointer {(here ? "there" : "gone")}: it closed to {Shown()}");
            Expect(!here || (bool)Program.Field(_deck, "_cursorInCompact")!, "the pointer still there would open it again");
        }
        // Opened by a shortcut while it is hidden, it closes to hidden, with the pointer on its place too.
        await Leave(off); Program.SetProperty(app, "UserHidden", true); var hidden = (HiddenPanel)Program.Field(_deck, "_hidden")!;
        Expect(hidden.Open(PanelHiding.User), "it was not hidden"); _deck.ApplySettings(); _deck.SetExpanded(true, true); await Settle();
        Program.Call(_deck, "DodgeBeforeClosing", [typeof(Point)], on); Expect(!dodge.Active, "opened while hidden, it turned as it closed");
        hidden.Close(PanelHiding.User); Program.SetProperty(app, "UserHidden", false); _deck.SetExpanded(false, true); _deck.ApplySettings(); await Settle(); await Leave(off);
        Expect(!dodge.Active && Shown() == CompactStyle.Notch, "shown again, it is not the notch");
        Console.WriteLine("PASS the panel's closing");

        // The whole of the panel's pointer check: nothing is to start the panel's opening while the pointer is not on the indicator.
        void Track(Point at)
        {
            while ((bool)Program.GetProperty(_deck, "DragArriving")!) System.Threading.Thread.Sleep(20);
            Program.Call(_deck, "TrackPointer", [typeof(Point)], at);
        }
        void Quiet(string when) => Expect(!_deck.IsExpanded && !(bool)Program.Field(_deck, "_pointerInside")! && _deck.HoverCountingSince is null, when + ": the pointer counts as on the indicator");
        bool Crossing() => (bool)Program.Field(_deck, "_edgeClearing")!;

        await Leave(off); _settings.LineEdge = ScreenEdge.Bottom; _deck.ApplySettings(); await Settle(); await Task.Delay(120);
        Track(off); Track(on); Expect(dodge.Active && Crossing(), "the way to the other edge does not wait for the island to be cleared");
        Track(on); Track(on); Expect(Crossing() && Passes(), "on the way to the other edge the notch still takes the mouse"); Quiet("on the way to the other edge");
        await Settle(); await Task.Delay(120); Track(on); Expect(!Crossing() && Shown() == CompactStyle.Line && Passes(), "it did not arrive at the other edge"); Quiet("arrived at the other edge");
        Track(Middle(Area())); Expect((bool)Program.Field(_deck, "_pointerInside")! && !Passes(), "the indicator on the other edge does not take the pointer"); Track(on); Quiet("back from the indicator");
        // A shortcut that moves or resizes it works on the notch, once the notch is back on its edge.
        int again = 0; Expect(!(bool)Program.Call(_deck, "KeepOwnStyle", [typeof(Action)], (Action)(() => again++))! && Crossing(), "the notch is back at once");
        await Settle(); await Task.Delay(120); Expect(again == 1 && !Crossing() && Shown() == CompactStyle.Notch, $"the shortcut ran {again} times"); Track(off);
        // The panel's opening is not still to come for a pointer that was on the indicator as it left for another edge.
        _settings.LineEdge = ScreenEdge.Top; _settings.OpenDelay = 5000; _deck.ApplySettings(); await Settle(); await Task.Delay(120); Track(off); Track(on); await Settle(); Track(Middle(Area())); Expect(_deck.HoverCountingSince is not null, "the indicator does not open");
        _settings.LineEdge = ScreenEdge.Bottom; _deck.ApplySettings(); Expect(Crossing(), "the indicator does not leave for the other edge"); Track(on); Quiet("the indicator left for another edge");
        await Settle(); await Task.Delay(120); _settings.OpenDelay = 0;
        // The indicator on a side edge opens into the capsule, which hangs elsewhere: the pointer that stays keeps it.
        _settings.LineEdge = ScreenEdge.Left; _settings.LineOpens = IndicatorOpens.Capsule; _settings.OpenDelay = 5000; _deck.ApplySettings(); await Settle(); await Task.Delay(120); Track(on); await Settle(); await Task.Delay(120);
        var side = Middle(Area()); Track(side); Expect(dodge.Active && _deck.HoverCountingSince is not null, "the indicator on the side does not open"); Program.Call(_deck, "BeginPeek", []);
        Expect((bool)Program.GetProperty(_deck, "IslandFromLine")!, "it did not open into the capsule"); for (int i = 0; i < 3; i++) Track(side);
        Expect(!(bool)Program.GetProperty(Program.Field(_deck, "_leave")!, "IsEnabled")!, "the capsule closes under the pointer that stayed");
        await Settle(); await Task.Delay(120); Program.Call(_deck, "EndPeek", [typeof(bool)], true); _settings.LineOpens = new DeckSettings().LineOpens; _settings.LineEdge = ScreenEdge.Bottom; _settings.OpenDelay = 0; _deck.ApplySettings(); await Settle(); await Task.Delay(120); Track(off); Track(on); await Settle(); await Task.Delay(120); Expect(dodge.Active, "after the capsule it did not turn");
        // Elsewhere on the same edge, as another profile may have it; a button held before is forgotten too.
        Program.SetField(_deck, "_dodgeHeld", true); Program.SetField(_deck, "_dodgePressBeneath", true);
        _settings.NotchOffsetX = 300; _deck.ApplySettings(); Expect(!dodge.Active && !(bool)Program.Field(_deck, "_dodgePressBeneath")!, "the notch moved along its edge still goes by its old place");
        _settings.NotchOffsetX = 0; _deck.ApplySettings(); await Settle(); await Task.Delay(120); Track(off); Track(on); Expect(dodge.Active, "back in its place, it did not turn"); await Settle(); await Task.Delay(120);
        // The place it turned at is no longer the surface's own (another profile, another display).
        _settings.NotchEdge = ScreenEdge.Left; _deck.ApplySettings(); Expect(!dodge.Active, "the surface moved elsewhere still goes by its old place");
        _settings.NotchEdge = _settings.LineEdge = ScreenEdge.Top; _deck.ApplySettings(); await Settle(); await Task.Delay(120); await Settle();
        Console.WriteLine("PASS on the way to another edge, and moved elsewhere");

        // A notice going back into the indicator: its larger place is still the sensing area.
        Track(off); Track(on); Expect(dodge.Active, "before a notice goes: it did not turn"); Program.Call(_deck, "BeginNoticePeek", []);
        Track(off); Quiet("a notice goes, the pointer away"); Expect(!_deck.NoticeIgnoresPointer, "the pointer that left is still ignored by the notice"); Track(on); Quiet("a notice goes, the pointer on its place");
        Program.SetField(_deck, "_noticePopup", null); _deck.ApplySettings(); Track(on); Quiet("the notice gone"); Expect(dodge.Active && Shown() == CompactStyle.Line, "the notice gone, it is not the indicator");
        Program.Call(_deck, "BeginNoticePeek", []); Track(on); Track(on); Expect(_deck.NoticeIgnoresPointer, "a notice that waits to show takes the pointer that stayed as resting on it");
        Program.SetField(_deck, "_noticePopup", null); _deck.ApplySettings(); Track(on); Expect(!_deck.NoticeIgnoresPointer, "the notice gone, the pointer is still ignored");
        Console.WriteLine("PASS a notice going back into the indicator, and one that waits");

        // The place of the unread dot is the pointer's from the start of the closing.
        await Leave(off); Program.SetProperty(app, "Exiting", true);
        var center = Activator.CreateInstance(Type.GetType("BrimDeck.NoticeCenter, BrimDeck")!, Program.Any, null, [app], null)!; Program.SetProperty(app, "Notices", center);
        ((NoticeHub)Program.GetProperty(center, "Hub")!).Receive(new NoticeInput { Origin = NoticeOrigin.Windows, AppKey = "windows:QQ", AppName = "QQ", AppId = "QQ", InstanceKey = "windows:QQ:1", Title = "QQ", Body = "QQ", CreatedAt = _now }, _now.ToUniversalTime());
        _settings.NoticesPage = _settings.NoticeLineDot = true; _settings.Style = CompactStyle.Line; _settings.Animations = true; _deck.ApplySettings(); await Settle(); await Task.Delay(700);
        var dotted = Area(); _settings.NoticeLineDot = false; _deck.ApplySettings(); await Settle(); Expect(dotted.Width > Area().Width, "the unread dot adds no room"); _settings.NoticeLineDot = true; _deck.ApplySettings();
        _deck.SetExpanded(true, true); await Settle(); _deck.SetExpanded(false, false); Expect(Area() == dotted, $"the closing panel senses the pointer in {Area()}, closed in {dotted}");
        await Task.Delay(700); await Settle(); Expect(Area() == dotted, $"closed, it senses the pointer in {Area()} instead of {dotted}");
        _settings.NoticeLineDot = false; _settings.Style = CompactStyle.Notch; _settings.Animations = false; _deck.ApplySettings(); await Settle();
        Console.WriteLine("PASS the unread dot of a closing panel");

        // The way there and back.
        await Leave(off); _settings.Animations = true; const double scale = 2; const int across = 460, down = 70, each = 60; var frames = new List<(string, BitmapSource)>();
        foreach (var (name, at) in new[] { ("there", on), ("back", off) })
        {
            if (name == "back") { Point(off); await Task.Delay(PointerDodge.LeaveDelay + 60); }
            Point(at); var clock = System.Diagnostics.Stopwatch.StartNew();
            for (int i = 0; i < 10; i++)
            {
                while (clock.ElapsedMilliseconds < i * each) await Task.Delay(4);
                var shape = ((CollapsedShape)Program.GetProperty(_deck, "Collapsed")!).Surface; double x = shape.X + shape.Width / 2 - (double)Program.Field(_deck, "_windowOffset")! - across / 2;
                var whole = Capture(scale); var place = Rect.Intersect(new Rect(x * scale, 0, across * scale, down * scale), new Rect(0, 0, whole.PixelWidth, whole.PixelHeight));
                var taken = new CroppedBitmap(whole, new Int32Rect((int)place.X, 0, (int)place.Width, (int)place.Height));
                frames.Add(($"{name} {clock.ElapsedMilliseconds} ms", taken));
            }
        }
        var drawn = new DrawingVisual();
        using (var drawing = drawn.RenderOpen())
        {
            drawing.DrawRectangle(new SolidColorBrush(Color.FromRgb(0x9F, 0xB4, 0xC8)), null, new Rect(0, 0, 2 * across, 10 * (down + 16)));
            for (int i = 0; i < frames.Count; i++)
            {
                var place = new Rect(i / 10 * across, i % 10 * (down + 16), across, down); drawing.DrawImage(frames[i].Item2, new Rect(place.X, place.Y, frames[i].Item2.PixelWidth / scale, frames[i].Item2.PixelHeight / scale));
                drawing.DrawText(new FormattedText(frames[i].Item1, System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface("Segoe UI"), 11, Brushes.Black, 1), new Point(place.X + 4, place.Bottom - 2));
            }
        }
        var sheet = new RenderTargetBitmap(2 * across, 10 * (down + 16), 96, 96, PixelFormats.Pbgra32); sheet.Render(drawn); sheet.Freeze(); Write(sheet, Path.Combine(output, "pointer-dodge.png"));
        _settings.PointerOver = WindowBehavior.Normal;
    }
}
