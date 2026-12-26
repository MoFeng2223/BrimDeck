using System.Globalization;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using BrimDeck.Core;

namespace BrimDeck;

// The categories of the clipboard and of the file transfer: name, color, order, whether what is in one is always kept (the
// clipboard's), and what goes in by itself (ShelfRules), edited under its row. Changes are saved as they are made; a text box is saved
// when it is left, and the row's line and the count of what is already here follow it while typing.
public sealed partial class SettingsWindow
{
    // The category whose rule is open, and one just made, whose name is ready to type.
    private Guid? _openCategory, _namingCategory;
    // Up to this many the count is the number; above, "999+", with the number in the tooltip.
    private const int CountShown = 999;
    private const string BinIcon = "M 3,4.5 H 13 M 6.2,4.5 V 3 H 9.8 V 4.5 M 4.3,4.5 L 5,13 H 11 L 11.7,4.5", CrossIcon = "M 4,4 L 12,12 M 12,4 L 4,12", PencilIcon = "M 3,13 L 3.6,10.4 L 10.8,3.2 L 12.8,5.2 L 5.6,12.4 Z";

    private RowSpec CategoriesRow(ShelfSide side)
    {
        bool clips = side == ShelfSide.Clipboard;
        return ButtonRow(clips ? "clipCat" : "fileCat", Loc.T("分类", "Categories"), new RowButton(Loc.T("新建分类", "New category"), () => AddCategory(side)))
            .Free().Kind("").FoundAs(clips ? Loc.T("剪贴板分类", "Clipboard categories") : Loc.T("文件分类", "File categories"))
            .Words("自动规则", "新建分类", "新建剪贴板分类", "新建文件中转分类", "颜色", "删除分类", "一直保留", "rules", "color")
            .Help(clips ? Loc.T("一条内容可以放进多个分类。没有选择“一直保留”的分类，其中的内容与普通历史一样清除。拖动左侧的手柄调整顺序。",
                    "An entry can be in several categories. What is in a category that is not always kept is cleared with the rest of the history. Drag the handle at the left to reorder.")
                : Loc.T("一个文件可以放进多个分类，原文件不受影响。拖动左侧的手柄调整顺序。", "A file can be in several categories; the original files are not touched. Drag the handle at the left to reorder."))
            .Body(() => ShowList(new ShelfList(this, () => CategoryShape(side), list => CategoryList(side, list))));
    }
    private string CategoryShape(ShelfSide side) =>
        ShelfData.GetHashCode() + "|" + _openCategory + "|" + JsonSerializer.Serialize(ShelfData.OwnCategories(side).Select(category => new { category.Id, category.Name, category.Color, category.Keep, category.Rule }));

    private void AddCategory(ShelfSide side)
    {
        string first = Loc.T("新分类", "New category"), name = first;
        for (int n = 2; ShelfData.Categories(side).Any(category => category.Name == name); n++) name = first + " " + n.ToString(CultureInfo.InvariantCulture);
        _namingCategory = Shelf.AddCategory(ShelfData, side, name, [.. PanelTheme.Current.Swatches.Take(8).Select(swatch => swatch.WithAlpha(255).ToString())]).Id;
        _app.Shelf.Edited();
    }

    // ---- The rows ----
    // Handle, color, name; the line under the name; what can be done at the right.
    private const double CategoryLine = 36, CategoryRowHeight = 70, CategoryHandle = 22, CategoryColor = 42;
    private static Grid CategoryGrid()
    {
        var row = new Grid { Height = CategoryRowHeight - 1, Background = Brushes.Transparent };
        row.RowDefinitions.Add(new RowDefinition { Height = new GridLength(5) }); row.RowDefinitions.Add(new RowDefinition { Height = new GridLength(CategoryLine) }); row.RowDefinitions.Add(new RowDefinition());
        foreach (var width in new[] { new GridLength(CategoryHandle), new GridLength(CategoryColor), new GridLength(1, GridUnitType.Star), GridLength.Auto }) row.ColumnDefinitions.Add(new ColumnDefinition { Width = width });
        return row;
    }
    private static void PlaceIn(Grid row, FrameworkElement element, int line, int column) { Grid.SetRow(element, line); Grid.SetColumn(element, column); row.Children.Add(element); }

