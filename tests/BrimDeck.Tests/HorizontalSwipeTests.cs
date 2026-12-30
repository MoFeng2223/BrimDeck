using BrimDeck.Core;

internal static class HorizontalSwipeTests
{
    private static void TouchpadPages(Action<string, bool> check)
    {
        var settings = new DeckSettings { PageOrder = [DeckPage.Usage, DeckPage.Music, DeckPage.Monitor, DeckPage.Clipboard,
            DeckPage.Devices, DeckPage.Notices, DeckPage.Agenda, DeckPage.Weather] };
        var input = new PageWheel();
        var page = DeckPage.Notices;
        var selected = new List<DeckPage>();
        var opened = new List<DeckPage>();
        DateTimeOffset At(int ms) => DateTimeOffset.UnixEpoch.AddMilliseconds(ms);
        void Preview(int turn)
        {
            if (input.Preview(settings, page, turn) && input.Target is { } tab) selected.Add(tab);
        }
        void Open()
        {
            if (input.Settle(page) is not { } target) return;
            page = target.Page;
            opened.Add(page);
        }
        input.Dragged += Preview;
        input.Lifted += Open;
        void Move(int ms, int delta)
        {
            int step = input.Swipe(delta, At(ms));
            if (step == 0) return;
            int turn = PageWheel.SwipeStep(settings, page, true, MusicGestures.Fingers(step, reversed: false));
            Preview(turn);
        }

        // Slowing down and speeding up again with the same two fingers used to count as a second swipe.
        input.Contact(1, true, At(0));
        input.Contact(2, true, At(1));
        foreach (int t in new[] { 5, 21, 38, 44, 51, 58 }) Move(t, -120);
        check("A flick highlights only the next tab while both fingers are down",
            input.Target == DeckPage.Agenda && page == DeckPage.Notices && opened.Count == 0);
        input.Contact(1, false, At(61));
        input.Contact(2, false, At(65));
        Move(155, -180);
        check("One right swipe from notices opens the planner exactly once on release", opened.SequenceEqual([DeckPage.Agenda]));

        input.Contact(3, true, At(160));
        input.Contact(4, true, At(161));
        Move(165, -120);
        Move(280, -120);
        input.Contact(3, false, At(285));
        input.Contact(4, false, At(290));
        Move(395, -120);
        check("A second swipe during inertia reaches weather without wrapping to the first page", page == DeckPage.Weather);
        input.Contact(5, true, At(400));
        input.Contact(6, true, At(401));
        Move(405, -120);
        check("A fresh swipe from weather previews the first page", input.Target == DeckPage.Usage && page == DeckPage.Weather);
        input.Contact(5, false, At(410));
        input.Contact(6, false, At(411));
        check("Releasing at the wrap opens the first page", page == DeckPage.Usage);
        input.Contact(7, true, At(420));
        input.Contact(8, true, At(421));
        Move(425, 120);
        Move(820, 120);
        check("A stationary two-finger hold cannot commit the preview",
            input.Settle(page) == null && page == DeckPage.Usage && input.Target == DeckPage.Weather);

        input.Contact(7, false, At(825));
        input.Contact(8, false, At(826));
        check("Lifting after a pause opens the preview exactly once", page == DeckPage.Weather && input.Target == null && opened.Count == 4);
        page = DeckPage.Usage;
        selected.Clear();
        opened.Clear();
        selected.Add(page);
        input.Contact(9, true, At(900));
        input.Contact(10, true, At(901));
        Move(910, -120);
        input.Move(3000, At(920));
        input.Move(5000, At(1019));
        input.Move(6399, At(1100));
        check("The initial flick turns once and a partial drag stays on music", selected.SequenceEqual([DeckPage.Usage, DeckPage.Music]));
        input.Move(6400, At(1120));
        input.Move(6400, At(1130));
        input.Move(6800, At(1150));
        input.Move(6201, At(1190));
        check("Holding still and small reversals keep the third tab selected", input.Target == DeckPage.Monitor && selected.Count == 3);
        input.Move(6201, At(6190));
        check("A five-second pause keeps the original page visible and the third tab highlighted",
            input.Held && input.Target == DeckPage.Monitor && page == DeckPage.Usage && opened.Count == 0);
        input.Move(6200, At(6210));
        input.Move(4800, At(6300));
        check("A single two-finger drag travels 1-2-3-2-1 across music without triggering a track swipe",
            selected.SequenceEqual([DeckPage.Usage, DeckPage.Music, DeckPage.Monitor, DeckPage.Music, DeckPage.Usage]));
        input.Contact(9, false, At(6310));
        input.Move(2800, At(6320));
        input.Contact(10, false, At(6330));
        Move(6350, 480);
        check("Returning to the starting tab opens no pages, including after release inertia",
            opened.Count == 0 && page == DeckPage.Usage && selected.Count == 5 && input.Target == null);

        input.Contact(11, true, At(7100));
        input.Contact(12, true, At(7101));
        input.Swipe(120, At(7110)); // Content gesture, no page turn.
        input.Move(7000, At(7120));
        input.Move(3500, At(7400));
        check("A gesture that began in a control cannot become a page drag", selected.Count == 5);
        input.Contact(11, false, At(7410));
        input.Contact(12, false, At(7420));

        input.Contact(13, true, At(7500));
        input.Contact(14, true, At(7501));
        Move(7520, -120);
        input.Move(3000, At(7540));
        input.Move(4400, At(7660));
        input.Contact(13, false, At(7670));
        input.Contact(14, false, At(7680));
        check("Dragging across music opens only the monitor on release", opened.SequenceEqual([DeckPage.Monitor]));
        input.Contact(15, true, At(7800));
        input.Contact(16, true, At(7801));
        Move(7820, -120);
        input.Cancel();
        input.Contact(15, false, At(7830));
        check("Cancelling the preview prevents a later page change on lift", opened.Count == 1 && input.Target == null);
    }

