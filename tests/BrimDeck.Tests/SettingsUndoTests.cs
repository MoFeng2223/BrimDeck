using BrimDeck.Core;

// Taking back one change of the settings (SettingsUndo).
internal static class SettingsUndoTests
{
    internal static void Run(Action<string, bool> check)
    {
        static DeckSettings Then(DeckSettings from, Action<DeckSettings> edit) { var settings = from.Copy(); edit(settings); settings.Normalize(); return settings; }

        var was = Then(new(), s => { s.ClickThrough = s.ClickThroughByRule = true; s.QuickSize = PanelSize.Spacious; });
        var after = Then(was, s => { s.ClickThrough = s.ClickThroughByRule = false; s.QuickSize = null; });
        check("What a change brought along goes back with it", SettingsUndo.TakeBack(after, was, after, true) is { ClickThrough: true, ClickThroughByRule: true, QuickSize: PanelSize.Spacious });

        check("What a rule had turned on does not come back without it", SettingsUndo.TakeBack(after, was, after, false) is { ClickThrough: false, ClickThroughByRule: false, QuickSize: PanelSize.Spacious });

        // Changed in one profile, which a rule had switched to, and taken back in the other, edited meanwhile.
        was = Then(Then(new(), _ => { }), s => { s.Profiles.Add(Profiles.Duplicate(s, s.CurrentProfile, "other")); s.ProfileRules = [new ProfileRule { Name = "rule" }]; s.OpenDelay = 200; });
        var home = was.CurrentProfile; var other = was.Profiles[1].Id; was = Profiles.Switch(was, other); was.OpenDelay = 300; was.MonitorPage = true;
        after = Then(was, s => { s.ProfileRules = []; s.OpenDelay = 0; });
        var now = Profiles.Switch(after, home); now.MonitorPage = false;
        var back = SettingsUndo.TakeBack(now, was, after, false);
        check("A change is taken back in the profile it was made in", back.CurrentProfile == home && back.ProfileRules.Count == 1 && back.OpenDelay == 200 && !back.MonitorPage
            && Profiles.For(back, other) is { OpenDelay: 300, MonitorPage: true });

        was = Then(new(), s => { s.ClockSeconds = true; s.OpenDelay = 200; });
        after = Then(was, s => { s.ClockSeconds = false; s.OpenDelay = 0; });
        now = Then(after, s => { s.OpenDelay = 500; PanelThemes.SwitchTheme(s, s.PanelTheme, null, "one-dark-pro", PanelThemes.Resolve(PanelThemes.BuiltIn("one-dark-pro")!)); });
        back = SettingsUndo.TakeBack(now, was, after, true);
        check("What was changed since, and what other themes keep, is left alone", back.ClockSeconds && back.OpenDelay == 500 && back.PanelTheme == now.PanelTheme
            && now.ThemeChoices.Count > 0 && back.ThemeChoices.Keys.SequenceEqual(now.ThemeChoices.Keys));

        was = Then(new(), s => s.Apps = [new() { DisplayName = "one" }, new() { DisplayName = "two" }]);
        after = Then(was, s => s.Apps[0].DisplayName = "");
        now = Then(after, s => { s.Apps.Insert(0, new() { DisplayName = "added" }); s.Apps[2].DisplayName = "mine"; });
        check("A list changed since is taken back item by item", SettingsUndo.TakeBack(now, was, after, true).Apps.Select(app => app.DisplayName).SequenceEqual(["added", "one", "mine"]));
    }
}
