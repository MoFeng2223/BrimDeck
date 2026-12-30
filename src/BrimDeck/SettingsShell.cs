using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Shell;
using System.Windows.Threading;
using BrimDeck.Core;

namespace BrimDeck;

// The window around the settings: the list of pages at the left, the search field on the title bar, the page's title, the tabs of its sections and the page itself.
// A page shows all of its sections one under another; a tab scrolls to its section, and scrolling moves the mark to the tab of the
// section in view. What needs a page of its own (an application, a player) opens below its page, with the way back in the title.
public sealed partial class SettingsWindow
{
    private const double SidebarWidth = 184, ContentWidth = 840, HeadLeft = 28, BarHeight = 48, SearchWidth = 460;
    private Dictionary<SettingsPage, PageSpec> _pages = [];
    private readonly Dictionary<string, RowSpec> _rows = [];
    private readonly Dictionary<SettingsPage, (Button Button, Shape? Icon, TextBlock Label, Border? Note)> _navigationItems = [];
    // Where the window is. Section follows the scrolling.
    private SettingsPlace _at = new(SettingsPage.Features);
    private SettingsPage _marked = SettingsPage.Features;
    private readonly DockPanel _head = new() { LastChildFill = true };
    private readonly SettingsTabs _tabs = new();
    private readonly Border _foot = new();
    private Grid _toastLayer = null!;
    // Menus with a search field and the search results are drawn here, inside the window: WPF Popups can give the box WPF focus while
    // Windows still sends IME messages to the owner.
    private Canvas _sourceLayer = null!;
    private Button _back = null!, _forward = null!;
    // What brings the page's parts up to date with the settings (RefreshRows), and the sections as built.
    private List<Action> _live = [];
    private readonly List<(SectionSpec Spec, FrameworkElement Element, TextBlock? Title)> _sections = [];
    private bool _changing, _building;
    // The section a tab or a link chose stays marked until the reader scrolls.
    private string? _pinned;
    private double _pinnedAt;
    private int _navigationVersion;

    public SettingsPlace Place => _at;

