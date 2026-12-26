using System.Diagnostics;
using System.Windows;
using System.Windows.Threading;

namespace BrimDeck;

// Long lists are made a few rows at a time: the first with the page, the others between other work, so that the window takes input
// and draws meanwhile.
public sealed partial class SettingsWindow
{
    // Asked later: whether the page open now is still the one open. Another page, the same one built again and the window's closing end it.
    private Func<bool> ThisPage() { var page = _content; return () => _content == page && PresentationSource.FromVisual(this) is not null; }

    // What a list still has to make. next makes one row and says whether more are to come; made is called after each turn. The turns go
    // on while wanted holds, by default while the page they began on is open. While a row of the page is dragged they
    // wait for the drag to end.
    private sealed class RestOfList(SettingsWindow window, Func<bool> next, Action? made = null, Func<bool>? wanted = null)
    {
        private readonly Func<bool> _wanted = wanted ?? window.ThisPage();
        private bool _asked;

        // Makes rows for this long, one at least, and leaves the others for later turns. Without a window on screen all are made at once.
        public void Go(double time = LaterTurn) { if (!_asked) Turn(window.IsVisible ? time : double.PositiveInfinity); }
        private void Turn(double time)
        {
            if (window.Dragging) { _asked = true; window._afterDrag.Add(Again); return; }
            var clock = Stopwatch.StartNew(); bool more;
            using (window.OwnFonts()) { do more = next(); while (more && clock.Elapsed.TotalMilliseconds < time); made?.Invoke(); }
            if (!more) return;
            _asked = true;
            window.Dispatcher.BeginInvoke(DispatcherPriority.Background, Again);
        }
        private void Again() { _asked = false; if (_wanted()) Turn(LaterTurn); }
    }
}