    private static void PageSwipes(Action<string, bool> check)
    {
        var start = DateTimeOffset.UtcNow;
        DateTimeOffset At(int ms) => start.AddMilliseconds(ms);

        var pages = new PageWheel();
        int Vertical(int delta, int ms, bool pad = false)
        {
            pages.Vertical(delta, pad, At(ms));
            return pages.MouseStep(delta, At(ms));
        }
        var settings = new DeckSettings { PageOrder = [DeckPage.Monitor, DeckPage.Music, DeckPage.Usage], MusicPage = false };
        int down = Vertical(-120, 0), up = Vertical(120, 10);
        check("Wheel down goes to the next shown page, up to the previous, wrapping in the configured order",
            DeckPages.Turn(settings, DeckPage.Monitor, down) == DeckPage.Usage &&
            DeckPages.Turn(settings, DeckPage.Usage, up) == DeckPage.Monitor &&
            DeckPages.Turn(settings, DeckPage.Monitor, up) == DeckPage.Agenda &&
            DeckPages.Turn(settings, DeckPage.Agenda, down) == DeckPage.Monitor);
        check("Vertical touchpad scrolling never turns pages, including whole notches within smooth scrolling",
            Vertical(120, 20, pad: true) == 0 && Vertical(-240, 30, pad: true) == 0 &&
            Vertical(-40, 500) == 0 && Vertical(-40, 510) == 0 && Vertical(-40, 520) == 0 &&
            Vertical(-120, 540) == 0 && Vertical(240, 560) == 0 && Vertical(-120, 860) == 1);
        check("Diagonal scroll is ignored and a new horizontal swipe accumulates after quiet",
            pages.Swipe(140, At(900)) == 0 && pages.Swipe(40, At(1200)) == 0 && pages.Swipe(80, At(1210)) == 1);
        pages.PageTurned(1);
        check("A long coast neither scrolls a newly exposed row nor turns another page",
            Enumerable.Range(1, 30).Select(i => At(1210 + i * 20)).All(t => pages.ContinuingTurn(t) && pages.Swipe(60, t) == 0) &&
            !pages.ContinuingTurn(At(1890)) && pages.Swipe(-360, At(1890)) == -1);

        // Five identical swipes 200 ms apart, either with a clear lift or with inertia
        // continuing until the next swipe. Each swipe must act exactly once.
        bool Repeated(int sign, bool coast)
        {
            var input = new PageWheel();
            for (int i = 0; i < 5; i++)
            {
                int turns = 0;
                for (int j = 0; j < 6; j++)
                {
                    int step = input.Swipe(sign * 40, At(i * 200 + j * 7));
                    if (step == 0) continue;
                    if (step != sign) return false;
                    input.PageTurned(step);
                    turns++;
                }
                if (turns != 1) return false;
                if (coast)
                    for (int j = 0; j < 8; j++)
                        if (input.Swipe(sign * 20, At(i * 200 + 55 + j * 20)) != 0) return false;
            }
            return true;
        }
        check("Separate page swipes in either direction do not require 300 ms of quiet", Repeated(1, false) && Repeated(-1, false));
        check("Repeated page swipes in either direction can interrupt inertia", Repeated(1, true) && Repeated(-1, true));

        int Turn(DeckPage page, bool toolbar, int delta, bool reversed = false) =>
            PageWheel.SwipeStep(settings, page, toolbar, MusicGestures.Fingers(delta, reversed));
        settings.MusicPage = true;
        check("Swipe left for previous and right for next across the music toolbar, regardless of scroll direction",
            DeckPages.Turn(settings, DeckPage.Music, Turn(DeckPage.Music, true, 1)) == DeckPage.Monitor &&
            DeckPages.Turn(settings, DeckPage.Music, Turn(DeckPage.Music, true, -1)) == DeckPage.Usage &&
            Turn(DeckPage.Music, true, -1, true) == -1 && Turn(DeckPage.Music, true, 1, true) == 1 &&
            Turn(DeckPage.Music, false, 1) == 0 && Turn(DeckPage.Music, false, -1) == 0);
        settings.MusicSwipeLeft = MusicGestureAction.None;
        check("An unassigned music gesture turns pages. Both columns of a split shelf allow page swipes",
            Turn(DeckPage.Music, false, 1) == -1 && Turn(DeckPage.Music, false, -1) == 0 &&
            Turn(DeckPage.Clipboard, false, 1) == -1 && Turn(DeckPage.Clipboard, false, -1) == 1);
        settings.ShelfArrangement = ShelfArrangement.Stacked;
        check("Stacked shelf switches columns in the body and pages in the toolbar",
            Turn(DeckPage.Clipboard, false, 1) == 0 && Turn(DeckPage.Clipboard, true, 1) == -1);
        settings.ShelfSwipeSwitch = false;
        check("Disabling the shelf gesture frees the body for page swipes", Turn(DeckPage.Clipboard, false, 1) == -1);
        settings.MouseWheel = MouseWheelAction.Volume;
        check("Volume mode leaves pages alone", Turn(DeckPage.Monitor, true, 1) == 0 && Turn(DeckPage.Monitor, false, -1) == 0);
    }