    internal void RebuildTheme() { using (OwnFonts()) { Fonts.Publish(Resources); RebuildThemeCore(); } }
    private void RebuildThemeCore()
    {
        RememberFocus(rebuildingNavigation: true);
        EndAppDrag(false, false);
        var standing = Standing();
        // A language change rebuilds the window the same way.
        Title = Loc.T("BrimDeck 设置", "BrimDeck Settings");
        _palette = new(SettingsPalette.IsDark(S.Theme)); _palette.Apply(Resources);
        Background = UI.Brush(Surface); Foreground = UI.Brush(TextPrimary); FontFamily = SettingsFont(UiFontRole.Panel);
        DescribePages(); StopBuild();
        // Detach reused panels before rebuilding the window's theme-specific surfaces.
        _navigation.Children.Clear(); _host.Children.Clear(); _head.Children.Clear();
        if (_navigation.Parent is ScrollViewer oldNavigation) oldNavigation.Content = null;
        if (_scroll is not null) { _scroll.ScrollChanged -= PageScrolled; _scroll.SizeChanged -= PageResized; if (_host.Parent is LeftColumn column) column.Child = null; _scroll.Content = null; }
        foreach (var reused in new FrameworkElement[] { _status, _head, _tabs, _foot })
            if (reused.Parent is Panel oldParent) oldParent.Children.Remove(reused); else if (reused.Parent is Decorator oldFrame) oldFrame.Child = null;

        var outer = new Grid { Background = UI.Brush(Surface) };
        outer.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(SidebarWidth) }); outer.ColumnDefinitions.Add(new ColumnDefinition());
        outer.Children.Add(BuildSidebar());
        outer.Children.Add(new Border { Width = 1, Background = UI.Brush(Divider), HorizontalAlignment = HorizontalAlignment.Right });

        var main = new DockPanel(); Grid.SetColumn(main, 1); outer.Children.Add(main);
        var bar = BuildBar(); DockPanel.SetDock(bar, Dock.Top); main.Children.Add(bar);
        // The title and the tabs stay; only the page under them scrolls.
        _head.Height = 34; _head.MaxWidth = ContentWidth; _head.Margin = new Thickness(HeadLeft, 16, 32, 12); _head.HorizontalAlignment = HorizontalAlignment.Stretch;
        var headHolder = new Grid { HorizontalAlignment = HorizontalAlignment.Stretch }; headHolder.Children.Add(new LeftColumn { Limit = HeadLeft + ContentWidth + 32, Child = _head });
        DockPanel.SetDock(headHolder, Dock.Top); main.Children.Add(headHolder);
        _tabs.Colors(UI.Brush(TextPrimary), UI.Brush(TextSecondary), (Brush)Resources["SettingsAccent"], (Color)ColorConverter.ConvertFromString(Surface), (Style)FindResource("SettingsTab"));
        // As high as brings its line level with the one under the feature switches at the left.
        var tabsHolder = new Border { Child = _tabs, MinHeight = 37, BorderBrush = UI.Brush(Divider), BorderThickness = new Thickness(0, 0, 0, 1), Padding = new Thickness(HeadLeft - SettingsTabs.Side, 0, 17, 0) };
        DockPanel.SetDock(tabsHolder, Dock.Top); main.Children.Add(tabsHolder);
        _status.Margin = new Thickness(HeadLeft, 12, 32, 0); _status.FontSize = 12; DockPanel.SetDock(_status, Dock.Top); main.Children.Add(_status);
        DockPanel.SetDock(_foot, Dock.Bottom); main.Children.Add(_foot);
        // The scroll area clips at its edges; the page keeps 4 DIP inside it at the left for the focus outlines that reach past a control,
        // and 12 at the right, where a button beside a section's title reaches past the cards so that its words end with them.
        // Only the controls inside take focus; a focusable scroll area would draw the system outline around the whole page.
        _scroll = new ScrollViewer { Style = (Style)FindResource("SettingsPageScrollViewer"), Content = new LeftColumn { Limit = ContentWidth + 8, Child = _host, Margin = new Thickness(0, 0, 12, 0) },
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Margin = new Thickness(HeadLeft - 4, 0, 0, 0), Focusable = false };
        _scroll.ScrollChanged += PageScrolled; _scroll.SizeChanged += PageResized;
        _scroll.PreviewMouseWheel += (_, _) => ReaderScrolls(); _scroll.PreviewMouseDown += (_, _) => ReaderScrolls(); _scroll.PreviewTouchDown += (_, _) => ReaderScrolls();
        main.Children.Add(_scroll);

        _toastLayer = new Grid(); Grid.SetColumnSpan(_toastLayer, 2); outer.Children.Add(_toastLayer); KeepToast();
        _sourceLayer = new Canvas(); _sourceLayer.SizeChanged += (_, _) => PlaceHits(); Grid.SetColumnSpan(_sourceLayer, 2); outer.Children.Add(_sourceLayer);
        // Focusable only to hold focus after a click on empty space; Tab never stops on it and it draws no outline.
        var frame = new Border { Child = outer, BorderBrush = UI.Brush(_palette.Border), BorderThickness = new Thickness(1), Focusable = true, FocusVisualStyle = null };
        KeyboardNavigation.SetIsTabStop(frame, false);
        RadioGroups.Use(); RadioGroups.SetEnabled(frame, true);
        Content = frame; RootVisual = frame; UpdateCaption(); Native.SettingsChrome.SetTheme(this, _palette.Dark);
        // The window comes up first; its page follows as soon as it is on screen, or at once where a link asks for another.
        DrawTravel(); if (_opened) { BuildPage(standing, sliced: IsVisible); BringUp(); }
        _status.SetResourceReference(TextBlock.ForegroundProperty, "SettingsError"); PaletteChanged?.Invoke();
    }

    // ---- The title bar ----
    // The way back and forward, the search field and the window's buttons, all on one line. The field stands in the middle of the bar;
    // the same room is kept free on both sides of it, so it stays there in a narrow window, where it is shorter.
    private Grid BuildBar()
    {
        var bar = new Grid { Height = BarHeight };
        _back = TravelButton("M 13,8 H 3 M 7,4 L 3,8 L 7,12", -1); _forward = TravelButton("M 3,8 H 13 M 9,4 L 13,8 L 9,12", 1);
        var travel = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(21, 0, 0, 0) };
        travel.Children.Add(_back); travel.Children.Add(_forward); bar.Children.Add(travel);
        var search = BuildSearch(); search.MaxWidth = SearchWidth; search.VerticalAlignment = VerticalAlignment.Center; search.Margin = new Thickness(154, 0, 154, 0);
        WindowChrome.SetIsHitTestVisibleInChrome(search, true); bar.Children.Add(search);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 0, 8, 0) };
        buttons.Children.Add(WindowButton("minimize", Loc.T("最小化", "Minimize"), () => SystemCommands.MinimizeWindow(this)));
        _maximize = WindowButton("maximize", Loc.T("最大化", "Maximize"), () => { if (WindowState == WindowState.Maximized) SystemCommands.RestoreWindow(this); else SystemCommands.MaximizeWindow(this); }); buttons.Children.Add(_maximize);
        buttons.Children.Add(WindowButton("close", Loc.T("关闭设置", "Close settings"), Close, true)); bar.Children.Add(buttons);
        return bar;
    }

    // ---- The list of pages ----
    private Grid BuildSidebar()
    {
        var sidebar = new Grid { Background = UI.Brush(Sidebar) };
        foreach (var height in new[] { new GridLength(76), GridLength.Auto, new GridLength(1, GridUnitType.Star) }) sidebar.RowDefinitions.Add(new RowDefinition { Height = height });
        sidebar.Children.Add(Brand(24, new Thickness(20, 0, 20, 0)));
        _navigationItems.Clear();
        var features = FeaturesEntry(); Grid.SetRow(features, 1); sidebar.Children.Add(features);
        string group = "";
        foreach (var page in _pages.Values.Where(page => page.Id != SettingsPage.Features))
        {
            if (page.Group != group)
            {
                var heading = TextLine(page.Group, 12, TextTertiary); heading.Margin = new Thickness(12, group.Length == 0 ? 4 : 18, 0, 6); _navigation.Children.Add(heading);
                group = page.Group;
            }
            var icon = Stroke(page.Icon, 16, 16, TextSecondary);
            var label = TextLine(page.Title, 13, TextSecondary); label.TextTrimming = TextTrimming.CharacterEllipsis;
            var note = NavigationNote(page.Id);
            var row = new DockPanel(); DockPanel.SetDock(note, Dock.Right); row.Children.Add(note); row.Children.Add(new MarkedLine(icon, label, 10));
            var button = new Button { Style = (Style)FindResource("SettingsNav"), Content = row, Margin = new Thickness(0, 0, 0, 2) };
            button.Click += (_, _) => Navigate(page.Id);
            AutomationProperties.SetName(button, page.Title);
            _navigation.Children.Add(button);
            _navigationItems[page.Id] = (button, icon, label, note);
        }
        // The list always keeps the scroll bar's column, here in place of its right margin, so the buttons keep their width when the bar
        // appears.
        _navigation.Margin = new Thickness(0, 2, 0, 14);
        var scroll = new ScrollViewer { Style = (Style)FindResource("SettingsPageScrollViewer"), Content = _navigation, Focusable = false,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Margin = new Thickness(12, 0, 0, 0) };
        Grid.SetRow(scroll, 2); sidebar.Children.Add(scroll);
        MarkNavigation(_marked, true); RefreshNavigation();
        return sidebar;
    }

    // The feature switches stand apart above the list: a larger name, what it is for, and a line below.
    private FrameworkElement FeaturesEntry()
    {
        var page = _pages[SettingsPage.Features];
        var icon = FeaturesIcon();
        var name = TextLine(page.Title, 15, TextPrimary, FontWeights.SemiBold);
        var arrow = Stroke("M 1,1 L 5.5,5.5 L 1,10", 7, 11, TextTertiary); DockPanel.SetDock(arrow, Dock.Right);
        var line = new DockPanel(); line.Children.Add(arrow); line.Children.Add(new MarkedLine(icon, name, 10));
        var use = TextLine(Loc.T("选择收起和展开时的功能", "What shows on the island"), 12, TextSecondary); use.Margin = new Thickness(0, 3, 0, 0);
        var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center }; words.Children.Add(line); words.Children.Add(use);
        var button = new Button { Style = (Style)FindResource("SettingsNav"), Content = words, Height = 60, Tag = null, ToolTip = null };
        NavMark.SetMargin(button, new Thickness(3, 0, 0, 20));
        button.Click += (_, _) => Navigate(SettingsPage.Features);
        AutomationProperties.SetName(button, page.Title);
        _navigationItems[SettingsPage.Features] = (button, null, name, null);
        var holder = new StackPanel { Margin = new Thickness(12, 0, 12, 6) };
        holder.Children.Add(button); holder.Children.Add(new Border { Height = 1, Background = UI.Brush(Divider), Margin = new Thickness(0, 10, 0, 0) });
        return holder;
    }

    // One switch on and one off, in the list's stroke; the on one's knob is the brand's dot.
    private Canvas FeaturesIcon()
    {
        var icon = new Canvas { Width = 16, Height = 16 };
        void Pill(double top, double knob, string fill)
        {
            var track = new Rectangle { Width = 15.4, Height = 7, RadiusX = 3.5, RadiusY = 3.5, Stroke = UI.Brush(TextPrimary), StrokeThickness = 1.4 };
            Canvas.SetLeft(track, .3); Canvas.SetTop(track, top); icon.Children.Add(track);
            var dot = new Ellipse { Width = 2.8, Height = 2.8, Fill = UI.Brush(fill) }; Canvas.SetLeft(dot, knob - 1.4); Canvas.SetTop(dot, top + 2.1); icon.Children.Add(dot);
        }
        Pill(.9, 11.9, "#E5A385"); Pill(8.1, 4.1, TextPrimary);
        return icon;
    }

    // At the right of a page's name: that its feature is off, or that there is a new version.
    private Border NavigationNote(SettingsPage page)
    {
        var text = TextLine(page == SettingsPage.About ? Loc.T("新版本", "New") : Loc.T("已关闭", "Off"), 11, page == SettingsPage.About ? _palette.Link : TextTertiary);
        text.VerticalAlignment = VerticalAlignment.Center;
        return new Border { Child = Inked(text), Margin = new Thickness(6, 0, 0, 0), Visibility = Visibility.Collapsed };
    }
    private void RefreshNavigation()
    {
        foreach (var (id, item) in _navigationItems)
            if (item.Note is { } note)
                note.Visibility = (id == SettingsPage.About ? _app.Updates?.HasUpdate == true : _pages[id].Feature is { } feature && !Features.IsOn(S, feature)) ? Visibility.Visible : Visibility.Collapsed;
    }

    private void MarkNavigation(SettingsPage page, bool selected)
    {
        if (!_navigationItems.TryGetValue(page, out var item)) return;
        item.Button.Tag = selected ? "Selected" : null;
        if (page != SettingsPage.Features)
        {
            if (item.Icon is { } icon) icon.Stroke = UI.Brush(selected ? TextPrimary : TextSecondary);
            item.Label.SetResourceReference(TextBlock.ForegroundProperty, selected ? "SettingsTextPrimary" : "SettingsTextSecondary");
            item.Label.FontWeight = selected ? FontWeights.SemiBold : FontWeights.Normal;
        }
        // A page opened from the tray or a link may be outside the visible part of the list.
        if (selected) Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => { if (item.Button.IsLoaded && _marked == page) item.Button.BringIntoView(new Rect(0, -14, 1, item.Button.ActualHeight + 28)); });
    }
    private void Mark(SettingsPage page)
    {
        if (_marked == page) return;
        MarkNavigation(_marked, false); _marked = page; MarkNavigation(page, true);
    }

    // Let the selection paint and process queued input before building the next page. Links and programmatic refreshes use Go
    // directly (some callers immediately reveal a row).
    private async void Navigate(SettingsPage page)
    {
        if (!IsLoaded) { Go(new(page)); return; }
        int version = ++_navigationVersion;
        Mark(page);
        if (page == _at.Page && _at.Sub is null) { ToSection(_pages[page].Sections.FirstOrDefault()?.Id, smooth: true); return; }
        await Dispatcher.Yield(DispatcherPriority.Background);
        if (IsLoaded && version == _navigationVersion) Go(new(page));
    }

    // ---- Going to a place, and back ----
    private readonly List<(SettingsPlace Place, double Top)> _travelled = [];
    private int _travel = -1;
    // Where a page was left, for the way back from a page below it.
    private readonly Dictionary<(SettingsPage, string?), double> _leftAt = [];

    // Opens a place. A row given is brought into view and marked for a moment.
    public void Go(SettingsPlace place)
    {
        TakeChoice();
        if (!_pages.TryGetValue(place.Page, out var page)) return;
        if (place.Row is { } named && _rows.TryGetValue(named, out var target)) place = place with { Section = target.Section, Sub = target.Sub };
        ++_navigationVersion;
        bool elsewhere = place.Page != _at.Page || place.Sub != _at.Sub;
        if (_travelled.Count == 0 || elsewhere || place.Row is not null || place.Section is not null && place.Section != _at.Section)
        {
            KeepTravel();
            if (_travel + 1 < _travelled.Count) _travelled.RemoveRange(_travel + 1, _travelled.Count - _travel - 1);
            _travelled.Add((place with { Row = null, Section = place.Section ?? page.Sections.FirstOrDefault()?.Id }, 0));
            if (_travelled.Count > 50) _travelled.RemoveAt(0);
            _travel = _travelled.Count - 1;
        }
        bool up = elsewhere && place.Page == _at.Page && _at.Sub is not null && place.Row is null;
        double? top = up && _leftAt.TryGetValue((place.Page, place.Sub), out var left) ? left : null;
        Open(place, top);
        DrawTravel();
        if (place.Row is { } row) Reach(row);
    }

    private void KeepTravel()
    {
        // The page before is still on screen: where it stands says nothing about this one.
        if (Coming) return;
        if (_travel >= 0 && _travel < _travelled.Count) _travelled[_travel] = (_travelled[_travel].Place with { Section = _at.Section }, _scroll.VerticalOffset);
        _leftAt[(_at.Page, _at.Sub)] = _scroll.VerticalOffset;
    }

    // Forward (1) or back (-1) through the places opened, each as it was left.
    private void Travel(int step)
    {
        ForgetRemoved();
        int to = _travel + step;
        if (to < 0 || to >= _travelled.Count) { DrawTravel(); return; }
        KeepTravel(); _travel = to; ++_navigationVersion;
        var (place, top) = _travelled[to];
        Open(place, top); DrawTravel();
    }
    // A page of something removed since then has nothing to go back to, and the pages before and after it may be the same one.
    private void ForgetRemoved()
    {
        for (int i = _travelled.Count - 1; i >= 0; i--)
        {
            var place = _travelled[i].Place;
            if (place.Sub is not { } sub || i == _travel || HasSub(_pages[place.Page], sub)) continue;
            Forget(i);
            if (i > 0 && i < _travelled.Count && _travelled[i - 1].Place is var before && _travelled[i].Place is var after && (before.Page, before.Sub) == (after.Page, after.Sub)) Forget(_travel == i - 1 ? i : i - 1);
        }
        void Forget(int at) { _travelled.RemoveAt(at); if (_travel > at) _travel--; }
    }
    private Button TravelButton(string data, int step)
    {
        var icon = Stroke(data, 16, 16, TextPrimary); icon.SetBinding(Shape.StrokeProperty, new System.Windows.Data.Binding("Foreground") { RelativeSource = new System.Windows.Data.RelativeSource(System.Windows.Data.RelativeSourceMode.FindAncestor, typeof(Button), 1) });
        var button = ActionButton("", () => Travel(step)); button.Content = icon; button.Width = 32; button.Height = 28; button.Padding = new Thickness(0); button.Margin = new Thickness(0, 0, 2, 0);
        button.SetResourceReference(ForegroundProperty, "SettingsTextPrimary");
        ToolTipService.SetShowOnDisabled(button, true); WindowChrome.SetIsHitTestVisibleInChrome(button, true);
        AutomationProperties.SetName(button, step < 0 ? Loc.T("后退", "Back") : Loc.T("前进", "Forward"));
        return button;
    }
    private void DrawTravel()
    {
        ForgetRemoved();
        foreach (var (button, step) in new[] { (_back, -1), (_forward, 1) })
        {
            int to = _travel + step; bool can = to >= 0 && to < _travelled.Count;
            button.IsEnabled = can;
            string name = can ? PlaceName(_travelled[to].Place) : "", keys = step < 0 ? "Alt + ←" : "Alt + →";
            button.ToolTip = step < 0 ? Loc.T(can ? $"后退到“{name}”（{keys}）" : $"后退（{keys}）", can ? $"Back to {name} ({keys})" : $"Back ({keys})")
                : Loc.T(can ? $"前进到“{name}”（{keys}）" : $"前进（{keys}）", can ? $"Forward to {name} ({keys})" : $"Forward ({keys})");
        }
    }
    private string PlaceName(SettingsPlace place) => place.Sub is { } sub && FindSub(_pages[place.Page], sub) is { } below ? below.Title : _pages[place.Page].Title;

    private void AttachShellInput()
    {
        // The place the window opened on is the first one to come back to; a link that opened the window has set it already.
        IsVisibleChanged += (_, _) => { if (IsVisible) Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => { if (_travelled.Count == 0) Go(_at); }); };
        PreviewMouseUp += (_, e) =>
        {
            if (e.ChangedButton is not (MouseButton.XButton1 or MouseButton.XButton2)) return;
            Travel(e.ChangedButton == MouseButton.XButton1 ? -1 : 1); e.Handled = true;
        };
        // The window's own keys, Esc to go one page up among them. The control in use has them first: a shortcut being recorded takes every key.
        KeyDown += (_, e) =>
        {
            if (e.Handled) return;
            if (Keyboard.Modifiers == ModifierKeys.Alt && e.Key == Key.System && e.SystemKey is Key.Left or Key.Right) Travel(e.SystemKey == Key.Left ? -1 : 1);
            else if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.F) FocusSearch();
            else if (e.Key == Key.Escape && _at.Sub is not null && _shownPopups.Count == 0) GoUp();
            else return;
            e.Handled = true;
        };
    }
    private void GoUp()
    {
        if (_at.Sub is { } sub && FindSub(_pages[_at.Page], sub) is { } below) Go(new(_at.Page, below.Section, below.Parent));
    }

    // ---- The page ----
    private static bool HasSub(PageSpec page, string id) => page.Subs.Any(sub => sub.Id == id) || (page.MadeSubs is { } made ? made().Any(sub => sub.Id == id) : page.MakeSub?.Invoke(id) is not null);
    private static SubSpec? FindSub(PageSpec page, string id) => page.Subs.FirstOrDefault(sub => sub.Id == id) ?? page.MakeSub?.Invoke(id);
    // The page below that is open, as described when it was built.
    private SubSpec? _sub;

    private bool _opened;
    private void Open(SettingsPlace place, double? top)
    {
        var page = _pages[place.Page];
        if (place.Sub is { } id && FindSub(page, id) is null) place = place with { Sub = null };
        bool elsewhere = place.Page != _at.Page || place.Sub != _at.Sub || !_opened; var goal = new Goal(top ?? 0, top is null && place.Row is null ? place.Section : null);
        Mark(place.Page);
        if (elsewhere)
        {
            if (_opened) LeavePage();
            _at = place with { Row = null, Section = place.Section ?? page.Sections.FirstOrDefault()?.Id };
            BuildPage(goal, sliced: IsVisible);
        }
        else _at = _at with { Section = place.Section ?? _at.Section };
        if (Coming) { _goal = goal; return; }
        Settle(top, place.Section, smooth: !elsewhere);
    }
    private void Settle(double? top, string? section, bool smooth)
    {
        _goal = null;
        if (top is { } offset) { _scroll.UpdateLayout(); StopScroll(); _scroll.ScrollToVerticalOffset(offset); _scroll.UpdateLayout(); _pinnedAt = _scroll.VerticalOffset; _pinned = _at.Section; MarkTab(); }
        else if (_at.Sub is null) ToSection(section, smooth);
    }

    // What the page being left holds on to: an app drag, a preview on the panel, a test of a source under way.
    private void LeavePage()
    {
        // What was said over the page goes with it. Said before the first page is up, it stays (a settings file that could not be read).
        if (_host.Shown is not null) SaveStatus("");
        StopBuild(); _whenShown.Clear(); _later.Clear(); _helpBubble?.Close();
        if (_entered && _pages.TryGetValue(_at.Page, out var page)) page.Left?.Invoke();
        _entered = false;
        EndAppDrag(false, false);
        if (_preview) { _preview = false; _app.PreviewDeck.Preview(false); }
    }

    // Builds the open page again in place, keeping the reader where they were.
    internal void Rebuild() { var standing = Standing(); using (OwnFonts()) { DescribePages(); BuildPage(standing, sliced: IsVisible, InPlaceTurn); } RefreshNavigation(); }
    // Where the open page stands, or where it is to stand while the one before is still on screen.
    private Goal Standing() => Coming ? _goal! : (_goal ?? new()) with { Top = _scroll?.VerticalOffset ?? 0 };
    // The window itself was made again and has no page before to keep on screen: as much as shows comes up with it, the rest after.
    private void BringUp()
    {
        while (Coming)
        {
            bool more = true; using (OwnFonts()) for (int part = 0; part < 12 && more; part++) more = NextPart();
            if (!more) { FinishBuild(); return; }
            _scroll.UpdateLayout(); if (EnoughBuilt()) ShowBuilt();
        }
    }

    // ---- Building a page ----
    // A page is built a few rows at a time, in turns of a few milliseconds between which the window takes input and draws, so opening one
    // never holds the window up. The page before stays on screen until as much of the new one as the window shows is ready; the rest
    // follows below it. Without a window on screen (checks, pictures) everything is built at once.
    private readonly PageHost _host = new();
    private IEnumerator<bool>? _build;
    private bool Building => _build is not null;
    // The open page is not on screen yet; the one before it still is.
    private bool Coming => Building && _host.Shown != _content;
    private bool _entered;
    // Where the page is to stand and does not yet, as it is not on screen or that part of it is not made: scrolled to Top, or at a section,
    // or at a row, which Way leads to where the row is not the whole of it. What is asked for last takes the place of what was before.
    private sealed record Goal(double Top = 0, string? Section = null, string? Row = null, Action? Way = null);
    private Goal? _goal;
    private readonly List<Action> _whenShown = [];
    // The open page made again takes shorter turns: the one before stands there meanwhile, often with a list closing over it.
    private const double ComingTurn = 80, InPlaceTurn = 10, LaterTurn = 6;
    private double _comingTurn = ComingTurn;

    private void WhenShown(Action act) { if (Coming) _whenShown.Add(act); else act(); }
    // Goes to a row, once the page is there; on a page already on screen that still grows, once it is complete.
    private void Reach(string row, Action? way = null)
    {
        _goal = new(Row: row, Way: way);
        if (!Building) Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => Arrive());
    }
    private void Arrive()
    {
        if (Coming || _goal is not { } goal) return;
        _goal = null;
        if (goal.Row is { } row) { if (goal.Way is { } way) way(); else RevealRow(row); }
        else if (goal.Section is { } section) { ToSection(section, smooth: true); PointOut(section); }
    }
    private void StopBuild()
    {
        if (_build is null) return;
        _build.Dispose(); _build = null;
        if (_host.Shown != _content) _host.Children.Remove(_content);
    }

    private void BuildPage(Goal goal, bool sliced, double turn = ComingTurn)
    {
        StopBuild(); _opened = true; _comingTurn = turn;
        RememberFocus();
        _goal = goal;
        _content = new StackPanel { Margin = new Thickness(4, 14, 4, 28) };
        _live = []; _later.Clear(); _sections.Clear(); _drawn.Clear();
        _appRowMotionVersions.Clear();
        _outdated = null; _build = BuildSteps(_pages[_at.Page]);
        // What is on screen belongs to a page already left.
        foreach (var part in new UIElement[] { _host, _head, _tabs, _foot }) part.IsHitTestVisible = false;
        _host.Children.Add(_content);
        // After whoever opens the page has said where it is to stand (Reach), and before the window is drawn again.
        if (sliced) { var build = _build; Dispatcher.BeginInvoke(DispatcherPriority.Normal, () => BuildTurn(build)); }
        else { using (OwnFonts()) while (NextPart()) { } FinishBuild(); }
    }
    private bool NextPart()
    {
        _building = true;
        var build = _build!;
        try { return build.MoveNext(); }
        // A part that fails leaves the page with what it has, open to use, and the error to the app's log.
        catch { Dispatcher.BeginInvoke(DispatcherPriority.Background, () => { if (build == _build) FinishBuild(); }); throw; }
        finally { _building = false; }
    }

    private void BuildTurn(IEnumerator<bool> build)
    {
        if (build != _build || Dispatcher.HasShutdownStarted) return;
        var turn = System.Diagnostics.Stopwatch.StartNew(); bool more = true; CollectLater.Hold();
        if (_host.Shown != _content)
        {
            // Not on screen yet: its rows are made and laid out here, with no wait for the window to lay them out between turns, until
            // they fill the window. It is shown in a turn after this one, when its rows have been told they are loaded: what waits for
            // that to take its place (a link's even height, words centred by their letters) has then taken it before the page is seen.
            for (int made = 0; ;)
            {
                _scroll.UpdateLayout();
                if (build != _build) return;
                bool whole = _sub?.Whole == true;
                if (!more || !whole && EnoughBuilt()) break;
                if (made > 0 && turn.Elapsed.TotalMilliseconds >= _comingTurn) { Dispatcher.BeginInvoke(DispatcherPriority.Background, () => BuildTurn(build)); return; }
                using (OwnFonts()) for (int batch = whole && made > 0 ? 8 : Batch(made); batch > 0 && more; batch--, made++) { more = NextPart(); if (build != _build) return; }
            }
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
            {
                if (build != _build) return;
                // Asked to stand elsewhere in the meantime, or no longer filling the window: more of it is made first.
                _scroll.UpdateLayout();
                if (build != _build) return;
                if (more && !EnoughBuilt()) { BuildTurn(build); return; }
                ShowBuilt(); Follow();
            });
            return;
        }
        else { using (OwnFonts()) do more = NextPart(); while (more && build == _build && turn.Elapsed.TotalMilliseconds < LaterTurn); }
        if (build == _build) Follow();
        void Follow()
        {
            if (more) Dispatcher.BeginInvoke(DispatcherPriority.Background, () => BuildTurn(build));
            else Dispatcher.BeginInvoke(DispatcherPriority.Background, () => { if (build == _build) FinishBuild(); });
        }
    }
    // How many parts to make before the page is laid out again: about as many as fill what the window still lacks, going by those
    // laid out so far.
    private int Batch(int made)
    {
        double height = _content.DesiredSize.Height, lacking = (_goal?.Top ?? 0) + _scroll.ViewportHeight + 60 - height;
        return made == 0 || height <= 0 ? 4 : (int)Math.Clamp(Math.Ceiling(lacking / (height / made)), 1, 8);
    }
    // Whether the rows made so far fill the window from the place the page is to be shown at.
    private bool EnoughBuilt()
    {
        double top = _goal?.Top ?? 0;
        if (_goal?.Row is { } row) { if (!_drawn.TryGetValue(row, out var drawn) || !drawn.Element.IsMeasureValid) return false; top = drawn.Element.TranslatePoint(new Point(), _content).Y; }
        else if (_goal?.Section is { } id && !ReferenceEquals(_pages[_at.Page].Sections.FirstOrDefault()?.Id, id))
        {
            if (_sections.FirstOrDefault(section => section.Spec.Id == id).Element is not { IsMeasureValid: true } element) return false;
            top = element.TranslatePoint(new Point(), _content).Y;
        }
        return _content.IsMeasureValid && _content.DesiredSize.Height >= top + _scroll.ViewportHeight + 60;
    }

    private IEnumerator<bool> BuildSteps(PageSpec page)
    {
        _sub = _at.Sub is { } id ? FindSub(page, id) : null;
        if (_at.Sub is not null && _sub is null) _at = _at with { Sub = null };
        if (_sub is not null) Index(page, _sub);
        _outdated = _sub?.Outdated;
        AddBanner(page); Update(_live, 0);
        bool first = true;
        foreach (var section in (_sub?.Sections ?? page.Sections).ToList())
        {
            var panel = new StackPanel { Margin = new Thickness(0, first ? 6 : 40, 0, 0) }; TextBlock? title = null; first = false; int from = _live.Count;
            using (new Collecting(this, panel))
            {
                if (section.Title.Length > 0) title = SectionHeading(section.Title, section.Action?.Invoke(), section.Help, section.Demo, section.Beside?.Invoke(), section.LinkedHelp);
                try
                {
                    if (section.Top is { } top) panel.Children.Add(top());
                    if (section.Table is { } table) panel.Children.Add(CardFrame(table()));
                }
                catch (Exception ex) { Failed(ex); }
            }
            if (section.Shown is { } shown) _live.Add(() => panel.Visibility = shown(S) ? Visibility.Visible : Visibility.Collapsed);
            _content.Children.Add(panel); _sections.Add((section, panel, title)); Update(_live, from);
            yield return true;
            if (section.Rows.Count == 0 || section.Table is not null) continue;
            var (card, add, settle) = StartCard(); card.Visibility = Visibility.Collapsed; panel.Children.Add(card);
            foreach (var row in section.Rows)
            {
                if (row.StartsCard)
                {
                    _live.Add(settle);
                    (card, add, settle) = StartCard(); card.Visibility = Visibility.Collapsed; card.Margin = new Thickness(0, 12, 0, 0); panel.Children.Add(card);
                }
                from = _live.Count; add(row); Update(_live, from); settle();
                yield return true;
            }
            _live.Add(settle);
        }
        void Update(List<Action> live, int from) { for (int i = from; i < live.Count; i++) if (!Bring(live[i])) live.RemoveAt(i--); }
    }
    // Runs a part's update; false where it failed, which is not to be tried again on every change.
    private bool Bring(Action update)
    {
        try { update(); return true; }
        catch (Exception ex) { Failed(ex); return false; }
    }

    // Puts the page built in the place of the one before.
    private void ShowBuilt()
    {
        if (_host.Shown == _content) return;
        using (OwnFonts()) { int from = _live.Count; BuildHead(_pages[_at.Page]); _foot.Child = _sub?.Footer?.Invoke() is { } footer ? new LeftColumn { Limit = HeadLeft + ContentWidth + 32, Child = footer } : null; for (int i = from; i < _live.Count; i++) _live[i](); }
        StopScroll(); _host.Show(_content); foreach (var part in new UIElement[] { _host, _head, _tabs, _foot }) part.IsHitTestVisible = true;
        // The page before is taken off once this one has been drawn.
        Dispatcher.BeginInvoke(DispatcherPriority.Background, () => _host.DropLeft());
        _tabs.Set(_sub is not null ? [] : _pages[_at.Page].Sections.Where(section => section.Title.Length > 0).Select(section => (section.Id, section.Tab ?? section.Title)).ToList(), TabChosen);
        ShowTabs(); TidyReasons(); FitRows();
        // Apply the offset before the frame is drawn, so the page never shows its top for a frame.
        _scroll.ScrollToTop();
        var goal = _goal ?? new(); if (goal.Row is null) _goal = null;
        if (goal.Top > 0) { _scroll.UpdateLayout(); _scroll.ScrollToVerticalOffset(goal.Top); _scroll.UpdateLayout(); }
        _pinned = null; if (goal is { Row: null, Section: { } section } && _sub is null) ToSection(section, smooth: false); else { _pinnedAt = _scroll.VerticalOffset; _pinned = _at.Section; }
        MarkTab();
        // Its words were drawn while it was out of sight, in grayscale; here for the ground they lie on, so that the first picture shows them as they stay.
        _scroll.UpdateLayout(); foreach (var part in new Visual[] { _content, _head, _tabs, _foot }) BrowserLabel.RefreshShown(part);
        var waiting = _whenShown.ToArray(); _whenShown.Clear(); foreach (var act in waiting) act();
        if (goal.Row is not null) Arrive();
    }
    private void FinishBuild()
    {
        // The last rows are laid out by now; a page shorter than the window is shown here.
        _build!.Dispose(); _build = null; bool shown = _host.Shown == _content;
        ShowBuilt();
        if (shown) { TidyReasons(); FitRows(); Arrive(); }
        _entered = true; using (OwnFonts()) _pages[_at.Page].Entered?.Invoke();
        // Focus that is still in the page before is looked for in this one.
        _host.DropLeft(); RestoreFocus();
    }
    private void ShowTabs() { if (_sub is null) foreach (var section in _pages[_at.Page].Sections) if (section.Shown is { } shown) _tabs.Show(section.Id, shown(S)); }

    private void BuildHead(PageSpec page)
    {
        _head.Children.Clear();
        var reset = ActionButton(_sub is null ? Loc.T("恢复本页默认", "Restore page defaults") : Loc.T("恢复此页默认", "Restore page defaults"), () => ResetPage());
        reset.FontSize = 12.5; reset.VerticalAlignment = VerticalAlignment.Center; reset.Margin = new Thickness(12, 0, -11, 0); ToolTipService.SetShowOnDisabled(reset, true);
        WindowChrome.SetIsHitTestVisibleInChrome(reset, true); DockPanel.SetDock(reset, Dock.Right); _head.Children.Add(reset);
        // Compares every row of the page and of the pages below it: after the page has come up, not before.
        // Several changes in a row, such as a slider's, are compared once.
        bool asked = false; reset.IsEnabled = false;
        _live.Add(() =>
        {
            if (!IsVisible) { Compare(); return; }
            if (asked) return;
            asked = true; Dispatcher.BeginInvoke(DispatcherPriority.Background, () => { asked = false; if (!Coming && _head.Children.Contains(reset)) Compare(); });
        });
        void Compare()
        {
            var changed = ChangedRows(); int count = changed.Count(row => row.KeepReason is null);
            reset.IsEnabled = count > 0;
            reset.ToolTip = count > 0 ? Loc.T($"{count} 项与默认值不同", count == 1 ? "1 setting differs from its default" : $"{count} settings differ from their defaults")
                : changed.Count > 0 ? changed[0].KeepReason : Loc.T("本页均为默认值", "Everything on this page is at its default");
        }
        TextBlock Heading(string text) // In the middle of the line, as the button at its right.
        { var heading = TextLine(text, 26, TextPrimary, FontWeights.SemiBold); heading.VerticalAlignment = VerticalAlignment.Center; heading.ToolTip = null; return heading; }
        if (_sub is null) { var main = Heading(page.Title); AutomationProperties.SetHeadingLevel(main, AutomationHeadingLevel.Level1); _head.Children.Add(Inked(main)); return; }
        // The way back: the page, and the page between, if any. Where they lead stands with them, as the page they are on may be on its way out.
        var sub = _sub;
        void Step(string text, Action go)
        {
            var link = new Button { Style = (Style)FindResource("SettingsCrumb"), }; var words = TextLine(text, 26, TextSecondary); Lined(link, Inked(words)); words.SetBinding(TextBlock.ForegroundProperty, new System.Windows.Data.Binding("Foreground") { Source = link });
            link.Click += (_, _) => go(); AutomationProperties.SetName(link, Loc.T("返回“" + text + "”", "Back to " + text)); WindowChrome.SetIsHitTestVisibleInChrome(link, true);
            DockPanel.SetDock(link, Dock.Left); _head.Children.Add(link);
            var arrow = Stroke("M 1,1 L 6.5,7 L 1,13", 8, 14, TextTertiary); arrow.StrokeThickness = 1.5; arrow.Margin = new Thickness(10, 0, 10, 0);
            DockPanel.SetDock(arrow, Dock.Left); _head.Children.Add(arrow);
        }
        Step(page.Title, () => Go(new(page.Id, sub.Section)));
        if (sub.Parent is { } parent && FindSub(page, parent) is { } above) Step(above.Title, () => Go(new(page.Id, sub.Section, parent)));
        var name = Heading(_sub.Title); name.ToolTip = _sub.Title; name.TextTrimming = TextTrimming.CharacterEllipsis; _head.Children.Add(Inked(name));
        if (_sub.TitleNow is { } title) _live.Add(() => { string now = title(); if (name.Text != now) name.ToolTip = name.Text = now; });
    }

    // One line above a page whose feature is off, and what the page itself has to say first.
    private void AddBanner(PageSpec page)
    {
        if (page.Feature is { } feature)
        {
            var words = TextLine(feature == page.Id ? Loc.T($"{page.Title}已关闭，下面的设置暂不生效。", $"{page.Title} is off, so the settings below have no effect for now.")
                : Loc.T($"“{_pages[feature].Title}”已关闭，本页设置暂不生效。", $"{_pages[feature].Title} is off, so the settings on this page have no effect for now."), 13, TextPrimary);
            var line = new WrapPanel(); words.Margin = new Thickness(0, 0, 12, 0); line.Children.Add(Inked(words));
            line.Children.Add(TextLink(Loc.T("前往“功能开关”", "Go to Features"), () => Go(new(SettingsPage.Features))));
            var gate = Notice(line); _content.Children.Add(gate);
            _live.Add(() => gate.Visibility = Features.IsOn(S, feature) ? Visibility.Collapsed : Visibility.Visible);
        }
        if (page.Banner is not { } banner) return;
        var host = new Border(); _content.Children.Add(host); bool built = false; object? key = null;
        _live.Add(() =>
        {
            var now = page.BannerKey?.Invoke();
            if (built && RowValue.Same(key, now)) return;
            built = true; key = now; host.Child = banner() is { } shown ? Notice(shown) : null;
        });
    }
    private Border Notice(FrameworkElement child) => new() { Child = child, Background = UI.Brush(Inset), CornerRadius = new CornerRadius(8), Padding = new Thickness(14, 9, 14, 9), Margin = new Thickness(0, 0, 0, 14) };

    // Brings what is on screen up to date with the settings.
    internal void RefreshRows()
    {
        if (_writing || _building || _scroll is null || Dispatcher.HasShutdownStarted) return;
        if (Dragging) { _refreshAfterDrag = true; return; }
        _refreshAfterDrag = false;
        // A page made for an account that has given way to another would show neither: its rows find nothing, go blank and move, just
        // before the page that takes its place comes up. It stays as it is until then.
        if (_outdated?.Invoke() == true) { MakeAgain(); RefreshNavigation(); RefreshHits(); return; }
        var live = _live;
        using (OwnFonts()) foreach (var update in live.ToArray()) if (!Bring(update)) live.Remove(update);
        if (_host.Shown == _content) { ShowTabs(); TidyReasons(); FitRows(); }
        RefreshNavigation(); RefreshHits();
    }
    // Of the open page (SubSpec.Outdated); none until it is described.
    private Func<bool>? _outdated;
    private List<Action>? _madeAgain;
    private void MakeAgain()
    {
        if (_madeAgain == _live) return;
        var page = _madeAgain = _live;
        // Whoever changed the settings may open another page, or this one again, right after.
        Dispatcher.BeginInvoke(() =>
        {
            if (_live != page) return;
            _madeAgain = null;
            if (_at.Sub is { } sub && !HasSub(_pages[_at.Page], sub)) StayOnPage(); else Rebuild();
        });
    }
    private bool _refreshAsked;
    // Settings changed somewhere else: on the panel, by a shortcut, by a profile's rule.
    internal void SettingsChanged()
    {
        if (_changing || _refreshAsked || !IsLoaded) return;
        _refreshAsked = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Background, () => { _refreshAsked = false; if (IsLoaded) RefreshRows(); });
    }

    // ---- Tabs and scrolling ----
    private void TabChosen(string section)
    {
        // The tabs still belong to the page before.
        if (Coming) return;
        // It comes after a page chosen at the left that has not been opened yet.
        ++_navigationVersion; Mark(_at.Page);
        ToSection(section, smooth: true); PointOut(section);
    }
    // The section's title turns blue for a moment each time, whether or not the page scrolled, to show where it is.
    private void PointOut(string section)
    {
        if (_sections.FirstOrDefault(s => s.Spec.Id == section).Title is not { } title) return;
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(_palette.Link)); title.Foreground = brush;
        var to = (Color)ColorConverter.ConvertFromString(TextPrimary);
        var fade = new ColorAnimationUsingKeyFrames { Duration = TimeSpan.FromMilliseconds(1100) };
        fade.KeyFrames.Add(new DiscreteColorKeyFrame(brush.Color, KeyTime.FromPercent(0))); fade.KeyFrames.Add(new DiscreteColorKeyFrame(brush.Color, KeyTime.FromPercent(.6)));
        fade.KeyFrames.Add(Soft.Enabled ? new LinearColorKeyFrame(to, KeyTime.FromPercent(1)) : new DiscreteColorKeyFrame(to, KeyTime.FromPercent(1)));
        fade.Completed += (_, _) => { if (ReferenceEquals(title.Foreground, brush)) title.SetResourceReference(TextBlock.ForegroundProperty, "SettingsTextPrimary"); };
        brush.BeginAnimation(SolidColorBrush.ColorProperty, fade);
    }
    private void MarkTab() => _tabs.Mark(_sub is null ? _at.Section : null);

    private void ToSection(string? id, bool smooth)
    {
        // Not on screen, or not made yet: gone to when it is.
        if (Coming) { _goal = new(Section: id); return; }
        if (_sections.Count == 0) return;
        _goal = null;
        if (Building && id is not null && !_sections.Any(section => section.Spec.Id == id)) { _goal = new(Section: id); _at = _at with { Section = id }; _pinned = id; _pinnedAt = _scroll.VerticalOffset; MarkTab(); return; }
        var target = _sections.FirstOrDefault(section => section.Spec.Id == id);
        if (target.Element is null) target = _sections[0];
        _scroll.UpdateLayout();
        double to = ReferenceEquals(target.Element, _sections[0].Element) ? 0 : target.Element.TranslatePoint(new Point(), _content).Y + _content.Margin.Top - 14;
        _at = _at with { Section = target.Spec.Id }; _pinned = target.Spec.Id; MarkTab();
        ScrollPage(Math.Min(to, _scroll.ScrollableHeight), smooth);
    }

    private static readonly DependencyProperty OffsetProperty = DependencyProperty.Register("ScrollOffset", typeof(double), typeof(SettingsWindow),
        new PropertyMetadata(0d, (d, e) => { var window = (SettingsWindow)d; if (window._gliding) window._scroll.ScrollToVerticalOffset((double)e.NewValue); }));
    private bool _gliding;
    private void StopScroll() { _gliding = false; BeginAnimation(OffsetProperty, null); }
    private void ScrollPage(double to, bool smooth)
    {
        StopScroll(); _pinnedAt = to;
        double from = _scroll.VerticalOffset;
        if (!smooth || !Soft.Enabled || Math.Abs(to - from) < 2) { _scroll.ScrollToVerticalOffset(to); return; }
        var glide = new DoubleAnimation(from, to, TimeSpan.FromMilliseconds(Math.Min(420, 220 + Math.Abs(to - from) * .08))) { EasingFunction = new QuarticEase { EasingMode = EasingMode.EaseOut } };
        glide.Completed += (_, _) => { if (_gliding) { _gliding = false; _scroll.ScrollToVerticalOffset(to); BeginAnimation(OffsetProperty, null); } };
        _gliding = true; BeginAnimation(OffsetProperty, glide);
    }
    // The wheel or a press on the page takes over from a glide under way.
    private void ReaderScrolls() { if (Coming) return; _goal = null; if (_gliding) { StopScroll(); _pinned = null; } }
    private void PageScrolled(object sender, ScrollChangedEventArgs e)
    {
        if (e.OriginalSource != _scroll) return;
        // Content that grew or shrank moves the page without the reader; anything else away from where a tab brought it is the reader
        // (the wheel, the bar, the keyboard, touch), and the tab follows what is in view again.
        if (e.ExtentHeightChange != 0 || e.ViewportHeightChange != 0 || _gliding) { _pinnedAt = _scroll.VerticalOffset; return; }
        if (e.VerticalChange == 0 || _sub is not null || _building) return;
        if (_pinned is not null) { if (Math.Abs(_scroll.VerticalOffset - _pinnedAt) < 1) return; _pinned = null; }
        var shown = _sections.Where(section => section.Element.Visibility == Visibility.Visible && section.Spec.Title.Length > 0).ToList();
        if (shown.Count == 0) return;
        // The line that decides moves down the view near the page's end, so the last short sections get their turn.
        double end = _scroll.ScrollableHeight, reach = Math.Min(300, end), y = _scroll.VerticalOffset;
        double line = y + 40 + (end > 0 ? Math.Max(0, (y - (end - reach)) / reach) * (_scroll.ViewportHeight - 80) : 0);
        var current = shown[0];
        foreach (var section in shown) if (section.Element.TranslatePoint(new Point(), _content).Y + _content.Margin.Top <= line) current = section;
        if (current.Spec.Id == _at.Section) return;
        _at = _at with { Section = current.Spec.Id }; MarkTab();
    }
    private void PageResized(object sender, SizeChangedEventArgs e) { if (e.WidthChanged) Dispatcher.BeginInvoke(DispatcherPriority.Loaded, FitRows); }

    // ---- A word at the bottom of the window about what was just done, with a way to take it back ----
    private Border? _toast;
    private DispatcherTimer? _toastTimer;
    // What the toast says and can take back, the profile that was done to, and until when; null once it has gone.
    private sealed record Said(string Text, Action? Undo, Guid Profile, DateTime Until);
    private Said? _said;
    internal void Toast(string text, Action? undo = null) => ShowToast(new(text, undo, S.CurrentProfile, DateTime.UtcNow.AddSeconds(undo is null ? 2.6 : 6)));
    // The window was built again under it.
    private void KeepToast() { if (_said is { } said) { if (said.Until > DateTime.UtcNow) ShowToast(said, again: true); else _said = null; } }
    private void ShowToast(Said said, bool again = false)
    {
        var (text, undo) = (said.Text, said.Undo); _said = said;
        _toastLayer.Children.Clear(); _toastTimer?.Stop();
        var words = TextLine(text, 12.5, "#FFFFFF"); words.VerticalAlignment = VerticalAlignment.Center; words.TextWrapping = TextWrapping.Wrap; words.MaxWidth = 460;
        AutomationProperties.SetLiveSetting(words, AutomationLiveSetting.Polite);
        var line = new StackPanel { Orientation = Orientation.Horizontal }; line.Children.Add(Inked(words));
        var toast = new Border { Child = line, Background = UI.Brush("#2B2D33"), BorderBrush = UI.Brush("#42424B"), BorderThickness = new Thickness(_palette.Dark ? 1 : 0), CornerRadius = new CornerRadius(8), Padding = new Thickness(16, 9, 16, 9),
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 20) };
        void Away() { if (_toast != toast) return; _toast = null; _said = null; _toastTimer?.Stop(); if (Soft.Enabled) Soft.Leave(toast, () => _toastLayer.Children.Remove(toast)); else _toastLayer.Children.Remove(toast); }
        if (undo is not null)
        {
            var back = ActionButton(Loc.T("撤销", "Undo"), () => { Away(); undo(); }); back.Style = (Style)FindResource("SettingsToastButton"); back.Margin = new Thickness(14, -4, -8, -4); line.Children.Add(back);
        }
        _toast = toast; _toastLayer.Children.Add(toast); if (!again) { Soft.Enter(toast, -6); Announce(words); }
        _toastTimer = new DispatcherTimer { Interval = said.Until - DateTime.UtcNow is { Ticks: > 0 } left ? left : TimeSpan.Zero }; _toastTimer.Tick += (_, _) => Away(); _toastTimer.Start();
    }

    // Taking back what was done to a profile no longer in use would write its values into the one in use.
    private void DropUndo() { if (_said is { Undo: not null } said && said.Profile != S.CurrentProfile) ForgetToast(); }
    private void ForgetToast() { _toast = null; _said = null; _toastTimer?.Stop(); _toastLayer.Children.Clear(); }
    // Screen readers hear words that have just appeared, once the page has laid them out. A live setting alone does not raise the event in WPF.
    private void Announce(TextBlock words) => Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
    {
        if (words.IsVisible && AutomationPeer.ListenerExists(AutomationEvents.LiveRegionChanged)) UIElementAutomationPeer.CreatePeerForElement(words)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    });

    // Everything built while one is open goes into panel, as Collect does it for a method.
    private readonly struct Collecting : IDisposable
    {
        private readonly SettingsWindow _window; private readonly Panel? _before;
        public Collecting(SettingsWindow window, Panel panel) { _window = window; _before = window._target; window._target = panel; }
        public void Dispose() => _window._target = _before;
    }
}

