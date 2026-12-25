using System.Diagnostics;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Threading;
using BrimDeck.Core;
using BrimDeck.Native;

namespace BrimDeck;

// "中转站": which columns the page of the panel shows and how, the clipboard's recording, the file transfer, and syncing with other
// devices (SettingsPage.Shelf.Sync.cs). The categories of each side (SettingsPage.Shelf.Categories.cs) and what is in "常用"
// (SettingsPage.Shelf.Phrases.cs) have pages of their own below it: the panel only uses them, they are made and changed here.
public sealed partial class SettingsWindow
{
    private const string ClipCategoriesPage = "clipCats", FileCategoriesPage = "fileCats", PhrasesPage = "phrases";

    private static string Named(ClipView view) => view switch { ClipView.Single => Loc.T("单行", "1 line"), ClipView.Three => Loc.T("三行", "3 lines"), _ => Loc.T("方块", "Blocks") };
    private static string Named(FileView view) => view switch
    {
        FileView.Single => Loc.T("单行", "1 line"), FileView.Two => Loc.T("双行", "2 lines"), FileView.Grid => Loc.T("网格", "Grid"), FileView.Row => Loc.T("横排", "Row"), _ => Loc.T("竖排", "Column")
    };
    private static string Named(HistoryLength length) => length switch { HistoryLength.Day => Loc.T("1 天", "1 day"), HistoryLength.Week => Loc.T("7 天", "7 days"), _ => Loc.T("30 天", "30 days") };

