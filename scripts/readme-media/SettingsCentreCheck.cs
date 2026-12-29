using System.Collections;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using BrimDeck;
using BrimDeck.Core;
using BrimDeck.Core.Mail;

namespace ReadmeMedia;

// Whether what stands in the settings window's controls is centred in them, measured on the pixels drawn: every page and the pages
// below, the lists of the drop-down buttons, and a page of the styles that only dialogs and menus use, at rest, under the pointer,
// pressed and with the keyboard's focus. Runs only when named (settings-centres), in one language and theme; the scales in
// BRIMDECK_CENTRE_SCALES ("1,1.25,1.5" unless set), the pages in BRIMDECK_CENTRE_PAGES (their names; all unless set).
//
// A text is measured as the collapsed row's is (CompactLineChecks): by what its kind goes by (CompactText.Sample: a few full Chinese
// characters, all ten digits, capitals), drawn alone in its font, size and scale where the text was drawn, and where its own letters came
// out in the picture is compared with that. Of a mark all that is drawn counts. In a control one line high each part is measured against the
// middle of the control's box, and marks also against the words beside them; in a taller one only marks against their words. In a row of the
// page, a heading or a line of a table, each text, mark and control is measured against the middle of the line they stand in. A control
// as wide as its content is measured from side to side too. Words that stand on a plain fill and are drawn in grayscale all the same,
// blurred beside the others, are found as well (gray). Everything measured goes to centres.csv; what is further off than the limits below
// fails the check.
internal sealed partial class Renderer
{
    // In device pixels, as in the collapsed row. Letters stand on whole pixels and a box can be an odd number of them higher: half a pixel.
    private const double CentreText = CompactText.Tolerance, CentreMark = CompactText.Tolerance, CentreBetween = CompactText.Tolerance;
    // How far a text's own letters may lie from its kind's sample: a capital hardly, a Chinese character reaches less high or low than a full one.
    private const double CentreLetters = .6, CentreChinese = 1.6;
    // From side to side the letters' own side bearings count too, in DIPs.
    private const double CentreSides = 1.25;

    private sealed record Centred(string Place, string State, double Scale, string Style, string Name, string Part, string Kind, double Off, double Limit)
    {
        public bool Bad => Math.Abs(Off) > Limit;
    }
    private readonly List<Centred> _centred = [];
    private string? _centrePictures;