// Holds the page on screen and, while the next one is built, that one too: laid out, but not drawn and without a say in the height.
// The page that was on screen stays a moment longer, neither drawn nor used, until the new one has been drawn (DropLeft): taking
// a whole page out of the window costs as much as laying a screen of rows out.
internal sealed class PageHost : Panel
{
    public UIElement? Shown { get; private set; }
    private readonly List<UIElement> _left = [];
    public void Show(UIElement page)
    {
        foreach (var other in Children.Cast<UIElement>().Where(child => child != page && !_left.Contains(child)))
        {
            // Keys are not to reach a page that is no longer seen: focus leaves it here, as it did when the page was taken out at once.
            if (other.IsKeyboardFocusWithin) Keyboard.ClearFocus();
            other.Opacity = 0; other.IsHitTestVisible = false; _left.Add(other);
            KeyboardNavigation.SetTabNavigation(other, KeyboardNavigationMode.None); KeyboardNavigation.SetDirectionalNavigation(other, KeyboardNavigationMode.None);
        }
        Shown = page; page.Opacity = 1; page.IsHitTestVisible = true; InvalidateMeasure();
    }
    public void DropLeft() { foreach (var page in _left.ToArray()) Children.Remove(page); _left.Clear(); }
    protected override void OnVisualChildrenChanged(DependencyObject added, DependencyObject removed)
    {
        base.OnVisualChildrenChanged(added, removed);
        if (added is UIElement next && next != Shown) { next.Opacity = 0; next.IsHitTestVisible = false; }
        if (removed == Shown) Shown = null;
        if (removed is UIElement gone) _left.Remove(gone);
    }
    protected override Size MeasureOverride(Size available)
    {
        foreach (UIElement child in InternalChildren) if (!_left.Contains(child)) child.Measure(new Size(available.Width, double.PositiveInfinity));
        return Shown is { } shown ? shown.DesiredSize : default;
    }
    protected override Size ArrangeOverride(Size final)
    {
        foreach (UIElement child in InternalChildren) if (!_left.Contains(child)) child.Arrange(new Rect(0, 0, final.Width, child == Shown ? Math.Max(final.Height, child.DesiredSize.Height) : child.DesiredSize.Height));
        return final;
    }
}

// Lays its child out at the left, at most Limit wide.
internal sealed class LeftColumn : Decorator
{
    public double Limit { get; init; }
    protected override Size MeasureOverride(Size available)
    {
        Child?.Measure(new Size(Math.Min(available.Width, Limit), available.Height));
        return Child?.DesiredSize ?? default;
    }
    protected override Size ArrangeOverride(Size final) { Child?.Arrange(new Rect(0, 0, Math.Min(final.Width, Limit), final.Height)); return final; }
}

// Where the accent mark of a button in the list of pages stands: centred, or higher by half of the bottom margin (an entry of two
// lines, whose mark belongs to the first).
internal static class NavMark
{
    public static readonly DependencyProperty MarginProperty = DependencyProperty.RegisterAttached("Margin", typeof(Thickness), typeof(NavMark), new PropertyMetadata(new Thickness(3, 0, 0, 0)));
    public static Thickness GetMargin(DependencyObject element) => (Thickness)element.GetValue(MarginProperty);
    public static void SetMargin(DependencyObject element, Thickness value) => element.SetValue(MarginProperty, value);
}