    private PageSpec ShelfPage()
    {
        // Nothing here works without the page in the panel: only it takes files, and copies are recorded only for it.
        RowSpec Panel(RowSpec row) => NeedsPanel(row, DeckPage.Clipboard);
        RowSpec Both(RowSpec row) => Panel(row).Need(s => s.ShelfShown == ShelfShown.Both, "shelfShown", Loc.T("只显示一栏时不需要", "Not needed with one column"));
        RowSpec Clips(RowSpec row) => Panel(row).Need(s => s.ShelfShown != ShelfShown.Files, "shelfShown", Loc.T("当前只显示文件中转", "Only the file transfer is shown now"));
        RowSpec Files(RowSpec row) => Panel(row).Need(s => s.ShelfShown != ShelfShown.Clipboard, "shelfShown", Loc.T("当前只显示剪贴板", "Only the clipboard is shown now"));
        RowSpec Stacked(RowSpec row) => Both(row).Under().ShowIf(s => s.ShelfArrangement == ShelfArrangement.Stacked, "shelfArrange", Loc.T("需要先把“排列方式”改为“叠放”", "Set Arrangement to Stacked first")).Words("切换方式", "叠放", "switching", "stacked");
        RowSpec Recorded(RowSpec row) => Panel(row).Need(s => s.ClipboardRecord, "clipRecord");
        string Categories(ShelfSide side) => ShelfData.OwnCategories(side).Count() is var n and > 0 ? Loc.T($"{n} 个分类", n == 1 ? "1 category" : $"{n} categories")
            : side == ShelfSide.Clipboard ? Loc.T("只有“常用”", "Favorites only") : Loc.T("还没有分类", "None yet");
        SubSpec Below(string id, string title, string section, RowSpec row) => new() { Id = id, Title = title, Section = section, Sections = [new() { Rows = [row] }] };
        return new()
        {
            Id = SettingsPage.Shelf, Title = Loc.T("中转站", "Shelf"), Group = FeaturesGroup,
            Icon = "M3 2.5H13V15H3ZM6 1H10V4H6ZM5.5 8H10.5M5.5 11H10.5",
            Words = ["复制", "粘贴", "剪贴板", "文件中转", "跨设备", "copy", "paste", "clipboard", "file transfer"],
            Feature = SettingsPage.Shelf,
            Keeps = Loc.T("恢复默认不会删除分类、常用语、剪贴板记录和已中转的文件，也不会解除设备关联。",
                "Restoring defaults does not delete categories, phrases, the clipboard history or transferred files, and does not disconnect any device."),
            Banner = ShelfTroubleNotice, BannerKey = () => (_app.Shelf.Trouble, _app.Shelf.SetAsidePath),
            Entered = EnterShelf, Left = LeaveShelf,
            Subs =
            [
                Below(ClipCategoriesPage, Loc.T("剪贴板分类", "Clipboard categories"), "clip", CategoriesRow(ShelfSide.Clipboard)),
                Below(FileCategoriesPage, Loc.T("文件分类", "File categories"), "files", CategoriesRow(ShelfSide.Files)),
                Below(PhrasesPage, Loc.T("常用内容", "Favorites"), "clip", PhrasesRow())
            ],
            Sections =
            [
                new()
                {
                    Id = "layout", Title = Loc.T("页面布局", "Layout"), Words = ["并排", "叠放", "布局", "side by side", "stacked"],
                    Rows =
                    [
                        Panel(ChoiceRow("shelfShown", Loc.T("显示的内容", "Show"),
                                [(ShelfShown.Both, Loc.T("都显示", "Both")), (ShelfShown.Clipboard, Loc.T("剪贴板", "Clipboard")), (ShelfShown.Files, Loc.T("文件中转", "File transfer"))],
                                s => s.ShelfShown, (s, v) => s.ShelfShown = v)).Words("显示内容")
                            .Help(Loc.T("只显示剪贴板时，不能把文件拖到岛上。", "With only the clipboard, files cannot be dragged onto the island.")),
                        Both(CardRow("shelfArrange", Loc.T("排列方式", "Arrangement"), 2,
                                [(ShelfArrangement.Split, Loc.T("并排", "Side by side")), (ShelfArrangement.Stacked, Loc.T("叠放", "Stacked"))],
                                s => s.ShelfArrangement, (s, v) => s.ShelfArrangement = v, ShelfArrangementPreview.Ratio, value => ShelfArrangementPreview.Create(value, _palette, S.ShelfSameSideStack), () => S.ShelfSameSideStack))
                            .Help(Loc.T("叠放时，后面一栏收成侧条。单击侧条、标题或当前页图标可以切换。", "Stacked, the column behind becomes a side strip. A click on the strip, the title or the page's icon switches.")),
                        Both(ShareRow()).Under().ShowIf(s => s.ShelfArrangement == ShelfArrangement.Split, "shelfArrange", Loc.T("需要先把“排列方式”改为“并排”", "Set Arrangement to Side by side first")),
                        Stacked(ChoiceRow("shelfSide", Loc.T("侧条位置", "Side strip"), [(true, Loc.T("在同一侧", "Same side")), (false, Loc.T("在两侧", "Both sides"))],
                                s => s.ShelfSameSideStack, (s, v) => s.ShelfSameSideStack = v)).Words("堆叠位置", "同侧堆叠", "异侧堆叠", "stack position")
                            .Help(Loc.T("在同一侧：两栏的侧条都出现在左侧。在两侧：剪贴板的侧条在左侧，文件中转的在右侧。",
                                "Same side: either column's strip stands at the left. Both sides: the clipboard's stands at the left, the file transfer's at the right.")),
                        Stacked(SwitchRow("swWheel", Loc.T("在侧条上滚动滚轮切换", "Switch by turning the wheel over the strip"), s => s.ShelfStripWheelSwitch, (s, v) => s.ShelfStripWheelSwitch = v)),
                        Stacked(SwitchRow("swMiddle", Loc.T("按下鼠标中键切换", "Switch with a middle click"), s => s.ShelfMiddleSwitch, (s, v) => s.ShelfMiddleSwitch = v)),
                        Stacked(SwitchRow("swSwipe", Loc.T("触控板双指横滑切换", "Switch with a two-finger sideways swipe"), s => s.ShelfSwipeSwitch, (s, v) => s.ShelfSwipeSwitch = v)),
                        Clips(CardRow("clipView", Loc.T("剪贴板的显示方式", "How the clipboard shows entries"), 1, [.. Enum.GetValues<ClipView>().Select(view => (view, Named(view)))],
                            s => s.ShelfClipView, (s, v) => s.ShelfClipView = v, ShelfViewPreview.Ratio, value => ShelfViewPreview.Create(value, _palette))),
                        Files(CardRow("fileView", Loc.T("文件中转的显示方式", "How the file transfer shows files"), 1, [.. Enum.GetValues<FileView>().Select(view => (view, Named(view)))],
                            s => s.ShelfFileView, (s, v) => s.ShelfFileView = v, ShelfViewPreview.Ratio, value => ShelfViewPreview.Create(value, _palette)))
                    ]
                },
                new()
                {
                    Id = "clip", Title = Loc.T("剪贴板", "Clipboard"), Words = ["历史", "复制", "记录", "history", "copy"],
                    Rows =
                    [
                        Panel(SwitchRow("clipRecord", Loc.T("记录复制的内容", "Record what you copy"), s => s.ClipboardRecord, (s, v) => s.ClipboardRecord = v)).Refresh(DeckRefresh.Clipboard).Words("记录剪贴板", "record the clipboard")
                            .Help(Loc.T("记录复制的文字和图片，只保存在本机。", "Keeps the text and pictures you copy, only on this computer.")),
                        ExcludedRow(),
                        Recorded(SwitchRow("clipKeep", Loc.T("退出后保留历史", "Keep history after exit"), s => s.ClipboardKeepHistory, (s, v) => s.ClipboardKeepHistory = v)).Refresh(DeckRefresh.None).Words("持久化", "重启后")
                            .Help(Loc.T("关闭时，退出 BrimDeck 就清除历史；常用和设为“一直保留”的分类不受影响。开启后，超过保存时长的记录自动删除。记录越多，占用的内存越多。",
                                "Off, the history is cleared when BrimDeck exits; favorites and categories that are always kept stay. On, entries older than the chosen length are deleted. More entries use more memory.")),
                        Recorded(ChoiceRow("clipFor", Loc.T("保存时长", "Keep for"), [.. Enum.GetValues<HistoryLength>().Select(length => (length, Named(length)))], s => s.ClipboardKeepFor, (s, v) => s.ClipboardKeepFor = v))
                            .Refresh(DeckRefresh.None).Under().Need(s => s.ClipboardKeepHistory, "clipKeep").Help(Loc.T("从最后一次复制起计算。", "Counted from the last copy.")),
                        Recorded(SwitchRow("clipNotice", Loc.T("复制时在岛上提示", "Notify on the island when copying"), s => s.ClipboardCopyNotice, (s, v) => s.ClipboardCopyNotice = v)).Refresh(DeckRefresh.None)
                            .Need(s => s.NoticesEnabled, InPanel(DeckPage.Notices), Loc.T("需要先开启“通知”", "Turn on Notices first"))
                            .Help(Loc.T("在岛上短暂显示内容摘要，不进入通知记录。", "Briefly shows a summary on the island; not kept in the notice history.")),
                        Clips(SwitchRow("clipOnly", Loc.T("单击只复制，不粘贴", "Click copies only"), s => s.ClipboardClickCopyOnly, (s, v) => s.ClipboardClickCopyOnly = v)).Refresh(DeckRefresh.None).Words("自动粘贴", "paste")
                            .Help(Loc.T("关闭时，单击一条记录会直接粘贴到当前窗口。开启后，右键菜单仍可粘贴。", "Off, clicking an entry pastes it into the current window. On, its right-click menu can still paste.")),
                        OpenRow("clipCats", Loc.T("分类", "Categories"), () => new(SettingsPage.Shelf, Sub: ClipCategoriesPage), () => Categories(ShelfSide.Clipboard)).Free().Kind(Loc.T("剪贴板", "Clipboard")).NotSearched(),
                        OpenRow("phrases", Loc.T("常用内容", "Favorites"), () => new(SettingsPage.Shelf, Sub: PhrasesPage),
                            () => FavoriteClips().Count() is var n and > 0 ? Loc.T($"{n} 条", n == 1 ? "1 entry" : $"{n} entries") : Loc.T("还没有内容", "None yet")).Free().NotSearched()
                    ]
                },
                new()
                {
                    Id = "files", Title = Loc.T("文件中转", "File transfer"), Words = ["拖拽", "暂存", "drag"],
                    Rows =
                    [
                        // One choice for both buttons: the right button always does what the left does not.
                        Files(ChoiceRow("dragOut", Loc.T("拖出文件时", "Dragging files out"),
                                [(TransferDragOut.Copy, Loc.T("左键复制，右键移动", "Left copies, right moves")), (TransferDragOut.Move, Loc.T("左键移动，右键复制", "Left moves, right copies"))],
                                s => s.TransferDragOut, (s, v) => s.TransferDragOut = v)).Refresh(DeckRefresh.None).Demo("drag").Words("拖出文件", "移动", "复制", "move", "copy")
                            .Help(Loc.T("复制：原文件不动，复制一份到新位置，中转站里同样保留。\n移动：原文件移到新位置，并从中转站里移除。",
                                "Copy: the original stays where it is, a copy goes to the new place, and the file stays on the shelf.\nMove: the original goes to the new place and leaves the shelf.")),
                        Files(SwitchRow("dragRemove", Loc.T("移动到聊天软件或浏览器后，也从中转站移除", "Also remove after a move to a chat app or browser"), s => s.TransferRemoveAfterCopyDrop, (s, v) => s.TransferRemoveAfterCopyDrop = v))
                            .Refresh(DeckRefresh.None).Words("移动到不支持移动的目标后，从中转站移除", "copy-only target")
                            .Help(Loc.T("聊天软件和浏览器不支持移动，拖到这些地方时一律按复制处理，原文件留在原处。", "Chat apps and browsers cannot take a move: files dragged there are always copied, and the originals stay.")),
                        Files(SwitchRow("fileExt", Loc.T("显示文件扩展名", "Show file extensions"), s => s.ShelfFileExtensions, (s, v) => s.ShelfFileExtensions = v)),
                        OpenRow("fileCats", Loc.T("分类", "Categories"), () => new(SettingsPage.Shelf, Sub: FileCategoriesPage), () => Categories(ShelfSide.Files)).Free().NotSearched()
                    ]
                },
                SyncSection(),
                PanelSize(DeckPage.Clipboard)
            ]
        };
    }

