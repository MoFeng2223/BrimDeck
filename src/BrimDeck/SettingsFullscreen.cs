using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using BrimDeck.Core;
using BrimDeck.Native;

namespace BrimDeck;

public sealed partial class SettingsWindow
{
    // The apps with rules of their own, which come before the rules for every window. Adding from the running apps is the shortest
    // path: the app that causes the problem is usually in front of the user, and its executable name is not obvious.
    private RowSpec AppRulesRow()
    {
        string title = Loc.T("已添加的应用", "Apps added");
        return new RowSpec("appRules", title)
        {
            Value = Bind(s => s.FullscreenRules, (s, rules) => s.FullscreenRules = [.. rules]),
            OptionText = now => now is List<FullscreenRule> { Count: > 0 } rules ? Loc.T($"{rules.Count} 个应用", rules.Count == 1 ? "1 app" : $"{rules.Count} apps") : Loc.T("未添加", "None"),
            Control = _ =>
            {
                var add = AddAppButton(Loc.T("添加应用程序规则", "Add an app rule"), ExceptionMenu); add.FontSize = 12.5; add.MinHeight = 30; add.Padding = new Thickness(13, 0, 13, 0); ToolTipService.SetShowOnDisabled(add, true);
                return new(add, () =>
                {
                    bool full = S.FullscreenRules.Count >= AppPresets.MaximumFullscreenExceptions;
                    add.IsEnabled = !full; add.ToolTip = full ? Loc.T($"最多添加 {AppPresets.MaximumFullscreenExceptions} 个应用", $"At most {AppPresets.MaximumFullscreenExceptions} apps") : null;
                });
            }
        }.Body(AppRulesList, follows: true).Words("例外", "应用程序规则", "豁免", "app rules", "exceptions").Buttons(Loc.T("添加应用程序规则", "Add an app rule")).Holds(() => S.FullscreenRules.Select(rule => new Held(rule.Name, ScreenPolicy.Key(rule))));
    }

    // The apps one under another. One that stays keeps its controls when another is added or removed. A list of several is filled in
    // one app at a time while nothing else is to be done, each into a place kept at its height, so a long one does not hold the page up.
    private FrameworkElement AppRulesList()
    {
        var list = new StackPanel(); var places = new Dictionary<string, AppPlace>(StringComparer.OrdinalIgnoreCase); var rest = new RestOfList(this, Next);
        _live.Add(() =>
        {
            var rules = S.FullscreenRules.ToList(); var keys = rules.Select(ScreenPolicy.Key).ToList();
            foreach (var gone in places.Keys.Where(key => !keys.Contains(key, StringComparer.OrdinalIgnoreCase)).ToList()) { list.Children.Remove(places[gone]); places.Remove(gone); }
            for (int i = 0; i < rules.Count; i++)
            {
                if (!places.TryGetValue(keys[i], out var place)) { places[keys[i]] = place = new AppPlace { MinHeight = AppRuleHeight }; }
                if (list.Children.IndexOf(place) != i) { list.Children.Remove(place); list.Children.Insert(i, place); }
                place.Margin = new Thickness(0, i == 0 ? 0 : 10, 0, 0);
                place.Rule = rules[i]; place.Show?.Invoke(rules[i]);
            }
            list.Margin = new Thickness(0, 0, 0, rules.Count > 0 ? 4 : 0);
            rest.Go();
        });
        return list;

        bool Next()
        {
            if (list.Children.Cast<AppPlace>().FirstOrDefault(place => place.Show is null) is not { } place) return false;
            (place.Child, place.Show) = AppRule(place.Rule, ScreenPolicy.Key(place.Rule)); place.Show(place.Rule);
            // One that was seen empty.
            if (place.IsLoaded) Arrive(place);
            return true;
        }
    }
    private sealed class AppPlace : Border
    {
        public FullscreenRule Rule = null!;
        public Action<FullscreenRule>? Show;
    }
    // The line with the name, and three choices with a rule above each.
    private const double AppRuleHeight = 40 + 3 * 45;

