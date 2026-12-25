using BrimDeck.Core;

// Taking back one change of the settings (SettingsUndo).
internal static class SettingsUndoTests
{
    internal static void Run(Action<string, bool> check)
    {
        static DeckSettings Then(DeckSettings from, Action<DeckSettings> edit) { var settings = from.Copy(); edit(settings); settings.Normalize(); return settings; }

        var was = Then(new(), s => { s.ClickThrough = s.ClickThroughByRule = true; s.QuickSize = PanelSize.Spacious; });
        var after = Then(was, s => { s.ClickThrough = s.ClickThroughByRule = false; s.QuickSize = null; });
        check("What a change brought along goes back with it", SettingsUndo.TakeBack(after, was, after) is { ClickThrough: true, ClickThroughByRule: true, QuickSize: PanelSize.Spacious });

        was = Then(new(), s => { s.ClockSeconds = true; s.OpenDelay = 200; });
        after = Then(was, s => { s.ClockSeconds = false; s.OpenDelay = 0; });
        var now = Then(after, s => { s.OpenDelay = 500; PanelThemes.SwitchTheme(s, s.PanelTheme, null, "one-dark-pro", PanelThemes.Resolve(PanelThemes.BuiltIn("one-dark-pro")!)); });
        var back = SettingsUndo.TakeBack(now, was, after);
        check("What was changed since, and what other themes keep, is left alone", back.ClockSeconds && back.OpenDelay == 500 && back.PanelTheme == now.PanelTheme
            && now.ThemeChoices.Count > 0 && back.ThemeChoices.Keys.SequenceEqual(now.ThemeChoices.Keys));

        was = Then(new(), s => s.Apps = [new() { DisplayName = "one" }, new() { DisplayName = "two" }]);
        after = Then(was, s => s.Apps[0].DisplayName = "");
        now = Then(after, s => { s.Apps.Insert(0, new() { DisplayName = "added" }); s.Apps[2].DisplayName = "mine"; });
        check("A list changed since is taken back item by item", SettingsUndo.TakeBack(now, was, after).Apps.Select(app => app.DisplayName).SequenceEqual(["added", "one", "mine"]));
    }
}