    // ---- Layout ----
    // A choice made on cards, each with its diagram and its name under it, standing on a grid of five columns; a card takes span of
    // them. ratio: a diagram's height to its width. key: what the diagrams depend on besides the palette; they are drawn again when it
    // changes. The first time they are drawn, which takes the longest, they come one by one as the interface is idle, into their places.
    private static readonly HashSet<string> CardsDrawn = [];
    private RowSpec CardRow<T>(string id, string title, int span, (T Value, string Name)[] choices, Func<DeckSettings, T> get, Action<DeckSettings, T> set, double ratio, Func<T, FrameworkElement> preview, Func<object>? key = null) where T : struct, Enum
        => new RowSpec(id, title)
        {
            Value = Bind(get, set), OptionText = now => choices.First(choice => Equals(choice.Value, now)).Name, OptionWords = [.. choices.Select(choice => choice.Name)],
            Control = row =>
            {
                var cards = new CardColumns { Span = span }; bool filling = false, soon = CardsDrawn.Add(id); object? drawn = key?.Invoke();
                foreach (var (value, name) in choices)
                {
                    var card = new RadioButton { Style = (Style)FindResource("SettingsChoice"), Content = new DiagramPlace { Ratio = ratio }, Tag = name, GroupName = "cards-" + id };
                    AutomationProperties.SetName(card, title + " · " + name);
                    card.Checked += (_, _) => { if (!filling) SetRow(row, value); };
                    cards.Children.Add(card);
                    var place = (DiagramPlace)card.Content;
                    if (!soon) place.Child = preview(value);
                    else Dispatcher.BeginInvoke(DispatcherPriority.Background, () => { if (place.Child is not null) return; using (OwnFonts()) place.Child = preview(value); Soft.Enter(place.Child, 0); });
                }
                return new(cards, () =>
                {
                    filling = true;
                    for (int i = 0; i < choices.Length; i++) ((RadioButton)cards.Children[i]).IsChecked = Equals(choices[i].Value, ValueOf(row));
                    filling = false;
                    if (key is null || Equals(drawn, key())) return;
                    drawn = key();
                    for (int i = 0; i < choices.Length; i++) ((DiagramPlace)((RadioButton)cards.Children[i]).Content).Child = preview(choices[i].Value);
                });
            }
        }.Stacked();

