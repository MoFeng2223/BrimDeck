using System.Reflection;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using BrimDeck;
using BrimDeck.Core;

// What the settings' search covers: a setting is found by the name of its present value, the settings of an application's page by
// their own names (those of one name as one result that opens into the applications), what the user added to a list by its name;
// what a page keeps from view is never found; and no row is left out of the search without being listed here.
internal static partial class SettingsSwitchChecks
{
    // Rows the search leaves out, each for a reason: a table's head, rows that only keep a value, and rows that open a page found
    // under the same name.
    private static readonly string[] s_notSearched = ["lvHead", "nListFold", "nListShare"];

    private static void CheckSearchCoverage(App app, SettingsWindow window)
    {
        object? Get(string name) => typeof(SettingsWindow).GetField(name, Fields)!.GetValue(window);
        Border? List() => (Border?)Get("_hits");
        List<SettingsWindow.SearchHit> Found() => (List<SettingsWindow.SearchHit>)Get("_found")!;
        string Path(SettingsWindow.SearchHit hit) => (string)typeof(SettingsWindow).GetMethod("PathOf", Fields)!.Invoke(window, [hit])!;
        void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        void Settled() { Until(() => !(bool)typeof(SettingsWindow).GetProperty("Building", Fields)!.GetValue(window)!); Pump(60); }
        void Write(Action<DeckSettings> edit) { var next = app.Settings.Copy(); edit(next); typeof(SettingsWindow).GetMethod("Write", Fields, [typeof(DeckSettings), typeof(DeckRefresh)])!.Invoke(window, [next, DeckRefresh.All]); }
        var before = app.Settings;
        window.SettingsChange = (next, _) => { next.Normalize(); Set(app, "Settings", next); };
        // An application's page asks whether it is signed in; there is no keeper of secrets here, so it is not.
        var folder = System.IO.Path.Combine(AppContext.BaseDirectory, "empty-settings");
        using var service = new UsageService(null!, DataLocations.Resolve(folder, folder, folder, null, null)); Set(app, "Usage", service);
        window.Go(new(SettingsPage.General)); Settled();
        var box = Tree(window).OfType<TextBox>().Single(one => AutomationProperties.GetAutomationId(one) == "settings-search");
        void Type(string text) { box.Focus(); box.Text = ""; box.Text = text; Pump(120); Until(box.Focus); window.UpdateLayout(); }

        // Applications of every kind: read without a key, with a script and a key, with a pair of keys and a sign-in.
        var claude = new AppEntry { QuotaSource = ProviderId.Claude, UsageSource = ProviderId.Claude }; var codex = new AppEntry { QuotaSource = ProviderId.Codex, UsageSource = ProviderId.Codex };
        var grok = new AppEntry { QuotaSource = ProviderId.GrokBot, UsageSource = ProviderId.Claude };
        var own = new AppEntry { QuotaSource = ProviderId.Custom, UsageSource = ProviderId.Codex, Script = "return zzscriptbody", DisplayName = "Gateway" };
        var ark = new AppEntry { QuotaSource = ProviderId.VolcengineArk, UsageSource = ProviderId.Codex };
        Write(s => { s.UsagePage = true; s.Apps = [claude, codex, grok, own, ark]; s.UsageColumns = [.. s.Apps.Select(one => new UsageColumn { Accounts = [one.InstanceId] })]; s.WeatherCities = [new City("Zzcity · Somewhere", 30, 120)]; });
        // The page of the column that shows an account.
        string PageOf(AppEntry one) => app.Settings.ColumnsOf(one.InstanceId)[0].Id.ToString("N");
        string usage = Loc.T("用量来源", "Usage source"), grokId = grok.InstanceId.ToString("N"), claudeId = claude.InstanceId.ToString("N"), ownId = own.InstanceId.ToString("N"), arkId = ark.InstanceId.ToString("N");
        List<SettingsWindow.Findable> Things() => [.. ((System.Collections.IEnumerable)typeof(SettingsWindow).GetMethod("Findables", Fields)!.Invoke(window, null)!).Cast<SettingsWindow.Findable>()];
        var things = Things(); var found = things.Where(one => one.Kind == SettingsWindow.FoundKind.Row && one.Id is not null).ToDictionary(one => one.Id!);

        // No row is left out without a reason, those of the applications' pages among them. The rows of an Agent style that is
        // not shown are not pages to open.
        var rows = ((System.Collections.IDictionary)Get("_rows")!).Values.Cast<RowSpec>().ToList();
        var left = rows.Where(row => !row.Searched && row.Title.Length > 0 && !(row.Sub is not null && (row.Id.StartsWith("mo.", StringComparison.Ordinal) || row.Id.EndsWith(".from", StringComparison.Ordinal)))).Select(row => row.Id).Except(s_notSearched).ToList();
        Check(left.Count == 0, "Settings rows are left out of the search without being listed in s_notSearched: " + string.Join(", ", left));
        Check(rows.Count(row => row.Sub == PageOf(grok)) > 10, "The rows of an application's page were not described.");
        string[] missing = [.. new[] { $"column.{PageOf(grok)}.on", $"column.{PageOf(grok)}.page", $"app.{grokId}.src", $"app.{grokId}.use", $"app.{grokId}.name", $"app.{grokId}.color", $"app.{ownId}.key", $"app.{ownId}.script", $"app.{arkId}.ak", $"app.{arkId}.sk", $"app.{arkId}.login" }.Where(id => !found.ContainsKey(id))];
        Check(missing.Length == 0, "Rows of an application's page are not found: " + string.Join(", ", missing));

        // The example this was made for: an application whose usage comes from Claude is found by "claude", at its usage source.
        var hits = window.Find("claude");
        var byValue = hits.Where(hit => hit.Thing.Kind == SettingsWindow.FoundKind.Row && hit.Title == usage).ToList();
        Check(byValue.Count == 1 && byValue[0].Thing.OfId == PageOf(grok) && byValue[0].Valued == "Claude" && byValue[0].Related && Path(byValue[0]).Contains("Grok Bot") && Path(byValue[0]).Contains(Loc.T("当前为“Claude”", "set to “Claude”")),
            "The usage source that is Claude was not found by its value, or Claude's own was: " + string.Join(" | ", byValue.Select(Path)));
        Check(hits[0].Thing is { Kind: SettingsWindow.FoundKind.Thing, Page: SettingsPage.Usage, Title: "Claude" }, "The application no longer comes first.");
        // An application's color in the theme has the application's name: it follows what is named so.
        Check(hits.Single(hit => hit.Thing.Id == "theme.app.claude").Related, "An application's color in the theme stands among the results with a fitting name.");

        // The same setting of several applications is one result. With an application named beside it, it is that application's.
        hits = window.Find(usage);
        Check(hits.Count(hit => hit.Title == usage) == 1 && hits[0] is { Members.Count: 5, Related: false } && Path(hits[0]).Contains(Loc.T("Claude 等 5 个", "Claude and 4 more")), "The usage sources are not one result: " + string.Join(" | ", hits.Select(Path)));
        hits = window.Find("grok " + usage);
        Check(hits[0] is { Alone: true, Members: null, Thing.OfId: var of } && of == PageOf(grok), "An application named beside a setting did not lead to its own.");
        hits = window.Find("grok claude");
        Check(hits.Any(hit => hit is { Alone: true, Valued: "Claude", Title: var title, Thing.OfId: var its } && title == usage && its == PageOf(grok)), "An application named beside a value did not lead to its setting.");

        // What does not apply to an application is not found for it, and what a page keeps from view is never found.
        var keys = window.Find(Loc.T("API 密钥", "API key")).SelectMany(hit => hit.Members ?? [hit]).Where(hit => hit.Thing.Kind == SettingsWindow.FoundKind.Row).ToList();
        Check(keys.Any(hit => hit.Thing.OfId == PageOf(own)) && keys.All(hit => hit.Thing.OfId != PageOf(claude)), "A key was found for an application that has none, or not for the one that has: " + string.Join(", ", keys.Select(hit => hit.Thing.Id + " on " + hit.Thing.OfId)));
        Check(window.Find("zzscriptbody").Count == 0, "A script's text was found.");
        foreach (string id in new[] { $"app.{ownId}.key", $"app.{ownId}.script", $"app.{arkId}.ak", $"app.{arkId}.sk", $"app.{arkId}.login" })
            Check(found[id].Now.Count == 0, id + " is searched by what it holds.");
        // An application's color in the theme follows even where nothing else has its name.
        Check(window.Find(Loc.T("手动填写的来源", "Sources entered by hand")).Single(hit => hit.Thing.Id == "theme.app.manual").Related, "A color of the theme stands before the related results.");

        // What the user added is found by its name; a choice by its name, said as a choice.
        Check(window.Find("zzcity").Single().Thing is { Kind: SettingsWindow.FoundKind.Thing, Page: SettingsPage.Weather }, "A city added was not found.");
        var sized = window.Find(Loc.T("紧凑", "Compact")).FirstOrDefault(hit => hit.Thing.Id == "size.Usage");
        Check(sized is not null && Path(sized).Contains(Loc.T("选项“紧凑”", "option “Compact”")), "A choice was not found by its name, or not said to be one.");

        // Where nothing is found for what was typed, the known words in it are searched, and the list says for which.
        string? Meant(string text) => (string?)typeof(SettingsWindow).GetMethod("Meant", Fields)!.Invoke(window, [text]);
        string longer = Loc.T("配对码", "pairingcode"), part = Loc.T("配对", "pair");
        Check(window.Find(longer).Count == 0 && Meant(longer) == part && Meant(Loc.T("天气设置", "weather settings")) == Loc.T("天气", "weather") && Meant("zzzzqqqq") is null && Meant("reload zzzz") is null,
            "A word longer than a known one does not lead to the known one: " + Meant(longer) + ", " + Meant(Loc.T("天气设置", "weather settings")));
        Type(longer); Until(() => List() is not null);
        Check(Found().Count > 0 && (string)Get("_searched")! == part && Found().All(hit => window.Find(part).Any(one => one.Same.Equals(hit.Same))), "The list does not show what the known part of the words finds.");
        box.Text = "";

        // A word on a button of the page leads to that page's setting, and a setting with a demonstration is found by its button.
        Check(window.Find(Loc.T("重新加载", "Reload")).Any(hit => hit.Thing.Id == "panelTheme" && Path(hit).Contains(Loc.T("按钮“重新加载”", "button “Reload”"))), "The themes' Reload button is not found.");
        Check(window.Find(Loc.T("迁移", "migrate")).Any(hit => hit.Thing.Id == "dataHome"), "Moving the data is not found where the data is moved.");
        Check(window.Find(Loc.T("演示", "Demo")).Count(hit => Path(hit).Contains(Loc.T("按钮“演示”", "button “Demo”"))) > 10, "Settings with a demonstration are not found by its button.");
        Check(window.Find(Loc.T("复制命令行路径", "Copy command line path")).Any(hit => hit.Thing.Id == "cliPath" && Path(hit).Contains(Loc.T("曾用名", "formerly"))), "A button's earlier name is not said to be one.");

        // A page below, the row that opens it and a row on it with its name are one result, which leads into the page.
        foreach (string name in new[] { Loc.T("单独存放部分数据", "Keep some data elsewhere"), Loc.T("编辑当前主题", "Edit current theme"), Loc.T("直接打开某个页面", "Open a certain page"), Loc.T("本地歌词", "Local lyrics"), Loc.T("模型价格", "Model prices") })
            Check(window.Find(name).Where(hit => hit.Title == name).ToList() is [{ Thing.Kind: SettingsWindow.FoundKind.Below }], name + " is not one result that is the page: " + string.Join(" | ", window.Find(name).Where(hit => hit.Title == name).Select(hit => hit.Thing.Kind + " " + Path(hit))));
        var twice = Things().Where(one => one.Kind is SettingsWindow.FoundKind.Row or SettingsWindow.FoundKind.Below && one.Of is null).GroupBy(one => (one.Page, one.Title, one.Place)).Where(same => same.Count() > 1 && same.Any(one => one.Kind == SettingsWindow.FoundKind.Below)).Select(same => same.Key.Title).ToList();
        Check(twice.Count == 0, "A page below and a row are two results of one name in one place: " + string.Join(", ", twice));
        Check(window.Find(Loc.T("各项位置", "各项位置")).Any(hit => hit.Thing is { Kind: SettingsWindow.FoundKind.Below, Page: SettingsPage.General }), "A page below is not found by the words of the row that opens it.");

        // The settings of a theme that cannot be edited (its file is gone) are not on its page, and not found; the page is.
        Write(s => s.PanelTheme = "zz-missing-theme");
        Check(Things().All(one => one.Id != "theme.app.manual") && window.Find(Loc.T("手动填写的来源", "Sources entered by hand")).All(hit => hit.Thing.Id != "theme.app.manual")
            && window.Find(Loc.T("编辑当前主题", "Edit current theme")).Any(hit => hit.Thing.Kind == SettingsWindow.FoundKind.Below), "Settings in a section that is not shown are found.");
        Write(s => s.PanelTheme = before.PanelTheme);

        // Clicked, the one result opens into the applications; one of those leads to its page.
        Type(usage); Until(() => List() is not null);
        Button Line(Func<string, bool> named) => Tree(List()!).OfType<Button>().First(one => named(AutomationProperties.GetName(one)));
        string closed = Loc.T("已收起", "Collapsed"), opened = Loc.T("已展开", "Expanded"); int lines = Found().Count;
        Click(Line(name => name.StartsWith(usage, StringComparison.Ordinal) && name.EndsWith(closed, StringComparison.Ordinal))); Pump(120);
        Check(List() is not null && box.Text == usage && Found().Count == lines + 5 && Found().Count(hit => hit.Inside) == 5, "The result did not open into its applications.");
        Click(Line(name => name.StartsWith(usage, StringComparison.Ordinal) && name.EndsWith(opened, StringComparison.Ordinal))); Pump(120);
        Check(List() is not null && Found().Count == lines, "The opened result did not close again.");
        // Clicked while the search for words since shortened waits, it opens among what those find; other words close it.
        box.Text = usage[..^1]; Click(Line(name => name.StartsWith(usage, StringComparison.Ordinal) && name.EndsWith(closed, StringComparison.Ordinal)));
        Check((string)Get("_searched")! == usage[..^1] && Found().Count(hit => hit.Inside) == 5, "The result did not open while a search was waiting.");
        box.Text = usage; Pump(120); Check(Found().Count == lines && !Found().Any(hit => hit.Inside), "What was opened for other words stayed open.");
        Click(Line(name => name.StartsWith(usage, StringComparison.Ordinal) && name.EndsWith(closed, StringComparison.Ordinal))); Pump(120);
        Click(Line(name => name.StartsWith("Grok Bot", StringComparison.Ordinal))); Settled();
        Check(window.Place is { Page: SettingsPage.Usage, Sub: var sub } && sub == PageOf(grok) && List() is null, "One of the applications of a result did not lead to its page.");

        box.Text = "";

        // A source that is no application but counts the usage of one is found at that application's usage source, once, and is
        // not said to be missing.
        Write(s => s.Apps.RemoveAll(one => one.InstanceId == claude.InstanceId));
        var counted = window.Find("claude").Where(hit => hit.Thing.Page == SettingsPage.Usage && (hit.Title == "Claude" || hit.Title == usage)).ToList();
        Check(counted is [{ Thing: { Kind: SettingsWindow.FoundKind.Thing, Id: var led, Button: null }, Related: false } only] && led == $"app.{grokId}.use" && Path(only).Contains("Grok Bot") && Path(only).Contains(usage) && !Path(only).Contains(Loc.T("未添加", "Not added")),
            "A source that only counts usage is not found at the usage source it is: " + string.Join(" | ", counted.Select(hit => hit.Thing.Kind + " " + hit.Title + " " + Path(hit))));
        Write(s => { s.AddColumn(claude); var column = s.UsageColumns[^1]; s.UsageColumns.Remove(column); s.UsageColumns.Insert(0, column); });

        // Two accounts of one name are told apart in the applications' order, as results and as those a result holds.
        var twin = new AppEntry { QuotaSource = ProviderId.Claude, UsageSource = ProviderId.Codex }; string twinId = twin.InstanceId.ToString("N");
        Write(s => s.AddColumn(twin));
        string First() => window.Find("claude").First(hit => hit.Thing is { Kind: SettingsWindow.FoundKind.Thing, Page: SettingsPage.Usage, Title: "Claude" } && hit.Number == 1).Thing.Id!;
        string FirstHeld() => window.Find(usage).First(hit => hit.Members is not null && hit.Title == usage).Members!.First(member => member.Thing.Of == "Claude" && member.Number == 1).Thing.OfId!;
        // Where only the second one's setting is found, it is still the second.
        int Alone() => window.Find("codex").SelectMany(hit => hit.Members ?? [hit]).Single(hit => hit.Title == usage && hit.Thing.OfId == PageOf(twin)).Number;
        Check(First() == claudeId && FirstHeld() == PageOf(claude) && Alone() == 2, "The first of two accounts is not the first application.");
        Write(s => { int a = s.UsageColumns.FindIndex(one => one.Accounts[0] == claude.InstanceId), b = s.UsageColumns.FindIndex(one => one.Accounts[0] == twin.InstanceId); (s.UsageColumns[a], s.UsageColumns[b]) = (s.UsageColumns[b], s.UsageColumns[a]); });
        Check(First() == twinId && FirstHeld() == PageOf(twin) && Alone() == 1, "Put the other way round, the first of two accounts is not the same in a result and in those it holds.");
        typeof(SettingsWindow).GetMethod("Write", Fields, [typeof(DeckSettings), typeof(DeckRefresh)])!.Invoke(window, [before, DeckRefresh.All]); window.SettingsChange = null; Pump(60);
        window.Go(new(SettingsPage.General)); Settled();
    }
}
