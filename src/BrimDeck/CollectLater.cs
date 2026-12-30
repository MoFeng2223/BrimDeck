using System.Runtime;
using System.Windows.Threading;

namespace BrimDeck;

// A full garbage collection stops every thread for 14 to 70 ms. While something moves or a page changes under the user's hand the
// runtime is asked to leave them until it has been still for a moment. It still collects when memory runs short. UI thread only.
internal static class CollectLater
{
    private const int Still = 200;
    private static DispatcherTimer? _timer;
    private static GCLatencyMode _latency;
    private static long _heldAt;

    // Called again for as long as it goes on: each call holds them off a little longer.
    public static void Hold()
    {
        _heldAt = Environment.TickCount64;
        if (_timer is null)
        {
            _timer = new() { Interval = TimeSpan.FromMilliseconds(250) };
            _timer.Tick += (_, _) => { if (Environment.TickCount64 - _heldAt < Still) return; _timer.Stop(); GCSettings.LatencyMode = _latency; };
        }
        if (_timer.IsEnabled) return;
        _latency = GCSettings.LatencyMode;
        GCSettings.LatencyMode = GCLatencyMode.LowLatency;
        _timer.Start();
    }
}