    // "两栏宽度": a slider that stands for the divider, with the clipboard's share at its left and the file transfer's at its right.
    // Moved to the right it widens the clipboard, as the divider does on the panel.
    private RowSpec ShareRow()
    {
        string Shares(double files) => Loc.T($"剪贴板 {100 - files:0}%，文件中转 {files:0}%", $"Clipboard {100 - files:0}%, file transfer {files:0}%");
        var value = Bind(s => s.ShelfFileShare, (DeckSettings s, double share) => s.ShelfFileShare = share); value.Text = now => Shares((double)now!);
        string title = Loc.T("两栏宽度", "Column widths");
        return new RowSpec("shelfShare", title)
        {
            Value = value,
            Control = row =>
            {
                var slider = new Slider { Style = (Style)FindResource("SettingsSlider"), Minimum = 100 - ShelfLayout.MaxShare, SmallChange = 1, LargeChange = 5, IsMoveToPointEnabled = true, Margin = new Thickness(12, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center };
                KeepPreview(slider);
                TextBlock Side(TextAlignment align, double width)
                {
                    var words = TextLine("", 12, TextSecondary); words.MinWidth = width; words.TextAlignment = align; words.VerticalAlignment = VerticalAlignment.Center;
                    Typography.SetNumeralAlignment(words, FontNumeralAlignment.Tabular); return words;
                }
                var clips = Side(TextAlignment.Left, Loc.IsEnglish ? 82 : 72); var files = Side(TextAlignment.Right, Loc.IsEnglish ? 98 : 84);
                var line = new DockPanel(); DockPanel.SetDock(clips, Dock.Left); DockPanel.SetDock(files, Dock.Right); line.Children.Add(clips); line.Children.Add(files); line.Children.Add(slider);
                bool dragging = false, filling = false;
                double Share() => Math.Round(100 - slider.Value, 1);
                void Show()
                {
                    double share = 100 - slider.Value;
                    clips.Text = Loc.T($"剪贴板 {100 - share:0}%", $"Clipboard {100 - share:0}%"); files.Text = Loc.T($"文件中转 {share:0}%", $"File transfer {share:0}%");
                    AutomationProperties.SetName(slider, title + Loc.T("：", ": ") + Shares(share));
                }
                // The panel opens on the page while the widths are set here, as it does for a page's size, so the change is seen.
                void Preview() { if (!DeckPages.Shown(S, DeckPage.Clipboard)) return; _preview = true; _app.PreviewDeck.Preview(true); _app.PreviewDeck.SelectPage(DeckPage.Clipboard, remember: false); }
                // While the thumb is dragged the panel's columns follow it directly, as they follow the divider, and nothing is saved until
                // it is let go: saving applies all the settings again, which is too slow to do for every step of a drag.
                slider.AddHandler(Thumb.DragStartedEvent, new DragStartedEventHandler((_, _) => { dragging = true; Preview(); }));
                slider.AddHandler(Thumb.DragCompletedEvent, new DragCompletedEventHandler((_, _) =>
                {
                    dragging = false;
                    if (Math.Abs(Share() - S.ShelfFileShare) >= .05) SetRow(row, Share());
                    _app.PreviewDeck.PreviewShelfShare(null);
                }));
                slider.ValueChanged += (_, _) =>
                {
                    Show();
                    if (filling) return;
                    if (dragging) _app.PreviewDeck.PreviewShelfShare(Share());
                    else if (Math.Abs(Share() - S.ShelfFileShare) >= .05) { SetRow(row, Share()); Preview(); }
                };
                return new(line, () =>
                {
                    if (dragging) return;
                    filling = true;
                    // In one column the file transfer may be a narrow strip (ShelfLayout.LeastShare), so the clipboard may take more.
                    slider.Maximum = 100 - ShelfLayout.LeastShare(S.ShelfFileView); slider.Value = 100 - ShelfLayout.ClampShare(S.ShelfFileShare, S.ShelfFileView);
                    filling = false; Show();
                }, Wide: true);
            }
        }.Words("宽度", "分隔线", "divider").Help(Loc.T("在面板上拖动分隔线也能调整。双击分隔线，恢复为剪贴板 60%、文件中转 40%。文件中转选择“竖排”时，可以窄至 8%。",
            "Dragging the divider on the panel works as well. A double-click on it gives back 60% for the clipboard and 40% for the file transfer. In a column, the file transfer can be as narrow as 8%."));
    }

    // ---- The apps not recorded ----
    // An app picked from the menu or a file is kept by its path, for its icon and name; one typed in earlier versions by its process
    // name. Either way every process of that executable is left out.
    private RowSpec ExcludedRow()
    {
        var value = Bind(s => s.ClipboardExcluded, (DeckSettings s, List<string> apps) => s.ClipboardExcluded = [.. apps]);
        value.Text = now => ((List<string>)now!).Count is var n and > 0 ? Loc.T($"{n} 个应用", n == 1 ? "1 app" : $"{n} apps") : Loc.T("未添加", "None"); value.Refresh = DeckRefresh.None;
        bool Syncing(DeckSettings s) => Enum.GetValues<SyncKind>().Any(kind => SyncConnected(kind) && SyncEnabled(s, kind));
        RowSpec made = null!;
        return made = new RowSpec("clipExcluded", Loc.T("不记录这些应用", "Apps not recorded"))
        {
            Value = value,
            Control = _ =>
            {
                var count = TextLine("", 12.5, TextSecondary); count.VerticalAlignment = VerticalAlignment.Center; count.Margin = new Thickness(0, 0, 12, 0);
                var add = AddAppButton(Loc.T("添加不记录的应用", "Add an app not to record"), ExcludedAppMenu); add.MinHeight = 30; add.FontSize = 12.5;
                var line = new StackPanel { Orientation = Orientation.Horizontal, Children = { count, add } };
                return new(line, () => count.Text = NowWords(made));
            }
        }.Words("密码", "隐私", "不记录的应用", "password", "privacy")
            // Syncing leaves these apps out as well, whether or not copies are recorded. No row is named in what is needed: a row named
            // holds this one up whenever it cannot be used itself, and syncing does not need it.
            .Free().Need(s => DeckPages.Shown(s, DeckPage.Clipboard) || Syncing(s), null, Loc.T("需要先开启中转站的“展开时”", "Turn on Shelf for Expanded first"))
            .Need(s => s.ClipboardRecord || Syncing(s), null, Loc.T("需要先开启“记录复制的内容”", "Turn on Record what you copy first"))
            .Help(Loc.T("从这些应用复制的内容不会记录，也不会同步到其他设备。", "What you copy from these apps is not recorded and not synced to other devices."))
            .Body(() =>
            {
                if (S.ClipboardExcluded.Count == 0) return null;
                ReadExcludedNames();
                var list = new StackPanel { Margin = new Thickness(0, 4, 0, 0) };
                foreach (var entry in S.ClipboardExcluded)
                {
                    string process = ClipboardExclusions.ProcessName(entry), path = ClipboardExclusions.IsPath(entry) ? entry : "";
                    list.Children.Add(new Border { Height = 1, Background = UI.Brush(_palette.RowDivider) });
                    list.Children.Add(AppLine(KnownAppName(process, path) ?? process, FileName(process, path), path, path,
                        () => SetRow(made, S.ClipboardExcluded.Where(other => !string.Equals(ClipboardExclusions.ProcessName(other), process, StringComparison.OrdinalIgnoreCase)).ToList())));
                }
                return list;
            }, () => _excludedNamed);
    }
    // The names are read from the executables, off this thread; until then a row shows the process's name.
    private int _excludedNamed;
    private async void ReadExcludedNames()
    {
        var unread = S.ClipboardExcluded.Where(ClipboardExclusions.IsPath).Where(path => KnownAppName("", path) is null).ToList();
        if (unread.Count == 0) return;
        await Task.Run(() => { foreach (var path in unread) AppName("", path); });
        if (!_shelfWatching) return;
        _excludedNamed++; RefreshRows();
    }
    private bool _excludedMenuReading;
    private async void ExcludedAppMenu(Button anchor)
    {
        if (_excludedMenuReading) return;
        _excludedMenuReading = true;
        // The windows, the programs' names and their icons are read off this thread; the menu opens with them.
        List<(RunningApps.App App, string Name)> apps;
        try
        {
            var excluded = S.ClipboardExcluded;
            apps = await Task.Run(() => RunningApps.WithWindows()
                .Where(app => !ClipboardExclusions.Excludes(excluded, app.Name))
                .Select(app => { ProcessIcons.Prepare(app.Path); return (App: app, Name: AppName(app.Name, app.Path)); })
                .OrderBy(entry => entry.Name, StringComparer.CurrentCultureIgnoreCase)
                .ToList());
        }
        finally { _excludedMenuReading = false; }
        if (!anchor.IsVisible) return;
        var menu = AppMenu(anchor);
        foreach (var (app, name) in apps)
            menu.Items.Add(AppMenuItem(name, FileName(app.Name, app.Path), app.Path, () => Add(app.Path.Length > 0 ? app.Path : app.Name)));
        if (apps.Count == 0) menu.Items.Add(new MenuItem { Header = Loc.T("没有可添加的应用", "No apps to add"), IsEnabled = false });
        AddBrowseItem(menu, Loc.T("选择不记录的应用", "Choose an app not to record"), Add);
        menu.IsOpen = true;
        void Add(string entry) { if (!ClipboardExclusions.Excludes(S.ClipboardExcluded, ClipboardExclusions.ProcessName(entry))) SetRow(_rows["clipExcluded"], S.ClipboardExcluded.Append(entry).ToList()); }
    }

    // ---- The saved list ----
    private ShelfData ShelfData => _app.Shelf.Data;
    private bool _shelfWatching, _shelfStale;
    // Goes up with every change of the entries and categories, for what is worked out from all of them (a rule's matches).
    private int _shelfVersion;

    // Copies and changes made on the panel show here while the page is open.
    private void EnterShelf()
    {
        EnterSync();
        if (_shelfWatching) return;
        _shelfWatching = true;
        _app.Shelf.Changed += ShelfDataChanged; LostKeyboardFocus += ShelfFocusLost; PreviewMouseLeftButtonUp += ShelfMouseUp;
    }
    private void LeaveShelf()
    {
        LeaveSync();
        _openCategory = null; _namingCategory = null; _shelfStale = false;
        if (!_shelfWatching) return;
        _shelfWatching = false;
        _app.Shelf.Changed -= ShelfDataChanged; LostKeyboardFocus -= ShelfFocusLost; PreviewMouseLeftButtonUp -= ShelfMouseUp;
    }
    private void ShelfDataChanged() { _shelfVersion++; RefreshRows(); }
    private void ShelfFocusLost(object sender, KeyboardFocusChangedEventArgs e) => CatchUp();
    private void ShelfMouseUp(object sender, MouseButtonEventArgs e) => CatchUp();
    // A list that waited (ShelfList) follows after the click that ended the typing, so that the button under the pointer is still there for it.
    private void CatchUp() { if (_shelfStale) Dispatcher.BeginInvoke(DispatcherPriority.Background, () => { if (_shelfStale) { _shelfStale = false; RefreshRows(); } }); }

    // A list built from the saved entries or categories. It is built again only when what it is made of changed, and not while the user
    // types, drags or picks in it; what changes by itself (counts, times) is brought up to date in place by Live.
    private sealed class ShelfList(SettingsWindow window, Func<string> shape, Action<ShelfList> build)
    {
        // Rows are made for about this long at a time, the first of them at once and the others as the interface is idle.
        private const double Spell = 8;
        public StackPanel Host { get; } = new();
        public List<Action> Live { get; } = [];
        private string? _shown;
        private Action<double>? _more;
        private Panel? _rows;
        // The rows made before anything else: those down to the one that has the focus, which it goes back to.
        private int _least;
        private bool Busy => window._appDrag is not null || Mouse.LeftButton == MouseButtonState.Pressed || Mouse.Captured is not null || window._shownPopups.Count > 0
            || Keyboard.FocusedElement is TextBox typing && Host.IsAncestorOf(typing);
        // The list shows an edit already, as the control that made it does.
        public void Took() => _shown = shape();
        public void Refresh()
        {
            if (_shown is null || _shown != shape() && !Busy) { Build(); return; }
            if (_shown != shape()) window._shelfStale = true;
            foreach (var update in Live.ToList()) update();
        }
        public void Build()
        {
            _shown = shape();
            window.RememberFocus();
            _more = null; _least = 1 + (_rows?.Children.OfType<UIElement>().ToList().FindIndex(row => row.IsKeyboardFocusWithin) ?? -1); _rows = null;
            using (window.OwnFonts()) { Host.Children.Clear(); Live.Clear(); build(this); foreach (var update in Live.ToList()) update(); }
            window.RestoreFocus();
        }

        // Puts rows into a panel, a long list little by little; it keeps the height of the rows still to come, each of rowHeight, so
        // that nothing below it moves. added: called after each part.
        public void Fill(Panel rows, IReadOnlyList<Func<UIElement>> make, double rowHeight, Action? added = null)
        {
            int next = 0, least = Math.Max(1, _least); Action<double> more = null!; _rows = rows;
            _more = more = spell =>
            {
                var clock = Stopwatch.StartNew(); int live = Live.Count;
                using (window.OwnFonts())
                    while (next < make.Count && (next < least || clock.Elapsed.TotalMilliseconds < spell)) rows.Children.Add(make[next++]());
                for (int i = live; i < Live.Count; i++) Live[i]();
                added?.Invoke();
                rows.Margin = new Thickness(0, 0, 0, (make.Count - next) * rowHeight);
                if (next == make.Count) { _more = null; return; }
                window.Dispatcher.BeginInvoke(DispatcherPriority.Background, () => { if (_more == more && window._shelfWatching) more(Spell); });
            };
            more(Spell);
        }
        // The rows still to come at once: before one is moved.
        public void Finish() => _more?.Invoke(double.PositiveInfinity);
    }
    private FrameworkElement ShowList(ShelfList list) { _live.Add(list.Refresh); return list.Host; }

    // Above the page while the saved list does not show (ShelfService.Trouble): why, and what can be done.
    private FrameworkElement? ShelfTroubleNotice()
    {
        var shelf = _app.Shelf; var trouble = shelf.Trouble;
        if (trouble == ShelfTrouble.None) return null;
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        void Add(string text, Action act)
        {
            var button = ActionButton(text, act); button.Style = (Style)FindResource("SettingsOutlineButton"); button.FontSize = 12.5; button.MinHeight = 30; button.Padding = new Thickness(13, 0, 13, 0);
            button.Margin = new Thickness(buttons.Children.Count == 0 ? 16 : 8, 0, 0, 0); buttons.Children.Add(button);
        }
        string file = shelf.SetAsidePath ?? shelf.DataFile;
        // A folder that is not there cannot be opened.
        if (trouble != ShelfTrouble.FolderMissing) Add(Loc.T("打开文件夹", "Open folder"), () => MainWindow.ShowInFolder(file));
        if (trouble == ShelfTrouble.SetAside) Add(Loc.T("知道了", "Got it"), shelf.DismissSetAside);
        else Add(Loc.T("重试", "Retry"), async () => Toast(await shelf.RetryAsync() ? Loc.T("已读取保存的记录和分类", "Saved history and categories read") : ShelfTroubleText.StillUnread));
        var title = TextLine(ShelfTroubleText.Title(trouble), 13, _palette.Negative); title.TextWrapping = TextWrapping.Wrap;
        var reason = TextLine(ShelfTroubleText.Reason(shelf), 12, TextSecondary); reason.TextWrapping = TextWrapping.Wrap; reason.Margin = new Thickness(0, 2, 0, 0);
        var line = new DockPanel(); DockPanel.SetDock(buttons, Dock.Right); line.Children.Add(buttons); line.Children.Add(new StackPanel { Children = { title, reason }, VerticalAlignment = VerticalAlignment.Center });
        return line;
    }
}

// Holds the room of a diagram, as high as its width asks, whether or not it is drawn yet.
internal sealed class DiagramPlace : Decorator
{
    public double Ratio { get; init; }
    protected override Size MeasureOverride(Size available)
    {
        var size = new Size(available.Width, available.Width * Ratio); Child?.Measure(size); return size;
    }
}

// Lays cards out on five columns over the whole width it is offered, each taking Span of them.
internal sealed class CardColumns : Panel
{
    private const int Columns = 5;
    private const double Gap = 12;
    public int Span { get; init; } = 1;
    private double CardWidth(double width) => Math.Max(0, (width - (Columns - 1) * Gap) / Columns * Span + (Span - 1) * Gap);
    protected override Size MeasureOverride(Size available)
    {
        double width = double.IsFinite(available.Width) ? available.Width : 760, card = CardWidth(width), height = 0;
        foreach (UIElement child in InternalChildren) { child.Measure(new Size(card, double.PositiveInfinity)); height = Math.Max(height, child.DesiredSize.Height); }
        return new Size(width, height);
    }
    protected override Size ArrangeOverride(Size final)
    {
        double card = CardWidth(final.Width), x = 0;
        foreach (UIElement child in InternalChildren) { child.Arrange(new Rect(x, 0, card, final.Height)); x += card + Gap; }
        return final;
    }
}
