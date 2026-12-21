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
                ? IndicatorFillValues.Quota(app, Snapshots) : null,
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
        // The fill runs along the indicator's own length, whatever length is set; a side edge turns it down the screen.
        double length = double.IsFinite(Collapsed.Surface.Width) ? Math.Max(0, Collapsed.Surface.Width) : 0;
        if (_frame.Across) IndicatorFill.Height = length * value; else IndicatorFill.Width = length * value;
    }

    private void HideIndicatorFill()
    {
        if (IndicatorFill.Visibility != Visibility.Collapsed) IndicatorFill.Visibility = Visibility.Collapsed;
    }
}