    // One app: its icon, the name its executable gives, the file name, and under them one choice for each situation.
    private (FrameworkElement Element, Action<FullscreenRule> Show) AppRule(FullscreenRule rule, string key)
    {
        string name = KnownAppName(rule.Name, rule.Path); var named = new List<Action>();
        void Set(Func<FullscreenRule, FullscreenRule> edit) => Change(s => { int at = s.FullscreenRules.FindIndex(entry => string.Equals(ScreenPolicy.Key(entry), key, StringComparison.OrdinalIgnoreCase)); if (at >= 0) s.FullscreenRules[at] = edit(s.FullscreenRules[at]); });
        void Remove()
        {
            var before = S.FullscreenRules.ToList();
            Change(s => s.FullscreenRules.RemoveAll(entry => string.Equals(ScreenPolicy.Key(entry), key, StringComparison.OrdinalIgnoreCase)));
            Toast(Loc.T($"已移除“{name}”", $"Removed {name}"), () => Change(s => s.FullscreenRules = before));
        }
        var row = new DockPanel { MinHeight = 40, Background = Brushes.Transparent, ToolTip = rule.Path.Length > 0 ? rule.Path : null };
        var remove = RemoveButton(name, Remove); named.Add(() => AutomationProperties.SetName(remove, RemoveName(name))); remove.Margin = new Thickness(12, 0, -8, 0); DockPanel.SetDock(remove, Dock.Right); row.Children.Add(remove);
        const double icon = 24, beside = 10;
        FrameworkElement picture = AppIcon(rule.Path);
        // Without a path there is no icon to read: its first letter stands in.
        if (rule.Path.Length == 0) picture = new Border { Child = new BrowserLabel { Text = name[..1].ToUpperInvariant(), FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }, Background = UI.Brush("#6F7683"), CornerRadius = new CornerRadius(6), VerticalAlignment = VerticalAlignment.Center };
        picture.Width = picture.Height = icon; picture.Margin = new Thickness(0, 0, beside, 0); row.Children.Add(picture);
        var file = TextLine(FileName(rule.Name, rule.Path), 12, TextSecondary); file.VerticalAlignment = VerticalAlignment.Center; file.TextTrimming = TextTrimming.CharacterEllipsis;
        var title = TextLine(name, 14); named.Add(() => { title.Text = name; Arrive(title); }); title.VerticalAlignment = VerticalAlignment.Center; title.TextTrimming = TextTrimming.CharacterEllipsis;
        row.Children.Add(new NameAndDetail(title, file, 8));

        (WindowBehavior? Value, string Name)[] choices = [(null, Loc.T("按上面的规则", "Rules above")), .. new[] { WindowBehavior.Normal, WindowBehavior.Line, WindowBehavior.Hide }.Select(choice => ((WindowBehavior?)choice, BehaviorName(choice)))];
        var panel = new StackPanel(); panel.Children.Add(row); var shows = new List<Action<FullscreenRule>>();
        void Pick(string situation, Func<FullscreenRule, WindowBehavior?> get, Func<FullscreenRule, WindowBehavior?, FullscreenRule> set)
        {
            var (list, show) = DropDown(name + " · " + situation, () => choices, choice => Set(entry => set(entry, choice))); named.Add(() => AutomationProperties.SetName(list, name + " · " + situation));
            var label = TextLine(situation, 13); label.VerticalAlignment = VerticalAlignment.Center;
            var line = new DockPanel { Margin = new Thickness(icon + beside, 0, 0, 0), MinHeight = 44 }; list.VerticalAlignment = VerticalAlignment.Center; DockPanel.SetDock(list, Dock.Right); line.Children.Add(list); line.Children.Add(Inked(label));
            panel.Children.Add(new Border { Height = 1, Background = UI.Brush(_palette.RowDivider), Margin = new Thickness(panel.Children.Count == 1 ? 0 : icon + beside, 0, 0, 0) });
            panel.Children.Add(line); shows.Add(now => show(get(now)));
        }
        Pick(Loc.T("窗口最大化时", "Maximized"), entry => entry.Maximized, (entry, choice) => entry with { Maximized = choice });
        Pick(Loc.T("无边框全屏时", "Borderless full screen"), entry => entry.Borderless, (entry, choice) => entry with { Borderless = choice });
        Pick(Loc.T("独占全屏时", "Exclusive full screen"), entry => entry.Exclusive, (entry, choice) => entry with { Exclusive = choice });
        Complete();
        return (panel, now => { foreach (var show in shows) show(now); });

        // The name the executable gives, where the row was drawn before it was read.
        async void Complete()
        {
            await ReadApp(rule.Path);
            if (KnownAppName(rule.Name, rule.Path) is var given && given == name) return;
            name = given; foreach (var show in named) show();
        }
    }

