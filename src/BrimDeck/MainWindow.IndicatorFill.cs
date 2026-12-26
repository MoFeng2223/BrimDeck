using System.Windows;
using BrimDeck.Core;
using BrimDeck.Native;

namespace BrimDeck;

// The fill inside the indicator (IndicatorFill in MainWindow.xaml): a rounded segment along the line, as long as the share
// the chosen source reports (DeckSettings.ShownIndicatorFill), in the theme's indicatorProgress colour. One source shows at a
// time: the playback progress, the chosen AI application's quota, a system reading's share, the machine's battery or the
// chosen wireless device's charge (IndicatorFillValues). Hidden while the panel is open, in another style, or while the
// source has no reading.
public partial class MainWindow
{
    // The share the fill currently draws, eased to each new reading as the collapsed readings' dials are (MonitorStrip): over
    // Eased.Seconds on the row clock at the memory mode's rate, with no motion when animations are off or the mode eases
    // nothing. The first reading of a filling indicator is taken at once, as a dial's first reading is.
    private Eased _indicatorFillShare;
    private bool _indicatorFillHas;
    private readonly object _indicatorFillFrames = new();
    private static readonly Func<MemoryPlan, int> FillEaseRate = static plan => Math.Max((int)CompactSmoothing.Ten, (int)plan.Smoothing);

    internal void RefreshIndicatorFill() => UpdateIndicatorFill();

    private void UpdateIndicatorFill()
    {
        if (_expanded || EffectiveStyle != CompactStyle.Line)
        {
            HideIndicatorFill();
            return;
        }
        double? share = Settings.ShownIndicatorFill switch
        {
            IndicatorFillSource.Music => _mediaTrack is { HasTimeline: true, State: not MediaState.Stopped } track
                ? IndicatorFillValues.Music(_seekPreview.Position(track, DateTimeOffset.UtcNow), track.Duration) : null,
            IndicatorFillSource.Quota => IndicatorFillValues.QuotaApp(Settings.ConfiguredApps, Settings.IndicatorFillApp) is { } app
                ? _app.IndicatorFillQuota(app, Snapshots) : null,
            IndicatorFillSource.Devices => IndicatorFillValues.Device(DeviceLists.Ordered(_app.Devices?.Showing ?? [], Settings.DeviceChoices), Settings.IndicatorFillDevice) is { } device
                ? IndicatorFillValues.DeviceCharge(device) : null,
            IndicatorFillSource.Off => null,
            var source => IndicatorFillValues.Monitor(source, _app.Monitor?.Latest)
        };
        if (share is not { } value)
        {
            HideIndicatorFill();
            return;
        }
        IndicatorFill.Visibility = Visibility.Visible;
        double now = Eased.Now;
        bool moving;
        if (!_indicatorFillHas) { _indicatorFillShare = new Eased(value); _indicatorFillHas = true; moving = false; }
        else moving = _indicatorFillShare.Set(value, Animates && !_islandCovered && IsVisible && _app.MemoryPlan.Smoothing != CompactSmoothing.Off, now, Eased.Seconds, followSmall: true);
        if (moving)
        {
            RowFrames.Start(_indicatorFillFrames, IndicatorFillFrame, FillEaseRate);
            ApplyIndicatorFill(_indicatorFillShare.At(now));
        }
        else ApplyIndicatorFill(value);
    }

    // One frame of the fill's move on the row clock (RowFrames). A hidden window takes the target at once, so no frame is left
    // holding a half-way width for when it shows again.
    private bool IndicatorFillFrame(double now)
    {
        if (!_indicatorFillHas || _expanded || EffectiveStyle != CompactStyle.Line) return false;
        if (!IsVisible) { ApplyIndicatorFill(_indicatorFillShare.Target); return false; }
        ApplyIndicatorFill(_indicatorFillShare.At(now));
        return _indicatorFillShare.Moving(now);
    }

    // The fill runs along the indicator's own length, whatever length is set; a side edge turns it down the screen.
    private void ApplyIndicatorFill(double share)
    {
        double length = double.IsFinite(Collapsed.Surface.Width) ? Math.Max(0, Collapsed.Surface.Width) : 0;
        if (_frame.Across) IndicatorFill.Height = length * share; else IndicatorFill.Width = length * share;
    }

    private void HideIndicatorFill()
    {
        if (IndicatorFill.Visibility != Visibility.Collapsed) IndicatorFill.Visibility = Visibility.Collapsed;
        if (_indicatorFillHas)
        {
            _indicatorFillHas = false;
            RowFrames.Stop(_indicatorFillFrames);
        }
    }
}