    private void CategoryList(ShelfSide side, ShelfList list)
    {
        if (side == ShelfSide.Clipboard) { list.Host.Children.Add(FavoritesCategory(list)); list.Host.Children.Add(new Border { Height = 1, Background = UI.Brush(_palette.RowDivider) }); }
        var rows = new StackPanel(); list.Host.Children.Add(rows);
        var categories = ShelfData.OwnCategories(side).ToList();
        if (categories.Count == 0) list.Host.Children.Add(EmptyLine(Loc.T("还没有分类。", "No categories yet.")));
        list.Fill(rows, [.. categories.Select(category => (Func<UIElement>)(() => CategoryRow(side, category, rows, list)))], CategoryRowHeight, () => UpdateDividers(rows));
    }
    private TextBlock EmptyLine(string text)
    { var words = TextLine(text, 13, TextSecondary); words.HorizontalAlignment = HorizontalAlignment.Center; words.TextWrapping = TextWrapping.Wrap; words.TextAlignment = TextAlignment.Center; words.Margin = new Thickness(0, 22, 0, 22); return words; }

    // "常用" is always first; it has no handle, no color and no delete.
    private Grid FavoritesCategory(ShelfList list)
    {
        var row = new Grid { Height = 52 };
        foreach (var width in new[] { new GridLength(CategoryHandle), new GridLength(CategoryColor), new GridLength(1, GridUnitType.Star), GridLength.Auto }) row.ColumnDefinitions.Add(new ColumnDefinition { Width = width });
        var star = Stroke("M 8,1.6 L 9.9,5.6 L 14.3,6.2 L 11.1,9.2 L 11.9,13.6 L 8,11.5 L 4.1,13.6 L 4.9,9.2 L 1.7,6.2 L 6.1,5.6 Z", 16, 15, "#E8B04B"); star.Fill = UI.Brush("#E8B04B");
        PlaceIn(row, star, 0, 1); star.Margin = new Thickness(0, 0, CategoryColor - 32, 0);
        var under = TextLine("", 12, TextSecondary); under.TextTrimming = TextTrimming.CharacterEllipsis; under.Margin = new Thickness(0, 2, 0, 0);
        list.Live.Add(() => under.Text = CountWords(ShelfSide.Clipboard, CountIn(ShelfSide.Clipboard, ShelfData.Favorites)) + Loc.T(" · 一直保留，不能删除", " · always kept, cannot be deleted"));
        PlaceIn(row, new StackPanel { Children = { TextLine(Loc.T("常用", "Favorites"), 14), under }, VerticalAlignment = VerticalAlignment.Center }, 0, 2);
        PlaceIn(row, PlainButton(Loc.T("查看内容", "Show contents"), () => Go(new(SettingsPage.Shelf, Sub: PhrasesPage))), 0, 3);
        return row;
    }
    // A borderless button at a row's right end: its words, not its fill, end at the row's edge.
    private Button PlainButton(string text, Action act, bool last = true)
    { var button = ActionButton(text, act); button.FontSize = 12.5; button.Height = 30; button.Padding = new Thickness(10, 0, 10, 0); button.VerticalAlignment = VerticalAlignment.Center; if (last) button.Margin = new Thickness(0, 0, -11, 0); return button; }
    // The same for an icon in a box of 16.
    private Button IconAction(string icon, string name, Action act, bool last = true)
    { var button = GlyphButton(icon, 16, 16, name, act); button.Width = 28; button.Height = 28; button.VerticalAlignment = VerticalAlignment.Center; if (last) button.Margin = new Thickness(4, 0, -9, 0); return button; }

    // How many entries each category holds: counted for all of them in one pass, and again after a change. A page counts for itself, as
    // changes are heard of only while one of these pages is open.
    private readonly Dictionary<ShelfSide, (object Page, ShelfData Data, int Version, Dictionary<Guid, int> Counts)> _shelfCounts = [];
    private int CountIn(ShelfSide side, Guid id)
    {
        if (!_shelfCounts.TryGetValue(side, out var kept) || kept.Page != _content || kept.Data != ShelfData || kept.Version != _shelfVersion)
        {
            var counts = new Dictionary<Guid, int>();
            foreach (var held in side == ShelfSide.Clipboard ? ShelfData.Clips.Select(clip => clip.Categories) : ShelfData.Files.Select(file => file.Categories))
                for (int i = 0; i < held.Count; i++) if (held.IndexOf(held[i]) == i) counts[held[i]] = counts.GetValueOrDefault(held[i]) + 1;
            _shelfCounts[side] = kept = (_content, ShelfData, _shelfVersion, counts);
        }
        return kept.Counts.GetValueOrDefault(id);
    }
    private static string CountWords(ShelfSide side, int count, bool whole = false)
    {
        string number = count > CountShown && !whole ? CountShown.ToString(CultureInfo.InvariantCulture) + "+" : count.ToString(whole ? "N0" : "0", CultureInfo.CurrentCulture);
        return side == ShelfSide.Clipboard ? Loc.T($"{number} 条", count == 1 ? "1 entry" : $"{number} entries") : Loc.T($"{number} 个", count == 1 ? "1 file" : $"{number} files");
    }
    // What happens to the history, and so to what is only in a category that is not always kept.
    private string HistoryFate() => !S.ClipboardKeepHistory ? Loc.T("退出时清除", "cleared on exit") : Loc.T("保留 ", "kept ") + Named(S.ClipboardKeepFor);

