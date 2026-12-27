using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using BrimDeck.Core;

namespace BrimDeck;

// The page of the models' unit prices, below the AI usage: a table to search, its update, and the window that edits or adds one.
public sealed partial class SettingsWindow
{
    private const string PricesSub = "prices";
    // Listed: the model has a price without the one entered by hand.
    private sealed record PriceRow(ModelPrice Model, bool Manual, bool Listed)
    {
        public string Name => Model.Model;
        public string Input => Format(Model.Prices.Input);
        public string Output => Format(Model.Prices.Output);
        public string Read => Format(Model.Prices.CacheRead);
        public string Write => Format(Model.Prices.CacheWrite);
        public Visibility ByHand => Manual ? Visibility.Visible : Visibility.Collapsed;
        private static string Format(decimal? price) => price is null ? "—" : (price.Value * 1_000_000m).ToString("0.######", CultureInfo.InvariantCulture);
    }
    private DataGrid? _priceTable;
    // Kept for the session, so the page opens with what it showed last while the rows are made again.
    private static PriceRow[] _priceRows = [];
    private const int PriceRowsDrawn = 18;
    private int _priceReading, _priceFill;
    private TextBox? _priceSearch;
    private TextBlock? _priceCount;
    private TextBlock? _priceUpdated;
    private TextBlock? _priceNote;
    // Everything on the page except the table and the note under it: the title, the tools above the table and the margins.
    private const double PriceTableReserve = 200;
    private void FitPriceTable() { if (_priceTable is not null) _priceTable.Height = Math.Max(220, ActualHeight - PriceTableReserve - Math.Max(36, _priceNote?.ActualHeight ?? 0)); }

    private SubSpec PricesPage() => new()
    {
        Id = PricesSub, Title = Loc.T("模型价格", "Model prices"), Section = "cost", Sections = [new() { Id = "table", Top = PriceTable }]
    };

