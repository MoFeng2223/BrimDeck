using BrimDeck.Core;

namespace BrimDeck;

// The features the user switches: each shows on the collapsed island, as a page of the expanded panel, or both. The notch and the
// capsule share the collapsed switch and the order of their parts. With both off, the feature stops working.
internal static class Features
{
    // Part: what it is on the island. Page: its page in the panel. The equalizer and the clock have no page.
    internal sealed record Feature(SettingsPage Settings, CompactPart Part, DeckPage? Page, Func<DeckSettings, bool> InPart, Action<DeckSettings, bool> SetPart, Func<DeckSettings, bool>? InPanel = null, Action<DeckSettings, bool>? SetPanel = null);

    public static readonly Feature[] All =
    [
        new(SettingsPage.Usage, CompactPart.Rings, DeckPage.Usage, s => s.NotchSummary, (s, on) => s.NotchSummary = s.CapsuleSummary = on, s => s.UsagePage, (s, on) => s.UsagePage = on),
        new(SettingsPage.Music, CompactPart.Music, DeckPage.Music, s => s.NotchMusic, (s, on) => s.NotchMusic = s.CapsuleMusic = on, s => s.MusicPage, (s, on) => s.MusicPage = on),
        new(SettingsPage.Music, CompactPart.Equalizer, null, s => s.NotchEqualizer, (s, on) => s.NotchEqualizer = s.CapsuleEqualizer = on),
        new(SettingsPage.Monitor, CompactPart.Monitor, DeckPage.Monitor, s => s.NotchMonitor, (s, on) => s.NotchMonitor = s.CapsuleMonitor = on, s => s.MonitorPage, (s, on) => s.MonitorPage = on),
        new(SettingsPage.Shelf, CompactPart.Transfer, DeckPage.Clipboard, s => s.NotchTransfer, (s, on) => s.NotchTransfer = s.CapsuleTransfer = on, s => s.ClipboardPage, (s, on) => s.ClipboardPage = on),
        new(SettingsPage.Devices, CompactPart.Devices, DeckPage.Devices, s => s.NotchDevices, (s, on) => s.NotchDevices = s.CapsuleDevices = on, s => s.DevicesPage, (s, on) => s.DevicesPage = on),
        new(SettingsPage.Weather, CompactPart.Weather, DeckPage.Weather, s => s.NotchWeather, (s, on) => s.NotchWeather = s.CapsuleWeather = on, s => s.WeatherPage, (s, on) => s.WeatherPage = on),
        new(SettingsPage.Notices, CompactPart.Notices, DeckPage.Notices, s => s.NotchNotices, (s, on) => s.NotchNotices = s.CapsuleNotices = on, s => s.NoticesPage, (s, on) => s.NoticesPage = on),
        new(SettingsPage.Planner, CompactPart.Agenda, DeckPage.Agenda, s => s.NotchAgenda, (s, on) => s.NotchAgenda = s.CapsuleAgenda = on, s => s.AgendaPage, (s, on) => s.AgendaPage = on),
        new(SettingsPage.Clock, CompactPart.Clock, null, s => s.NotchClock, (s, on) => s.NotchClock = s.CapsuleClock = on)
    ];

    // Whether the feature set up on this page works: a switch of it is on and takes effect. An indicator that opens the panel has no
    // collapsed form, where notices count only by their page (DeckSettings.NoticesOn).
    public static bool IsOn(DeckSettings settings, SettingsPage page) => page == SettingsPage.Notices ? settings.NoticesOn
        : All.Where(feature => feature.Settings == page).Any(feature => ShowsCollapsed(settings, feature.Part) || feature.InPanel?.Invoke(settings) == true);

    // Whether the part's switch takes effect: the file transfer's count and the planner's part need their page (DeckSettings.ShowsTransfer, ShowsAgenda).
    public static bool ShowsCollapsed(DeckSettings settings, CompactPart part) => All.First(feature => feature.Part == part).InPart(settings)
        && (part != CompactPart.Transfer || settings.ClipboardPage && settings.ShelfShown != ShelfShown.Clipboard) && (part != CompactPart.Agenda || settings.AgendaPage);

    // The whole order after those of its items that show were put in another one: the others keep their places.
    public static List<T> Reorder<T>(IReadOnlyList<T> whole, IReadOnlyList<T> shown)
    { var next = new Queue<T>(shown); return [.. whole.Select(item => shown.Contains(item) ? next.Dequeue() : item)]; }
}
