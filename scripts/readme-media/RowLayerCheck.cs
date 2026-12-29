using System.Collections;
using System.Reflection;
using System.Windows;
using System.Windows.Media.Imaging;
using BrimDeck;
using BrimDeck.Core;

namespace ReadmeMedia;

internal sealed partial class Renderer
{
    // The bars alone on the row's layer (RowLayer), given up while a notice covers the island for longer than an empty layer
    // keeps its surface, have to be drawn again afterwards (issue 642). The real panel is used, off screen.
    private async Task CheckRowLayer()
    {
        _settings.Style = CompactStyle.Capsule;
        _settings.MusicText = CompactMusicText.None;
        _settings.EqualizerAlways = true;
        _settings.MusicCompactCover = true;
        _settings.CapsuleSummary = false;
        _settings.CapsuleOrder = [CompactPart.Equalizer, CompactPart.Clock];
        _deck.ApplySettings();
        _deck.SetExpanded(false, true);
        await Settle();
        if (_deck.Left >= -10000) throw new InvalidOperationException("Expected an off-screen panel.");
        _deck.Opacity = 1;
        var type = Type.GetType("BrimDeck.RowLayer, BrimDeck")!;
        void Commit() => type.GetMethod("CommitAll", Program.Any)!.Invoke(null, null);
        object? Layer() => Program.Field(_deck, "_rowLayer");
        int Number(object target, string name) => (int)Program.Field(target, name)!;
        async Task Until(string what, Func<bool> done)
        {
            for (long end = Environment.TickCount64 + 5000; !done(); await Task.Delay(30))
                if (Environment.TickCount64 > end) throw new InvalidOperationException("Timed out: " + what);
        }
        // One step of the bars, handed to the layer when it takes them.
        bool Drawn()
        {
            var bars = Program.Field(_deck, "_compactEqualizer")!;
            Program.Call(bars, "Tick", [typeof(float), typeof(bool), typeof(double), typeof(int)], .5f, true, .033, 0);
            Commit();
            return Layer() is not null && Program.Field(bars, "_piece") is { } piece && (bool)Program.GetProperty(piece, "On")!;
        }
        unsafe int Pixels()
        {
            var layer = Layer()!;
            var piece = Program.Field(Program.Field(_deck, "_compactEqualizer")!, "_piece")!;
            int width = Number(layer, "_width"), height = Number(layer, "_height");
            int left = Number(piece, "X") - Number(layer, "_left"), top = Number(piece, "Y") - Number(layer, "_top");
            int right = left + Number(piece, "W"), bottom = top + Number(piece, "H");
            if (left < 0 || top < 0 || right > width || bottom > height)
                throw new InvalidOperationException($"The bars ({left},{top} to {right},{bottom}) lie outside the layer's surface ({width}x{height}).");
            var bits = (byte*)Pointer.Unbox(Program.Field(layer, "_bits")!);
            int lit = 0;
            for (int y = top; y < bottom; y++)
                for (int x = left; x < right; x++)
                    if (bits[(y * width + x) * 4 + 3] > 0) lit++;
            return lit;
        }
        void Cover(bool covered) => Program.Call(_deck, "SetIslandCovered", [typeof(bool), typeof(bool), typeof(bool)], covered, false, true);

        await Until("the layer takes the bars", Drawn);
        void Playback(MediaState state)
        {
            var track = _track with { State = state };
            Program.Call(_deck, "ApplyMediaUpdate", [typeof(MediaTrack), typeof(IReadOnlyList<MediaTrack>), typeof(BitmapSource), typeof(bool)],
                track, new[] { track, _other }, _cover, false);
            _deck.UpdateLayout();
        }
        FrameworkElement Bars() => (FrameworkElement)Program.Field(_deck, "_compactEqualizer")!;
        var original = Bars();
        Playback(MediaState.Paused);
        if (Bars() != original) throw new InvalidOperationException("Pausing replaced the always-visible bars.");
        Playback(MediaState.Playing);
        if (Bars() != original) throw new InvalidOperationException("Resuming replaced the always-visible bars.");

        // Rebuilding is necessary if pausing hides the cover. When it returns, check before a later
        // tick can correct the coordinates that the first OnRender offered to the layer.
        _settings.MusicPausedHide = PausedMusicHide.Cover;
        Drawn();
        var heights = ((double[])Program.Field(original, "_levels")!).ToArray();
        Playback(MediaState.Paused);
        if (Bars() == original) throw new InvalidOperationException("The row did not respond to the cover being hidden.");
        if (!heights.Any(h => h > 0) || !heights.SequenceEqual((double[])Program.Field(Bars(), "_levels")!))
            throw new InvalidOperationException("Hiding the cover reset the displayed heights.");
        await Until("paused bars", Drawn);
        double pausedX = Bars().TranslatePoint(new Point(), _deck).X;
        Playback(MediaState.Playing);
        var resumed = Bars();
        double x = resumed.TranslatePoint(new Point(), _deck).X;
        if (x <= pausedX) throw new InvalidOperationException("The cover did not move the bars to the right.");
        void CheckPosition()
        {
            if (Program.Field(resumed, "_piece") is { } piece && (bool)Program.GetProperty(piece, "On")!
                && Number(piece, "X") != (int)Math.Floor(x + 1e-6))
                throw new InvalidOperationException($"The layer placed the bars at {Number(piece, "X")} instead of {x}.");
        }
        CheckPosition();
        await Until("resumed bars", Drawn);
        CheckPosition();
        Console.WriteLine("PASS: playback keeps unchanged bars and a returning cover places them correctly");
        if (Pixels() == 0) throw new InvalidOperationException("The layer shows no bars before the notice.");
        Cover(true);
        await Until("the layer is empty", () =>
        {
            Commit();
            return ((ICollection)Program.Field(Layer()!, "_leaving")!).Count == 0 && (double)Program.Field(Layer()!, "_emptySince")! != 0;
        });
        // As if the notice had covered the island for longer than EmptyKeep.
        Program.SetField(Layer()!, "_emptySince", (double)Program.Field(Layer()!, "_emptySince")! - 60);
        Commit();
        if ((Number(Layer()!, "_width"), Number(Layer()!, "_height")) != (64, 16)) throw new InvalidOperationException("An empty layer kept its surface.");
        Cover(false);
        await Until("the layer takes the bars again", Drawn);
        if (Pixels() == 0) throw new InvalidOperationException("The layer shows no bars after the notice.");
        Console.WriteLine("PASS: the bars are drawn again after a long notice emptied the row's layer");

        // The open page is built anew when the song stops. Its bars come to rest from where they stood, and then their frames end.
        _settings.Animations = true;
        _deck.SetExpanded(true, true); SelectPage(DeckPage.Music);
        foreach (var stop in new[] { MediaState.Paused, MediaState.Stopped })
        {
            Playback(MediaState.Playing);
            await Until("the page's bars run", () => (bool)Program.Field(_deck, "_musicFrames")! && (bool)Program.Field(_deck, "_musicFramesPage")!);
            object PageBars() => Program.Field(_deck, "_musicEqualizer")!;
            double[] PageLevels() => ((double[])Program.Field(PageBars(), "_levels")!).ToArray();
            var playing = PageBars(); var stood = PageLevels();
            Array.Fill(stood, .8, 0, 3);
            ((MusicEqualizer)playing).Show(stood, true);
            Playback(stop);
            if (PageBars() == playing) throw new InvalidOperationException("The page was not built anew when the song stopped.");
            if (PageLevels()[2] < .7) throw new InvalidOperationException($"{stop}: the page's bars fell at once: {string.Join(' ', PageLevels())}");
            // The wave reaches bars that were at rest when the song stopped.
            bool passed = false;
            await Until("the page's bars come to rest", () => { passed |= PageLevels()[4] > .2; return ((MusicEqualizer)PageBars()).IsAtRest; });
            if (!passed) throw new InvalidOperationException($"{stop}: the wave did not pass along the page's bars.");
            await Until("the page's frames end", () => !(bool)Program.Field(_deck, "_musicFrames")!);
        }
        Console.WriteLine("PASS: the wave passes out of the page's bars when the song stops, and their frames end");
    }
}
