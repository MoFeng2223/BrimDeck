using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using BrimDeck.Core;
using BrimDeck.Native;

namespace BrimDeck;

// "自动切换": the rules that switch profiles while an app runs or is in front (ProfileRule), first to last; the first that holds applies.
public sealed partial class SettingsWindow
{
    private SectionSpec RulesSection() => new()
    {
        Id = "auto", Title = Loc.T("自动切换", "Automatic switching"), Words = ["自动", "规则", "automatic", "rules"],
        Help = () => Loc.T("指定的应用运行或在前台时，自动切换到所选的配置，也可以开启鼠标穿透，或为每台显示器单独指定配置。条件结束后恢复。\n多条规则同时满足时，排在上面的生效，拖动左侧的手柄可以调整顺序。规则对所有配置都有效。",
            "While the app runs or is in front, BrimDeck switches to the chosen profile, and can turn on mouse pass-through or give each display its own profile. When that ends, everything goes back.\nWhen several rules hold, the one higher up applies; drag the handle at the left to reorder. The rules apply whatever profile is in use."),
        Rows =
        [
            new RowSpec("autoRules", Loc.T("规则", "Rules"))
            {
                Value = Bind<List<ProfileRule>>(s => s.ProfileRules, (s, rules) => s.ProfileRules = [.. rules.Select(rule => rule.Copy())]),
                Control = _ =>
                {
                    var add = AddAppButton(Loc.T("添加自动切换规则", "Add an automatic switch rule"), RuleMenu); add.FontSize = 12.5; add.MinHeight = 30;
                    return new(add, () => add.IsEnabled = S.ProfileRules.Count < Profiles.MaximumRules);
                }
            }.Words("进程", "应用运行时", "游戏", "鼠标穿透", "app", "process").Buttons(Loc.T("添加自动切换规则", "Add an automatic switch rule")).Holds(() => S.ProfileRules.Select(rule => new Held(rule.Name, rule.Id.ToString("N")) { Words = [Profiles.Name(S, rule.Profile)] })).DefaultText(Loc.T("未添加", "None")).Now(() => S.ProfileRules.Count == 0 ? Loc.T("未添加", "None") : Loc.T($"{S.ProfileRules.Count} 条", S.ProfileRules.Count == 1 ? "1 rule" : $"{S.ProfileRules.Count} rules"))
                .Message(() => S.ProfileRules.Count >= Profiles.MaximumRules ? new(Loc.T($"最多 {Profiles.MaximumRules} 条规则。", $"There can be up to {Profiles.MaximumRules} rules.")) : null)
                .Body(RuleList, follows: true)
        ]
    };

