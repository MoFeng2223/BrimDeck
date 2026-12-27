using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using BrimDeck.Core;

namespace BrimDeck;

// "排列顺序" of the feature switches: the parts of the collapsed island and the pages of the expanded panel, each a column with a fixed
// sample on a dark strip and its name below, dragged to another place or moved by the arrow keys. Only the switches and the order
// change what stands here. Both lists use the same columns, so that they stand under one another.
public sealed partial class SettingsWindow
{
    private RowSpec CollapsedOrderRow()
        => OrderRow("in.order", CollapsedWord, s => s.NotchOrder, (s, order) => { s.NotchOrder = [.. order]; s.CapsuleOrder = [.. order]; }, Features.ShowsCollapsed,
            // The cover is a column of its own: what moves is the title or the lyric beside it.
            part => part == CompactPart.Music ? Loc.T("歌名歌词", "Title or lyric") : PartName(part), s => Features.ShowsCollapsed(s, CompactPart.Music)).Words("显示内容 · 刘海", "显示内容 · 胶囊", "显示顺序");
    private RowSpec PageOrderRow()
        => OrderRow("pageOrder", ExpandedWord, s => s.PageOrder, (s, order) => s.PageOrder = [.. order], DeckPages.Shown, page => FeatureName(Features.All.First(feature => feature.Page == page).Part)).Words("显示的页面", "标签页", "pages");

    // The items switched on, in their order. Those switched off keep their places among the others for when they are on again.
    // cover: whether the music's cover stands first, where it cannot be moved from.
    private RowSpec OrderRow<T>(string id, string title, Func<DeckSettings, List<T>> get, Action<DeckSettings, List<T>> set, Func<DeckSettings, T, bool> shown, Func<T, string> name, Func<DeckSettings, bool>? cover = null) where T : struct
    {
        var row = new RowSpec(id, title) { Value = Bind(get, set) }.Words("排序", "顺序", "order").FoundAs(Loc.T(title + "的排列顺序", "Order while " + title.ToLowerInvariant())).DefaultText(Loc.T("初始顺序", "Initial order")).Now(() => Loc.T("自定义顺序", "Own order"));
        return row.Body(follows: true, build: () =>
        {
            var strip = new Border { Height = OrderColumn.Strip, CornerRadius = new CornerRadius(10), Background = OrderSamples.Ground, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
            var list = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Left }; var columns = new Dictionary<T, OrderColumn>(); OrderColumn? first = null; double each = OrderColumn.Widest;
            var none = TextLine(Loc.T("没有开启任何功能", "Nothing is switched on"), 12, TextSecondary); none.Margin = new Thickness(0, 0, 0, 4);
            var all = new Grid { Margin = new Thickness(0, 4, 0, 0) }; all.Children.Add(strip); all.Children.Add(list); all.Children.Add(none);
            var sorting = new SettingsSorting(list, wraps: true, changed =>
            {
                if (changed) SetRow(row, SettingsSorting.Reorder(get(S), item => item, list));
            }) { Overhang = 0, Lifted = (item, up) => ((OrderColumn)item).Up = up };
            var hover = UI.Brush(Inset);
            OrderColumn Column(T item)
            {
                var column = new OrderColumn(item, name(item), "SettingsTextPrimary", hover, moves: true) { Tag = item, Cursor = Cursors.SizeAll, Focusable = true, FocusVisualStyle = (Style)FindResource("SettingsFocus") };
                AutomationProperties.SetAutomationId(column, id + "." + item); sorting.Attach(column, column, column, alt: false); return column;
            }
            OrderColumn CoverColumn()
            {
                var column = new OrderColumn(OrderSamples.Cover, Loc.T("音乐封面", "Music cover"), "SettingsTextSecondary", hover, moves: false) { ToolTip = Loc.T("音乐封面始终在最左侧", "The music cover always stays at the left") };
                AutomationProperties.SetName(column, Loc.T("音乐封面，始终在最左侧", "Music cover, always at the left")); return column;
            }
            // As wide as they go with every part switched on, so that switching one does not change the others.
            void Fit()
            {
                double scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
                if (all.ActualWidth > 0) each = Math.Floor(Math.Min(OrderColumn.Widest, all.ActualWidth / (Features.All.Length + 1)) * scale) / scale;
                foreach (OrderColumn column in list.Children) if (column.Width != each) column.Fit(each);
                strip.Width = list.Width = each * list.Children.Count;
            }
            all.SizeChanged += (_, e) => { if (e.WidthChanged) Fit(); };
            _live.Add(() =>
            {
                var on = get(S).Where(item => shown(S, item)).ToList(); bool led = cover?.Invoke(S) == true;
                foreach (var item in on) if (!columns.ContainsKey(item)) columns[item] = Column(item);
                for (int i = 0; i < on.Count; i++) AutomationProperties.SetName(columns[on[i]], Loc.T($"{name(on[i])}，第 {i + 1} 项，共 {on.Count} 项，按左右方向键移动", $"{name(on[i])}, {i + 1} of {on.Count}, press the left and right arrow keys to move"));
                if (led) first ??= CoverColumn();
                if (list.Children.Contains(first) != led || !list.Children.OfType<OrderColumn>().Where(column => column != first).Select(column => (T)column.Tag).SequenceEqual(on))
                {
                    foreach (var column in on.Select(item => columns[item]).Append(first)) column?.Fit(each);
                    list.Width = strip.Width = each * (on.Count + (led ? 1 : 0)); sorting.Arrange([.. on.Select(item => columns[item])], led ? first : null);
                }
                bool any = led || on.Count > 0; none.Visibility = any ? Visibility.Collapsed : Visibility.Visible; list.Visibility = strip.Visibility = any ? Visibility.Visible : Visibility.Collapsed;
            });
            return all;
        });
    }
}
