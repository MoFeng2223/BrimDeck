using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using BrimDeck.Core;
using BrimDeck.Native;

namespace BrimDeck;

public partial class MainWindow
{
    private readonly Dictionary<string, Button> _pluginPageButtons = new(StringComparer.Ordinal);
    private Panel? _pageButtonContainer;
    private (double Width, double Height) LargestPageSize()
    {
        var directory = PageDirectory;
        var shown = directory.Visible;
        return shown.Count == 0 ? DeckPages.Size(Settings, DeckPage.Usage)
            : (shown.Max(p => directory.Size(p).Width), shown.Max(p => directory.Size(p).Height));
    }
    private void RenderPageNavigation()
    {
        _pageButtonContainer ??= AIUsageButton.Parent as Panel;
        if (_pageButtonContainer is not { } container) return;
        var directory = PageDirectory;
        var visible = directory.Visible;
        var all = new List<(DeckPageDefinition Page, Button Button)>();
        foreach (var page in visible)
        {
            Button button;
            if (page.BuiltIn is { } builtin) button = PageButton(builtin);
            else if (!_pluginPageButtons.TryGetValue(page.Id, out button!))
            {
                button = new Button { Style = (Style)FindResource("PanelIconButton"), Width = 28, Height = _header.ButtonHeight };
                string id = page.Id;
                button.Click += (_, _) => OpenModulePage(id);
                _pluginPageButtons[id] = button;
            }
            string title = Loc.T(page.Title, page.TitleEn);
            button.ToolTip = title; AutomationProperties.SetName(button, title);
            string visualKey = page.IconPath + "|" + title;
            if (page.BuiltIn is null && !Equals(button.Tag, visualKey))
            {
                button.Tag = visualKey;
                if (page.IconPath is { Length: > 0 } path)
                {
                    var icon = new System.Windows.Shapes.Path { Data = Geometry.Parse(path), Width = 15, Height = 15, Stretch = Stretch.Uniform, StrokeThickness = 1.5 };
                    icon.SetBinding(System.Windows.Shapes.Shape.StrokeProperty, new System.Windows.Data.Binding("Foreground") { Source = button });
                    button.Content = icon;
                }
                else button.Content = new TextBlock { Text = title.Length > 0 ? title[..1] : "·", FontSize = 13, FontFamily = UI.PanelFont };
            }
            button.Visibility = Visibility.Visible;
            button.Foreground = UI.Brush(page.Id == CurrentPageId ? Look.Primary : Look.Secondary);
            ToolTipService.SetIsEnabled(button, !IsMusicPage);
            all.Add((page, button));
        }
        foreach (var id in _pluginPageButtons.Keys.Except(visible.Select(p => p.Id), StringComparer.Ordinal).ToArray()) _pluginPageButtons.Remove(id);
        int direct = all.Count;
        double width = ContentCanvas.Width, each = SwitchButtonWidth;
        if (double.IsFinite(width) && direct > 0)
        {
            double clock = ClockLabel.Text.Length > 0 ? TextWidth(ClockLabel.Text, 12, FontWeights.Normal) : 34;
            double pager = PagerWidth();
            double room = (width - clock) / 2 - ClockGap - _header.Side - (pager > 0 ? pager + PagerGap : 0);
            each = PageSwitchFit.ButtonWidth(all.Count, room, SwitchButtonWidth, SwitchNarrowWidth, 2 * PanelHeader.SwitchPadding);
            direct = PageSwitchFit.Direct(all.Count, room, each, SwitchMoreWidth, 2 * PanelHeader.SwitchPadding);
        }
        _pagesInMenu = all.Skip(direct).Select(p => p.Page).ToList();
        bool overflow = _pagesInMenu.Count > 0;
        var projected = all.Take(direct).Select(p => p.Button).ToList();
        foreach (var button in projected) button.Width = each;
        PageMoreButton.Visibility = overflow ? Visibility.Visible : Visibility.Collapsed;
        if (overflow) projected.Add(PageMoreButton);
        UpdateMoreButton();
        _navigationButtons = projected;
        string currentId = CurrentPageId;
        _navigationSelection = all.FirstOrDefault(p => p.Page.Id == currentId).Button;
        if (_navigationSelection is null || !projected.Contains(_navigationSelection)) _navigationSelection = overflow ? PageMoreButton : projected.FirstOrDefault();
        if (!container.Children.Cast<UIElement>().SequenceEqual(projected))
        {
            container.Children.Clear(); foreach (var button in projected) container.Children.Add(button);
        }
        for (int i = 0; i < projected.Count; i++) projected[i].Margin = new Thickness(i == 0 ? 0 : 1, 0, 0, 0);
        FitPageButtons(_header);
        double switchWidth = PageSwitchFit.Width(direct, overflow, each, SwitchMoreWidth, 2 * PanelHeader.SwitchPadding);
        ApplicationPages.Margin = new Thickness(_header.Side + switchWidth + (all.Count <= 1 ? 4 : PagerGap), 0, 0, 0);
        var fit = (direct, overflow, each);
        bool moved = fit != _switchFit;
        _switchFit = fit;
        if (_capsuleOn is { } on && (moved || !ReferenceEquals(on, ActivePageButton))) PlacePageCapsule();
        PageCapsule.Visibility = projected.Count > 0 ? Visibility.Visible : Visibility.Hidden;
    }
    private void OpenPagesMenu()
    {
        if (_pagesInMenu.Count == 0) return;
        if (_modulePageMenu?.IsOpen == true) { _modulePageMenu.IsOpen = false; return; }
        var menu = new ContextMenu { Style = (Style)FindResource("MediaSourceMenu"), Width = 260, MaxHeight = 400,
            PlacementTarget = PageMoreButton, Placement = PlacementMode.Bottom };
        var search = new TextBox { MinWidth = 208, Padding = new Thickness(8, 5, 8, 5), FontFamily = UI.PanelFont };
        AutomationProperties.SetName(search, Loc.T("搜索页面", "Search pages"));
        var searchItem = new MenuItem { Header = search, StaysOpenOnClick = true, Focusable = false };
        menu.Items.Add(searchItem);
        foreach (var page in PageDirectory.All)
        {
            string title = Loc.T(page.Title, page.TitleEn);
            var item = new MenuItem { Style = (Style)FindResource("ModulePageMenuItem"), Header = title, IsCheckable = true,
                IsChecked = page.Id == CurrentPageId, IsEnabled = PageDirectory.Shown(page), Tag = title + " " + page.Id };
            if (page.BuiltIn is { } builtIn)
                item.Icon = new Viewbox { Width = 14, Height = 14, Child = PageGlyph(builtIn, null) };
            item.Click += (_, _) => { menu.IsOpen = false; if (page.BuiltIn is not null) SelectPage(page.Id); else OpenModulePage(page.Id); };
            menu.Items.Add(item);
        }
        search.TextChanged += (_, _) =>
        {
            foreach (var item in menu.Items.OfType<MenuItem>().Skip(1)) item.Visibility = ((string)item.Tag).Contains(search.Text, StringComparison.OrdinalIgnoreCase) ? Visibility.Visible : Visibility.Collapsed;
        };
        menu.Opened += (_, _) => _leave.Stop();
        menu.Closed += (_, _) => { if (ReferenceEquals(_modulePageMenu, menu) && _expanded) PointerChanged(InsideOpenPanel(WindowsHost.Cursor())); };
        _modulePageMenu = menu; UI.Scale(menu, _scale); menu.VerticalOffset = 6 * _scale; menu.IsOpen = true;
    }
}
