using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;
using BrimDeck.Core;
using BrimDeck.Native;

namespace BrimDeck;

// "配置方案": where the panels show and the profile each display shows, the named profiles (DeckProfile), and the rules that switch
// profiles while an app runs or is in front (SettingsPage.Profiles.Rules.cs). All of it is shared by every profile.
public sealed partial class SettingsWindow
{
    // Before another profile comes into use: what is typed in a field and not yet taken still belongs to this one.
    internal void FinishEditing()
    {
        if (IsLoaded && Keyboard.FocusedElement is TextBoxBase or PasswordBox && Keyboard.FocusedElement is DependencyObject field && _content.IsAncestorOf(field)) RootVisual.Focus();
    }
    // A rule switched profiles, the user chose another one, or the list changed: the open page follows.
    internal void ProfilesChanged()
    {
        if (!IsLoaded) return;
        if (_preview) EndPreview();
        DropUndo(); Rebuild();
    }

    private PageSpec ProfilePage()
    {
        var sections = new List<SectionSpec>
        {
            new()
            {
                Id = "profiles", Title = Loc.T("配置", "Your profiles"), Words = ["多套设置", "方案", "工作", "游戏", "work", "games"],
                // A name whose setting is not there, as the displays with only one, is plain words.
                LinkedHelp = () => Loc.T($"每个配置单独保存外观、展开方式、避让规则，以及显示的功能和内容。\n所有配置共用[语言|language]、[快捷键|{HotkeyRowId(HotkeyKind.Expand)}]、[开机自启动|startup]、[鼠标穿透|click-through]、[像素位移|pixelShift]、[显示器|display]、[设备|deviceList]、[天气城市|wCities]、[通知应用|noticeApps]和[账户|usageApps]。",
                    $"Each profile keeps its own looks, ways of opening and window rules, and the features and content it shows.\nAll profiles share the [language|language], [shortcuts|{HotkeyRowId(HotkeyKind.Expand)}], [starting with Windows|startup], [mouse pass-through|click-through], [pixel shift|pixelShift], [displays|display], [devices|deviceList], [weather cities|wCities], [notification apps|noticeApps] and [accounts|usageApps]."),
                Action = () =>
                {
                    var add = AddAppButton(Loc.T("新建配置", "New profile"), NewProfileMenu, Loc.T("新建配置", "New profile")); add.FontSize = 12.5;
                    _live.Add(() => add.IsEnabled = S.Profiles.Count < Profiles.Maximum);
                    return add;
                },
                Rows =
                [
                    new RowSpec("profiles", Loc.T("我的配置", "My profiles")).Bare()
                        .Words("新建", "重命名", "复制", "删除", "切换配置", "rename", "copy", "delete", "switch").Buttons(Loc.T("新建配置", "New profile")).Message(ProfileMessage)
                        .Holds(() => S.Profiles.Select(profile => new Held(Profiles.Name(profile), profile.Id.ToString("N"))))
                        .Body(ProfileList, () => string.Join('\n', S.Profiles.Select(profile => profile.Id + profile.Name).Append(S.CurrentProfile.ToString())))
                ]
            },
            RulesSection()
        };
        if (DisplaySection() is { } displays) sections.Insert(0, displays);
        return new()
        {
            Id = SettingsPage.Profiles, Title = Loc.T("配置方案", "Profiles"), Group = BasicsGroup, Icon = "M1 2H15V11H1ZM5.5 14H10.5M8 11V14",
            Words = ["多屏", "双屏", "副屏", "场景", "displays", "monitors"], Sections = sections
        };
    }

    // ---- The displays ----
    private static string InUseLabel => Loc.T("跟随使用中的配置", "Follow the profile in use");
    private static string NoPanelLabel => Loc.T("不显示面板", "No panel");
    private const string NoPanel = "none", InUse = "";
    private static bool IsMain(DisplayInfo display, IReadOnlyList<DisplayInfo> displays) => display.Primary || displays[0] == display && !displays.Any(other => other.Primary);
    private static string DisplayName(DisplayInfo display, IReadOnlyList<DisplayInfo> displays) => Displays.Label(display, displays) + (display.Primary ? Loc.T(" · 主显示器", " · primary") : "");
    private static string ProfileChoice(DeckSettings settings, Guid? id) => id is { } own && Profiles.Find(settings, own) is not null ? own.ToString() : InUse;
    private IEnumerable<(string, string)> ProfileChoices() => S.Profiles.Select(profile => (profile.Id.ToString(), Profiles.Name(profile)));

    // The panels as they stand on the connected displays by the chosen ones, no rule counted (App.AssignDisplays counts it): with none
    // of the chosen ones connected, the primary display shows the panel meanwhile.
    private static DisplayLayout.Plan ChosenLayout(DeckSettings settings, IReadOnlyList<DisplayInfo> displays) => DisplayLayout.Arrange(DisplayPlacement.Chosen, settings.DisplayMonitors, null, [.. displays.Select(display => (display.Id, display.Primary))]);