    private FrameworkElement RuleList()
    {
        var list = new StackPanel(); var lines = new Dictionary<Guid, (Border Element, Action Update, Action Identify)>(); bool first = true; Border? added = null; var here = ThisPage();
        var sorting = new SettingsSorting(list, wraps: false, changed =>
        {
            if (changed) Change(s => s.ProfileRules = SettingsSorting.Reorder(s.ProfileRules, rule => rule.Id, list));
        }) { Lifted = (item, up) => { var line = (Border)item; line.Background = up ? UI.Brush(Inset) : Brushes.Transparent; line.CornerRadius = new CornerRadius(up ? 8 : 0); } };
        // A long list is made a few lines at a time, the room for the rest kept from the start.
        var rest = new RestOfList(this, Next, Settle);
        void Fill()
        {
            foreach (var gone in lines.Keys.Except(S.ProfileRules.Select(rule => rule.Id)).ToList()) lines.Remove(gone);
            foreach (var id in lines.Keys) Show(id);
            Place(); rest.Go();
        }
        bool Next()
        {
            if (S.ProfileRules.Find(rule => !lines.ContainsKey(rule.Id)) is not { } rule) return false;
            lines[rule.Id] = RuleLine(rule, sorting); added = lines[rule.Id].Element; Show(rule.Id); Place();
            return lines.Count < S.ProfileRules.Count;
        }
        void Show(Guid id) { var (line, update, _) = lines[id]; update(); line.BorderBrush = id == S.ProfileRules[^1].Id ? Brushes.Transparent : UI.Brush(_palette.RowDivider); }
        void Place()
        {
            var ready = S.ProfileRules.Where(rule => lines.ContainsKey(rule.Id)).Select(rule => lines[rule.Id].Element).ToList();
            if (!list.Children.OfType<Border>().SequenceEqual(ready)) sorting.Arrange(ready);
        }
        void Settle()
        {
            bool all = lines.Count == S.ProfileRules.Count; list.MinHeight = all ? 0 : S.ProfileRules.Count * RuleHeight;
            if (!all) return;
            // One just added is brought into view with its choices.
            if (!first && added is { } last) Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => last.BringIntoView());
            first = false; added = null;
            _ = IdentifyRules(here, [.. S.ProfileRules.Select(rule => rule.Path)], () => { foreach (var line in lines.Values) line.Identify(); });
        }
        _live.Add(Fill);
        return list;
    }
    private double RuleHeight => 49 + (3 + _app.Displays.Count) * 46 + 2 + _app.Displays.Count;
    // The applications' names and icons, read in the background once each; those that come after the page was left (here) are dropped.
    private async Task IdentifyRules(Func<bool> here, string[] paths, Action identify)
    {
        var unknown = paths.Where(path => !AppKnown(path)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (unknown.Count == 0) return;
        await Task.Run(() => { foreach (var path in unknown) LearnApp(path); });
        if (!here()) return;
        identify(); RefreshRows();
    }

    // One rule: the handle, the app and whether the rule holds now, its switch and its removal; under them when it applies, the
    // profile it switches to, pass-through, and each display's panel while it does.
    private (Border, Action, Action) RuleLine(ProfileRule made, SettingsSorting sorting)
    {
        var id = made.Id; string name = KnownAppName(made.Name, made.Path); var updates = new List<Action<ProfileRule>>();
        void Edit(Action<ProfileRule> edit) => Change(s => { if (s.ProfileRules.FirstOrDefault(rule => rule.Id == id) is { } found) edit(found); });

        var head = new Grid { MinHeight = 44, Background = Brushes.Transparent };
        foreach (var width in new[] { new GridLength(26), new GridLength(1, GridUnitType.Star), GridLength.Auto }) head.ColumnDefinitions.Add(new ColumnDefinition { Width = width });
        var handle = new GripHandle { Width = 22, Background = Brushes.Transparent, Cursor = Cursors.SizeAll, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(-6, 0, 0, 0), Child = Grip(TextTertiary), Focusable = true, FocusVisualStyle = null };
        KeyboardNavigation.SetIsTabStop(handle, false);
        head.Children.Add(handle);
        var app = new DockPanel { Margin = new Thickness(0, 0, 12, 0) }; Grid.SetColumn(app, 1); head.Children.Add(app);
        var icon = new Image { Source = ProcessIcons.For(made.Path), Width = 16, Height = 16, Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center }; app.Children.Add(icon);
        var file = TextLine(FileName(made.Name, made.Path), 12, TextSecondary); file.Margin = new Thickness(8, 0, 0, 0); file.VerticalAlignment = VerticalAlignment.Center; file.TextTrimming = TextTrimming.CharacterEllipsis;
        // The full path only on the file's name, which it spells out.
        if (made.Path.Length > 0) file.ToolTip = made.Path;
        var title = TextLine(name, 14); title.TextTrimming = TextTrimming.CharacterEllipsis; title.VerticalAlignment = VerticalAlignment.Center; title.MaxWidth = 300;
        app.Children.Add(Inked(title)); app.Children.Add(Inked(file));
        var active = InEffect(Loc.T("生效中", "Active")); active.Margin = new Thickness(0, 0, 14, 0);
        var enabled = new CheckBox { Style = (Style)FindResource("SettingsToggle"), Padding = new Thickness(0), VerticalAlignment = VerticalAlignment.Center };
        bool filling = false; enabled.Checked += (_, _) => { if (!filling) Edit(rule => rule.Enabled = true); }; enabled.Unchecked += (_, _) => { if (!filling) Edit(rule => rule.Enabled = false); };
        var remove = RemoveButton(name, () =>
        {
            int at = S.ProfileRules.FindIndex(rule => rule.Id == id); if (at < 0) return;
            var gone = S.ProfileRules[at].Copy(); Change(s => s.ProfileRules.RemoveAll(rule => rule.Id == id));
            Toast(Loc.T($"已移除“{name}”", $"{name} removed"), () => Change(s => { if (s.ProfileRules.All(rule => rule.Id != id)) s.ProfileRules.Insert(Math.Min(at, s.ProfileRules.Count), gone); }));
        });
        remove.Margin = new Thickness(10, 0, -8, 0);
        void Name()
        {
            title.Text = name; AutomationProperties.SetName(remove, Loc.T("移除 ", "Remove ") + name); AutomationProperties.SetName(enabled, Loc.T($"启用 {name} 规则", $"Enable the {name} rule"));
            AutomationProperties.SetName(handle, Loc.T($"{name}：拖动，或在本行按 Alt+↑/↓ 调整顺序", $"{name}: drag, or press Alt+Up/Down in its row, to reorder"));
        }
        Name();
        // The description and the icon arrived: they take the places of the process name and of the room left for the icon.
        void Identify()
        {
            string now = KnownAppName(made.Name, made.Path); if (now != name) { name = now; Name(); if (IsVisible) Soft.Enter(title, 0); }
            if (ProcessIcons.For(made.Path) is { } picture && picture != icon.Source) { bool came = icon.Source is null; icon.Source = picture; if (came && IsVisible) Soft.Enter(icon, 0); }
        }
        var controls = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center }; Grid.SetColumn(controls, 2); head.Children.Add(controls);
        foreach (var part in new FrameworkElement[] { active, enabled, remove }) controls.Children.Add(part);

        var fields = new StackPanel { Margin = new Thickness(52, 0, 0, 4) };
        void Field(string label, (FrameworkElement Element, Action<object?> Show) control, Func<ProfileRule, object?> value)
        {
            var words = TextLine(label, 13.5); words.VerticalAlignment = VerticalAlignment.Center; words.TextTrimming = TextTrimming.CharacterEllipsis; words.Margin = new Thickness(0, 0, 12, 0);
            var line = new Grid { MinHeight = 46 }; line.ColumnDefinitions.Add(new ColumnDefinition()); line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            control.Element.VerticalAlignment = VerticalAlignment.Center; Grid.SetColumn(control.Element, 1); line.Children.Add(Inked(words)); line.Children.Add(control.Element);
            fields.Children.Add(new Border { Child = line, BorderBrush = UI.Brush(_palette.RowDivider), BorderThickness = new Thickness(0, fields.Children.Count == 0 ? 0 : 1, 0, 0) });
            updates.Add(rule => control.Show(value(rule)));
        }
        string when = Loc.T("何时生效", "When"), to = Loc.T("切换到", "Switch to"), through = Loc.T("鼠标穿透", "Mouse pass-through");
        Field(when, Segments<ProfileTrigger>(name + " · " + when, [(ProfileTrigger.Running, Loc.T("应用运行时", "While it runs")), (ProfileTrigger.Foreground, Loc.T("应用在前台时", "While in front"))], trigger => Edit(rule => rule.Trigger = trigger)), rule => rule.Trigger);
        Field(to, DropDown<string>(name + " · " + to, () => [(InUse, Loc.T("不切换配置", "Keep the profile in use")), .. ProfileChoices()], choice => Edit(rule => rule.Profile = Guid.TryParse(choice, out var chosen) ? chosen : null)), rule => ProfileChoice(S, rule.Profile));
        Field(through, Segments<bool>(name + " · " + through, [(true, Loc.T("开启", "Turn on")), (false, Loc.T("保持原有设置", "Leave as is"))], on => Edit(rule => rule.ClickThrough = on)), rule => rule.ClickThrough);
        // Each display while the rule holds: as the displays section sets it (what that is, in brackets), the profile in use, a
        // chosen profile, or no panel.
        const string usual = "usual"; var displays = _app.Displays;
        foreach (var display in displays)
        {
            string label = displays.Count == 1 ? Loc.T("面板", "Panel") : DisplayName(display, displays);
            Field(label, DropDown<string>(name + " · " + label, () => [(usual, Loc.T($"跟随显示器设置（{DisplayUsually(display, displays)}）", $"As the display is set ({DisplayUsually(display, displays)})")), (InUse, InUseLabel), .. ProfileChoices(), (NoPanel, NoPanelLabel)],
                choice => Edit(rule =>
                {
                    rule.Displays.RemoveAll(own => own.Id == display.Id);
                    if (choice != usual) rule.Displays.Add(new ProfileRuleDisplay { Id = display.Id, Name = display.Name, HardwareKey = Displays.HardwareKey(display.Id), Hidden = choice == NoPanel, Profile = Guid.TryParse(choice, out var chosen) ? chosen : null });
                })), rule => rule.Displays.FirstOrDefault(own => own.Id == display.Id) is not { } own ? usual : own.Hidden ? NoPanel : ProfileChoice(S, own.Profile));
        }

        var body = new StackPanel(); body.Children.Add(head); body.Children.Add(fields);
        var item = new Border { Child = body, BorderThickness = new Thickness(0, 0, 0, 1), Background = Brushes.Transparent, Tag = id };
        sorting.Attach(item, handle, item, alt: true);
        return (item, () =>
        {
            if (S.ProfileRules.FirstOrDefault(rule => rule.Id == id) is not { } rule) return;
            filling = true; enabled.IsChecked = rule.Enabled; filling = false;
            fields.IsEnabled = rule.Enabled; fields.Opacity = rule.Enabled ? 1 : .45;
            active.Visibility = _app.HoldingRule?.Id == id ? Visibility.Visible : Visibility.Collapsed;
            foreach (var update in updates) update(rule);
        }, Identify);
    }

    // What a display shows outside rules: the profile in use, a profile's name, or no panel.
    private string DisplayUsually(DisplayInfo display, IReadOnlyList<DisplayInfo> displays)
    {
        string inUse = Loc.T("使用中的配置", "profile in use"), none = Loc.T("不显示面板", "no panel");
        if (S.Display != DisplayPlacement.Chosen) return IsMain(display, displays) ? inUse : none;
        var plan = ChosenLayout(S, displays);
        return !plan.Shows(display.Id) ? none : Profiles.Find(S, plan.ProfileOf(display.Id)) is { } profile ? Profiles.Name(profile) : inUse;
    }

    // Adds a rule for an app with a window open, or one chosen from its executable.
    private void RuleMenu(Button anchor)
    {
        var menu = AppMenu(anchor);
        AddBrowseItem(menu, Loc.T("选择应用", "Choose an app"), path => AddRule(System.IO.Path.GetFileNameWithoutExtension(path), path));
        PopupMotion.Open(menu);
        ListRunningApps(menu, apps => apps.Where(entry => !string.Equals(entry.App.Name, "BrimDeck", StringComparison.OrdinalIgnoreCase))
            .Select(entry => AppMenuItem(entry.Name, FileName(entry.App.Name, entry.App.Path), entry.App.Path, () => AddRule(entry.App.Name, entry.App.Path))));
    }
    // A new rule switches to the first profile that is not the current one, when there is one.
    private void AddRule(string name, string path) => Change(s => s.ProfileRules.Add(new ProfileRule { Name = name, Path = path, Profile = s.Profiles.FirstOrDefault(profile => profile.Id != s.CurrentProfile)?.Id }));
}
