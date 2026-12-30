using System.Windows;
using BrimDeck;
using BrimDeck.Core;
using BrimDeck.Core.Notices;

namespace ReadmeMedia;

// The collapsed panel that has not been used for a while (DeckSettings.Idle) on the real panel, off screen, with a pointer that is only
// told to it and windows that are only named to it; the mouse and the windows of this PC play no part. For each of the three things
// it can do: with each window rule, with the pointer's rule, what brings it back and to what, and what leaves it as it is.
internal sealed partial class Renderer
{
    private async Task CheckIdle()
    {
        _settings.Animations = false; _settings.OpenDelay = 60_000; _settings.FullscreenRules = [];
        _settings.Maximized = WindowBehavior.Normal; _settings.Borderless = WindowBehavior.Normal; _settings.Occupied = WindowBehavior.Normal;
        _settings.NotchEdge = _settings.LineEdge = ScreenEdge.Top; _settings.IdleTransparency = 60; _settings.IdleAfter = 3600; _settings.ClickThroughTransparency = 30;
        Program.SetProperty(app, "WindowDrags", System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(Type.GetType("BrimDeck.Native.WindowDrags, BrimDeck")!));
        var host = Program.Field(_deck, "_host")!; Program.SetProperty(host, "HoldContext", (Func<bool>)(() => true));
        var dodge = (PointerDodge)Program.Field(_deck, "_dodge")!; var failures = new List<string>(); string title = ""; int held = 0;
        void Expect(bool holds, string what) { if (holds) held++; else { failures.Add($"{title}: {what}"); Console.WriteLine($"FAIL {title}: {what}"); } }

        // What shows: the style and how see-through it is.
        string Shown()
        {
            if (_deck.IsSuppressed) return "hidden";
            var island = Program.Field(_deck, "Island")!;
            return $"{((CollapsedShape)Program.GetProperty(_deck, "Collapsed")!).Style} {Math.Round((1 - (double)Program.GetProperty(island, "SurfaceOpacity")!) * 100)}";
        }
        void Is(string what, string when) => Expect(Shown() == what, $"{when}: {Shown()} instead of {what}");
        void Window(ScreenContext context)
        {
            var reading = new ScreenReading(context, "app", "");
            Program.SetProperty(host, "Raised", reading); Program.SetField(host, "_taken", null); Program.SetField(_deck, "_context", context); Program.Call(_deck, "ApplySettings", [typeof(bool), typeof(bool), typeof(bool)], true, false, false);
        }
        void Unused()
        {
            _settings.IdleAfter = 0; Program.Call(_deck, "CheckIdle", []); _settings.IdleAfter = 3600;
        }
        Rect Area() => (Rect)Program.Call(_deck, "CompactHoverScreenRect", [])!;
        void Track(Point at)
        {
            while ((bool)Program.GetProperty(_deck, "DragArriving")!) System.Threading.Thread.Sleep(20);
            Program.Call(_deck, "TrackPointer", [typeof(Point)], at);
        }
        static Point Middle(Rect r) => new(r.X + r.Width / 2, r.Y + r.Height / 2);
        var away = new Point(-90_000, -90_000);
        // Without the keyboard, which the panel would otherwise take from the window in use.
        async Task OpenAndClose(string during)
        {
            Program.Call(_deck, "OpenFromHotkey", [typeof(DeckPage?), typeof(bool), typeof(bool), typeof(bool)], null, false, false, false);
            Expect(_deck.IsExpanded, during + ": the shortcut did not open the panel"); Unused(); Expect(_deck.IsExpanded, during + ": the open panel went idle");
            _deck.SetExpanded(false, true); await Settle();
        }
        // As the coordinator does for a notice, up to its own window.
        void Notice(string during, string expected)
        {
            bool shows = _deck.CanPresentNotice(NoticeLevel.Glow); Expect(shows, during + ": a notice cannot show");
            Program.Call(_deck, "WakeForNotice", []); Is(expected, during + ", a notice comes");
            // One that waits to show stands for it: it is in use as long.
            Program.SetField(_deck, "_noticeAfterBoot", new AttentionItem { Lane = "main", Kind = AttentionKind.Notice, Key = "n", Level = NoticeLevel.Glow });
            Program.Call(_deck, "BeginNoticePeek", []); Unused(); Expect((bool)Program.GetProperty(_deck, "IslandShown")!, during + ": the notice has no island");
            Program.SetField(_deck, "_noticeAfterBoot", null); Program.SetField(_deck, "_noticePopup", null); _deck.ApplySettings();
        }
        async Task Reset(WindowBehavior rule, WindowBehavior pointer = WindowBehavior.Normal, CompactStyle style = CompactStyle.Notch)
        {
            Program.SetProperty(app, "UserHidden", false); Window(ScreenContext.Desktop); _settings.Maximized = rule; _settings.PointerOver = pointer; _settings.Style = style;
            _deck.ApplySettings(); Track(away); await Task.Delay(PointerDodge.LeaveDelay + 40); Track(away); await Settle();
            Program.Call(Program.Field(_deck, "_idle")!, "Use", [typeof(long)], Environment.TickCount64); _deck.ApplySettings(); await Settle();
        }

        foreach (var effect in new[] { IdleBehavior.Fade, IdleBehavior.Line, IdleBehavior.Hide })
        {
            _settings.Idle = effect;
            string idle = effect switch { IdleBehavior.Fade => "Notch 60", IdleBehavior.Line => "Line 0", _ => "hidden" }, idleLine = effect switch { IdleBehavior.Fade => "Line 60", IdleBehavior.Line => "Line 0", _ => "hidden" };

            title = $"{effect}, 1 maximized as indicator"; await Reset(WindowBehavior.Line); Is("Notch 0", "at the start"); var notch = Area();
            Unused(); await Settle(); Is(idle, "idle"); Window(ScreenContext.Maximized); Is("Line 0", "maximized"); await Settle(); Unused(); Is(idleLine, "idle again"); await Settle();
            var line = Area(); Track(new Point(notch.X + 4, Middle(notch).Y)); Is(idleLine, "the pointer on the notch's old place"); Track(Middle(line)); Is("Line 0", "the pointer on the indicator's place"); Track(away);
            Unused(); await OpenAndClose("maximized"); Is("Line 0", "opened and closed"); Unused(); Notice("maximized", "Line 0"); Is("Line 0", "the notice gone");
            Unused(); Is(idleLine, "idle a third time"); Window(ScreenContext.Desktop); Is("Notch 0", "the window restored");

            title = $"{effect}, 2 full screen as hidden"; await Reset(WindowBehavior.Hide); Unused(); Is(idle, "idle"); Window(ScreenContext.Maximized); Is("hidden", "full screen"); await Settle();
            Unused(); Expect(!((IdleRest)Program.Field(_deck, "_idle")!).Active, "it counts while hidden by a rule"); Track(Middle(notch)); Is("hidden", "the pointer on its place");
            await OpenAndClose("full screen"); _deck.ApplySettings(); Is("hidden", "opened and closed"); Window(ScreenContext.Desktop); Is("Notch 0", "full screen left");

            title = $"{effect}, 3 a window that changes nothing"; await Reset(WindowBehavior.Normal); Unused(); Window(ScreenContext.Maximized); Is(idle, "another window"); Window(ScreenContext.Desktop); Is(idle, "and back"); await Settle();
            Track(effect == IdleBehavior.Hide ? new Point(notch.X + 4, Middle(notch).Y) : Middle(Area())); Is("Notch 0", "the pointer on its place"); Track(away); Unused(); await OpenAndClose("usual"); Is("Notch 0", "opened and closed");
            Unused(); Notice("usual", "Notch 0"); Is("Notch 0", "the notice gone");

            title = $"{effect}, 4 maximized as pass-through"; await Reset(WindowBehavior.PassThrough); Unused(); Window(ScreenContext.Maximized); Is("Notch 30", "maximized"); await Settle(); Unused();
            string through = effect switch { IdleBehavior.Fade => "Notch 60", IdleBehavior.Line => "Line 30", _ => "hidden" }; Is(through, "idle again"); await Settle(); Track(Middle(Area())); Is(through, "the pointer on its place");
            await OpenAndClose("pass-through"); Is("Notch 30", "opened and closed"); Unused(); Notice("pass-through", "Notch 30"); Unused(); Window(ScreenContext.Desktop); Is("Notch 0", "the window restored");

            title = $"{effect}, 6 the pointer's rule as indicator"; await Reset(WindowBehavior.Normal, WindowBehavior.Line); Unused(); Is(idle, "idle"); await Settle(); Track(Middle(Area()));
            Is("Line 0", "the pointer on it"); Expect(dodge.Active, "it is not the pointer's indicator"); Unused(); Track(new Point(notch.X + 4, Middle(notch).Y)); Is("Line 0", "the pointer on the notch's place"); Track(away);
            await Task.Delay(PointerDodge.LeaveDelay + 60); Track(away); Is("Notch 0", "the pointer gone"); Unused(); Is(idle, "idle again"); await OpenAndClose("the pointer's rule"); Is("Notch 0", "opened and closed");

            title = $"{effect}, 7 notices at the indicator off"; await Reset(WindowBehavior.Line); (_settings.NoticePopupsEnabled, _settings.NoticePopupsIncludePlain) = (true, false); Unused();
            Expect(_deck.CanPresentNotice(NoticeLevel.Plain), "a plain notice does not come to the notch"); Window(ScreenContext.Maximized); Unused(); Expect(!_deck.CanPresentNotice(NoticeLevel.Plain), "a plain notice comes to the indicator");
            Program.Call(_deck, "WakeForNotice", []); Is("Line 0", "a plain notice came");
            _settings.NoticePopupsEnabled = false; Unused(); Notice("the switch off", "Line 0"); Is("Line 0", "the notice gone"); Window(ScreenContext.Desktop); Unused(); Notice("the switch off, the window restored", "Notch 0"); Is("Notch 0", "the notice gone there");
            _settings.NoticePopupsIncludePlain = true;

            title = $"{effect}, 8 the hide shortcut"; await Reset(WindowBehavior.Normal); Unused(); app.ToggleHidden();
            if (effect == IdleBehavior.Hide) { Is("Notch 0", "once"); app.ToggleHidden(); Is("hidden", "twice"); app.ToggleHidden(); }
            else { Is("hidden", "once"); await Settle(); Unused(); Track(Middle(notch)); Is("hidden", "the pointer on its place"); app.ToggleHidden(); }
            Is("Notch 0", "at the end");

            title = $"{effect}, 9 the indicator as the style"; await Reset(WindowBehavior.Normal, style: CompactStyle.Line); Unused(); Is(idleLine, "idle"); await Settle(); Track(Middle(Area())); Is("Line 0", "the pointer on it"); Track(away);
            Unused(); await OpenAndClose("the indicator"); Is("Line 0", "opened and closed");

            title = $"{effect}, a capsule"; await Reset(WindowBehavior.Normal, style: CompactStyle.Capsule); Unused(); await Settle(); Track(Middle(Area())); Is("Capsule 0", "the pointer on it"); Track(away);

            title = $"{effect}, settings"; await Reset(WindowBehavior.Normal); Unused(); _settings.Idle = IdleBehavior.Normal; _deck.ApplySettingsKeepingRow(); Is("Notch 0", "switched off"); _settings.Idle = effect;
            _deck.ApplySettingsKeepingRow(); Unused(); _deck.Preview(true, false, CompactStyle.Notch); Is("Notch 0", "a preview"); _deck.ResumeAfterPreview(); await Settle(); Is("Notch 0", "after a preview");

            // The indicator on another edge: the surface is moved there and back only once it has been cleared.
            title = $"{effect}, the indicator at the bottom"; _settings.LineEdge = ScreenEdge.Bottom; await Reset(WindowBehavior.Normal); Unused(); await Settle(); await Task.Delay(120); await Settle(); Is(idle, "idle");
            Program.Call(_deck, "OpenFromHotkey", [typeof(DeckPage?), typeof(bool), typeof(bool), typeof(bool)], null, false, false, false); await Settle(); await Task.Delay(120); await Settle();
            Expect(_deck.IsExpanded, "the shortcut did not open the panel"); _deck.SetExpanded(false, true); await Settle(); Is("Notch 0", "opened and closed"); _settings.LineEdge = ScreenEdge.Top; _deck.ApplySettings(); await Settle(); await Task.Delay(120);
            Console.WriteLine($"done {effect}, {failures.Count} failures so far");
        }

        // The timer itself, from the end of a use.
        title = "the timer"; _settings.Idle = IdleBehavior.Fade; _settings.IdleAfter = 1; await Reset(WindowBehavior.Normal); _settings.IdleAfter = 1; Program.Call(_deck, "WakeIdle", [typeof(Action), typeof(bool)], null, true); Program.Call(_deck, "UpdateIdle", []);
        await Task.Delay(500); Is("Notch 0", "half a second"); await Task.Delay(900); Is("Notch 60", "after a second");
        // What is drawn: everything the surface is made of is as see-through, the music's backdrop too, and no shadow shows through it.
        // How opaque the picture is along a line inside the surface, above its content, in percent.
        (int Least, int Most) Drawn()
        {
            var shape = ((CollapsedShape)Program.GetProperty(_deck, "Collapsed")!).Surface; double left = shape.X - (double)Program.Field(_deck, "_windowOffset")!;
            var picture = Capture(1); var row = new uint[(int)(shape.Width * .6)]; picture.CopyPixels(new Int32Rect((int)(left + shape.Width * .2), (int)shape.Y + 3, row.Length, 1), row, row.Length * 4, 0);
            return ((int)Math.Round((row.Min(pixel => pixel >> 24)) / 2.55), (int)Math.Round((row.Max(pixel => pixel >> 24)) / 2.55));
        }
        _settings.IdleAfter = 3600; _settings.Idle = IdleBehavior.Fade;
        foreach (var style in new[] { CompactStyle.Notch, CompactStyle.Capsule })
            foreach (var backdrop in new[] { MusicBackdrop.None, MusicBackdrop.Cover, MusicBackdrop.Glow })
            {
                title = $"drawn, {style}, backdrop {backdrop}"; _settings.MusicCompactBackdrop = backdrop; await Reset(WindowBehavior.Normal, style: style);
                Expect(backdrop == MusicBackdrop.None || Program.Field(_deck, "_musicWash") is MusicWashSurface { Level: 1 }, "the backdrop does not show"); Expect(Drawn() == (100, 100), $"in use {Drawn()}");
                Unused(); await Settle(); // The glow tints the surface, which takes a little of its transparency.
                int tint = backdrop == MusicBackdrop.Glow ? 6 : 1; var idle = Drawn(); Expect(idle.Least >= 39 && idle.Most <= 40 + tint, $"idle {idle} instead of 40"); Track(Middle(Area())); Track(away); await Settle(); Expect(Drawn() == (100, 100), $"used again {Drawn()}");
                _settings.ClickThrough = true; Program.Call(_deck, "ClickThroughChanged", []); await Settle(); var through = Drawn(); Expect(through.Least >= 69 && through.Most <= 70 + tint, $"pass-through {through} instead of 70");
                _settings.ClickThrough = false; Program.Call(_deck, "ClickThroughChanged", []);
            }
        _settings.MusicCompactBackdrop = MusicBackdrop.None; _deck.ApplySettings();

        // It counts from the end of a use, not from its beginning: an open panel, and the pointer that keeps the indicator.
        foreach (var effect in new[] { IdleBehavior.Fade, IdleBehavior.Line })
        {
            string idle = effect == IdleBehavior.Fade ? "Notch 60" : "Line 0"; _settings.Idle = effect;
            title = $"{effect}, the end of a use"; await Reset(WindowBehavior.Normal); _settings.IdleAfter = 2; _deck.ApplySettings(); Program.Call(_deck, "OpenFromHotkey", [typeof(DeckPage?), typeof(bool), typeof(bool), typeof(bool)], null, false, false, false);
            await Task.Delay(1500); _deck.SetExpanded(false, true); await Task.Delay(1200); Is("Notch 0", "1.2 s after the panel closed"); await Task.Delay(1400); Is(idle, "2.6 s after it closed");
            _settings.IdleAfter = 3600; await Reset(WindowBehavior.Normal, WindowBehavior.Line); _settings.IdleAfter = 2; _deck.ApplySettings(); var there = Area(); there = new Rect(there.X + 4, there.Y + there.Height / 2, 0, 0); Track(there.TopLeft);
            Expect(dodge.Active, "the pointer did not turn it"); for (int i = 0; i < 15; i++) { await Task.Delay(100); Track(there.TopLeft); }
            Track(away); await Task.Delay(PointerDodge.LeaveDelay + 60); Track(away); await Task.Delay(1000); Is("Notch 0", "a second after the pointer left"); await Task.Delay(1500); Is(idle, "2.5 s after it left"); _settings.IdleAfter = 3600;
        }
        title = "the end of a preview"; _settings.Idle = IdleBehavior.Fade; await Reset(WindowBehavior.Normal); _settings.IdleAfter = 1; _deck.Preview(true, false, CompactStyle.Notch); await Task.Delay(1500); _deck.ResumeAfterPreview();
        await Task.Delay(600); Is("Notch 0", "0.6 s after it"); await Task.Delay(900); Is("Notch 60", "1.5 s after it"); _settings.IdleAfter = 3600;

        // The pointer was on it as pass-through began, which stops asking where the pointer is.
        title = "pass-through under the pointer"; _settings.ClickToExpand = true; await Reset(WindowBehavior.Normal); Track(Middle(Area())); Expect((bool)Program.Field(_deck, "_pointerInside")!, "the pointer is not on it");
        _settings.ClickThrough = true; Program.Call(_deck, "ClickThroughChanged", []); Unused(); await Settle(); Is("Notch 60", "idle"); _settings.ClickThrough = false; Program.Call(_deck, "ClickThroughChanged", []); Is("Notch 0", "pass-through ended"); _settings.ClickToExpand = false; Track(away);

        // Two presses of a shortcut on the way back to another edge: both wait, and both are done there.
        title = "shortcuts on the way to another edge"; _settings.Idle = IdleBehavior.Line; _settings.LineEdge = ScreenEdge.Left; await Reset(WindowBehavior.Normal); Unused(); await Settle(); await Task.Delay(120); await Settle(); Is("Line 0", "idle");
        int done = 0; for (int i = 0; i < 2; i++) Expect(!(bool)Program.Call(_deck, "WakeIdle", [typeof(Action), typeof(bool)], (Action)(() => done++), true)!, $"press {i + 1} does not wait");
        await Settle(); await Task.Delay(120); await Settle(); Is("Notch 0", "back"); Expect(done == 2, $"{done} of 2 presses done"); Expect((bool)Program.Call(_deck, "WakeIdle", [typeof(Action), typeof(bool)], null, true)!, "it still waits");
        _settings.LineEdge = ScreenEdge.Top; _deck.ApplySettings(); await Settle(); await Task.Delay(120); await Settle();

        // The pointer has brought it back: a notice waits for the shape.
        title = "a notice as it comes back"; _settings.Animations = true; await Reset(WindowBehavior.Normal); Unused(); await Task.Delay(700); await Settle(); Track(Middle(Area())); Expect((bool)Program.GetProperty(_deck, "HoldsNotices")!, "a notice does not wait");
        await Task.Delay(700); Expect(!(bool)Program.GetProperty(_deck, "HoldsNotices")!, "a notice still waits"); Track(away); _settings.Animations = false;
        _settings.Idle = IdleBehavior.Normal; _deck.ApplySettings();
        if (failures.Count > 0) throw new InvalidOperationException($"{failures.Count} of {held + failures.Count} failed");
        Console.WriteLine($"PASS {held} checks of an unused panel");
    }
}