    // The primary display only, or chosen displays, each showing the profile in use (following a switch), a profile of its own or no
    // panel. A chosen display that is not connected is listed, marked, so that it can be removed. There with two or more displays,
    // or while a chosen one is not connected or the only one there has a profile of its own, so that both can be undone.
    private SectionSpec? DisplaySection()
    {
        var displays = _app.Displays;
        bool Missing(DeckSettings s, ChosenDisplay chosen) => s.Display == DisplayPlacement.Chosen && displays.All(display => !display.Id.Equals(chosen.Id, StringComparison.Ordinal));
        bool Set(DeckSettings s) => s.Display == DisplayPlacement.Chosen && s.DisplayMonitors.Any(chosen => Missing(s, chosen) || Profiles.Find(s, chosen.Profile) is not null);
        if (displays.Count == 0 || displays.Count < 2 && !Set(S)) return null;
        // Choosing displays starts from the primary one, showing the profile in use; some display always has a panel.
        static ChosenDisplay Choose(DisplayInfo d) => new(d.Id, d.Name) { HardwareKey = Displays.HardwareKey(d.Id) };
        void Seed(DeckSettings s) { if (s.DisplayMonitors.Count == 0) s.DisplayMonitors.Add(Choose(displays.First(display => IsMain(display, displays)))); }
        var rows = new List<RowSpec>
        {
            ChoiceRow("display", Loc.T("显示在", "Show on"), [(DisplayPlacement.Primary, Loc.T("仅主显示器", "Primary only")), (DisplayPlacement.Chosen, Loc.T("自选显示器", "Choose displays"))],
                s => s.Display, (s, placement) => { s.Display = placement; if (placement == DisplayPlacement.Chosen) Seed(s); }).Words("双屏", "副屏", "多屏", "显示器", "monitor")
        };
        foreach (var display in displays)
        {
            string title = DisplayName(display, displays); bool main = IsMain(display, displays);
            (string, string)[] Options() => [(InUse, InUseLabel), .. ProfileChoices(), (NoPanel, NoPanelLabel)];
            string Shown(DeckSettings s) => ChosenLayout(s, displays) is var plan && plan.Shows(display.Id) ? ProfileChoice(s, plan.ProfileOf(display.Id)) : NoPanel;
            rows.Add(new RowSpec("screen." + display.Id, title)
            {
                Value = Bind(Shown, (s, choice) =>
                {
                    Seed(s); s.DisplayMonitors.RemoveAll(chosen => chosen.Id == display.Id);
                    if (choice != NoPanel) s.DisplayMonitors.Add(Choose(display) with { Profile = Guid.TryParse(choice, out var id) ? id : null });
                    Seed(s);
                }),
                OptionText = now => Options().FirstOrDefault(option => option.Item1 == (string)now!).Item2 ?? InUseLabel,
                Control = row =>
                {
                    var (list, show) = DropDown(title, Options, choice =>
                    {
                        if (choice == NoPanel && ChosenLayout(S, displays) is { Others.Count: 0 } only && only.Main == display.Id) { RefreshRows(); Toast(Loc.T("至少要有一台显示器显示面板", "At least one display must show the panel")); }
                        else SetRow(row, choice);
                    });
                    return new(list, () => show(ValueOf(row)));
                }
            }.Default(_ => main ? InUse : NoPanel).Options(() => Options().Select(option => option.Item2)).Under().Need(s => s.Display == DisplayPlacement.Chosen, "display", Loc.T("需要先将“[显示在]”设为“自选显示器”", "Set [Show on] to Choose displays first"))
                .Message(() => S.DisplayMonitors.Count > 0 && S.DisplayMonitors.All(chosen => Missing(S, chosen)) && ChosenLayout(S, displays).Shows(display.Id)
                    ? new(Loc.T("所选的显示器都没有连接，面板暂时显示在这里。重新连接后恢复原来的选择。", "None of the chosen displays is connected, so the panel shows here for now. Your choice applies again once one is.")) : null));
        }
        foreach (var gone in S.DisplayMonitors.Where(chosen => Missing(S, chosen)))
        {
            string name = gone.Name.Length > 0 ? gone.Name : Loc.T("显示器", "Display");
            rows.Add(CustomRow("screen." + gone.Id, name + Loc.T("（未连接）", " (not connected)"), () =>
            {
                var profile = TextLine("", 12.5, TextSecondary); profile.VerticalAlignment = VerticalAlignment.Center; profile.MaxWidth = 220; profile.TextTrimming = TextTrimming.CharacterEllipsis;
                var remove = RemoveButton(name, () =>
                {
                    var before = S.DisplayMonitors.ToList(); Change(s => { s.DisplayMonitors.RemoveAll(chosen => chosen.Id == gone.Id); Seed(s); });
                    Toast(Loc.T($"已移除“{name}”", $"{name} removed"), () => Change(s => s.DisplayMonitors = [.. before]));
                });
                remove.Margin = new Thickness(8, 0, -4, 0);
                var line = new StackPanel { Orientation = Orientation.Horizontal }; line.Children.Add(Inked(profile)); line.Children.Add(remove);
                return (line, () => profile.Text = S.DisplayMonitors.FirstOrDefault(chosen => chosen.Id == gone.Id)?.Profile is { } id && Profiles.Find(S, id) is { } own ? Profiles.Name(own) : InUseLabel);
            }).Under().ShowIf(s => s.DisplayMonitors.Any(chosen => chosen.Id == gone.Id && Missing(s, chosen))));
        }
        return new() { Id = "screens", Title = Loc.T("显示器", "Displays"), Rows = rows, Shown = displays.Count > 1 ? null : Set };
    }

