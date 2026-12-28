using BrimDeck.Core;

// A hidden panel the hotkeys open all the same (HiddenPanel): by a window rule, by the user, or by both.
internal static class HiddenPanelTests
{
    internal static void Run(Action<string, bool> check)
    {
        const PanelHiding none = PanelHiding.None, user = PanelHiding.User, window = PanelHiding.Window, noPanel = PanelHiding.NoPanel;

        bool Returns(PanelHiding hiding)
        {
            var panel = new HiddenPanel();
            return panel.Hides(hiding) && panel.Open(hiding) && !panel.Hides(hiding) && panel.Close(hiding) && panel.Hides(hiding);
        }
        check("A hotkey opens a panel hidden by a window rule, by the user or by both, and closing hides it again",
            Returns(window) && Returns(user) && Returns(user | window));

        var shown = new HiddenPanel();
        bool plain = !shown.Hides(none) && !shown.Open(none) && !shown.Close(none);
        shown.Open(none); shown.Update(window);
        check("A panel opened while nothing hides it needs no showing, and a rule or the user hiding it later hides it",
            plain && shown.Hides(window) && shown.Hides(user) && !shown.Close(window));

        var ended = new HiddenPanel();
        ended.Open(window); ended.Update(none);
        bool stays = !ended.Hides(none);
        bool again = ended.Hides(window);
        check("A rule that ends leaves the open panel as it is, to close into its collapsed shape; one that begins anew hides it",
            stays && again && !ended.Close(none));

        // A pinned panel stays open as windows change, so it can see both reasons come and go.
        var pinned = new HiddenPanel();
        pinned.Open(window); pinned.Update(window);
        bool kept = !pinned.Hides(window), byUser = pinned.Hides(user | window);
        var both = new HiddenPanel();
        both.Open(user | window); both.Update(window);
        bool ruleLeft = !both.Hides(window) && both.Hides(user | window) && both.Close(window);
        check("A pinned panel stays over a rule that goes on, the hide hotkey hides it, and one of two reasons ending keeps the other's",
            kept && byUser && ruleLeft);

        var without = new HiddenPanel();
        check("A profile rule that leaves no panel is not opened over",
            !without.Open(noPanel) && without.Hides(noPanel) && !without.Open(noPanel | user) && !without.Close(noPanel | user));
    }
}
