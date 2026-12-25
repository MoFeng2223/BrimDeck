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

    // The displays were connected, removed or rearranged.
    internal void DisplaysChanged() { if (IsLoaded) Rebuild(); }
}
