using BrimDeck;

namespace ReadmeMedia;

// The settings pages by the numbers the scenes draw them by.
internal static class SettingsPages
{
    private static readonly (BrimDeck.SettingsPage Page, string? Section)[] Places =
    [
        (BrimDeck.SettingsPage.General, null), (BrimDeck.SettingsPage.Look, null), (BrimDeck.SettingsPage.Features, null), (BrimDeck.SettingsPage.Usage, null), (BrimDeck.SettingsPage.Usage, "prices"), (BrimDeck.SettingsPage.Music, null), (BrimDeck.SettingsPage.Music, "players"),
        (BrimDeck.SettingsPage.About, null), (BrimDeck.SettingsPage.Look, "theme"), (BrimDeck.SettingsPage.Monitor, null), (BrimDeck.SettingsPage.Monitor, "sensors"), (BrimDeck.SettingsPage.Controls, null), (BrimDeck.SettingsPage.Devices, null), (BrimDeck.SettingsPage.Shelf, "clip"), (BrimDeck.SettingsPage.Shelf, "files"),
        (BrimDeck.SettingsPage.Music, "gestures"), (BrimDeck.SettingsPage.Profiles, null), (BrimDeck.SettingsPage.Shelf, null), (BrimDeck.SettingsPage.Shelf, "sync"), (BrimDeck.SettingsPage.Notices, null), (BrimDeck.SettingsPage.Notices, "apps"), (BrimDeck.SettingsPage.Agents, null), (BrimDeck.SettingsPage.Notices, "mail"),
        (BrimDeck.SettingsPage.Planner, null), (BrimDeck.SettingsPage.Weather, null), (BrimDeck.SettingsPage.Music, "lyrics")
    ];
    public static int Count => Places.Length;
    public static void ShowPage(this SettingsWindow window, int page) => window.Go(new(Places[page].Page, Places[page].Section));
}
