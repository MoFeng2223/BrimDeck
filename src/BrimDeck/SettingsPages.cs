using System.Windows;
using System.Windows.Controls;
using BrimDeck.Core;

namespace BrimDeck;

// The pages of the settings, each described in its own file (SettingsPage.<Name>.cs).
public sealed partial class SettingsWindow
{
    private static string BasicsGroup => Loc.T("基础", "Basics");
    private static string FeaturesGroup => Loc.T("功能", "Features");
    private static string OtherGroup => Loc.T("其他", "Other");

    private IEnumerable<PageSpec> Describe()
    {
        _alsoFound.Clear();
        return [FeaturesPage(), GeneralPage(), LookPage(), WindowPage(), ControlsPage(), ProfilePage(), UsagePage(), MusicPage(), MonitorPage(), ShelfPage(),
            DevicesPage(), WeatherPage(), NoticePage(), AgentsPage(), PlannerPage(), ClockPage(), AboutPage()];
    }

    // ---- Until every page is described by rows: the pages as they were, shown inside the new ones, and their numbers ----
    private static readonly (SettingsPage Page, string? Section)[] LegacyPlaces =
    [
        (SettingsPage.General, null), (SettingsPage.Look, null), (SettingsPage.Features, null), (SettingsPage.Usage, null), (SettingsPage.Usage, "prices"), (SettingsPage.Music, null), (SettingsPage.Music, "players"),
        (SettingsPage.About, null), (SettingsPage.Look, "theme"), (SettingsPage.Monitor, null), (SettingsPage.Monitor, "sensors"), (SettingsPage.Controls, null), (SettingsPage.Devices, null), (SettingsPage.Shelf, "clip"), (SettingsPage.Shelf, "files"),
        (SettingsPage.Music, "gestures"), (SettingsPage.Profiles, null), (SettingsPage.Shelf, null), (SettingsPage.Shelf, "sync"), (SettingsPage.Notices, null), (SettingsPage.Notices, "apps"), (SettingsPage.Agents, null), (SettingsPage.Notices, "mail"),
        (SettingsPage.Planner, null), (SettingsPage.Weather, null), (SettingsPage.Music, "local")
    ];
    public void ShowPage(int page) { var (to, section) = LegacyPlaces[page]; if (to == _at.Page && _content.Children.Count > 0) Rebuild(); else Go(new(to, section)); }
    private bool On(params int[] pages) => pages.Any(page => LegacyPlaces[page].Page == _at.Page);
    private SectionSpec Legacy(string id, string title, Action build) => new() { Id = id, Title = title, Top = () => Collect(build) };
    private void LegacyLeave()
    {
        ClearAgentRows(); _expandedSource = null; _openSizes.Clear(); _openSeeThrough.Clear(); _phraseEdit = null; _agendaResult = null;
        WatchThemeFolder(false); LeaveLocalLyrics();
    }
    private void LegacyReset()
    {
        _appRowMotionVersions.Clear(); _sourceRows.Clear(); _ringChoices.Clear(); _appRows = null;
        _exceptionsReservedHeight = 0; _exceptionsOpen = false; _exceptionsHost = null; _ignoredOpen = false; _ignoredHost = null;
        if (_scroll is not null) _scroll.ScrollChanged -= ExceptionsScrollChanged;
        _refreshSensors = null; _categories = _favorites = null; _aboutUpdateView = null;
    }
    // The displays were connected, removed or rearranged.
    internal void DisplaysChanged() { if (IsLoaded) Rebuild(); }
    // The style shortcut changed the collapsed style.
    internal void CompactStyleChanged() { if (IsLoaded && _at.Page == SettingsPage.Look) Rebuild(); }
}