    // ---- The profiles ----
    // While a rule holds, which one; what it does is in the rule below.
    private RowMessage? ProfileMessage()
    {
        if (_app.HoldingRule is { } holding)
        {
            string app = KnownAppName(holding.Name, holding.Path);
            return new(holding.Trigger == ProfileTrigger.Foreground ? Loc.T($"自动切换规则生效中：{app} 在前台。", $"An automatic switch rule applies: {app} is in front.")
                : Loc.T($"自动切换规则生效中：{app} 正在运行。", $"An automatic switch rule applies: {app} is running."), MessageKind.Good);
        }
        return S.Profiles.Count >= Profiles.Maximum ? new(Loc.T($"最多 {Profiles.Maximum} 个配置。", $"There can be up to {Profiles.Maximum} profiles.")) : null;
    }
    // The profile made last, whose name is edited as soon as its line shows.
    private Guid? _renamingProfile;
    private void NewProfileMenu(Button anchor)
    {
        var menu = AppMenu(anchor);
        foreach (var (words, blank) in new[] { (Loc.T("以当前配置新建", "Copy the profile in use"), false), (Loc.T("以默认设置新建", "Start from the defaults"), true) })
        {
            var item = new MenuItem { Header = words }; item.Click += (_, _) => { var id = Guid.NewGuid(); _renamingProfile = id; _app.CreateProfile(id, blank); };
            menu.Items.Add(item);
        }
        PopupMotion.Open(menu);
    }
    private FrameworkElement ProfileList()
    {
        var list = new StackPanel();
        foreach (var profile in S.Profiles)
            list.Children.Add(new Border { Child = ProfileLine(profile), BorderBrush = UI.Brush(_palette.RowDivider), BorderThickness = new Thickness(0, list.Children.Count == 0 ? 0 : 1, 0, 0) });
        return list;
    }

    // A green dot and a word: what is in effect now.
    private MarkedLine InEffect(string text)
    {
        var words = TextLine(text, 12.5, TextSecondary);
        return new(new System.Windows.Shapes.Ellipse { Width = 7, Height = 7, Fill = UI.Brush(_palette.Positive) }, words, 6) { VerticalAlignment = VerticalAlignment.Center };
    }

