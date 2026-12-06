using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using BrimDeck.Core;
using BrimDeck.Modules;

namespace BrimDeck;

public sealed partial class SettingsWindow
{
    private IReadOnlyList<Contribution<ModuleWidget>> ModuleWidgetEntries(string? owner = null) => _app.Modules.Registry.List<ModuleWidget>()
        .Where(w => owner is null || w.ModuleId == owner)
        .OrderBy(w => w.ModuleId, StringComparer.Ordinal).ThenBy(WidgetOrder).ThenBy(w => w.Id, StringComparer.Ordinal).ToArray();
    private bool WidgetEnabled(Contribution<ModuleWidget> widget) => _app.Modules.Invoke(widget.ModuleId, "widget state", widget.Value.Enabled);
    private int WidgetOrder(Contribution<ModuleWidget> widget) => widget.Value.ReadOrder is { } read
        ? _app.Modules.Invoke(widget.ModuleId, "widget order", read) : widget.Value.Order;
    private IEnumerable<int> VisibleSettingsPages()
    {
        foreach (int page in PageOrder)
        {
            yield return page;
            if (page == ModulesPage) foreach (int extra in ExternalSettingsPages()) yield return extra;
        }
    }
    private Border ExperimentalBadge()
    {
        var badge = new Border { Background = UI.Brush(Inset), CornerRadius = new CornerRadius(6), Padding = new Thickness(5, 1, 5, 1), Margin = new Thickness(7, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center, Child = TextLine(Loc.T("测试中", "Beta"), 9.5, TextSecondary, FontWeights.Medium) };
        AutomationProperties.SetName(badge, Loc.T("测试中", "Beta")); return badge;
    }
    private void RenderModuleWidgets(string owner, IReadOnlyList<Contribution<ModuleWidget>> widgets)
    {
        SectionTitle(Loc.T("组件", "Components"));
        var rows = new StackPanel();
        AutomationProperties.SetAutomationId(rows, "module-widgets-" + owner);
        foreach (var widget in widgets) rows.Children.Add(ModuleWidgetManagementRow(widget, rows));
        UpdateDividers(rows);
        Group(rows);
    }
    private Border ModuleWidgetManagementRow(Contribution<ModuleWidget> entry, StackPanel rows)
    {
        string title = Loc.T(entry.Value.Name, entry.Value.NameEn);
        var row = new Grid { Background = Brushes.Transparent };
        row.ColumnDefinitions.Add(new() { Width = new GridLength(PartHandleWidth) });
        row.ColumnDefinitions.Add(new() { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        var handle = new Border { Width = 22, Background = Brushes.Transparent, Cursor = entry.Value.MoveTo is null ? Cursors.Arrow : Cursors.SizeAll,
            HorizontalAlignment = HorizontalAlignment.Left, Child = Grip(TextTertiary), Opacity = entry.Value.MoveTo is null ? .3 : 1 };
        row.Children.Add(handle);
        var label = SettingLabel(title); Grid.SetColumn(label, 1); row.Children.Add(label);
        var toggle = ModuleToggle(title, WidgetEnabled(entry), enabled =>
        {
            if (!ModuleWidgetIsCurrent(entry)) return;
            _app.Modules.Invoke(entry.ModuleId, "toggle widget", () => { entry.Value.SetEnabled(enabled); return true; });
            Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, new Action(RefreshModules));
        });
        AutomationProperties.SetAutomationId(toggle, "widget-enable-" + entry.Id);
        Grid.SetColumn(toggle, 2); row.Children.Add(toggle);
        if (entry.Value.MoveTo is not null) AttachDrag(handle, title, () => rows, PartRowHeight, list =>
        {
            var current = ModuleWidgetEntries(entry.ModuleId);
            var order = list.Children.OfType<Border>().Select(item => item.Tag).OfType<Contribution<ModuleWidget>>().ToArray();
            for (int index = 0; index < order.Length; index++)
            {
                var widget = order[index];
                if (!current.Any(w => ReferenceEquals(w, widget)) || widget.Value.MoveTo is not { } move) continue;
                int target = index;
                _app.Modules.Invoke(widget.ModuleId, "reorder widget", () => { move(target); return true; });
            }
            Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, new Action(RefreshModules));
        });
        return new Border { Tag = entry, Child = row, BorderBrush = UI.Brush(_palette.RowDivider), Height = PartRowHeight, RenderTransform = new TranslateTransform() };
    }
    private bool ModuleWidgetIsCurrent(Contribution<ModuleWidget> entry) =>
        _app.Modules.Registry.List<ModuleWidget>().Any(widget => ReferenceEquals(widget, entry));
}