    public static void Run(Action<string, bool> check)
    {
        TouchpadPages(check);
        PageSwipes(check);
        var start = DateTimeOffset.UtcNow;
        DateTimeOffset At(int ms) => start.AddMilliseconds(ms);

        var swipe = new HorizontalSwipe();
        var tilt = new HorizontalSwipe();
        check("HorizontalSwipe accumulates parts into one swipe, ignores coasting/held tilt, and acts again after quiet",
            swipe.Feed(40, At(0)) == 0 && swipe.Feed(40, At(10)) == 0 && swipe.Feed(40, At(20)) == 1
            && swipe.Feed(200, At(30)) == 0 && swipe.Feed(120, At(300)) == 0
            && swipe.Feed(-120, At(600)) == -1
            && tilt.Feed(120, At(0)) == 1 && tilt.Feed(120, At(100)) == 0 && tilt.Feed(120, At(200)) == 0);

        swipe = new HorizontalSwipe();
        var turnBack = new HorizontalSwipe();
        check("HorizontalSwipe reverses cleanly during coasting and resets count on partial turn-back",
            swipe.Feed(120, At(0)) == 1 && swipe.Feed(60, At(20)) == 0 && swipe.Feed(-30, At(40)) == 0 && swipe.Feed(40, At(60)) == 0
            && swipe.Feed(-60, At(80)) == 0 && swipe.Feed(-60, At(100)) == -1 && swipe.Feed(-80, At(120)) == 0
            && swipe.Feed(70, At(140)) == 0 && swipe.Feed(50, At(160)) == 1
            && turnBack.Feed(100, At(0)) == 0 && turnBack.Feed(-100, At(10)) == 0 && turnBack.Feed(-20, At(20)) == -1);

        swipe = new HorizontalSwipe();
        swipe.Vertical(At(0));
        var mixed = new HorizontalSwipe();
        mixed.Vertical(At(0));
        check("HorizontalSwipe suppresses horizontal motion during vertical scroll and recovers after quiet",
            swipe.Feed(200, At(50)) == 0 && swipe.Feed(200, At(100)) == 0 && swipe.Feed(120, At(400)) == 1
            && mixed.Feed(200, At(50)) == 0 && mixed.Feed(-200, At(100)) == 0 && mixed.Feed(200, At(150)) == 0);

        var wheel = new WheelSteps();
        var touchpad = new WheelSteps();
        check("WheelSteps steps once a notch at any pace, and once a touchpad's swipe, also when a part of it is a whole notch",
            wheel.Feed(120, At(0)) == 1 && wheel.Feed(120, At(10)) == 1 && wheel.Feed(-240, At(20)) == -2 && wheel.Feed(0, At(30)) == 0
            && touchpad.Feed(-119, At(0)) == 0 && touchpad.Feed(-1, At(10)) == -1 && touchpad.Feed(-120, At(20)) == 0 && touchpad.Feed(-90, At(40)) == 0
            && touchpad.Feed(120, At(400)) == 1);

        // Precision touchpad pace: ~7 ms while moving, 15-25 ms while coasting.
        swipe = new HorizontalSwipe();
        int[] fingers = [0, 7, 14, 21, 28, 35], coast = [50, 70, 85, 105, 120, 140];
        check("Precision touchpad suppresses coasting and allows a consecutive same-way swipe during coast",
            fingers.Select(t => swipe.Feed(-150, At(t))).Count(s => s != 0) == 1
            && coast.All(t => swipe.Feed(-60, At(t)) == 0)
            && new[] { 147, 154, 161, 168, 175 }.Select(t => swipe.Feed(-300, At(t))).Where(s => s != 0).SequenceEqual([-1]));

        var spike = new HorizontalSwipe();
        check("Irregular start pace and a single opposite spike mid-swipe do not trigger",
            swipe.Feed(-150, At(187)) == 0 && new[] { 194, 201, 208 }.All(t => swipe.Feed(-150, At(t)) == 0)
            && spike.Feed(-300, At(0)) == -1 && spike.Feed(-150, At(7)) == 0 && spike.Feed(320, At(20)) == 0
            && spike.Feed(-100, At(27)) == 0 && spike.Feed(-300, At(50)) == 0);

        // Straight drag path helper (~4 DIP steps, optional cross-axis wobble).
        static List<(double X, double Y)> Line(double dx, double dy, double wobble = 0)
        {
            int steps = (int)Math.Ceiling(Math.Max(Math.Abs(dx), Math.Abs(dy)) / 4);
            return [.. Enumerable.Range(0, steps + 1).Select(i => (dx * i / steps + (dy != 0 && dx == 0 ? wobble * (i % 2) : 0), dy * i / steps + (dx != 0 ? wobble * (i % 2) : 0)))];
        }
        check("MusicGestures recognizes straight and slightly slanted drags and ignores short drags",
            MusicGestures.Direction(Line(30, 0)) == GestureDirection.None
            && MusicGestures.Direction(Line(-60, 0)) == GestureDirection.Left
            && MusicGestures.Direction(Line(80, 0, 1.5)) == GestureDirection.Right
            && MusicGestures.Direction(Line(0, -50)) == GestureDirection.Up
            && MusicGestures.Direction(Line(0, 70, 1.5)) == GestureDirection.Down
            && MusicGestures.Direction(Line(90, 25)) == GestureDirection.Right);

        var scribble = Enumerable.Range(0, 200).Select(i => i / 199.0 * 4 * Math.PI).Select(t => (t * 12 + 35 * Math.Sin(t), 30 * Math.Cos(t) - 30)).ToList();
        var bulge = Enumerable.Range(0, 41).Select(i => (i * 3.0, 40 * Math.Sin(i / 40.0 * Math.PI))).ToList();
        check("MusicGestures rejects diagonal, turn-back, looping scribble, and wide-bulge drags",
            MusicGestures.Direction(Line(60, 50)) == GestureDirection.None
            && MusicGestures.Direction([.. Line(-80, 0), .. Line(80, 0).Select(p => (p.X - 80, p.Y))]) == GestureDirection.None
            && MusicGestures.Direction([.. Line(120, 0), .. Line(-70, 0).Select(p => (p.X + 120, p.Y))]) == GestureDirection.None
            && MusicGestures.Direction(scribble) == GestureDirection.None
            && MusicGestures.Direction(bulge) == GestureDirection.None);

        var settings = new DeckSettings { MusicDragUp = MusicGestureAction.PlayPause };
        check("MusicGestures maps drag actions, detects disabled drags, and sanitizes unknown actions",
            MusicGestures.Drag(settings, GestureDirection.Left) == MusicGestureAction.PreviousTrack
            && MusicGestures.Drag(settings, GestureDirection.Right) == MusicGestureAction.NextTrack
            && MusicGestures.Drag(settings, GestureDirection.Up) == MusicGestureAction.PlayPause
            && MusicGestures.Drag(settings, GestureDirection.Down) == MusicGestureAction.PlayerVolumeDown
            && MusicGestures.AnyDrag(settings)
            && !MusicGestures.AnyDrag(new DeckSettings { MusicDragLeft = MusicGestureAction.None, MusicDragRight = MusicGestureAction.None,
                MusicDragUp = MusicGestureAction.None, MusicDragDown = MusicGestureAction.None })
            && new DeckSettings { MusicSwipeLeft = (MusicGestureAction)99 }.MusicSwipeLeft == MusicGestureAction.None);

        check("MusicGestures finger direction respects standard and reversed scroll",
            MusicGestures.Fingers(1, reversed: false) == GestureDirection.Left && MusicGestures.Fingers(1, reversed: true) == GestureDirection.Right
            && MusicGestures.Fingers(-1, reversed: false) == GestureDirection.Right && MusicGestures.Fingers(-1, reversed: true) == GestureDirection.Left);

        check("MusicGestures volume drag computes sign and clamps level for system and player volume",
            MusicGestures.VolumeSign(GestureDirection.Up, MusicGestureAction.VolumeUp) == -1
            && MusicGestures.VolumeSign(GestureDirection.Right, MusicGestureAction.VolumeDown) == -1
            && MusicGestures.VolumeSign(GestureDirection.Left, MusicGestureAction.NextTrack) == 0
            && MusicGestures.VolumeSign(GestureDirection.Up, MusicGestureAction.PlayerVolumeUp) == -1
            && MusicGestures.VolumeSign(GestureDirection.Right, MusicGestureAction.PlayerVolumeDown) == -1
            && Math.Abs(MusicGestures.VolumeLevel(.5, -1, -40) - .7) < 1e-9 && Math.Abs(MusicGestures.VolumeLevel(.5, -1, 20) - .4) < 1e-9
            && MusicGestures.VolumeLevel(.9, 1, 100) == 1 && MusicGestures.VolumeLevel(.1, -1, 100) == 0);

        check("Player volume actions are distinct from system volume and step in clamped tenths",
            MusicGestures.IsPlayerVolume(MusicGestureAction.PlayerVolumeUp)
            && !MusicGestures.IsSystemVolume(MusicGestureAction.PlayerVolumeDown) && !MusicGestures.IsPlayerVolume(MusicGestureAction.VolumeUp)
            && MusicGestures.IsVolume(MusicGestureAction.PlayerVolumeDown) && MusicGestures.IsVolume(MusicGestureAction.VolumeDown)
            && !MusicGestures.IsVolume(MusicGestureAction.PlayPause)
            && MusicGestures.PlayerVolumeStepped(.5, MusicGestureAction.PlayerVolumeUp) == .6
            && MusicGestures.PlayerVolumeStepped(.5, MusicGestureAction.PlayerVolumeDown) == .4
            && MusicGestures.PlayerVolumeStepped(.95, MusicGestureAction.PlayerVolumeUp) == 1
            && MusicGestures.PlayerVolumeStepped(.04, MusicGestureAction.PlayerVolumeDown) == 0);
    }
}