    private FrameworkElement PriceTable()
    {
        var page = new StackPanel(); var tools = new Grid { Margin = new Thickness(0, 0, 0, 10) };
        foreach (var width in new[] { GridLength.Auto, GridLength.Auto, new GridLength(1, GridUnitType.Star), GridLength.Auto, GridLength.Auto }) tools.ColumnDefinitions.Add(new ColumnDefinition { Width = width });
        void Tool(FrameworkElement element, int column) { element.VerticalAlignment = VerticalAlignment.Center; Grid.SetColumn(element, column); tools.Children.Add(element is TextBlock words ? Inked(words) : element); }
        var search = SearchField(Loc.T("搜索模型", "Search models"), out _priceSearch); search.Width = Loc.IsEnglish ? 150 : 200; _priceSearch.MaxLength = 200; Tool(search, 0);
        _priceCount = TextLine("", 12.5, TextSecondary); _priceCount.Margin = new Thickness(10, 0, 0, 0); Tool(_priceCount, 1);
        _priceUpdated = TextLine("", 12.5, TextSecondary); _priceUpdated.TextTrimming = TextTrimming.CharacterEllipsis; _priceUpdated.HorizontalAlignment = HorizontalAlignment.Right; _priceUpdated.Margin = new Thickness(12, 0, 0, 0); Tool(_priceUpdated, 2);
        AutomationProperties.SetLiveSetting(_priceUpdated, AutomationLiveSetting.Polite);
        string update = Loc.T("更新价格", "Update prices");
        var refresh = OutlineButton(update, () => { }); refresh.Margin = new Thickness(10, 0, 0, 0); Tool(refresh, 3);
        refresh.Click += async (_, _) =>
        {
            refresh.IsEnabled = false; refresh.Content = Loc.T("正在更新…", "Updating…");
            try { await _app.Prices.RefreshAsync(true, _app.Lifetime.Token); foreach (var deck in _app.Decks) deck.RenderUsage(); RefreshPriceRows(); }
            catch (OperationCanceledException) { }
            finally { refresh.IsEnabled = true; refresh.Content = update; }
        };
        var add = PlusButton(Loc.T("添加模型", "Add model"), () => CreatePriceEditor(null).ShowModal()); add.Margin = new Thickness(8, 0, 0, 0); Tool(add, 4);
        page.Children.Add(tools);

        var table = _priceTable = new DataGrid { Style = (Style)FindResource("SettingsPriceTable"), FontSize = 12.5, FontFamily = SettingsFont(UiFontRole.Panel) }; FitPriceTable();
        table.Resources[typeof(ScrollViewer)] = new Style(typeof(ScrollViewer));
        AutomationProperties.SetName(table, Loc.T("模型单价", "Model unit prices"));
        var numericHeader = new Style(typeof(DataGridColumnHeader), table.ColumnHeaderStyle);
        numericHeader.Setters.Add(new Setter(Control.HorizontalContentAlignmentProperty, HorizontalAlignment.Right));
        // The model, with a line under one priced by hand. An ID cut off by its ellipsis shows whole on hover; whether it is cut is
        // checked when the tooltip would open, so a resized column or a reused row is measured afresh.
        var lines = new FrameworkElementFactory(typeof(StackPanel)); lines.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
        var id = new FrameworkElementFactory(typeof(BrowserLabel)); id.SetBinding(TextBlock.TextProperty, new Binding(nameof(PriceRow.Name))); id.SetBinding(ToolTipProperty, new Binding(nameof(PriceRow.Name)));
        id.SetValue(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis); id.SetValue(TextBlock.TextWrappingProperty, TextWrapping.NoWrap); id.SetValue(TextBlock.FontSizeProperty, 13d);
        id.AddHandler(ToolTipOpeningEvent, new ToolTipEventHandler((sender, e) => { if (sender is TextBlock block && !UI.IsCut(block)) e.Handled = true; }));
        var hand = new FrameworkElementFactory(typeof(BrowserLabel)); hand.SetValue(TextBlock.TextProperty, Loc.T("手动填写", "Entered by hand")); hand.SetValue(TextBlock.FontSizeProperty, 11d); hand.SetResourceReference(TextBlock.ForegroundProperty, "SettingsTextSecondary");
        hand.SetBinding(VisibilityProperty, new Binding(nameof(PriceRow.ByHand)));
        lines.AppendChild(id); lines.AppendChild(hand);
        table.Columns.Add(new DataGridTemplateColumn { Header = Loc.T("模型", "Model"), CellTemplate = new DataTemplate { VisualTree = lines } });
        foreach (var (name, path) in new[] { (Loc.T("输入", "Input"), nameof(PriceRow.Input)), (Loc.T("输出", "Output"), nameof(PriceRow.Output)), (Loc.T("缓存读取", "Cache read"), nameof(PriceRow.Read)), (Loc.T("缓存写入", "Cache write"), nameof(PriceRow.Write)) })
        {
            var style = new Style(typeof(TextBlock)); style.Setters.Add(new Setter(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis)); style.Setters.Add(new Setter(TextBlock.TextWrappingProperty, TextWrapping.NoWrap));
            style.Setters.Add(new Setter(TextBlock.TextAlignmentProperty, TextAlignment.Right));
            table.Columns.Add(new PriceTextColumn { Header = name, Binding = new Binding(path), ElementStyle = style, HeaderStyle = numericHeader });
        }
        var edit = new FrameworkElementFactory(typeof(Button)); edit.SetValue(StyleProperty, FindResource("SettingsButton")); edit.SetValue(ContentControl.ContentProperty, Loc.T("编辑", "Edit")); edit.SetValue(FontSizeProperty, 12d); edit.SetValue(Control.PaddingProperty, new Thickness(8, 5, 8, 5));
        edit.SetValue(HorizontalAlignmentProperty, HorizontalAlignment.Right); edit.SetValue(AutomationProperties.NameProperty, Loc.T("编辑模型价格", "Edit model price"));
        edit.AddHandler(ButtonBase.ClickEvent, new RoutedEventHandler((sender, _) => { if (((FrameworkElement)sender).DataContext is PriceRow item) CreatePriceEditor(item).ShowModal(); }));
        const double editWidth = 66;
        table.Columns.Add(new DataGridTemplateColumn { Width = editWidth, CellTemplate = new DataTemplate { VisualTree = edit } });
        // English price headings are longer, so the model column gives some of its width to the four price columns.
        double[] weights = [Loc.IsEnglish ? 2.4 : 2.8, 1, 1, 1, 1];
        table.SizeChanged += (_, _) =>
        {
            double room = Math.Max(360, table.ActualWidth - editWidth - 14);
            for (int i = 0; i < weights.Length; i++) table.Columns[i].Width = new DataGridLength(Math.Floor(room * weights[i] / weights.Sum()));
        };
        table.MouseDoubleClick += (_, e) => { if (table.SelectedItem is PriceRow item && e.OriginalSource is FrameworkElement element && FindVisualParent<DataGridRow>(element) is not null && FindVisualParent<ButtonBase>(element) is null) CreatePriceEditor(item).ShowModal(); };
        var card = CardFrame(table); card.Padding = new Thickness(8, 2, 8, 4); page.Children.Add(card);

        var note = TextLine(Loc.T("单位：美元 / 百万 Token。面板和模型明细中的费用按这里的单价估算。价格每天从 OpenRouter 更新，手动填写的价格优先。DeepSeek 使用官方单价，表中为高峰价，低峰时段减半。",
            "In US dollars per million tokens. Costs in the panel and model details are estimated with these prices. They are updated daily from OpenRouter; prices entered by hand take precedence. DeepSeek uses its own list prices: the table shows the peak price, and off-peak hours cost half."), 12, TextSecondary);
        note.TextWrapping = TextWrapping.Wrap; note.LineHeight = 18; note.Margin = new Thickness(0, 10, 0, 0); page.Children.Add(note); _priceNote = note; note.SizeChanged += (_, e) => { if (e.HeightChanged) FitPriceTable(); };

        // Let the text box paint first. Several changes from one IME edit need only the final query.
        bool pending = false;
        _priceSearch.TextChanged += (_, _) =>
        {
            if (pending) return;
            pending = true;
            Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
            {
                pending = false;
                if (_priceTable != table || !table.IsLoaded) return;
                FilterPriceRows(table);
                if (FindVisualChild<ScrollViewer>(table) is { VerticalOffset: > 0 } viewer) viewer.ScrollToTop();
            });
        };
        FilterPriceRows(table); RefreshPriceRows();
        return page;
    }
    private static T? FindVisualChild<T>(DependencyObject element) where T:DependencyObject
    {
        for(int i=0;i<VisualTreeHelper.GetChildrenCount(element);i++)
        {
            var child=VisualTreeHelper.GetChild(element,i);
            if(child is T match)return match;
            if(FindVisualChild<T>(child) is {} found)return found;
        }
        return null;
    }
    private static T? FindVisualParent<T>(DependencyObject element) where T:DependencyObject
    {for(var item=element;item is not null;item=VisualTreeHelper.GetParent(item))if(item is T match)return match;return null;}
    // The rows are made off the UI thread: there are hundreds of models, and an update of the prices may hold them meanwhile.
    internal async void RefreshPriceRows()
    {
        if (_priceTable is null) return;
        int reading = ++_priceReading; var prices = _app.Prices;
        SayPricesUpdated();
        var rows = await Task.Run(() => prices.Models.Select(model => prices.IsManual(model.Model) ? new PriceRow(model, true, prices.IsInCatalog(model.Model)) : new PriceRow(model, false, true)).ToArray());
        // A later reading, or leaving the page, puts this one aside.
        if (reading != _priceReading) return;
        _priceRows = rows; if (_priceTable is { } table) FilterPriceRows(table);
    }
    private void SayPricesUpdated()
    {
        if (_priceUpdated is { } said)
        {
            var failed = _app.Prices.LastError;
            said.Text = failed ?? (_app.Prices.UpdatedAt is { } at ? Loc.T($"上次更新 {at.Wall():MM-dd HH:mm}", $"Updated {at.Wall():MM-dd HH:mm}") : Loc.T("尚未更新价格", "Not updated yet"));
            said.ToolTip = failed; said.Foreground = UI.Brush(failed is null ? TextSecondary : _palette.Negative);
        }
        if (_app.Prices.ManualLoadWarning is { } warning) SaveStatus(warning, true);
    }
    private void FilterPriceRows(DataGrid table)
    {
        var query = _priceSearch!.Text.Trim();
        var matches = query.Length == 0 ? _priceRows : _priceRows.Where(row => row.Name.Contains(query, StringComparison.OrdinalIgnoreCase)).ToArray();
        // Replacing ItemsSource or resetting a collection view rebuilds every visible cell.
        // Replace items in place so the grid can reuse the rows and their bindings.
        int fill = ++_priceFill; var here = ThisPage();
        if (table.ItemsSource is not ObservableCollection<PriceRow> rows) table.ItemsSource = rows = [];
        table.SelectedItem = null;
        if (rows.Count > 0 || !IsVisible) UpdatePriceMatches(rows, matches); else Dispatcher.BeginInvoke(DispatcherPriority.Background, Fill);
        // A row takes a few milliseconds to draw, so those of an empty table come a few at a time until the window is full; the rest,
        // below, are not drawn yet.
        void Fill()
        {
            if (fill != _priceFill || !here()) return;
            if (rows.Count >= PriceRowsDrawn) { UpdatePriceMatches(rows, matches); return; }
            foreach (var row in matches.Skip(rows.Count).Take(3)) rows.Add(row);
            if (rows.Count < matches.Length) Dispatcher.BeginInvoke(DispatcherPriority.Background, Fill);
        }
        int total = _priceRows.Length;
        _priceCount!.Text = total == 0 ? "" : query.Length == 0
            ? Loc.T($"{total} 个模型", Loc.Count(total, "model", "models"))
            : Loc.T($"{matches.Length} / {total} 个模型", $"{matches.Length} / " + Loc.Count(total, "model", "models"));
    }
    private static void UpdatePriceMatches(ObservableCollection<PriceRow> rows, IEnumerable<PriceRow> matches)
    {
        int count = 0;
        foreach (var row in matches)
        {
            if (count == rows.Count) rows.Add(row);
            else if (rows[count] != row) rows[count] = row;
            count++;
        }
        if (count == 0 && rows.Count > 0) rows.Clear();
        while (rows.Count > count) rows.RemoveAt(rows.Count - 1);
    }
    private Window CreatePriceEditor(PriceRow? row)
    {
        var model=row?.Model;bool adding=model is null;
        var dialog=new Window {Title=adding?Loc.T("添加模型", "Add model"):Loc.T("编辑模型价格", "Edit model price"),Owner=this,Width=500,SizeToContent=SizeToContent.Height,ResizeMode=ResizeMode.NoResize,
            WindowStartupLocation=WindowStartupLocation.CenterOwner,Background=UI.Brush(Surface),Foreground=UI.Brush(TextPrimary),FontFamily=SettingsFont(UiFontRole.Panel),ShowInTaskbar=false};
        dialog.Resources.MergedDictionaries.Add(new ResourceDictionary {Source=new Uri("/BrimDeck;component/SettingsResources.xaml",UriKind.Relative)});_palette.Apply(dialog.Resources);
        void UpdateDialogTheme()
        {
            _palette.Apply(dialog.Resources);dialog.Background=UI.Brush(Surface);dialog.Foreground=UI.Brush(TextPrimary);
            Native.SettingsChrome.SetTheme(dialog,_palette.Dark);ShowGround();
        }
        // The hints lie over their fields, whose fill they stand on.
        var hints=new List<TextBlock>();
        void ShowGround(){foreach(var hint in hints)TextSurface.SetDeclaredGround(hint,((SolidColorBrush)UI.Brush(_palette.Input)).Color);}
        PaletteChanged+=UpdateDialogTheme;dialog.Closed+=(_,_)=>PaletteChanged-=UpdateDialogTheme;
        Native.SettingsChrome.Apply(dialog);
        dialog.SourceInitialized+=(_,_)=>Native.SettingsChrome.SetTheme(dialog,_palette.Dark);
        // The title and the button stay put; on a screen too short for the fields, the fields scroll between them.
        var panel=new DockPanel {Margin=new Thickness(26,18,26,24)};var body=new StackPanel();
        var head=new DockPanel {Margin=new Thickness(0,0,0,22)};
        var close=ActionButton("",dialog.Close);close.Content=CaptionIcon("close");close.Width=30;close.Height=30;close.Padding=new Thickness(0);close.ToolTip=Loc.T("关闭", "Close");AutomationProperties.SetName(close,Loc.T("关闭价格编辑", "Close price editor"));WindowChromeVisible(close);DockPanel.SetDock(close,Dock.Right);head.Children.Add(close);
        head.Children.Add(Inked(TextLine(dialog.Title,20,TextPrimary,FontWeights.SemiBold)));DockPanel.SetDock(head,Dock.Top);panel.Children.Add(head);
        body.Children.Add(TextLine(Loc.T("模型 ID", "Model ID"),12,TextSecondary));
        var id=new TextBox {Style=(Style)dialog.FindResource("SettingsField"),Text=model?.Model??"",MaxLength=200,IsReadOnly=!adding,Margin=new Thickness(0,7,0,18)};
        AutomationProperties.SetName(id,Loc.T("模型 ID", "Model ID"));body.Children.Add(id);
        var units=TextLine(Loc.T("美元 / 百万 Token", "US dollars per million tokens"),11,TextTertiary);units.Margin=new Thickness(0,0,0,14);body.Children.Add(units);
        var fields=new Dictionary<string,TextBox>();var grid=new Grid();grid.ColumnDefinitions.Add(new());grid.ColumnDefinitions.Add(new());
        var values=new (string Name,decimal? Value)[]{(Loc.T("输入", "Input"),model?.Prices.Input),(Loc.T("输出", "Output"),model?.Prices.Output),(Loc.T("缓存读取", "Cache read"),model?.Prices.CacheRead),
            (Loc.T("缓存写入", "Cache write"),model?.Prices.CacheWrite),(Loc.T("缓存写入（1 小时）", "Cache write (1 hour)"),model?.Prices.CacheWriteHour)};
        for(int i=0;i<values.Length;i++)
        {
            if(i%2==0)grid.RowDefinitions.Add(new RowDefinition {Height=GridLength.Auto});
            var cell=new StackPanel {Margin=new Thickness(i%2==0?0:9,0,i%2==0?9:0,16)};cell.Children.Add(TextLine(values[i].Name,12,TextSecondary));
            var input=new TextBox {Style=(Style)dialog.FindResource("SettingsField"),Text=values[i].Value is {} v?(v*1_000_000m).ToString("0.############################",CultureInfo.InvariantCulture):"",Margin=new Thickness(0,7,0,0),MaxLength=40};
            AutomationProperties.SetName(input,Loc.T(values[i].Name+"单价", values[i].Name+" price"));fields.Add(values[i].Name,input);
            if(i<2)cell.Children.Add(input);
            else
            {
                // Cache prices may stay blank; the hint sits where typed text starts (border 1 + padding 10 + text inset 2).
                var hint=TextLine(i switch {2=>Loc.T("留空按 0 计算", "Empty counts as 0"),3=>Loc.T("留空按输入价格计算", "Empty uses the input price"),_=>Loc.T("留空按缓存写入价格计算", "Empty uses the cache write price")},13,TextTertiary);hint.IsHitTestVisible=false;hint.Margin=new Thickness(13,0,0,0);hints.Add(hint);
                void Hint()=>hint.Visibility=input.Text.Length==0?Visibility.Visible:Visibility.Collapsed;
                input.TextChanged+=(_,_)=>Hint();Hint();
                var overlay=new Grid();overlay.Children.Add(input);overlay.Children.Add(Inked(hint));input.Margin=default;overlay.Margin=new Thickness(0,7,0,0);cell.Children.Add(overlay);
            }Grid.SetColumn(cell,i%2);Grid.SetRow(cell,i/2);grid.Children.Add(cell);
        }
        body.Children.Add(grid);ShowGround();
        var error=TextLine("",12,_palette.Dark?"#F0A6AA":"#B12E3A");error.TextWrapping=TextWrapping.Wrap;error.Visibility=Visibility.Collapsed;AutomationProperties.SetLiveSetting(error,AutomationLiveSetting.Assertive);body.Children.Add(error);
        async Task<bool> Commit()
        {
            var prices=new List<decimal?>();
            foreach(var (name,input) in fields)
            {
                var text=input.Text.Trim();
                if(text.Length==0&&name!=values[0].Name&&name!=values[1].Name){prices.Add(null);continue;}
                if(!decimal.TryParse(text,NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out var value)||value<0||value>1_000_000_000m)
                {error.Text=Loc.T(name+"单价必须为零或正数。", "The "+name.ToLowerInvariant()+" price must be zero or a positive number.");error.Visibility=Visibility.Visible;return false;}
                prices.Add(value/1_000_000m);
            }
            var next=new TokenPrices(prices[0]!.Value,prices[1]!.Value,prices[2],prices[3],prices[4]);
            if(!adding&&model!.Prices==next){error.Visibility=Visibility.Collapsed;return true;}
            string typed=id.Text;return await Write(()=>_app.Prices.TrySetManual(typed,next,!adding,out var message)?null:message);
        }
        // The prices are kept in a file, so they are written off the UI thread, and an exit waits for it (App.Saves). write: what went wrong, null when nothing did.
        async Task<bool> Write(Func<string?> write)
        {
            var focused=Keyboard.FocusedElement;panel.IsEnabled=false;var fault=await _app.Saves.Turn(()=>Task.Run(write));panel.IsEnabled=true;
            if(fault is not null){focused?.Focus();error.Text=fault;error.Visibility=Visibility.Visible;return false;}
            foreach(var deck in _app.Decks)deck.RenderUsage();RefreshPriceRows();return true;
        }
        var actions=new DockPanel {Margin=new Thickness(0,10,0,0),LastChildFill=false};DockPanel.SetDock(actions,Dock.Bottom);panel.Children.Add(actions);
        var done=ActionButton(adding?Loc.T("添加", "Add"):Loc.T("保存", "Save"),async ()=>{if(await Commit())dialog.Close();},true);done.IsDefault=true;
        var cancel=ActionButton(Loc.T("取消", "Cancel"),dialog.Close);cancel.Style=(Style)dialog.FindResource("SettingsOutlineButton");
        foreach(var button in new[]{done,cancel}){button.MinWidth=84;button.Padding=new Thickness(14,6,14,6);button.Margin=new Thickness(8,0,0,0);DockPanel.SetDock(button,Dock.Right);actions.Children.Add(button);}
        // A price entered by hand can be taken away: the model goes back to its price from the catalog, or leaves the table.
        if(row is {Manual:true})
        {
            var remove=ActionButton(row.Listed?Loc.T("恢复自动价格", "Use the automatic price"):Loc.T("删除", "Delete"),async ()=>{if(await Write(()=>_app.Prices.TryRemoveManual(row.Name,out var message)?null:message))dialog.Close();});
            remove.Margin=new Thickness(-10,0,0,0);DockPanel.SetDock(remove,Dock.Left);actions.Children.Add(remove);
        }
        panel.Children.Add(new ScrollViewer {Content=body,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,Focusable=false});
        // Opened over the settings window, on its screen; the dialog grows with its content up to that screen's work area.
        var screen=Native.WindowsHost.WindowScreen(this);dialog.MaxHeight=screen.Work.Height/screen.Scale-24;
        var frame=new Border {Child=panel,BorderThickness=new Thickness(1),Focusable=true,FocusVisualStyle=null};
        KeyboardNavigation.SetIsTabStop(frame,false);ReleaseFocusOnEmptyClick(dialog,()=>frame);
        frame.SetResourceReference(Border.BackgroundProperty,"SettingsSurface");frame.SetResourceReference(Border.BorderBrushProperty,"SettingsBorder");dialog.Content=frame;
        dialog.PreviewKeyDown+=(_,e)=>{if(e.Key==Key.Escape){dialog.Close();e.Handled=true;}};
        dialog.Loaded+=(_,_)=>{if(adding)id.Focus();else fields[values[0].Name].Focus();};
        return dialog;
    }
    private static void WindowChromeVisible(UIElement element)=>System.Windows.Shell.WindowChrome.SetIsHitTestVisibleInChrome(element,true);
    private sealed class PriceTextColumn : DataGridTextColumn
    {
        protected override FrameworkElement GenerateElement(DataGridCell cell, object dataItem)
        {
            var label = new BrowserLabel { Style = ElementStyle };
            if (Binding != null) BindingOperations.SetBinding(label, TextBlock.TextProperty, Binding);
            return label;
        }
    }

}