    private static string RemoveName(string name) => Loc.T("移除 ", "Remove ") + name;
    // The cross at the end of an app's line that takes the app off its list.
    private Button RemoveButton(string name, Action remove)
    {
        var button = new Button { Style = (Style)FindResource("SettingsGlyphButton"), Width = 24, Height = 26, Padding = new Thickness(0), VerticalAlignment = VerticalAlignment.Center };
        var cross = Stroke("M 0,0 L 8,8 M 8,0 L 0,8", 8, 8, TextSecondary);
        cross.SetBinding(Shape.StrokeProperty, new Binding("Foreground") { RelativeSource = new RelativeSource(RelativeSourceMode.FindAncestor, typeof(Button), 1) });
        button.Content = cross;
        AutomationProperties.SetName(button, RemoveName(name));
        button.Click += (_, _) => remove();
        return button;
    }

    // The "Add app" button with its chevron, which opens a menu of apps.
    private Button AddAppButton(string name, Action<Button> open, string? label = null)
    {
        // Its height is its own, not its words' and a padding above and below, which are rounded apart from each other.
        var add = new Button { Style = (Style)FindResource("SettingsOutlineButton"), VerticalAlignment = VerticalAlignment.Center, MinHeight = 30, Padding = new Thickness(14, 0, 14, 0) };
        var content = new StackPanel { Orientation = Orientation.Horizontal };
        content.Children.Add(Inked(new BrowserLabel { Text = label ?? Loc.T("添加应用", "Add app"), VerticalAlignment = VerticalAlignment.Center }));
        // The drop-down lists' arrow, drawn: an icon font's glyph sits where the font puts it.
        var arrow = Stroke("M 0.5,0.5 L 4.5,4.5 L 8.5,0.5", 9, 5, TextPrimary); arrow.Margin = new Thickness(8, 0, 0, 0); content.Children.Add(arrow);
        Lined(add, content);
        AutomationProperties.SetName(add, name);
        add.Click += (_, _) => open(add);
        return add;
    }

    // Runs as the button's menu, so the menu is anchored to the button that opened it.
    private void ExceptionMenu(Button anchor)
    {
        var menu = AppMenu(anchor);
        AddBrowseItem(menu, Loc.T("选择应用", "Choose an app"), path => AddException(new(System.IO.Path.GetFileNameWithoutExtension(path), path)));
        PopupMotion.Open(menu);
        ListRunningApps(menu, apps => apps.Where(entry => !S.FullscreenRules.Any(rule => ScreenPolicy.Matches(rule, entry.App.Name, entry.App.Path)))
            .Select(entry => AppMenuItem(entry.Name, FileName(entry.App.Name, entry.App.Path), entry.App.Path, () => AddException(new(entry.App.Name, entry.App.Path)))));
    }

    // A menu of apps opened under its button. A menu opened from code is not in the window's tree and would take the
    // application's dark menu colors; it takes the settings palette instead, as the settings' drop-down lists do.
    private ContextMenu AppMenu(Button anchor)
    {
        var menu = new ContextMenu { PlacementTarget = anchor, Placement = PlacementMode.Bottom };
        menu.Resources["MenuSurface"] = UI.Brush(_palette.Popup);
        // The highlighted item keeps the settings ink: the app's own (the dark panel menus') is near white, unreadable on a light hover.
        menu.Resources["MenuInk"] = menu.Resources["MenuInkHover"] = UI.Brush(_palette.Primary);
        menu.Resources["MenuEdge"] = UI.Brush(_palette.Border);
        menu.Resources["MenuHover"] = UI.Brush(_palette.Dark ? "#25252B" : "#E8E9EF");
        menu.Resources["MenuRule"] = UI.Brush(_palette.Divider);
        // The outline around the item the keyboard is on, as in the settings' own lists.
        menu.Resources["SettingsAccent"] = UI.Brush(_palette.Accent);
        menu.Resources[typeof(MenuItem)] = new Style(typeof(MenuItem), Application.Current.TryFindResource(typeof(MenuItem)) as Style) { Setters = { new Setter(FocusVisualStyleProperty, FindResource("SettingsFocus")) } };
        return menu;
    }