    private async Task SettingsCentres()
    {
        _settings.Animations = false; SettingsWindowData(); _settings.AgendaHolidayRegions = ["", "US", "CN"];
        // One that is not signed in, which says so at the right of its row.
        if (!_settings.Apps.Any(app => app.QuotaSource == ProviderId.Muse)) _settings.AddColumn(new AppEntry { QuotaSource = ProviderId.Muse, UsageSource = ProviderCatalog.UsageBeside(ProviderId.Muse), LoginRevision = Guid.NewGuid() });
        _centrePictures = Environment.GetEnvironmentVariable("BRIMDECK_CENTRE_PICTURES");
        var scales = (Environment.GetEnvironmentVariable("BRIMDECK_CENTRE_SCALES") ?? "1,1.25,1.5").Split(',').Select(text => double.Parse(text, CultureInfo.InvariantCulture)).ToList();
        var pages = Environment.GetEnvironmentVariable("BRIMDECK_CENTRE_PAGES")?.Split(',');
        var themes = (Environment.GetEnvironmentVariable("BRIMDECK_CENTRE_THEMES") ?? "light,dark").Split(',');
        foreach (double scale in scales)
            foreach (string theme in themes)
            {
                _settings.Theme = theme == "dark" ? SettingsTheme.Dark : SettingsTheme.Light;
                await CentresOf(scale, theme, pages);
            }
        var text = new StringBuilder("place,state,scale,style,name,part,kind,off,limit,bad\n");
        foreach (var one in _centred) text.AppendLine(CultureInfo.InvariantCulture, $"{Csv(one.Place)},{one.State},{one.Scale},{one.Style},{Csv(one.Name)},{Csv(one.Part)},{one.Kind},{one.Off:0.00},{one.Limit:0.00},{(one.Bad ? 1 : 0)}");
        File.WriteAllText(System.IO.Path.Combine(output, "centres.csv"), text.ToString(), new UTF8Encoding(true));
        var bad = _centred.Where(one => one.Bad).ToList();
        foreach (var group in bad.GroupBy(one => (one.Style, one.Kind)).OrderByDescending(group => group.Count()))
        {
            var worst = group.MaxBy(one => Math.Abs(one.Off))!;
            Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"OFF {group.Key.Style} {group.Key.Kind}: {group.Count()} measured beyond the limit, worst {worst.Off:0.00} at {worst.Scale:0.##}x in {worst.Place} ({worst.State}) \"{worst.Name}\" {worst.Part}"));
        }
        Console.WriteLine($"settings-centres: {_centred.Count} measured, {bad.Count} beyond the limit");
        if (_centred.Count == 0 || bad.Count > 0) throw new InvalidOperationException("What stands in the settings' controls is not centred.");
        static string Csv(string text) => "\"" + text.Replace("\"", "\"\"").Replace("\n", " ") + "\"";
    }

    private async Task CentresOf(double scale, string theme, string[]? only)
    {
        const double width = 1040; double height = 780;
        var window = new SettingsWindow(app);
        var root = window.RootVisual; var resources = window.Resources; window.Content = null; root.Resources = resources;
        System.Windows.Documents.TextElement.SetFontFamily(root, window.FontFamily);
        // What the window hands down to its content.
        root.UseLayoutRounding = true; root.SnapsToDevicePixels = true; TextOptions.SetTextFormattingMode(root, TextFormattingMode.Ideal);
        // A window of its own that is never shown: some of the content places itself once it is loaded.
        using var source = new HwndSource(new HwndSourceParameters("settings-centres") { WindowStyle = unchecked((int)0x80000000), ExtendedWindowStyle = 0x08000080, PositionX = -20000, PositionY = -20000, Width = (int)width, Height = 9000 }) { RootVisual = root };
        // Reaches only what the window holds when it is called, so what was built since is laid out at the scale from here on too.
        void Rescale() { VisualTreeHelper.SetRootDpi(root, new DpiScale(scale + .01, scale + .01)); VisualTreeHelper.SetRootDpi(root, new DpiScale(scale, scale)); Again(root); }
        // Most elements keep the layout they had for another scale until something asks them for a new one.
        static void Again(DependencyObject parent) { for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++) { var child = VisualTreeHelper.GetChild(parent, i); (child as UIElement)?.InvalidateMeasure(); Again(child); } }
        void Lay() { root.Measure(new Size(width, height)); root.Arrange(new Rect(0, 0, width, height)); root.UpdateLayout(); }
        var scroll = (ScrollViewer)Program.Field(window, "_scroll")!; var layer = (Canvas)Program.Field(window, "_sourceLayer")!;
        var styles = new Dictionary<Style, string>(ReferenceEqualityComparer.Instance);
        void Name(ResourceDictionary dictionary) { foreach (var key in dictionary.Keys) if (key is string text && dictionary[key] is Style style) styles.TryAdd(style, text); foreach (var merged in dictionary.MergedDictionaries) Name(merged); }
        Name(resources);

        // Some of the content moves itself after a layout, which asks for another: until two pictures are the same. Measured at once then,
        // before anything can move again.
        async Task Rested(Action<CentrePicture> measure)
        {
            CentrePicture? before = null;
            for (int i = 0; ; i++)
            {
                Lay(); await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.ApplicationIdle); Lay();
                var now = new CentrePicture(root, width, height, scale);
                if (before is not null && now.Same(before) || i == 8) { measure(now); return; }
                before = now;
            }
        }

        async Task Measure(string place, FrameworkElement from, bool frame)
        {
            Rescale(); Lay(); await Settle();
            foreach (string state in new[] { "rest", "hover", "pressed", "focus" })
            {
                var set = new List<(DependencyObject, DependencyPropertyKey)>();
                if (state != "rest") { SetState(from, state, set); }
                await Rested(picture =>
                {
                    MeasureControls(place + " " + theme, state, picture, from, root, styles);
                    if (state is "rest" or "hover") MeasureLines(place + " " + theme, state, picture, from, root);
                    MeasureGray(place + " " + theme, state, picture, from, root, styles);
                    if (frame && state is "rest" or "hover") MeasureTitle(place + " " + theme, state, picture, (Panel)Program.Field(window, "_head")!, root);
                    if (state is "rest" or "hover" && _centrePictures is not null) // Last: writing a file lets the window lay itself out again.
                        picture.Save(System.IO.Path.Combine(output, $"{place.Replace('/', '-')}-{theme}-{scale * 100:0}{(Loc.IsEnglish ? "-en" : "")}{(state == "hover" ? "-hover" : "")}.png"));
                });
                foreach (var (element, key) in set) element.ClearValue(key);
            }
            Lay(); await Settle();
        }

        // Choosing another of a segmented control's options leaves them all where they are, as wide as they were, and their words as sharp; so does
        // switching the control off.
        async Task SegmentsStay()
        {
            var content = (Panel)Program.Field(window, "_content")!;
            foreach (string[] names in new[] { new[] { "刘海", "胶囊", "指示条" }, ["屏幕边缘", "任务栏边缘"], ["Notch", "Capsule", "Indicator"] })
            {
                var made = (System.Runtime.CompilerServices.ITuple)typeof(SettingsWindow).GetMethods(Program.Any).Single(method => method.Name == "Segments").MakeGenericMethod(typeof(int))
                    .Invoke(window, ["Segments", names.Select((name, i) => (i, name)).ToArray(), (Action<int>)(_ => { })])!;
                var element = (FrameworkElement)made[0]!; var show = (Action<object?>)made[1]!; element.HorizontalAlignment = HorizontalAlignment.Left; content.Children.Clear(); content.Children.Add(element); Lay(); await Settle(); Rescale(); Lay();
                List<Rect>? before = null;
                void Look(string state, CentrePicture picture)
                {
                    var now = Under<RadioButton>(element).Select(option => option.TransformToAncestor(root).TransformBounds(new Rect(option.RenderSize))).ToList();
                    if (before is not null) _centred.Add(new("Segments " + theme, state, scale, "SettingsSegment", names[0], "all", "moves", now.Zip(before, (a, b) => Math.Max(Math.Abs(a.X - b.X), Math.Abs(a.Width - b.Width))).Max() * scale, .01));
                    before = now; if (_centrePictures is not null) picture.Save(System.IO.Path.Combine(output, $"Segments-{names[0]}-{state}-{theme}-{scale * 100:0}.png"));
                    MeasureControls("Segments " + theme, state, picture, element, root, styles); MeasureGray("Segments " + theme, state, picture, element, root, styles);
                }
                for (int i = 0; i < names.Length; i++) { show(i); Lay(); await Settle(); await Rested(picture => Look("chosen" + i, picture)); }
                element.IsEnabled = false; element.Opacity = .42; Lay(); await Settle(); await Rested(picture => Look("off", picture));
            }
        }

        // A dialog's or a pop-up's content by itself on a page, with the fonts and colours it has in its own window.
        async Task Alone(string place, FrameworkElement shown, Window? dialog, double wide)
        {
            height = 1200; var content = (Panel)Program.Field(window, "_content")!; content.Children.Clear();
            var host = new Border { Child = shown, Width = wide, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 8, 0, 8), UseLayoutRounding = dialog?.UseLayoutRounding ?? false, SnapsToDevicePixels = dialog?.SnapsToDevicePixels ?? false };
            if (dialog is not null)
            {
                host.Resources = dialog.Resources; host.Background = dialog.Background; TextOptions.SetTextFormattingMode(host, TextOptions.GetTextFormattingMode(dialog));
                System.Windows.Documents.TextElement.SetFontFamily(host, dialog.FontFamily); System.Windows.Documents.TextElement.SetForeground(host, dialog.Foreground); System.Windows.Documents.TextElement.SetFontSize(host, dialog.FontSize);
            }
            content.Children.Add(host); Lay(); await Settle(); Lay(); await Measure(place.Replace(' ', '_'), host, frame: false);
        }

        foreach (DictionaryEntry entry in (IDictionary)Program.Field(window, "_pages")!)
        {
            if (only is not null && !only.Contains(entry.Key.ToString())) continue;
            var subs = ((IEnumerable)Program.GetProperty(entry.Value!, "Subs")!).Cast<object>().Select(sub => (string?)Program.GetProperty(sub, "Id")).Prepend(null).ToList();
            foreach (string? sub in subs)
            {
                string place = entry.Key + (sub is null ? "" : "/" + new string([.. sub.Select(c => char.IsLetterOrDigit(c) || c == '.' ? c : '_')]));
                height = 780; window.Go(new((BrimDeck.SettingsPage)entry.Key, null, sub)); Lay(); await Settle();
                Program.Call(window, "RefreshRows", []); Lay();
                height = Math.Min(8000, height + scroll.ScrollableHeight + 2); Lay(); await Settle(); Lay();
                await Measure(place, root, frame: true);
                // What the drop-down buttons and one of the colour buttons open: a list in the window, or a pop-up, which is taken in place of
                // being opened and laid on the page once all of them have been asked for.
                int index = 0; var popups = new List<Popup>(); PopupMotion.Taken = taken => { if (taken is Popup popup) popups.Add(popup); };
                var opening = Under<Button>(root).Where(button => button.IsVisible && !Cut(button, root)).ToList();
                foreach (var select in opening.Where(button => button.GetType().Name == "DropDownButton").Concat(opening.Where(button => button.Style == resources["SettingsColorButton"]).Take(1)))
                {
                    int had = popups.Count; if (index == 3 && popups.Count == 6) break;
                    select.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); Lay();
                    if (popups.Count > had) continue;
                    await Settle(); Lay();
                    if (index < 3 && layer.Children.OfType<Border>().LastOrDefault(border => border.Child is not null) is { } list) await Measure($"{place} list {++index}", list, frame: false);
                    (Program.GetProperty(select, "CloseMenu") as Action)?.Invoke(); Lay();
                }
                PopupMotion.Taken = null;
                foreach (var popup in popups.Take(6))
                    if (popup.Child is FrameworkElement shown) { popup.Child = null; await Alone($"{place} popup {popups.IndexOf(popup) + 1}", shown, null, double.NaN); }
            }
        }
        if (only is null || only.Contains("Dialogs"))
        {
            // A dialog belongs to a window, which has to have a handle for that; it does not show for it.
            new WindowInteropHelper(window).EnsureHandle(); window.Go(new(BrimDeck.SettingsPage.General)); Lay(); await Settle();
            var asked = new List<(string Name, Window? Dialog, FrameworkElement? Menu)>(); string now = "";
            OwnerModal.Taken = dialog => asked.Add((now, dialog, null)); PopupMotion.Taken = menu => asked.Add((now, null, menu));
            void Ask(string name, Action open) { now = name; int had = asked.Count; open(); if (asked.Count == had) Console.WriteLine("settings-centres: nothing opened for " + name); }
            object? Call(string name, params object?[] arguments)
            {
                foreach (var method in typeof(SettingsWindow).GetMethods(Program.Any).Where(method => method.Name == name && method.GetParameters().Length >= arguments.Length))
                {
                    var parameters = method.GetParameters(); if (parameters.Skip(arguments.Length).Any(parameter => !parameter.HasDefaultValue)) continue;
                    if (arguments.Where((argument, i) => argument is not null && !parameters[i].ParameterType.IsInstanceOfType(argument)).Any()) continue;
                    return method.Invoke(method.IsStatic ? null : window, [.. arguments, .. parameters.Skip(arguments.Length).Select(parameter => parameter.DefaultValue)]);
                }
                throw new InvalidOperationException("There is no " + name + " in the settings window.");
            }
            try
            {
                Ask("mail", () => Call("ShowMailDialog", [null])); foreach (string preset in new[] { "qq", "gmail" }) if (MailProviders.All.FirstOrDefault(one => one.Id.Contains(preset, StringComparison.OrdinalIgnoreCase)) is { } provider) Ask("mail " + preset, () => Call("ShowMailDialog", null, provider));
                foreach (string name in new[] { "PickNoticeApps", "PickPrograms", "AddToPathByHand", "ShowAddCity", "ShowHeFengDialog", "ShowReleaseNotes", "ShowUpdateDialog" }) Ask(name, () => Call(name));
                Ask("phrase", () => Call("EditPhrase", [null])); Ask("price", () => ((Window)Call("CreatePriceEditor", [null])!).ShowModal()); Ask("connect", () => window.ConnectToolDialog().ShowModal());
                Ask("move data", () => Call("ChangeData", [null])); Ask("move failed", () => Call("ShowMoveFailed", new DataMoveResult { Reason = "", File = "C:/Data/settings.json" }));
                Ask("confirm", () => Call("Confirm", Loc.T("删除主题", "Delete theme"), Loc.T("删除后无法恢复。", "This cannot be undone."), Loc.T("删除", "Delete")));
                foreach (var action in Enum.GetValues<NeteaseControlAction>()) Ask("netease " + action, () => new NeteaseControlWindow(_settings.Theme, action).ShowModal());
                Ask("netease file", () => new NeteaseFileControlWindow(_settings.Theme).ShowModal()); Ask("kugou", () => new KugouControlWindow(_settings.Theme).ShowModal());
                Ask("wechat", () => ChatReadWindow.WeChat(_settings.Theme).ShowModal()); Ask("dingtalk", () => ChatReadWindow.DingTalk(_settings.Theme).ShowModal());
                Ask("profile menu", () => Call("NewProfileMenu", new Button()));
                Ask("app menu", () =>
                {
                    var menu = (ContextMenu)Call("AppMenu", new Button())!; menu.Items.Add(Call("AppMenuItem", "Photoshop", "Photoshop.exe", "", (Action)(() => { }))); menu.Items.Add(Call("AppMenuItem", "记事本", "notepad.exe", "", (Action)(() => { })));
                    Call("AddBrowseItem", menu, Loc.T("选择应用", "Choose an app"), (Action<string>)(_ => { })); PopupMotion.Open(menu);
                });
            }
            finally { OwnerModal.Taken = null; PopupMotion.Taken = null; }
            await Settle();
            foreach (var (name, dialog, menu) in asked)
            {
                if (dialog is { Content: FrameworkElement inside }) { dialog.Content = null; dialog.Owner = null; await Alone("Dialog " + name, inside, dialog, double.IsFinite(dialog.Width) ? dialog.Width : 440); }
                else if (menu is ContextMenu { Items: var items } from)
                {
                    var column = new StackPanel { UseLayoutRounding = from.UseLayoutRounding, SnapsToDevicePixels = from.SnapsToDevicePixels, Resources = from.Resources, Background = (Brush)from.Resources["MenuSurface"] }; var all = items.Cast<FrameworkElement>().ToList(); items.Clear();
                    foreach (var item in all) column.Children.Add(item); await Alone("Menu " + name, column, null, 300);
                }
            }
        }
        if (only is null || only.Contains("Styles"))
        {
            height = 1600; var content = (Panel)Program.Field(window, "_content")!; window.Go(new(BrimDeck.SettingsPage.About)); Lay(); await Settle(); Lay(); await Settle();
            content = (Panel)Program.Field(window, "_content")!; content.Children.Clear(); content.Children.Add(StylesPage(window)); Lay(); await Settle(); Lay();
            await Measure("Styles", content, frame: false);
            await SegmentsStay();
            // What is found for some words, in the list under the search field.
            ((TextBox)Program.Field(window, "_searchBox")!).Text = Loc.T("主题", "theme"); Lay(); await Settle(); Lay();
            if (Program.Field(window, "_hits") is FrameworkElement hits) await Measure("Search", hits, frame: false);
        }
        source.RootVisual = null;
        // One given a handle for the dialogs is left as it is: closing it would save the settings.
        if (new WindowInteropHelper(window).Handle != IntPtr.Zero) return;
        try { window.Close(); } catch (ArgumentOutOfRangeException) { }
    }

    // The styles of buttons, lists and marks that no page shows by itself, with short and long, Chinese, mixed and English words.
    private static StackPanel StylesPage(SettingsWindow window)
    {
        var page = new StackPanel(); string[] words = ["确定", "检查更新", "退出时清除", "跟随 Windows", "OK", "Export…", "Settings"];
        void Row(string style, Func<string, FrameworkElement> make)
        {
            var row = new WrapPanel { Margin = new Thickness(0, 6, 0, 6), Tag = style };
            foreach (string word in words) { var one = make(word); one.Margin = new Thickness(0, 0, 10, 0); one.VerticalAlignment = VerticalAlignment.Top; row.Children.Add(one); }
            page.Children.Add(row);
        }
        foreach (string style in new[] { "SettingsButton", "SettingsPrimaryButton", "SettingsDangerButton", "SettingsOutlineButton", "SettingsToastButton" })
        {
            Row(style, word => new Button { Style = (Style)window.FindResource(style), Content = word });
            Row(style, word => new Button { Style = (Style)window.FindResource(style), Content = word, FontSize = 12.5, MinHeight = 30, Padding = new Thickness(13, 0, 13, 0) });
        }
        var combo = new ComboBox { Style = (Style)window.FindResource("SettingsCombo") };
        Row("SettingsCombo", word => new ComboBox { Style = combo.Style, Height = 30, FontSize = 12.5, Width = 150, ItemsSource = new[] { word }, SelectedIndex = 0 });
        Row("SettingsCombo", word => new ComboBox { Style = combo.Style, Width = 130, ItemsSource = new[] { word }, SelectedIndex = 0 });
        Row("SettingsCombo", word => new ComboBox { Style = combo.Style, Height = 30, Width = 120, ItemsSource = new[] { word.Length < 4 ? "08:00" : word }, SelectedIndex = 0, HorizontalContentAlignment = HorizontalAlignment.Center });
        Row("ComboBoxItem", word => new ComboBoxItem { Style = combo.ItemContainerStyle, Content = word });
        Row("MenuEntry", word => (FrameworkElement)Program.Call(window, "MenuEntry", [typeof(string), typeof(string), typeof(bool), typeof(bool)], word, "note 注", true, word.Length > 4)!);
        Row("KeyCaps", word => new Button { Template = (ControlTemplate)typeof(SettingsWindow).GetField("HotkeyBoxTemplate", Program.Any)!.GetValue(null)!, Height = 30, MinWidth = 100, Padding = new Thickness(9, 0, 9, 0), Background = Brushes.Transparent,
            Content = (FrameworkElement)Program.Call(window, "KeyCaps", [typeof(string)], word.Length > 4 ? "Ctrl+Alt+Space" : word.Any(c => c > 127) ? "Alt+方向键" : "Win+B")! });
        object?[] frame = [window, Loc.T("删除主题", "Delete theme"), Loc.T("删除后无法恢复。", "This cannot be undone."), Loc.T("删除", "Delete"), true, null, (Action<bool>)(_ => { }), null];
        page.Children.Add((FrameworkElement)typeof(SettingsWindow).GetMethod("ConfirmFrame", Program.Any)!.Invoke(window, frame)!);
        page.Children.Add((FrameworkElement)Program.Call(window, "ReleaseSection", [typeof(ReleaseEntry), typeof(bool)], new ReleaseEntry("9.9.9", "- 1"), true)!); ((FrameworkElement)page.Children[^1]).Margin = new Thickness(0, 20, 0, 0);
        return page;
    }

    // The properties the styles' triggers go by are set as the mouse and the keyboard would set them.
    private static void SetState(DependencyObject from, string state, List<(DependencyObject, DependencyPropertyKey)> set)
    {
        static DependencyPropertyKey Key(Type owner, string name) => (DependencyPropertyKey)owner.GetField(name, Program.Any | BindingFlags.FlattenHierarchy)!.GetValue(null)!;
        void Set(DependencyObject element, Type owner, string name) { var key = Key(owner, name); element.SetValue(key, true); set.Add((element, key)); }
        foreach (var control in Under<Control>(from).ToList())
        {
            if (control is ComboBoxItem) { Set(control, typeof(ComboBoxItem), "IsHighlightedPropertyKey"); continue; }
            if (control is not (ButtonBase or ComboBox or TextBox)) continue;
            if (state == "focus") { Set(control, typeof(UIElement), "IsKeyboardFocusedPropertyKey"); continue; }
            Set(control, typeof(UIElement), "IsMouseOverPropertyKey");
            if (state == "pressed" && control is ButtonBase) Set(control, typeof(ButtonBase), "IsPressedPropertyKey");
        }
    }

    private static IEnumerable<T> Under<T>(DependencyObject root) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is UIElement { Visibility: not Visibility.Visible }) continue;
            if (child is T match) yield return match;
            foreach (var nested in Under<T>(child)) yield return nested;
        }
    }

    // What is drawn in a control: its words and its marks. A canvas, a picture, a handle of dots or an element that draws itself is one mark.
    private static List<FrameworkElement> Parts(DependencyObject root)
    {
        var parts = new List<FrameworkElement>();
        void Walk(DependencyObject parent)
        {
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
            {
                if (VisualTreeHelper.GetChild(parent, i) is not FrameworkElement { Visibility: Visibility.Visible, ActualWidth: > 0, ActualHeight: > 0, Opacity: > 0 } child) continue;
                if (child is TextBlock text) { if (text.Text.Trim().Length > 0) parts.Add(text); continue; }
                if (child.Effect is not null || child is TextBoxBase or PasswordBox) continue;
                if (child is Shape shape) { if (shape.Stroke is not null || shape.Fill is not null) parts.Add(shape); continue; }
                if (child is Canvas or Image or Viewbox or UniformGrid) { parts.Add(child); continue; }
                if (VisualTreeHelper.GetChildrenCount(child) == 0) { if (child is not Border && VisualTreeHelper.GetDrawing(child) is not null) parts.Add(child); continue; }
                // A control within a control is measured by itself.
                if (child is ButtonBase or ComboBox && !(root is ComboBox && (child as FrameworkElement).TemplatedParent == root)) continue;
                Walk(child);
            }
        }
        Walk(root);
        return parts;
    }

    private void MeasureTitle(string place, string state, CentrePicture picture, Panel head, FrameworkElement root)
    {
        var parts = head.Children.OfType<Button>().Where(button => DockPanel.GetDock(button) == Dock.Left).SelectMany(Parts).Concat(head.Children.Cast<FrameworkElement>().Where(child => child is Shape)).Concat(head.Children.Cast<FrameworkElement>().Where(child => child is not (Button or Shape)).SelectMany(Parts)).Where(part => part.IsVisible).ToList();
        Compare(place, state, picture, root, "Title", parts.OfType<TextBlock>().LastOrDefault()?.Text ?? "", null, parts, new Int32Rect(0, 0, picture.Width, picture.Height));
    }

    private void MeasureControls(string place, string state, CentrePicture picture, DependencyObject from, FrameworkElement root, Dictionary<Style, string> styles)
    {
        foreach (var control in Under<Control>(from).Prepend(from as Control).OfType<Control>().Where(control => control is ButtonBase or ComboBox or ComboBoxItem or MenuItem or TextBox { IsReadOnly: true }))
        {
            if (Cut(control, root) || !control.IsVisible || control.ActualWidth <= 0 || control.TemplatedParent is ComboBox or ScrollBar or Slider || control is RepeatButton { Style: null }) continue;
            string style = control.Style is { } own && styles.TryGetValue(own, out var name) ? name : control.GetType().Name;
            if (style is "SettingsToggle" or "SettingsTrack" or "SettingsScrollPage") continue;
            FrameworkElement box = Under<Border>(control).FirstOrDefault(border => border.Name is "Chrome" or "Selection" or "Item" && border.TemplatedParent == control) ?? (FrameworkElement)control;
            if (control is ComboBox) box = control;
            if (style is "SettingsCheck" or "SettingsRadio" or "SettingsOptionCard" or "SettingsAddCard" or "SettingsClockSwatch" or "SettingsColorButton") box = control;
            if (style == "SettingsCheck") box = Under<Grid>(control).First(line => line.Name == "Line"); // What its box and words share.
            if (control is not ComboBox && Under<Border>(box).Any(border => border.Name == "Chrome" && border.TemplatedParent != control)) continue;
            var parts = Parts(control);
            if (parts.Count == 0) continue;
            string called = System.Windows.Automation.AutomationProperties.GetName(control);
            if (called.Length == 0) called = parts.OfType<TextBlock>().FirstOrDefault()?.Text ?? "";
            // One without a fill or a frame has no box to be seen: only its marks go by its words.
            bool bare = style is "SettingsCrumb" or "SettingsTab" or "SettingsInlineLink" or "SettingsLink" or "SettingsCardName";
            Compare(place, state, picture, root, style, called, bare ? null : box, parts, picture.Pixels(box, root));
            if (!bare) Sides(place, state, picture, root, style, called, control, box, parts);
        }
        // Tags and counts: words in a rounded fill or frame of their own, outside of a control. A button in one is measured by itself.
        foreach (var tag in Under<Border>(from))
        {
            if (!Framed(tag) || !tag.IsVisible || Cut(tag, root)) continue;
            if (Within<Control>(tag, control => control is ButtonBase or ComboBoxItem)) continue;
            var parts = Parts(tag); if (parts.OfType<TextBlock>().FirstOrDefault() is not { } words) continue;
            Compare(place, state, picture, root, "Tag", words.Text, tag, parts, picture.Pixels(tag, root));
        }
    }

    private static bool Framed(Border tag) => tag.TemplatedParent is null && tag.CornerRadius.TopLeft > 0 && tag.ActualHeight is <= 34 and >= 10 && (tag.Background ?? tag.BorderBrush) is not null && tag.Child is not null;
    private static bool Within<T>(DependencyObject element, Func<T, bool> kind) where T : class
    {
        for (var up = VisualTreeHelper.GetParent(element); up is not null; up = VisualTreeHelper.GetParent(up)) if (up is T match && kind(match)) return true;
        return false;
    }
    // Whether what it scrolls in shows only a part of it.
    private static bool Cut(FrameworkElement element, Visual root)
    {
        var area = element.TransformToAncestor(root).TransformBounds(new Rect(element.RenderSize));
        for (var up = VisualTreeHelper.GetParent(element); up is not null && up != root; up = VisualTreeHelper.GetParent(up))
            if (up is ScrollContentPresenter view) { var shown = view.TransformToAncestor(root).TransformBounds(new Rect(view.RenderSize)); shown.Inflate(.6, .6); if (!shown.Contains(area)) return true; }
        return false;
    }

    private void Compare(string place, string state, CentrePicture picture, FrameworkElement root, string style, string name, FrameworkElement? box, List<FrameworkElement> parts, Int32Rect within)
    {
        double scale = picture.Scale;
        // The box's edge lines are no part of what stands in it.
        int edge = box is null ? 0 : (int)Math.Ceiling(1.5 * scale);
        var inside = new Int32Rect(within.X + edge, within.Y + edge, Math.Max(0, within.Width - 2 * edge), Math.Max(0, within.Height - 2 * edge));
        var measured = new List<(FrameworkElement Part, bool Text, (double A, double B) Middle, string Label)>();
        // How far a middle is from another, by the nearer of the two places it can be taken to be.
        static double From((double A, double B) one, double other) => Math.Abs(one.A - other) < Math.Abs(one.B - other) ? one.A - other : one.B - other;
        (double A, double B)? Letters(TextBlock text)
        {
            if (picture.Sample(text, root) is not { } at) return null;
            // A line under the words, as a link has under the pointer, is no part of them.
            if (!(state is "hover" or "pressed" && style is "SettingsInlineLink" or "SettingsCardName") && picture.Letters(text, root, inside) is { } own)
            {
                bool wide = text.Text.Any(c => CompactText.Wide(c));
                _centred.Add(new(place, state, scale, style, name, "T:" + text.Text, "letters", From(own, at), wide ? CentreChinese : CentreLetters));
            }
            return (at, at);
        }
        double Frame(FrameworkElement part) { var at = part.TransformToAncestor(root).TransformBounds(new Rect(part.RenderSize)); return (at.Top + at.Bottom) / 2 * scale; }
        foreach (var part in parts)
        {
            // The words of a field draw themselves; in Chinese all of them count.
            bool typed = part.GetType().Name == "InputInk"; if (typed && Loc.IsEnglish) continue;
            bool sign = part is TextBlock said && !said.Text.Any(char.IsLetterOrDigit); // A plus or an icon font's glyph goes by what it draws.
            var middle = part is TextBlock text && !sign ? Letters(text) : sign ? picture.Middle(picture.Pixels(part, root), inside) is { } glyph ? (glyph, glyph) : null : typed ? picture.Letters([picture.Pixels(part, root)], picture.Pixels(part, root), inside, wide: true)
                // An application's own icon goes by its frame: what it draws in there, and how palely at the edges, is not the window's.
                : part is Image ? (Frame(part), Frame(part)) : picture.Mark(part, root, inside, underlined: state is "hover" or "pressed" && style == "SettingsInlineLink") is { } own ? (own, own) : null;
            if (middle is { } at) measured.Add((part, part is TextBlock || typed, at, part is TextBlock words ? "T:" + words.Text : part.GetType().Name));
        }
        if (measured.Count == 0) return;
        bool line = box is not null && within.Height <= 46 * scale && measured.Max(one => one.Middle.A) - measured.Min(one => one.Middle.A) < 8 * scale;
        double centre = within.Y + within.Height / 2d;
        foreach (var (part, isText, middle, label) in measured)
        {
            if (line) _centred.Add(new(place, state, scale, style, name, label, isText ? "text" : "mark", From(middle, centre), isText ? CentreText : CentreMark));
            if (isText) continue;
            // A mark beside a name and the lines under it stands in the middle of them all.
            if (!line && box is not null && measured.Where(one => one.Text).Select(one => one.Middle.A).DefaultIfEmpty().Max() - measured.Where(one => one.Text).Select(one => one.Middle.A).DefaultIfEmpty().Min() > 8 * scale && Math.Abs(middle.A - centre) < 4 * scale)
            { _centred.Add(new(place, state, scale, style, name, label, "mark", From(middle, centre), CentreMark)); continue; }
            if (part is Image && !line) continue;
            // The words on the same line, the nearest first.
            var at = picture.Pixels(part, root);
            var beside = measured.Where(one => one.Text && Math.Abs(one.Middle.A - middle.A) < 7 * scale).OrderBy(one => { var other = picture.Pixels(one.Part, root); return Math.Max(other.X - at.X - at.Width, at.X - other.X - other.Width); }).FirstOrDefault();
            if (beside.Part is not null) _centred.Add(new(place, state, scale, style, name, label + " by " + beside.Label, "between", -From(beside.Middle, middle.A), CentreBetween));
        }
    }

    // What stands on one line outside of a control, wherever the page has such a line (a row, a heading, a line of a table): each text, mark
    // and control against the middle of the outermost line it is part of, and each help mark against the words before it.
    private void MeasureLines(string place, string state, CentrePicture picture, DependencyObject from, FrameworkElement root)
    {
        double scale = picture.Scale; const double highest = 58; var links = new[] { "SettingsInlineLink", "SettingsLink", "SettingsCrumb" }.Select(name => root.TryFindResource(name) as Style).ToList();
        double Middle(FrameworkElement element) { var at = element.TransformToAncestor(root).TransformBounds(new Rect(element.RenderSize)); return (at.Top + at.Bottom) / 2 * scale; }
        var whole = new Int32Rect(0, 0, picture.Width, picture.Height);
        static bool Shown(object child) => child is FrameworkElement { Visibility: Visibility.Visible, ActualHeight: > 0, ActualWidth: > 0, Opacity: > 0 };
        FrameworkElement? Line(FrameworkElement element)
        {
            FrameworkElement? line = null; if (element.VerticalAlignment is VerticalAlignment.Top or VerticalAlignment.Bottom && VisualTreeHelper.GetParent(element) is Grid or DockPanel or StackPanel) return null;
            for (var up = VisualTreeHelper.GetParent(element) as FrameworkElement; up is not null && up != from; up = VisualTreeHelper.GetParent(up) as FrameworkElement)
            {
                if (up is ScrollViewer or Viewbox or Canvas or ItemsControl or UniformGrid || up.ActualHeight > highest) break;
                if (up is Panel panel)
                {
                    int shown = panel.Children.Cast<UIElement>().Count(Shown);
                    if (shown > 1 && (panel is StackPanel { Orientation: Orientation.Vertical } or WrapPanel or Grid { RowDefinitions.Count: > 1 } || panel.GetType().Name == "StepLine")) break;
                    if (shown > 1 && panel is Grid or DockPanel or StackPanel) line = up;
                }
                if (up.VerticalAlignment is VerticalAlignment.Top or VerticalAlignment.Bottom && VisualTreeHelper.GetParent(up) is Grid or DockPanel) break;
            }
            return line;
        }
        string Name(FrameworkElement line) => Under<TextBlock>(line).FirstOrDefault(text => text.IsVisible && text.Opacity > 0)?.Text ?? "";
        void Add(FrameworkElement element, string part, string kind, double at) { if (Line(element) is { } line) _centred.Add(new(place, state, scale, "Line", Name(line), part, kind, at - Middle(line), CompactText.Tolerance)); }
        void Walk(DependencyObject parent)
        {
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
            {
                if (VisualTreeHelper.GetChild(parent, i) is not FrameworkElement child || !Shown(child) || Cut(child, root)) { if (VisualTreeHelper.GetChild(parent, i) is ScrollContentPresenter or ScrollViewer) Walk(VisualTreeHelper.GetChild(parent, i)); continue; }
                // Words in a fill or a frame go by that one's middle (MeasureControls), and it by the line's.
                if (child is Border tag && Framed(tag) && Parts(tag).OfType<TextBlock>().Any()) { Add(child, "Tag", "box", Middle(child)); continue; }
                if (child is TextBlock text)
                {
                    // A list's number is part of the line of text after it and stands on its baseline.
                    if (text.Text.Any(char.IsLetterOrDigit) && !System.Text.RegularExpressions.Regex.IsMatch(text.Text, @"^\d+\.$") && text.ActualHeight < text.FontSize * 2.2 && picture.Sample(text, root) is { } at) Add(text, "T:" + text.Text, "text", at);
                    continue;
                }
                if (child is ButtonBase or ComboBox or TextBoxBase) {
                    Add(child, child.GetType().Name, "box", Middle(child));
                    // Words without a fill or a frame around them stand in the row as its other words do.
                    if (child is Button { Style: { } style } && links.Contains(style)) foreach (var link in Under<TextBlock>(child)) if (picture.Sample(link, root) is { } words) Add(child, "T:" + link.Text, "text", words);
                    continue;
                }
                if (child is Shape or Image) { if ((child is Image ? Middle(child) : picture.Mark(child, root, whole)) is { } at) Add(child, child.GetType().Name, "mark", at); continue; }
                if (child.GetType().Name == "HelpMark" && ((Border)child).Child is FrameworkElement icon && picture.Mark(icon, root, whole) is { } mark)
                {
                    Add(child, "HelpMark", "mark", mark);
                    if (Under<TextBlock>(VisualTreeHelper.GetParent(child)).FirstOrDefault() is { } label && picture.Sample(label, root) is { } words) _centred.Add(new(place, state, scale, "HelpHeading", label.Text, "HelpMark by T:" + label.Text, "between", mark - words, CompactText.Tolerance));
                    continue;
                }
                if (child is Viewbox or Canvas or Popup) continue;
                Walk(child);
            }
        }
        Walk(from);
    }

    private void MeasureGray(string place, string state, CentrePicture picture, DependencyObject from, FrameworkElement root, Dictionary<Style, string> styles)
    {
        foreach (var label in Under<BrowserLabel>(from).Where(label => label.IsVisible && label.IsPainted && !label.Silent && label.Text.Trim().Length > 0 && !Cut(label, root)))
        {
            bool clear = false; string style = "";
            for (DependencyObject? up = label; up is not null; up = VisualTreeHelper.GetParent(up))
            {
                if (up is UIElement { Opacity: 0 }) clear = true;
                // A picture of the panel on a card is drawn as the panel is, or faintly on purpose.
                if (up is ContentPresenter { Name: "Preview" } || TextOptions.GetTextRenderingMode(up) == TextRenderingMode.Grayscale) clear = true;
                if (style.Length == 0 && up is Control control) style = control.Style is { } own && styles.TryGetValue(own, out var name) ? name : control.GetType().Name;
            }
            if (!clear) _centred.Add(new(place, state, picture.Scale, style, label.Text, "T:" + label.Text, "gray", label.OnGround ? 0 : 1, .5));
        }
        // Words WPF draws itself, unlike all the others.
        foreach (var text in Under<TextBlock>(from).Where(text => text is not BrowserLabel && text.IsVisible && text.Text.Any(char.IsLetterOrDigit) && text.FontFamily.Source.IndexOf("Icons", StringComparison.Ordinal) < 0 && !Cut(text, root)))
            _centred.Add(new(place, state, picture.Scale, "TextBlock", text.Text, "T:" + text.Text, "native", 1, .5));
    }

    private void Sides(string place, string state, CentrePicture picture, FrameworkElement root, string style, string name, Control control, FrameworkElement box, List<FrameworkElement> parts)
    {
        // A full-width bracket at an end is half empty by itself.
        if (parts.OfType<TextBlock>().Any(text => text.Text.Length > 0 && (text.Text[0] is '（' or '“' || text.Text[^1] is '）' or '”' or '。' or '：'))) return;
        // Content set at the left on purpose, or filling the control, has no room to share between its sides.
        if (control.HorizontalContentAlignment == HorizontalAlignment.Stretch || control is ComboBox or ComboBoxItem or MenuItem or CheckBox or TextBox or DataGridColumnHeader || style is "SettingsRadio" or "SettingsNav" or "SettingsHit" or "SettingsOptionCard" or "SettingsAddCard") return;
        var area = picture.Pixels(box, root); int edge = (int)Math.Ceiling(1.5 * picture.Scale);
        var inside = new Int32Rect(area.X + edge, area.Y + edge, Math.Max(0, area.Width - 2 * edge), Math.Max(0, area.Height - 2 * edge));
        double left = double.MaxValue, right = double.MinValue;
        foreach (var part in parts) if (picture.Span(picture.Pixels(part, root, part is TextBlock ? 1 : 2), inside, across: true) is { } span) { left = Math.Min(left, span.First); right = Math.Max(right, span.Last); }
        if (left > right) return;
        _centred.Add(new(place, state, picture.Scale, style, name, "all", "sides", ((left - area.X) - (area.X + area.Width - right)) / 2 / picture.Scale, CentreSides));
    }

    private sealed class CentrePicture
    {
        private readonly byte[] _bytes; private readonly BitmapSource _bitmap;
        public int Width { get; } public int Height { get; } public double Scale { get; }

        public CentrePicture(FrameworkElement root, double width, double height, double scale)
        {
            Scale = scale; Width = (int)Math.Round(width * scale); Height = (int)Math.Round(height * scale);
            var bitmap = new RenderTargetBitmap(Width, Height, 96 * scale, 96 * scale, PixelFormats.Pbgra32); bitmap.Render(root); bitmap.Freeze(); _bitmap = bitmap;
            _bytes = new byte[Width * Height * 4]; bitmap.CopyPixels(_bytes, Width * 4, 0);
        }
        public void Save(string path) { var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(_bitmap)); using var stream = File.Create(path); encoder.Save(stream); }

        public bool Same(CentrePicture other) => _bytes.AsSpan().SequenceEqual(other._bytes);

        public Int32Rect Pixels(FrameworkElement element, Visual root, int more = 0)
        {
            var at = element.TransformToAncestor(root).TransformBounds(new Rect(element.RenderSize));
            int x = (int)Math.Floor(at.X * Scale + .01) - more, y = (int)Math.Floor(at.Y * Scale + .01) - more;
            return new(x, y, (int)Math.Ceiling(at.Right * Scale - .01) + more - x, (int)Math.Ceiling(at.Bottom * Scale - .01) + more - y);
        }

        public double? Middle(Int32Rect area, Int32Rect inside) => Span(area, inside, across: false) is { } span ? (span.First + span.Last) / 2 : null;

        // The middle of a drawn mark: by its geometry, where the picture bears it out. The pixels alone put it up to a tenth of a pixel beside
        // the place, as the pale rows at its edges do not say exactly how much of them it covers.
        public double? Mark(FrameworkElement part, Visual root, Int32Rect inside, bool underlined = false)
        {
            if (Middle(Pixels(part, root, 2), inside) is not { } seen) return null;
            var bounds = VisualTreeHelper.GetDescendantBounds(part); if (bounds.IsEmpty) return seen;
            bounds = part.TransformToAncestor(root).TransformBounds(bounds); double at = (bounds.Top + bounds.Bottom) / 2 * Scale;
            if (part.Effect is not null) return at; // Its shadow is no part of it.
            // Round ends and corners reach as far past the lines at the top as at the bottom, which WPF's bounds do not say exactly.
            if (part is System.Windows.Shapes.Path { StrokeStartLineCap: PenLineCap.Round, StrokeEndLineCap: PenLineCap.Round, StrokeLineJoin: PenLineJoin.Round, Stretch: Stretch.None } drawn)
            { var lines = part.TransformToAncestor(root).TransformBounds(drawn.Data.Bounds); at = (lines.Top + lines.Bottom) / 2 * Scale; }
            if (underlined) return at;
            return Math.Abs(at - seen) < .3 ? at : seen;
        }

        // Where the middle of a text's first line is, by its kind's sample drawn at the same place on the screen's pixels.
        private static readonly Dictionary<(string, string, double, int, bool, TextFormattingMode, double, double, double, Color), double?> Samples = [];
        public double? Sample(TextBlock block, Visual root)
        {
            var kind = CompactText.Kind(block.Text); double line = double.IsFinite(block.LineHeight) ? block.LineHeight : double.NaN;
            // Other letters beside Chinese bring their font's line with them.
            string words = CompactText.Sample(kind) + (kind == InkKind.Wide && block.Text.Any(c => !CompactText.Wide(c)) ? "x" : "");
            double top = block.TransformToAncestor(root).Transform(new Point(0, block.Padding.Top)).Y * Scale, whole = Math.Floor(top + .01), part = Math.Max(0, Math.Round(top - whole, 2));
            var mode = TextOptions.GetTextFormattingMode(block); var color = (block.Foreground as SolidColorBrush)?.Color ?? Colors.Black; color.A = 255;
            var key = (words, block.FontFamily.Source, block.FontSize, block.FontWeight.ToOpenTypeWeight(), block.FontStyle == FontStyles.Italic, mode, line, Scale, part, color);
            if (!Samples.TryGetValue(key, out var middle)) Samples[key] = middle = Drawn(block, words, line, mode, part, color);
            return whole + middle;
        }
        private double? Drawn(TextBlock block, string words, double line, TextFormattingMode mode, double part, Color color)
        {
            var probe = new TextBlock { Text = words, FontFamily = block.FontFamily, FontSize = block.FontSize, FontWeight = block.FontWeight, FontStyle = block.FontStyle, FontStretch = block.FontStretch, TextWrapping = TextWrapping.NoWrap, Foreground = new SolidColorBrush(color), UseLayoutRounding = true };
            if (double.IsFinite(line)) { probe.LineHeight = line; probe.LineStackingStrategy = block.LineStackingStrategy; }
            TextOptions.SetTextFormattingMode(probe, mode); VisualTreeHelper.SetRootDpi(probe, new DpiScale(Scale, Scale));
            probe.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity)); probe.Arrange(new Rect(probe.DesiredSize));
            int width = (int)Math.Ceiling(probe.ActualWidth * Scale) + 2, height = (int)Math.Ceiling(probe.ActualHeight * Scale) + 3; bool pale = .2126 * color.R + .7152 * color.G + .0722 * color.B > 127;
            var visual = new DrawingVisual { Offset = new Vector(0, part / Scale) };
            using (var context = visual.RenderOpen())
            {
                context.DrawRectangle(pale ? Brushes.Black : Brushes.White, null, new Rect(-2, -2, width + 4, height + 4));
                if (VisualTreeHelper.GetDrawing(probe) is not { } drawing) return null;
                GlyphPaint.Copy(context, drawing, new PixelGrid(Scale, Scale, 0, part), new Point(), pale ? Colors.Black : Colors.White, false);
            }
            var bitmap = new RenderTargetBitmap(width, height, 96 * Scale, 96 * Scale, PixelFormats.Pbgra32); bitmap.Render(visual);
            var bytes = new byte[width * height * 4]; bitmap.CopyPixels(bytes, width * 4, 0); double under = pale ? 0 : 255;
            var rows = Enumerable.Range(1, height - 2).Select(y => Enumerable.Range(0, width).Max(x => { int i = (y * width + x) * 4; return Math.Abs(.2126 * bytes[i + 2] + .7152 * bytes[i + 1] + .0722 * bytes[i] - under); })).ToArray();
            double most = rows.Max(); if (most < 12) return null;
            int first = Array.FindIndex(rows, row => row > .05 * most), last = Array.FindLastIndex(rows, row => row > .05 * most);
            return 1 + (first + 1 - rows[first] / most + last + rows[last] / most) / 2;
        }

        // The middle of a text's first line, as the two places it can be taken to be. Chinese goes by all its characters: from the first row
        // drawn to the last, and with a row at either end that holds only the tips of a few strokes counted for as much of a row as its ink
        // is of a usual one's (the settings place their words by either, StepLine.Middle and InkCentredText.InkSpan). Other text goes by
        // the letters that stand from the line to the height of a capital.
        public (double A, double B)? Letters(TextBlock block, Visual root, Int32Rect inside)
        {
            var area = Pixels(block, root, 1); var to = block.TransformToAncestor(root); string all = block.Text;
            bool wide = all.Any(Wide); double? line = null; var letters = new List<Int32Rect>();
            for (var at = block.ContentStart; at is not null && at.CompareTo(block.ContentEnd) < 0; at = at.GetNextInsertionPosition(System.Windows.Documents.LogicalDirection.Forward))
            {
                if (at.GetPointerContext(System.Windows.Documents.LogicalDirection.Forward) != System.Windows.Documents.TextPointerContext.Text) { if (at.GetInsertionPosition(System.Windows.Documents.LogicalDirection.Forward) is { } next && next.CompareTo(at) > 0) at = next; else continue; }
                string run = at.GetTextInRun(System.Windows.Documents.LogicalDirection.Forward); if (run.Length == 0) continue;
                char c = run[0]; if (!(wide ? Wide(c) : c is >= 'A' and <= 'Z' and not ('Q' or 'J') or >= '0' and <= '9')) continue;
                var start = at.GetCharacterRect(System.Windows.Documents.LogicalDirection.Forward); var end = at.GetPositionAtOffset(1)?.GetCharacterRect(System.Windows.Documents.LogicalDirection.Backward) ?? start;
                if (start.IsEmpty || end.IsEmpty) continue;
                line ??= start.Y; if (Math.Abs(start.Y - line.Value) > 2) break;
                var here = to.TransformBounds(new Rect(start.X, start.Y, Math.Max(1, end.X - start.X), start.Height));
                int x = (int)Math.Round(here.X * Scale), y = Math.Max(area.Y, (int)Math.Floor(here.Y * Scale) - 1);
                letters.Add(new(x, y, Math.Max(1, (int)Math.Round(here.Right * Scale) - x), Math.Min(area.Y + area.Height, (int)Math.Ceiling(here.Bottom * Scale) + 1) - y));
            }
            return Letters(letters, area, inside, wide);
        }
        private static bool Wide(char c) => c is >= '⺀' and <= '鿿';

        public (double A, double B)? Letters(IEnumerable<Int32Rect> letters, Int32Rect area, Int32Rect inside, bool wide)
        {
            double under = Ground(area, inside); var rows = new SortedDictionary<int, (double Ink, double Peak)>();
            foreach (var letter in letters.Select(letter => Both(Both(letter, inside), new(0, 0, Width, Height))))
                for (int row = letter.Y; row < letter.Y + letter.Height; row++)
                    for (int column = letter.X; column < letter.X + letter.Width; column++)
                        if (Math.Abs(Light(column, row) - under) is > 6 and var ink) { var (sum, peak) = rows.GetValueOrDefault(row); rows[row] = (sum + ink, Math.Max(peak, ink)); }
            if (rows.Count < 3) return null;
            double most = rows.Values.Max(row => row.Peak); var drawn = rows.Where(row => row.Value.Peak >= .5 * most).Select(row => row.Key).ToList();
            double outline = (drawn[0] + drawn[^1] + 1) / 2d; if (!wide) return (outline, outline);
            double usual = rows.Values.Select(row => row.Ink).Order().ElementAt(rows.Count / 2), top = rows.Keys.First(), bottom = rows.Keys.Last() + 1;
            foreach (var (ink, _) in rows.Values) { if (ink >= usual) break; top += 1 - ink / usual; }
            foreach (var (ink, _) in rows.Values.Reverse()) { if (ink >= usual) break; bottom -= 1 - ink / usual; }
            return (outline, (top + bottom) / 2);
        }

        private static Int32Rect Both(Int32Rect a, Int32Rect b)
        {
            int x = Math.Max(a.X, b.X), y = Math.Max(a.Y, b.Y);
            return new(x, y, Math.Max(0, Math.Min(a.X + a.Width, b.X + b.Width) - x), Math.Max(0, Math.Min(a.Y + a.Height, b.Y + b.Height) - y));
        }
        private double Light(int x, int y) { int i = (y * Width + x) * 4; return .2126 * _bytes[i + 2] + .7152 * _bytes[i + 1] + .0722 * _bytes[i]; }
        // The commonest shade: what the ink lies on.
        private double Ground(Int32Rect area, Int32Rect inside)
        {
            var at = Both(Both(area, inside), new(0, 0, Width, Height)); var count = new int[256];
            for (int y = at.Y; y < at.Y + at.Height; y++) for (int x = at.X; x < at.X + at.Width; x++) count[(int)Light(x, y)]++;
            return Array.IndexOf(count, count.Max());
        }

        // The first and last row (across: column) of the ink; an edge row counts for as much as its strongest pixel is of the ink's.
        public (double First, double Last)? Span(Int32Rect area, Int32Rect inside, bool across)
        {
            var at = Both(Both(area, inside), new(0, 0, Width, Height)); if (at.Width <= 0 || at.Height <= 0) return null;
            double under = Ground(area, inside); int count = across ? at.Width : at.Height; var peaks = new double[count];
            for (int y = 0; y < at.Height; y++) for (int x = 0; x < at.Width; x++) { int i = across ? x : y; peaks[i] = Math.Max(peaks[i], Math.Abs(Light(at.X + x, at.Y + y) - under)); }
            double most = peaks.Max(); if (most < 12) return null;
            int first = Array.FindIndex(peaks, peak => peak > .1 * most), last = Array.FindLastIndex(peaks, peak => peak > .1 * most), from = across ? at.X : at.Y;
            return (from + first + 1 - peaks[first] / most, from + last + peaks[last] / most);
        }
    }
}