    // One profile: a mark that says whether it is in use, and its name; a click on either uses it. At the right a menu to rename, copy
    // or delete it.
    private FrameworkElement ProfileLine(DeckProfile profile)
    {
        string name = Profiles.Name(profile); var id = profile.Id; bool current = id == S.CurrentProfile;
        var line = new Grid { MinHeight = 46 }; line.ColumnDefinitions.Add(new ColumnDefinition()); line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var words = TextLine(name, 14); words.TextTrimming = TextTrimming.CharacterEllipsis; words.VerticalAlignment = VerticalAlignment.Center; words.Margin = new Thickness(0, 0, 12, 0);
        var title = new RadioButton { Style = (Style)FindResource("SettingsRadio"), Content = Inked(words), GroupName = "Profiles", IsChecked = current, MinHeight = 46, Padding = new Thickness(0), VerticalContentAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(title, name);
        title.Click += (_, _) =>
        {
            if (id == S.CurrentProfile) return;
            _app.ChooseProfile(id); Toast(Loc.T($"已切换到“{name}”", $"Switched to {name}"));
        };
        // Over the name, its words where the name's are.
        var box = new TextBox { Style = (Style)FindResource("SettingsField"), Height = 30, FontSize = 13.5, Padding = new Thickness(7, 0, 7, 0), MaxWidth = 320, MinWidth = 180, Margin = new Thickness(18, 0, 12, 0),
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center, Visibility = Visibility.Collapsed, MaxLength = Profiles.MaximumName };
        AutomationProperties.SetName(box, Loc.T("配置名称", "Profile name"));
        line.Children.Add(title); line.Children.Add(box);
        bool editing = false;
        void Edit() { editing = true; box.Text = name; words.Visibility = Visibility.Hidden; box.Visibility = Visibility.Visible; box.Focus(); box.SelectAll(); }
        void Finish(bool keep)
        {
            if (!editing) return;
            editing = false;
            string text = Profiles.Clean(box.Text);
            box.Visibility = Visibility.Collapsed; words.Visibility = Visibility.Visible;
            if (!keep || text.Length == 0 || text == name) return;
            // Once the click that ended the edit has been handled, not under it.
            Dispatcher.BeginInvoke(() => Change(s => { if (Profiles.Find(s, id) is { } found) found.Name = Profiles.FreeName(s, text, id); }));
        }
        box.KeyDown += (_, e) =>
        {
            if (e.Key is not (Key.Enter or Key.Escape)) return;
            Finish(e.Key == Key.Enter); title.Focus(); e.Handled = true;
        };
        box.LostKeyboardFocus += (_, _) => Finish(true);
        if (_renamingProfile == id) { _renamingProfile = null; Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => { line.BringIntoView(); Edit(); }); }

        // Three dots in a 14 by 4 box, centred as the box is.
        Button? more = null;
        more = GlyphButton("M 1.9,2 L 2.1,2 M 6.9,2 L 7.1,2 M 11.9,2 L 12.1,2", 14, 4, Loc.T("更多操作：", "More: ") + name, () =>
        {
            var menu = AppMenu(more!);
            var rename = new MenuItem { Header = Loc.T("重命名", "Rename") }; rename.Click += (_, _) => Dispatcher.BeginInvoke(DispatcherPriority.Input, Edit);
            bool full = S.Profiles.Count >= Profiles.Maximum;
            var copy = new MenuItem { Header = Loc.T("复制", "Copy"), IsEnabled = !full, ToolTip = full ? Loc.T($"最多 {Profiles.Maximum} 个配置", $"There can be up to {Profiles.Maximum} profiles") : null };
            copy.Click += (_, _) => Change(s => s.Profiles.Add(Profiles.Duplicate(s, id, Profiles.NextName(s))));
            var delete = new MenuItem { Header = Loc.T("删除", "Delete"), IsEnabled = !current, ToolTip = current ? Loc.T("使用中的配置不能删除", "The profile in use cannot be deleted") : null };
            delete.Click += (_, _) => DeleteProfile(id, name);
            foreach (var item in new[] { copy, delete }) ToolTipService.SetShowOnDisabled(item, true);
            menu.Items.Add(rename); menu.Items.Add(copy); menu.Items.Add(new Separator()); menu.Items.Add(delete);
            PopupMotion.Open(menu);
        });
        if (more.Content is System.Windows.Shapes.Path dots) dots.StrokeThickness = 2.2;
        // Three dots need no words beside the pointer.
        more.Style = (Style)FindResource("SettingsMoreButton"); more.ToolTip = null;
        more.Width = 30; more.Height = 30; more.Margin = new Thickness(8, 0, -8, 0); Grid.SetColumn(more, 1); line.Children.Add(more);
        return line;
    }

    private void DeleteProfile(Guid id, string name)
    {
        // What changes is said only for what uses the profile, the rules by their apps' names.
        var lines = new List<string> { Loc.T($"确定删除“{name}”吗？", $"Delete “{name}”?") };
        if (S.Display == DisplayPlacement.Chosen && S.DisplayMonitors.Any(display => display.Profile == id))
            lines.Add(Loc.T("使用它的显示器会自动改为当前正在使用的配置。", "Displays that use it will change to the profile in use."));
        string Apps(IEnumerable<ProfileRule> rules) => string.Join(Loc.T("、", ", "), rules.Select(rule => KnownAppName(rule.Name, rule.Path)).Distinct());
        if (S.ProfileRules.Where(rule => rule.Profile == id).ToList() is { Count: > 0 } switching)
            lines.Add(Loc.T($"删除后，{Apps(switching)}的自动切换规则不会再切换配置。", $"The automatic switch rules for {Apps(switching)} will no longer switch profiles."));
        if (S.ProfileRules.Where(rule => rule.Displays.Any(display => display.Profile == id)).ToList() is { Count: > 0 } showing)
            lines.Add(Loc.T($"{Apps(showing)}的规则中使用它的显示器，会自动改为跟随当前正在使用的配置。", $"In the rules for {Apps(showing)}, displays that use it will follow the profile in use."));
        if (Confirm(Loc.T("删除配置", "Delete profile"), string.Join(Environment.NewLine, lines), Loc.T("删除", "Delete"))) Change(s => s.Profiles.RemoveAll(profile => profile.Id == id));
    }
}