    // One app in the menu: its icon, its name and, lighter, its file or id.
    private static MenuItem AppMenuItem(string name, string detail, string path, Action add)
    {
        var line = new StackPanel { Orientation = Orientation.Horizontal };
        line.Children.Add(AppIcon(path));
        line.Children.Add(Inked(new BrowserLabel { Text = name }));
        if (detail.Length > 0 && !string.Equals(detail, name, StringComparison.OrdinalIgnoreCase))
            { var file = new BrowserLabel { Text = detail, Opacity = .55, FontSize = 11.5, Margin = new Thickness(10, 0, 0, 0) }; TextSurface.SetFadesOnGround(file, true); line.Children.Add(Inked(file)); }
        var item = new MenuItem { Header = line, ToolTip = path.Length > 0 ? path : null };
        AutomationProperties.SetName(item, name);
        item.Click += (_, _) => add();
        return item;
    }

    // A new app keeps the panel as it is, whatever it does; the list then lets each situation be chosen.
    private void AddException(FullscreenRule rule)
    {
        if (S.FullscreenRules.Any(entry => string.Equals(ScreenPolicy.Key(entry), ScreenPolicy.Key(rule), StringComparison.OrdinalIgnoreCase))) { Toast(Loc.T("这个应用已在列表中", "This app is already listed")); return; }
        Change(s => s.FullscreenRules.Add(rule with { Maximized = WindowBehavior.Normal, Borderless = WindowBehavior.Normal, Exclusive = WindowBehavior.Normal }));
    }

    private static string FileName(string processName, string path)
        => path.Length > 0 ? System.IO.Path.GetFileName(path) : ScreenPolicy.NormalizeName(processName) + ".exe";
}

// A name and, lighter after it, a detail on one line. A long name leaves the detail up to a third of the line; each ends in an
// ellipsis where it has no room.
internal sealed class NameAndDetail : Panel
{
    private readonly double _gap;
    public NameAndDetail(TextBlock name, TextBlock detail, double gap) { _gap = gap; Children.Add(name); Children.Add(detail); }
    protected override Size MeasureOverride(Size available)
    {
        var any = new Size(double.PositiveInfinity, available.Height); Children[0].Measure(any); Children[1].Measure(any);
        double name = Children[0].DesiredSize.Width, detail = Children[1].DesiredSize.Width;
        if (name + _gap + detail > available.Width)
        {
            detail = Math.Min(detail, Math.Max(available.Width / 3, available.Width - _gap - name)); Children[1].Measure(new Size(Math.Max(0, detail), available.Height));
            Children[0].Measure(new Size(Math.Max(0, available.Width - _gap - Children[1].DesiredSize.Width), available.Height));
        }
        return new Size(Children[0].DesiredSize.Width + _gap + Children[1].DesiredSize.Width, Math.Max(Children[0].DesiredSize.Height, Children[1].DesiredSize.Height));
    }
    protected override Size ArrangeOverride(Size final)
    {
        // Each by its letters in the middle of the line, as what stands beside them in the row.
        double at = 0, pixels = UI.PixelsPerDip(this);
        foreach (TextBlock words in Children) { words.Arrange(new Rect(at, MarkedLine.Centred(final.Height, MarkedLine.LineMiddle(words, pixels), pixels), words.DesiredSize.Width, words.DesiredSize.Height)); at += words.DesiredSize.Width + _gap; }
        return final;
    }
}
