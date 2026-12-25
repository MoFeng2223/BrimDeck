using System.Diagnostics;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Shapes;
using BrimDeck.Core;
using BrimDeck.Native;

namespace BrimDeck;

public sealed partial class SettingsWindow
{
    // Executable descriptions read for the list and the menu, by path; the row is rebuilt on every change.
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, string> AppDescriptions = new(StringComparer.OrdinalIgnoreCase);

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
        }.Body(AppRulesList, follows: true).Words("例外", "应用程序规则", "豁免", "app rules", "exceptions");
    }

    // The apps one under another. One that stays keeps its controls when another is added or removed.
    private FrameworkElement AppRulesList()
    {
        var list = new StackPanel(); var drawn = new Dictionary<string, (FrameworkElement Element, Action<FullscreenRule> Show)>(StringComparer.OrdinalIgnoreCase);
        _live.Add(() =>
        {
            var rules = S.FullscreenRules.ToList(); var keys = rules.Select(ScreenPolicy.Key).ToList();
            foreach (var gone in drawn.Keys.Where(key => !keys.Contains(key, StringComparer.OrdinalIgnoreCase)).ToList()) { list.Children.Remove(drawn[gone].Element); drawn.Remove(gone); }
            for (int i = 0; i < rules.Count; i++)
            {
                if (!drawn.TryGetValue(keys[i], out var app)) drawn[keys[i]] = app = AppRule(rules[i], keys[i]);
                if (list.Children.IndexOf(app.Element) != i) { list.Children.Remove(app.Element); list.Children.Insert(i, app.Element); }
                app.Element.Margin = new Thickness(0, i == 0 ? 0 : 10, 0, 0);
                app.Show(rules[i]);
            }
            list.Margin = new Thickness(0, 0, 0, rules.Count > 0 ? 4 : 0);
        });
        return list;
    }

    // One app: its icon, the name its executable gives, the file name, and under them one choice for each situation.
    private (FrameworkElement Element, Action<FullscreenRule> Show) AppRule(FullscreenRule rule, string key)
    {
        string name = AppName(rule.Name, rule.Path);
        void Set(Func<FullscreenRule, FullscreenRule> edit) => Change(s => { int at = s.FullscreenRules.FindIndex(entry => string.Equals(ScreenPolicy.Key(entry), key, StringComparison.OrdinalIgnoreCase)); if (at >= 0) s.FullscreenRules[at] = edit(s.FullscreenRules[at]); });
        void Remove()
        {
            var before = S.FullscreenRules.ToList();
            Change(s => s.FullscreenRules.RemoveAll(entry => string.Equals(ScreenPolicy.Key(entry), key, StringComparison.OrdinalIgnoreCase)));
            Toast(Loc.T($"已移除“{name}”", $"Removed {name}"), () => Change(s => s.FullscreenRules = before));
        }
        var row = new DockPanel { MinHeight = 40, Background = Brushes.Transparent, ToolTip = rule.Path.Length > 0 ? rule.Path : null };
        var remove = RemoveButton(name, Remove); remove.Margin = new Thickness(12, 0, -8, 0); DockPanel.SetDock(remove, Dock.Right); row.Children.Add(remove);
        const double icon = 24, beside = 10;
        FrameworkElement picture = AppIcon(rule.Path);
        // Without a path there is no icon to read: its first letter stands in.
        if (rule.Path.Length == 0) picture = new Border { Child = new BrowserLabel { Text = name[..1].ToUpperInvariant(), FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }, Background = UI.Brush("#6F7683"), CornerRadius = new CornerRadius(6), VerticalAlignment = VerticalAlignment.Center };
        picture.Width = picture.Height = icon; picture.Margin = new Thickness(0, 0, beside, 0); row.Children.Add(picture);
        var file = TextLine(FileName(rule.Name, rule.Path), 12, TextSecondary); file.VerticalAlignment = VerticalAlignment.Center; file.TextTrimming = TextTrimming.CharacterEllipsis;
        var title = TextLine(name, 14); title.VerticalAlignment = VerticalAlignment.Center; title.TextTrimming = TextTrimming.CharacterEllipsis;
        row.Children.Add(new NameAndDetail(title, file, 8));

        (WindowBehavior? Value, string Name)[] choices = [(null, Loc.T("按上面的规则", "Rules above")), .. new[] { WindowBehavior.Normal, WindowBehavior.Line, WindowBehavior.Hide }.Select(choice => ((WindowBehavior?)choice, BehaviorName(choice)))];
        var panel = new StackPanel(); panel.Children.Add(row); var shows = new List<Action<FullscreenRule>>();
        void Pick(string situation, Func<FullscreenRule, WindowBehavior?> get, Func<FullscreenRule, WindowBehavior?, FullscreenRule> set)
        {
            var (list, show) = DropDown(name + " · " + situation, () => choices, choice => Set(entry => set(entry, choice)));
            var label = TextLine(situation, 13); label.VerticalAlignment = VerticalAlignment.Center;
            var line = new DockPanel { Margin = new Thickness(icon + beside, 0, 0, 0), MinHeight = 44 }; list.VerticalAlignment = VerticalAlignment.Center; DockPanel.SetDock(list, Dock.Right); line.Children.Add(list); line.Children.Add(label);
            panel.Children.Add(new Border { Height = 1, Background = UI.Brush(_palette.RowDivider), Margin = new Thickness(panel.Children.Count == 1 ? 0 : icon + beside, 0, 0, 0) });
            panel.Children.Add(line); shows.Add(now => show(get(now)));
        }
        Pick(Loc.T("窗口最大化时", "Maximized"), entry => entry.Maximized, (entry, choice) => entry with { Maximized = choice });
        Pick(Loc.T("无边框全屏时", "Borderless full screen"), entry => entry.Borderless, (entry, choice) => entry with { Borderless = choice });
        Pick(Loc.T("独占全屏时", "Exclusive full screen"), entry => entry.Exclusive, (entry, choice) => entry with { Exclusive = choice });
        return (panel, now => { foreach (var show in shows) show(now); });
    }

    // The cross at the end of an app's line that takes the app off its list.
    private Button RemoveButton(string name, Action remove)
    {
        var button = new Button { Style = (Style)FindResource("SettingsGlyphButton"), Width = 24, Height = 26, Padding = new Thickness(0), VerticalAlignment = VerticalAlignment.Center };
        var cross = Stroke("M 0,0 L 8,8 M 8,0 L 0,8", 8, 8, TextSecondary);
        cross.SetBinding(Shape.StrokeProperty, new Binding("Foreground") { RelativeSource = new RelativeSource(RelativeSourceMode.FindAncestor, typeof(Button), 1) });
        button.Content = cross;
        AutomationProperties.SetName(button, Loc.T("移除 ", "Remove ") + name);
        button.Click += (_, _) => remove();
        return button;
    }

    // The "Add app" button with its chevron, which opens a menu of apps.
    private Button AddAppButton(string name, Action<Button> open, string? label = null)
    {
        var add = new Button { Style = (Style)FindResource("SettingsOutlineButton"), VerticalAlignment = VerticalAlignment.Center };
        var content = new StackPanel { Orientation = Orientation.Horizontal };
        content.Children.Add(new BrowserLabel { Text = label ?? Loc.T("添加应用", "Add app"), VerticalAlignment = VerticalAlignment.Center });
        var chevron = Chevron(); chevron.Margin = new Thickness(6, 1, 0, -1); content.Children.Add(chevron);
        add.Content = content;
        AutomationProperties.SetName(add, name);
        add.Click += (_, _) => open(add);
        return add;
    }

    // Runs as the button's menu, so the menu is anchored to the button that opened it.
    private void ExceptionMenu(Button anchor)
    {
        var menu = AppMenu(anchor);
        var apps = RunningApps.WithWindows()
            .Where(app => !S.FullscreenRules.Any(exception => ScreenPolicy.Matches(exception, app.Name, app.Path)))
            .Select(app => (App: app, Name: AppName(app.Name, app.Path)))
            .OrderBy(entry => entry.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
        foreach (var (app, name) in apps)
            menu.Items.Add(AppMenuItem(name, FileName(app.Name, app.Path), app.Path, () => AddException(new(app.Name, app.Path))));
        if (apps.Count == 0) menu.Items.Add(new MenuItem { Header = Loc.T("没有可添加的应用", "No apps to add"), IsEnabled = false });
        AddBrowseItem(menu, Loc.T("选择应用", "Choose an app"), path => AddException(new(System.IO.Path.GetFileNameWithoutExtension(path), path)));
        menu.IsOpen = true;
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
        return menu;
    }

    // One app in the menu: its icon, its name and, lighter, its file or id.
    private static MenuItem AppMenuItem(string name, string detail, string path, Action add)
    {
        var line = new StackPanel { Orientation = Orientation.Horizontal };
        line.Children.Add(AppIcon(path));
        line.Children.Add(new BrowserLabel { Text = name, VerticalAlignment = VerticalAlignment.Center });
        if (detail.Length > 0 && !string.Equals(detail, name, StringComparison.OrdinalIgnoreCase))
            line.Children.Add(new BrowserLabel { Text = detail, Opacity = .55, FontSize = 11.5, Margin = new Thickness(10, 1, 0, 0), VerticalAlignment = VerticalAlignment.Center });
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

    // The executable's icon at 16 DIP; an app whose path is unknown keeps the space, so the names stay in line.
    // One not read yet is read off this thread and fades in.
    private static FrameworkElement AppIcon(string path)
    {
        var image = new Image { Source = ProcessIcons.For(path), Width = 16, Height = 16, Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center };
        if (image.Source is null && path.Length > 0) Read();
        return image;
        async void Read()
        {
            await Task.Run(() => ProcessIcons.Prepare(path));
            image.Source = ProcessIcons.For(path); Soft.Enter(image, 0);
        }
    }

    // The name AppName gives, when that needs no file read; null before it was read.
    private static string? KnownAppName(string processName, string path)
        => path.Length == 0 ? processName : AppDescriptions.TryGetValue(path, out var known) ? known.Length > 0 ? known : processName : null;

    // The executable's description, as Task Manager names apps, or the process name when it has none.
    private static string AppName(string processName, string path)
    {
        if (path.Length == 0) return processName;
        if (AppDescriptions.TryGetValue(path, out var known)) return known.Length > 0 ? known : processName;
        string description = "";
        try
        {
            var text = FileVersionInfo.GetVersionInfo(path).FileDescription?.Trim();
            if (!string.IsNullOrEmpty(text) && text.Length <= 40) description = text;
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException or ArgumentException) { }
        AppDescriptions[path] = description;
        return description.Length > 0 ? description : processName;
    }

    private static string FileName(string processName, string path)
        => path.Length > 0 ? System.IO.Path.GetFileName(path) : ScreenPolicy.NormalizeName(processName) + ".exe";
}

// A name and, lighter after it, a detail on one line. A long name leaves the detail up to a third of the line; each ends in an
// ellipsis where it has no room.
internal sealed class NameAndDetail : Panel
{
    private readonly double _gap;
    public NameAndDetail(TextBlock name, TextBlock detail, double gap) { _gap = gap; Children.Add(name); Children.Add(detail); VerticalAlignment = VerticalAlignment.Center; }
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
        // Both on one baseline.
        double at = 0, line = Children.Cast<TextBlock>().Max(words => words.BaselineOffset);
        foreach (TextBlock words in Children) { words.Arrange(new Rect(at, line - words.BaselineOffset, words.DesiredSize.Width, words.DesiredSize.Height)); at += words.DesiredSize.Width + _gap; }
        return final;
    }
}