    private Border CategoryRow(ShelfSide side, ShelfCategory category, StackPanel rows, ShelfList list)
    {
        bool clips = side == ShelfSide.Clipboard, open = _openCategory == category.Id;
        // What the control that was used shows already.
        void Edited() { list.Took(); _app.Shelf.Edited(); }
        var row = CategoryGrid();
        var handle = new GripHandle { Width = 18, Background = Brushes.Transparent, Cursor = Cursors.SizeAll, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(-5, 0, 0, 0), Child = Grip(TextTertiary) };
        PlaceIn(row, handle, 1, 0);

        var color = new Button { Style = (Style)FindResource("SettingsColorButton"), Foreground = UI.Brush(category.Color), HorizontalAlignment = HorizontalAlignment.Left };
        AutomationProperties.SetName(color, Loc.T($"{category.Name}的颜色", $"{category.Name} color"));
        var popup = new Popup { PlacementTarget = color, Placement = PlacementMode.Bottom, StaysOpen = false, AllowsTransparency = true, VerticalOffset = 4 };
        // A category has no default color.
        TogglePopup(color, popup, () => ColorPicker(category.Color, true, value =>
        {
            popup.IsOpen = false;
            PopupMotion.AfterClose(() => { if (value.Length == 0) return; category.Color = value; Edited(); list.Build(); });
        }));
        PlaceIn(row, color, 1, 1);

        var name = Field(category.Name, Loc.T("分类名称", "Category name")); name.Width = 180; name.MaxLength = 24; name.HorizontalAlignment = HorizontalAlignment.Left; name.VerticalAlignment = VerticalAlignment.Center;
        void Rename()
        {
            string value = name.Text.Trim();
            if (value.Length == 0) { name.Text = category.Name; return; }
            if (value == category.Name) return;
            category.Name = value;
            // The open rule names the category too: the list is built again once the typing has ended.
            if (_openCategory != category.Id) list.Took();
            _app.Shelf.Edited();
        }
        name.LostKeyboardFocus += (_, _) => Rename(); name.Unloaded += (_, _) => Rename();
        name.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) name.Text = category.Name; else if (e.Key != Key.Enter) return;
            Keyboard.ClearFocus(); e.Handled = true;
        };
        if (_namingCategory == category.Id)
        {
            _namingCategory = null;
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => { name.Focus(); name.SelectAll(); name.BringIntoView(); });
        }
        PlaceIn(row, name, 1, 2);

        var actions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        if (clips)
        {
            var keep = Check(Loc.T("一直保留", "Always keep"), category.Keep, on => { category.Keep = on; Edited(); }); keep.Margin = new Thickness(0, 0, 8, 0);
            AutomationProperties.SetName(keep, Loc.T($"{category.Name}：一直保留", $"{category.Name}: always keep"));
            actions.Children.Add(keep);
        }
        var rule = PlainButton(Loc.T("自动规则", "Auto-add"), () => { _openCategory = _openCategory == category.Id ? null : category.Id; list.Build(); }, last: false); rule.Width = Loc.IsEnglish ? 88 : 74; rule.Padding = new Thickness(0);
        AutomationProperties.SetName(rule, Loc.T($"{category.Name}的自动规则", $"{category.Name}: what goes in by itself")); actions.Children.Add(rule);
        actions.Children.Add(IconAction(BinIcon, Loc.T("删除 ", "Delete ") + category.Name, () => DeleteCategory(side, category)));
        PlaceIn(row, actions, 1, 3);

        var under = TextLine("", 12, TextSecondary); under.VerticalAlignment = VerticalAlignment.Top; under.TextTrimming = TextTrimming.CharacterEllipsis; PlaceIn(row, under, 2, 2); Grid.SetColumnSpan(under, 2);
        // The whole line on hover only when it is cut short, or a count that is not the number.
        under.ToolTipOpening += (_, e) =>
        {
            under.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            if (under.DesiredSize.Width <= under.ActualWidth + .5 && CountIn(side, category.Id) <= CountShown) e.Handled = true;
        };
        void Line()
        {
            bool wrong = ShelfRules.Problem(category.Rule, side) is not null; int count = CountIn(side, category.Id);
            string adds = wrong ? Loc.T("规则有误", "the rule has a mistake") : ShelfRules.Active(category.Rule, side) ? Loc.T("自动：", "adds: ") + ShelfRules.Summary(category.Rule!, side)
                : clips ? Loc.T("只收入手动加入的内容", "only what you put in") : Loc.T("只收入手动加入的文件", "only the files you put in");
            string rest = " · " + adds + (clips && !category.Keep ? " · " + HistoryFate() : "");
            under.Text = CountWords(side, count) + rest; under.ToolTip = CountWords(side, count, whole: true) + rest;
            under.SetResourceReference(TextBlock.ForegroundProperty, wrong ? "SettingsError" : "SettingsTextSecondary");
            bool shown = _openCategory == category.Id;
            rule.Content = shown ? Loc.T("收起规则", "Close") : Loc.T("自动规则", "Auto-add"); AutomationProperties.SetItemStatus(rule, shown ? Loc.T("已展开", "Expanded") : Loc.T("已收起", "Collapsed"));
        }
        list.Live.Add(Line);

        var body = new StackPanel(); body.Children.Add(row);
        if (open) body.Children.Add(RuleEditor(side, category, list, Line));
        var border = new Border { Child = body, Height = open ? double.NaN : CategoryRowHeight, BorderBrush = UI.Brush(_palette.RowDivider), Tag = category.Id, RenderTransform = new TranslateTransform() };
        AttachDrag(handle, category.Name, () => rows, CategoryRowHeight, sorted =>
        {
            Shelf.Reorder(ShelfData, side, [.. SettingsSorting.Reorder([.. ShelfData.OwnCategories(side)], one => one.Id, sorted).Select(one => one.Id)]);
            Edited();
        }, () => CloseRules(rows, list));
        return border;
    }
    // Before a row is dragged: every rule closed, so all rows are the same height.
    private void CloseRules(Panel rows, ShelfList list)
    {
        if (_openCategory is null) return;
        _openCategory = null;
        foreach (var row in rows.Children.OfType<Border>()) if (row.Child is StackPanel { Children.Count: > 1 } body) { body.Children.RemoveRange(1, body.Children.Count - 1); row.Height = CategoryRowHeight; }
        list.Took(); foreach (var update in list.Live) update();
    }

    // Deleting puts the entries that are only in this category back in "全部", where they go with the history, so it asks first. Entries
    // also in another category stay there.
    private void DeleteCategory(ShelfSide side, ShelfCategory category)
    {
        bool clips = side == ShelfSide.Clipboard; var data = ShelfData;
        var held = (clips ? data.Clips.Select(clip => clip.Categories) : data.Files.Select(file => file.Categories)).Where(ids => ids.Contains(category.Id)).ToList();
        int alone = held.Count(ids => ids.Count == 1), at = data.Categories(side).IndexOf(category);
        string what = alone == 0 ? Loc.T($"将删除分类“{category.Name}”。其中的内容仍保留在其他分类中。", $"This deletes {category.Name}. What is in it stays in its other categories.")
            : clips ? Loc.T($"将删除分类“{category.Name}”。只在这个分类中的 {alone} 条内容回到“全部”，与普通历史一样清除。", $"This deletes {category.Name}. The {alone} entries only in it go back to All and are cleared with the rest of the history.")
            : Loc.T($"将删除分类“{category.Name}”。只在这个分类中的 {alone} 个文件回到“全部”，原文件不受影响。", $"This deletes {category.Name}. The {alone} files only in it go back to All; the original files are not touched.");
        if (held.Count > 0 && !Confirm(Loc.T("删除分类", "Delete category"), what, Loc.T("删除", "Delete"))) return;
        if (_openCategory == category.Id) _openCategory = null;
        Shelf.DeleteCategory(data, side, category.Id); _app.Shelf.Edited();
        Toast(Loc.T($"已删除分类“{category.Name}”", $"{category.Name} deleted"), () =>
        {
            // The list may have been read anew since.
            if (!ReferenceEquals(data, ShelfData) || data.Categories(side).Contains(category)) return;
            var categories = data.Categories(side); categories.Insert(Math.Clamp(at, 0, categories.Count), category);
            foreach (var ids in held) if (!ids.Contains(category.Id)) ids.Add(category.Id);
            _app.Shelf.Edited();
        });
    }

    // ---- What goes in by itself ----
    private LetterBox Field(string text, string name)
    {
        var box = new LetterBox { Style = (Style)FindResource("SettingsField"), Height = 30, Padding = new Thickness(10, 0, 10, 0), FontSize = 12.5, FontFamily = SettingsFont(UiFontRole.Panel), Text = text, Sample = "中" };
        AutomationProperties.SetName(box, name); return box;
    }
    private CheckBox Check(string text, bool on, Action<bool> changed)
    {
        var check = new CheckBox { Style = (Style)FindResource("SettingsCheck"), Content = text, IsChecked = on, VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(check, text);
        check.Checked += (_, _) => changed(true); check.Unchecked += (_, _) => changed(false);
        return check;
    }
    private ComboBox RuleCombo(IReadOnlyList<string> items, int selected, double width, string name, Action<int> chosen)
    {
        var combo = new ComboBox { Style = (Style)FindResource("SettingsCombo"), ItemsSource = items, SelectedIndex = selected, FontSize = 12.5, Height = 30, Width = width, VerticalAlignment = VerticalAlignment.Top };
        AutomationProperties.SetName(combo, name); PopupMotion.Attach(combo);
        combo.SelectionChanged += (_, _) => { if (combo.SelectedIndex >= 0) chosen(combo.SelectedIndex); };
        return combo;
    }

    private Border RuleEditor(ShelfSide side, ShelfCategory category, ShelfList list, Action line)
    {
        bool clips = side == ShelfSide.Clipboard; var conditions = category.Rule?.Conditions ?? [];
        var box = new StackPanel();
        int counted = -1; CancellationTokenSource? looking = null; Action<bool>? count = null;
        // An edit the editor shows already; the row's line follows at once, before it is saved, and the count when the typing rests.
        void Typed() { list.Took(); line(); counted = -1; count?.Invoke(true); }
        void Saved() { counted = -1; list.Took(); _app.Shelf.Edited(); }

        // ---- The first line: how the conditions combine ----
        var lead = new WrapPanel { Margin = new Thickness(0, 0, 0, 8), MinHeight = 24 };
        TextBlock Words(string text) { var words = TextLine(text, 13); words.VerticalAlignment = VerticalAlignment.Center; words.TextWrapping = TextWrapping.Wrap; return words; }
        string into = Loc.T($"自动放入“{category.Name}”", $"go into {category.Name} by themselves"), things = clips ? "Entries" : "Files";
        if (conditions.Count == 0) lead.Children.Add(Words(clips ? Loc.T("没有规则时，只收入手动加入的内容。", "Without a rule, only what you put in by hand goes in.") : Loc.T("没有规则时，只收入手动加入的文件。", "Without a rule, only the files you put in by hand go in.")));
        else if (conditions.Count == 1) lead.Children.Add(Words(Loc.T($"符合以下条件时，{into}", $"{things} that meet this condition {into}")));
        else
        {
            var rule = category.Rule!;
            var match = RuleCombo([Loc.T("任一", "any"), Loc.T("全部", "all")], rule.Match == RuleMatch.All ? 1 : 0, 76, Loc.T("条件组合", "How the conditions combine"), index => { rule.Match = index == 1 ? RuleMatch.All : RuleMatch.Any; Saved(); });
            match.Margin = new Thickness(8, 0, 8, 0);
            foreach (var part in new FrameworkElement[] { Words(Loc.T("符合", $"{things} that meet")), match, Words(Loc.T($"条件时，{into}", $"of the conditions {into}")) }) lead.Children.Add(part);
        }
        box.Children.Add(lead);
        foreach (var condition in conditions.ToList()) box.Children.Add(ConditionRow(side, category, condition, Typed, Saved));

        var plus = Stroke("M 6.5,2 V 11 M 2,6.5 H 11", 13, 13, TextPrimary);
        var add = ActionButton("", () => { (category.Rule ??= new ShelfRule()).Conditions.Add(ShelfRules.NewCondition(side)); _app.Shelf.Edited(); });
        add.Style = (Style)FindResource("SettingsOutlineButton"); add.Height = 30; add.Padding = new Thickness(12, 0, 13, 0); add.HorizontalAlignment = HorizontalAlignment.Left; add.Content = new MarkedLine(plus, TextLine(Loc.T("添加条件", "Add a condition"), 12.5), 6);
        AutomationProperties.SetName(add, Loc.T($"给{category.Name}添加条件", $"Add a condition to {category.Name}")); box.Children.Add(add);

        // ---- What is already here and meets the rule ----
        if (conditions.Count > 0)
        {
            var put = ActionButton(Loc.T("放进这个分类", "Put them in"), () => PutIn(side, category)); put.Style = (Style)FindResource("SettingsOutlineButton"); put.FontSize = 12.5; put.Height = 30; put.Padding = new Thickness(13, 0, 13, 0);
            var words = TextLine("", 12, TextSecondary); words.VerticalAlignment = VerticalAlignment.Center; words.TextWrapping = TextWrapping.Wrap; words.Margin = new Thickness(0, 0, 12, 0); AutomationProperties.SetLiveSetting(words, AutomationLiveSetting.Polite);
            var foot = new DockPanel { Margin = new Thickness(0, 10, 0, 0) }; DockPanel.SetDock(put, Dock.Right); foot.Children.Add(put); foot.Children.Add(words);
            box.Children.Add(new Border { Height = 1, Background = UI.Brush(_palette.Border), Margin = new Thickness(0, 10, 0, 0) }); box.Children.Add(foot);
            void Say(int outside)
            {
                words.Text = clips
                    ? Loc.T($"现有记录中有 {outside} 条内容符合，尚未放进这个分类", outside == 1 ? "1 entry already here meets it and is not in this category" : $"{outside} entries already here meet it and are not in this category")
                    : Loc.T($"现有文件中有 {outside} 个符合，尚未放进这个分类", outside == 1 ? "1 file already here meets it and is not in this category" : $"{outside} files already here meet it and are not in this category");
                put.IsEnabled = outside > 0;
            }
            count = Count; list.Live.Add(() => Count(false));
            async void Count(bool typing)
            {
                if (counted == _shelfVersion) return;
                counted = _shelfVersion; looking?.Cancel(); var stop = (looking = new()).Token;
                if (ShelfRules.Problem(category.Rule, side) is not null)
                {
                    words.Text = clips ? Loc.T("现有记录暂不计算：请先改正正则表达式。", "The entries here are not counted until the regular expression is corrected.") : Loc.T("现有文件暂不计算：请先改正正则表达式。", "The files here are not counted until the regular expression is corrected.");
                    put.IsEnabled = false; return;
                }
                // The count shown stays until the new one is here; an older one that comes after it is dropped.
                if (words.Text.Length == 0) { words.Text = Loc.T("正在查找符合的内容…", "Looking for what meets it…"); put.IsEnabled = false; }
                if (typing) { await Task.Delay(200); if (stop.IsCancellationRequested) return; }
                int outside = (await OutsideAsync(side, category, stop)).Count;
                if (!stop.IsCancellationRequested) Say(outside);
            }
        }
        return new Border { Child = box, Background = UI.Brush(Inset), CornerRadius = new CornerRadius(8), Padding = new Thickness(12, 10, 12, 10), Margin = new Thickness(CategoryHandle, 0, 0, 10) };
    }
    // The categories of each entry that meets the rule and is not in the category. Looked for off this thread, in a copy of the list and
    // the rule as they are now: a regular expression over a long history takes its time, and a file's kind may be asked of its drive.
    private Task<List<List<Guid>>> OutsideAsync(ShelfSide side, ShelfCategory category, CancellationToken stop = default)
    {
        if (category.Rule is null) return Task.FromResult<List<List<Guid>>>([]);
        var now = new ShelfCategory { Id = category.Id, Rule = JsonSerializer.Deserialize<ShelfRule>(JsonSerializer.Serialize(category.Rule)) };
        var data = new ShelfData { Clips = [.. ShelfData.Clips], Files = [.. ShelfData.Files] };
        return Task.Run(() => side == ShelfSide.Clipboard ? ShelfRules.Outside(data, now, stop).Select(clip => clip.Categories).ToList() : ShelfRules.OutsideFiles(data, now, stop).Select(file => file.Categories).ToList());
    }
    private async void PutIn(ShelfSide side, ShelfCategory category)
    {
        var put = (await OutsideAsync(side, category)).Where(ids => !ids.Contains(category.Id)).ToList();
        // Deleted meanwhile.
        if (put.Count == 0 || !ShelfData.Categories(side).Contains(category)) return;
        foreach (var ids in put) ids.Add(category.Id);
        _app.Shelf.Edited();
        Toast(side == ShelfSide.Clipboard ? Loc.T($"已将 {put.Count} 条内容放进“{category.Name}”", put.Count == 1 ? $"1 entry put in {category.Name}" : $"{put.Count} entries put in {category.Name}")
            : Loc.T($"已将 {put.Count} 个文件放进“{category.Name}”", put.Count == 1 ? $"1 file put in {category.Name}" : $"{put.Count} files put in {category.Name}"),
            () => { foreach (var ids in put) ids.Remove(category.Id); _app.Shelf.Edited(); });
    }

    // One condition: what it looks at, how it compares, the value, and its delete button.
    private Grid ConditionRow(ShelfSide side, ShelfCategory category, RuleCondition condition, Action typed, Action saved)
    {
        var line = new Grid { Margin = new Thickness(0, 0, 0, 8) };
        foreach (var width in new[] { GridLength.Auto, GridLength.Auto, new GridLength(1, GridUnitType.Star), GridLength.Auto }) line.ColumnDefinitions.Add(new ColumnDefinition { Width = width });
        void Add(FrameworkElement element, int column) { element.VerticalAlignment = VerticalAlignment.Top; Grid.SetColumn(element, column); line.Children.Add(element); }

        var fields = ShelfRules.Fields(side);
        // Another field or kind of comparison needs other controls: the editor is built again.
        Add(RuleCombo([.. fields.Select(ShelfRules.Name)], Array.IndexOf(fields, condition.Field), 118, Loc.T("条件", "Condition"), index =>
        {
            if (fields[index] == condition.Field) return;
            condition.Field = fields[index]; condition.Test = RuleTest.Contains; condition.Values = []; condition.Value = "";
            _app.Shelf.Edited();
        }), 0);
        bool text = condition.Field is RuleField.Text or RuleField.FileName;
        if (text)
        {
            RuleTest[] tests = [RuleTest.Contains, RuleTest.StartsWith, RuleTest.EndsWith, .. condition.Field == RuleField.Text ? new[] { RuleTest.Format } : [], RuleTest.Regex];
            var test = RuleCombo([.. tests.Select(one => one == RuleTest.Format ? Loc.T("内置格式", "is a") : ShelfRules.Name(one))], Math.Max(0, Array.IndexOf(tests, condition.Test)), Loc.IsEnglish ? 128 : 104, Loc.T("比较方式", "Comparison"), index =>
            {
                if (tests[index] == condition.Test) return;
                if (tests[index] == RuleTest.Format) condition.Value = nameof(TextFormat.Email); else if (condition.Test == RuleTest.Format) condition.Value = "";
                condition.Test = tests[index]; _app.Shelf.Edited();
            });
            test.Margin = new Thickness(8, 0, 0, 0); Add(test, 1);
        }
        else
        {
            var word = TextLine(condition.Field == RuleField.Folder ? Loc.T("在其中", "contains it") : Loc.T("是", "is"), 12.5, TextSecondary); word.VerticalAlignment = VerticalAlignment.Center;
            Add(new Border { Height = 30, Child = word, Padding = new Thickness(8, 0, 0, 0) }, 1);
        }
        FrameworkElement value = condition.Field is RuleField.Kind or RuleField.FileType ? KindChecks(condition, saved)
            : text && condition.Test == RuleTest.Format ? FormatPick(condition, saved) : ConditionText(condition, typed);
        value.Margin = new Thickness(8, 0, 0, 0); Add(value, 2);
        var remove = IconAction(CrossIcon, Loc.T("删除条件", "Delete the condition"), () =>
        {
            if (category.Rule is { } rule) { rule.Conditions.Remove(condition); if (rule.Conditions.Count == 0) category.Rule = null; }
            _app.Shelf.Edited();
        });
        remove.Height = 30; remove.Margin = new Thickness(4, 0, -8, 0); Add(remove, 3);
        return line;
    }
    private WrapPanel KindChecks(RuleCondition condition, Action saved)
    {
        var checks = new WrapPanel();
        void Add(string key, string name, string? tip)
        {
            var check = Check(name, condition.Values.Contains(key), on => { if (!on) condition.Values.Remove(key); else if (!condition.Values.Contains(key)) condition.Values.Add(key); saved(); });
            check.Height = 30; check.Margin = new Thickness(0, 0, 12, 0); check.ToolTip = tip; checks.Children.Add(check);
        }
        if (condition.Field == RuleField.Kind) foreach (var kind in Enum.GetValues<ContentKind>()) Add(kind.ToString(), ShelfRules.Name(kind), ShelfRules.Example(kind));
        else foreach (var kind in Enum.GetValues<FileKind>()) Add(kind.ToString(), ShelfRules.Name(kind), ShelfRules.ExtensionsOf(kind) is { Count: > 0 } extensions ? string.Join(" ", extensions.Select(one => "." + one)) : null);
        return checks;
    }
    private ComboBox FormatPick(RuleCondition condition, Action saved)
    {
        var formats = Enum.GetValues<TextFormat>(); int chosen = Array.FindIndex(formats, format => format.ToString() == condition.Value);
        if (chosen < 0) condition.Value = formats[chosen = 0].ToString();
        var pick = RuleCombo([.. formats.Select(format => $"{ShelfRules.Name(format)}　{ShelfRules.Example(format)}")], chosen, double.NaN, Loc.T("内置格式", "Format"), index => { condition.Value = formats[index].ToString(); saved(); });
        pick.MaxWidth = 300; pick.HorizontalAlignment = HorizontalAlignment.Left; pick.MinWidth = 220; return pick;
    }
    private FrameworkElement ConditionText(RuleCondition condition, Action typed)
    {
        bool regex = condition is { Test: RuleTest.Regex, Field: RuleField.Text or RuleField.FileName };
        var box = Field(condition.Value, ShelfRules.Name(condition.Field)); if (regex) { box.FontFamily = new FontFamily("Cascadia Mono, Consolas"); box.Sample = "H"; }
        string example = condition.Field switch
        {
            RuleField.Site => Loc.T("例如 github.com", "e.g. github.com"), RuleField.Source => Loc.T("例如 chrome, msedge", "e.g. chrome, msedge"),
            RuleField.Extension => Loc.T("例如 .psd, .fig", "e.g. .psd, .fig"), RuleField.Folder => Loc.T(@"例如 D:\下载", @"e.g. D:\Downloads"), _ => ""
        };
        box.ToolTip = condition.Field switch
        {
            RuleField.Site => Loc.T("域名，多个用逗号分隔，例如 github.com", "Domains separated by commas, e.g. github.com"),
            RuleField.Source => Loc.T("进程名，多个用逗号分隔，例如 chrome, msedge", "Process names separated by commas, e.g. chrome, msedge"),
            RuleField.Extension => Loc.T("多个用逗号分隔，例如 .psd, .fig", "Separated by commas, e.g. .psd, .fig"),
            _ => null
        };
        var hint = AgendaFields.Hint(box, example, TextTertiary); hint.Height = 30;
        var mistake = TextLine("", 12, _palette.Negative); mistake.TextWrapping = TextWrapping.Wrap; mistake.Margin = new Thickness(0, 4, 0, 0);
        void Look()
        {
            hint.Visibility = box.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            string? problem = ShelfRules.Problem(condition);
            mistake.Text = problem ?? ""; mistake.Visibility = problem is null ? Visibility.Collapsed : Visibility.Visible;
            box.SetResourceReference(Control.BorderBrushProperty, problem is null ? "SettingsInputBorder" : "SettingsError");
        }
        box.TextChanged += (_, _) => { condition.Value = box.Text; Look(); typed(); };
        string before = condition.Value;
        void Save() { if (before == condition.Value) return; before = condition.Value; _app.Shelf.Edited(); }
        box.LostKeyboardFocus += (_, _) => Save(); box.Unloaded += (_, _) => Save();
        box.KeyDown += (_, e) => { if (e.Key == Key.Enter) { Keyboard.ClearFocus(); e.Handled = true; } };
        Look();
        var field = new Grid { Children = { box, hint } }; var stack = new StackPanel();
        if (condition.Field == RuleField.Folder)
        {
            var browse = ActionButton(Loc.T("选择…", "Choose…"), () =>
            {
                var dialog = new Microsoft.Win32.OpenFolderDialog { Title = Loc.T("选择文件夹", "Choose a folder") };
                if (dialog.ShowDialog(this) == true) box.Text = dialog.FolderName;
                Save();
            });
            browse.Style = (Style)FindResource("SettingsOutlineButton"); browse.FontSize = 12.5; browse.Height = 30; browse.Padding = new Thickness(13, 0, 13, 0); browse.Margin = new Thickness(6, 0, 0, 0);
            var pick = new DockPanel(); DockPanel.SetDock(browse, Dock.Right); pick.Children.Add(browse); pick.Children.Add(field); stack.Children.Add(pick);
        }
        else stack.Children.Add(field);
        stack.Children.Add(mistake);
        return stack;
    }
}
