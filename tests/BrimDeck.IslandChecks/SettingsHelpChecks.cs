using System.IO;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using BrimDeck;
using BrimDeck.Core;

// dotnet run -c Release --project tests/BrimDeck.IslandChecks -- settings-help [folder]
// The descriptions the settings' info marks (ⓘ) show (HelpBubble): how words with the names of settings in them are read (LinkedText),
// that a description's plain words carry none of the marks, where the names lead, that the pop-up is drawn as the tooltip it took the
// place of, that a name changes only its color and is hit where it is drawn, and what the keys do. Without a window on screen: the
// pop-up itself is never opened, its frame is laid out in a window of the check's own. With a folder it draws the descriptions there.
internal static partial class SettingsSwitchChecks
{
    private static readonly (string Chinese, string English) LineOpensHelp = (
        "选择胶囊或刘海后，指示条先展开为胶囊或刘海，单击它再打开面板。避让规则选择“显示为指示条”时，这项设置同样生效。",
        "With Capsule or Notch, the indicator first opens into it, and a click on that opens the panel. This also applies when a rule under Making room is set to As indicator.");

    public static int RunHelp(string[] args)
    {
        _ = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
        string? folder = args.FirstOrDefault();
        var data = Directory.CreateTempSubdirectory("brim-help-").FullName;
        try
        {
            CheckLinkedText(); CheckHelpWay();
            // The tooltips' style of App.xaml, which the settings' own is based on: read into an App that is never started.
            var styles = (App)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(App)); styles.InitializeComponent();
            foreach (var key in new[] { "BrimDeckToolTip", "FontPanel", "PanelPrimary", "PanelToolTip", "PanelToolTipBorder", "PanelR6" }) if (styles.Resources.Contains(key)) Application.Current.Resources[key] = styles.Resources[key];
            Check(Application.Current.Resources["BrimDeckToolTip"] is Style, "The tooltips' style was not found.");
            foreach (var language in new[] { "zh-CN", "en-US" })
            {
                Loc.Use(language); var app = ReasonsApp(data); app.Settings.Style = CompactStyle.Line;
                CheckHelpWords(app); CheckHelpLooks(app, folder);
            }
            CheckHelpKeys();
            Console.WriteLine("settings-help: ok");
            return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
        finally { try { Directory.Delete(data, true); } catch (IOException) { } }
    }

    // ---- Words with names in them
    private static void CheckLinkedText()
    {
        static string Names(LinkedText text) => string.Join(",", text.Names.Select(name => $"{name.At}+{name.Length}>{name.Row ?? "-"}"));
        static void Reads(string written, string text, string names)
        {
            LinkedText read = written;
            Check(read.Text == text && Names(read) == names, $"\"{written}\" reads \"{read.Text}\" with {Names(read)}, not \"{text}\" with {names}.");
        }
        Reads("", "", "");
        Reads("没有名称的说明。", "没有名称的说明。", "");
        Reads("[名称]", "名称", "0+2>-");
        Reads("[名称|row]", "名称", "0+2>row");
        // Where a name stands counts the words as they read, without the marks before it.
        Reads("前[甲]中[乙|b-1]后", "前甲中乙后", "1+1>-,3+1>b-1");
        Reads("A [Making room|rule-maximized] B", "A Making room B", "2+11>rule-maximized");
        // Not a name: nothing between the brackets, no row after the bar, a second bar, a bracket alone.
        foreach (string plain in new[] { "[]", "[名称|]", "[|row]", "[甲|乙|丙]", "[名称", "名称]" }) Reads(plain, plain, "");
        // Any other pair of brackets is a name, also where the words mean the brackets themselves (the mail's “[图片]”): so a
        // description is read for names only where it is written as one with names.
        Reads("用“[图片]”标出", "用“图片”标出", "2+2>-");
        // Of brackets inside brackets the innermost pair is the name.
        Reads("[[名称]]", "[名称]", "1+2>-");
        Check((LinkedText?)(string?)null is null, "No words read as some.");
        var after = ((LinkedText)"[甲|a]乙").After("前：");
        Check(after.Text == "前：甲乙" && Names(after) == "2+1>a", $"Words put before a name leave it at {Names(after)} in \"{after.Text}\".");
        // A row's name put in whole, whatever characters it has.
        var with = LinkedText.With("需要先开启“{0}”", "[名称|x]");
        Check(with.Text == "需要先开启“[名称|x]”" && Names(with) == "6+6>-", $"A name with brackets of its own reads \"{with.Text}\" with {Names(with)}.");

        // A description is plain words unless it is written as one with names; either way HelpText gives the words alone.
        var plainRow = new RowSpec("a", "A").Help("用“[图片]”标出图片位置。");
        Check(plainRow.HelpText!() == "用“[图片]”标出图片位置。" && plainRow.HelpLinks is null, "A plain description lost its brackets or got names.");
        var linkedRow = new RowSpec("b", "B").LinkedHelp("见[名称|row]。");
        Check(linkedRow.HelpText!() == "见名称。" && Names(linkedRow.HelpLinks!()) == "1+2>row" && linkedRow.HelpLinks!().Text == "见名称。", $"A description with a name reads \"{linkedRow.HelpText!()}\".");
    }

    // ---- The way of the pointer from a mark to its pop-up
    private static void CheckHelpWay()
    {
        var mark = new Rect(100, 100, 24, 24); var below = new Rect(98, 130, 300, 40); var above = new Rect(98, 50, 300, 40);
        void Is(bool expected, Rect bubble, double x, double y, string where) =>
            Check(HelpBubble.Within(mark, bubble, new Point(x, y)) == expected, $"A pointer {where} ({x}, {y}) {(expected ? "left" : "stayed on")} the description.");
        Is(true, below, 110, 110, "on the mark"); Is(true, below, 300, 150, "on the pop-up"); Is(true, below, 110, 127, "between the mark and the pop-up");
        // Half way down, the way reaches half way from the mark's sides to the pop-up's: from 99 to 261.
        Is(true, below, 260, 127, "inside the way's right side"); Is(false, below, 262, 127, "outside the way's right side"); Is(false, below, 98.5, 127, "outside the way's left side");
        Is(false, below, 110, 99, "above the mark"); Is(false, below, 97, 150, "beside the pop-up"); Is(false, below, 110, 171, "below the pop-up"); Is(false, below, 200, 110, "beside the mark");
        // The pop-up above the mark, where there is no room below.
        Is(true, above, 110, 95, "between the pop-up above and the mark"); Is(true, above, 250, 95, "inside the way to the pop-up above"); Is(false, above, 300, 95, "outside the way to the pop-up above");
        // Edge to edge there is no way between them, and beside the mark none either.
        Is(true, new Rect(98, 124, 300, 40), 110, 124, "on the shared edge"); Is(false, new Rect(200, 100, 100, 24), 150, 110, "between a mark and a pop-up beside it");
    }

    private static HelpBubble Bubble(SettingsWindow window, bool popup)
    {
        if (popup) return (HelpBubble)typeof(SettingsWindow).GetProperty("HelpShown", Fields)!.GetValue(window)!;
        var write = typeof(SettingsWindow).GetMethods(Fields).Single(method => method.Name == "Write" && method.GetParameters() is [{ } line, { } words, _] && line.ParameterType == typeof(TextBlock) && words.ParameterType == typeof(LinkedText));
        var palette = (SettingsPalette)typeof(SettingsWindow).GetField("_palette", Fields)!.GetValue(window)!;
        return new HelpBubble(() => palette, (line, words) => write.Invoke(window, [line, words, null]), window: false);
    }
    private static FrameworkElement HelpMarkOf(ReasonsWindow shown, string row) => Tree(shown.Drawn(row).Element).OfType<FrameworkElement>().Single(element => element.GetType().Name == "HelpMark");
    [GeneratedRegex(@"\[[^\[\]|]+\|[^\[\]|]+\]")] private static partial Regex NameWithRow();

    // ---- What the descriptions say, and where their names lead
    private static void CheckHelpWords(App app)
    {
        using var shown = new ReasonsWindow(app); var window = shown.Window; var wrong = new List<string>(); int linked = 0, plain = 0;
        _ = ((IEnumerable<RowSpec>)Call(window, "Everything")!).ToList();
        foreach (var row in shown.Rows.Values.ToList())
        {
            if (row.HelpText is not { } help) continue;
            string text = help();
            if (row.HelpLinks is not { } links)
            {
                plain++;
                // Words written for a row of their own, but shown as they are written.
                if (NameWithRow().IsMatch(text)) wrong.Add($"{row.Id}: \"{text}\" names a row and is not a description with names");
                continue;
            }
            linked++; var words = links();
            if (words.Text != text) wrong.Add($"{row.Id}: the search and a screen reader have \"{text}\", the pop-up \"{words.Text}\"");
            if (text.IndexOfAny(['[', ']', '|']) >= 0) wrong.Add($"{row.Id}: \"{text}\" keeps the marks of a name");
            if (words.Names.Length == 0) wrong.Add($"{row.Id}: \"{text}\" names nothing");
            foreach (var name in words.Names) if (name.Row is not { } to || !shown.Rows.ContainsKey(to)) wrong.Add($"{row.Id}: \"{text.Substring(name.At, name.Length)}\" leads nowhere");
        }
        Check(wrong.Count == 0, string.Join(Environment.NewLine, wrong));
        Check(plain > 100 && linked >= 1, $"Only {plain} plain descriptions and {linked} with names were found.");

        // The indicator's row, whose description names the rules for making room.
        string said = Loc.IsEnglish ? LineOpensHelp.English : LineOpensHelp.Chinese, named = Loc.IsEnglish ? "Making room" : "避让规则";
        var opens = shown.Rows["lineOpens"]; var its = opens.HelpLinks!();
        Check(opens.HelpText!() == said, $"The indicator's description reads \"{opens.HelpText!()}\".");
        Check(its.Names is [{ Row: "rule-maximized" } only] && said.Substring(only.At, only.Length) == named, "The indicator's description does not name the rules for making room.");
        // What the search matches and shows is the words alone.
        var found = window.Find(Loc.IsEnglish ? "Indicator opens" : "指示条展开为").Select(hit => hit.Thing).FirstOrDefault(thing => thing.Help?.Invoke().Contains(said, StringComparison.Ordinal) == true);
        Check(found is not null, "A search for the indicator's row does not find its description.");

        shown.Go(new(SettingsPage.Look, Row: "lineOpens")); shown.Unmark();
        var mark = HelpMarkOf(shown, "lineOpens");
        Check(AutomationProperties.GetHelpText(mark) == said, $"A screen reader is told \"{AutomationProperties.GetHelpText(mark)}\" about the indicator's row.");
        Check(AutomationProperties.GetName(mark) == (Loc.IsEnglish ? "About Indicator opens" : "指示条展开为说明"), $"The mark is named \"{AutomationProperties.GetName(mark)}\".");

        // The window's own pop-up, filled as it is when the mark is pointed at; it is not opened.
        var bubble = Bubble(window, popup: true); bubble.Fill(its, null);
        string all = string.Concat(bubble.Words.Inlines.Select(inline => inline is Hyperlink one ? Words(one) : ((Run)inline).Text));
        Check(all == said, $"The pop-up reads \"{all}\".");
        Check(bubble.Links is [var link] && Words(link) == named && AutomationProperties.GetName(link) == named, "The pop-up does not show the name as one link, named as it reads.");
        var start = window.Place; var target = shown.Rows["rule-maximized"];
        bubble.Links[0].DoClick(); shown.Settle();
        Check(window.Place == new SettingsPlace(target.Page, target.Section, target.Sub), $"The name led to {window.Place}.");
        Check(shown.Marked is [var marked] && marked == shown.Drawn("rule-maximized").Element, "The row the name leads to is not the one marked.");
        Call(window, "Travel", -1); shown.Settle();
        Check(window.Place.Page == start.Page && window.Place.Sub == start.Sub, $"Back from the name leads to {window.Place}, not {start}.");

        // A description without a name is the words alone, with nothing to click.
        var other = shown.Rows.Values.First(row => row.HelpText is not null && row.HelpLinks is null);
        bubble.Fill(new LinkedText(other.HelpText!()), null);
        Check(bubble.Links.Count == 0 && bubble.Words.Text == other.HelpText!() && !bubble.Words.Inlines.OfType<Hyperlink>().Any(), "A plain description came with a link.");
    }

    // ---- How they are drawn
    // An element laid out as the window's content is, in a window of its own that is never shown.
    private sealed class HelpStage : IDisposable
    {
        public readonly FrameworkElement Root; private readonly HwndSource _source; private readonly double _scale;
        public HelpStage(SettingsWindow window, FrameworkElement root, double scale)
        {
            Root = root; _scale = scale;
            root.Resources = window.Resources; root.UseLayoutRounding = true; root.HorizontalAlignment = HorizontalAlignment.Left; root.VerticalAlignment = VerticalAlignment.Top;
            if (root is not Control) TextElement.SetFontFamily(root, window.FontFamily);
            TextOptions.SetTextFormattingMode(root, TextFormattingMode.Ideal);
            _source = new HwndSource(new HwndSourceParameters("settings-help") { WindowStyle = unchecked((int)0x80000000), ExtendedWindowStyle = 0x08000080, PositionX = -20000, PositionY = -20000, Width = 1200, Height = 800 }) { RootVisual = root };
            // Twice: the scale reaches only what the root holds when it is set, and a template's elements are made by the first layout.
            Lay(); Lay();
        }
        public void Lay()
        {
            VisualTreeHelper.SetRootDpi(Root, new DpiScale(_scale + .01, _scale + .01)); VisualTreeHelper.SetRootDpi(Root, new DpiScale(_scale, _scale));
            // A frame keeps the pen it first drew its line with, as wide as the scale of that moment made it (the screen's own, before
            // the check's was set): it makes a new one for a new thickness.
            foreach (var frame in Tree(Root).OfType<Border>()) { var line = frame.BorderThickness; frame.BorderThickness = new Thickness(line.Left + 1); frame.BorderThickness = line; }
            foreach (var element in Tree(Root).OfType<UIElement>()) { element.InvalidateMeasure(); element.InvalidateVisual(); }
            for (int i = 0; i < 3; i++) { Root.UpdateLayout(); Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.ContextIdle, () => { }); }
            Pump(350); Root.UpdateLayout();
        }
        // The picture with the root's own margin around it, in device pixels.
        public (int Width, int Height, byte[] Pixels, RenderTargetBitmap Picture) Draw()
        {
            var margin = Root.Margin;
            int width = (int)Math.Ceiling((Root.ActualWidth + margin.Left + margin.Right) * _scale), height = (int)Math.Ceiling((Root.ActualHeight + margin.Top + margin.Bottom) * _scale);
            var picture = new RenderTargetBitmap(width, height, 96 * _scale, 96 * _scale, PixelFormats.Pbgra32); picture.Render(Root);
            var pixels = new byte[width * height * 4]; picture.CopyPixels(pixels, width * 4, 0);
            return (width, height, pixels, picture);
        }
        public void Dispose() => _source.Dispose();
    }

    private static void CheckHelpLooks(App app, string? folder)
    {
        string said = Loc.IsEnglish ? LineOpensHelp.English : LineOpensHelp.Chinese, language = Loc.IsEnglish ? "en" : "zh"; var wrong = new List<string>();
        foreach (var theme in new[] { SettingsTheme.Light, SettingsTheme.Dark })
        {
            app.Settings.Theme = theme; using var shown = new ReasonsWindow(app); var window = shown.Window; _ = ((IEnumerable<RowSpec>)Call(window, "Everything")!).ToList();
            var words = shown.Rows["lineOpens"].HelpLinks!(); FontFamily font; using (BrimDeck.Fonts.Plain()) font = BrimDeck.Fonts.Panel;
            foreach (double scale in new[] { 1, 1.25, 1.5, 2 })
            {
                string at = $"{language} {theme} {scale}x";
                // The tooltip these descriptions were, with the same words.
                var tip = new ToolTip { Content = new BrowserLabel { TextWrapping = TextWrapping.Wrap, MaxWidth = 320, Text = said }, FontFamily = font };
                (int Width, int Height, byte[] Pixels, RenderTargetBitmap Picture) old, plain, linked, under;
                using (var stage = new HelpStage(window, tip, scale)) old = stage.Draw();
                var bubble = Bubble(window, popup: false);
                using var own = new HelpStage(window, bubble.Frame, scale);
                bubble.Fill(new LinkedText(said), font); own.Lay(); plain = own.Draw(); var size = bubble.Frame.RenderSize;
                bubble.Fill(words, font); own.Lay(); linked = own.Draw();
                if (folder is not null) { Directory.CreateDirectory(folder); Save(old.Picture, "tooltip"); Save(plain.Picture, "plain"); Save(linked.Picture, "linked"); }
                void Save(BitmapSource picture, string name) { var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(picture)); using var file = File.Create(Path.Combine(folder!, $"help-{language}-{(theme == SettingsTheme.Dark ? "dark" : "light")}-{scale:0.##}x-{name}.png")); encoder.Save(file); }

                // Without a name it is the tooltip, pixel for pixel.
                if ((old.Width, old.Height) != (plain.Width, plain.Height)) { wrong.Add($"{at}: the pop-up is {plain.Width}×{plain.Height} pixels, the tooltip was {old.Width}×{old.Height}"); continue; }
                int differ = Differ(old.Pixels, plain.Pixels, old.Width).Count;
                if (differ > 0) wrong.Add($"{at}: {differ} pixels of the pop-up are not the tooltip's");

                // With a name: as large, the lines broken at the same places, and nothing drawn differently but the name and, by less
                // than a pixel, the letters after it in its line (a name is a run of its own, which Latin letters are spaced within).
                if (bubble.Frame.RenderSize != size) { wrong.Add($"{at}: with a name the pop-up is {bubble.Frame.RenderSize}, without {size}"); continue; }
                if (bubble.Links is not [var link]) { wrong.Add($"{at}: {bubble.Links.Count} links"); continue; }
                var changed = Differ(plain.Pixels, linked.Pixels, plain.Width);
                if (changed.Count == 0) { wrong.Add($"{at}: the name is drawn as the words around it"); continue; }
                // The name's place in the words as they are laid out, and what was drawn differently, both in the label's DIPs.
                Rect first = link.ContentStart.GetCharacterRect(LogicalDirection.Forward), last = link.ContentEnd.GetCharacterRect(LogicalDirection.Backward);
                if (Math.Abs(first.Top - last.Top) > .5) { wrong.Add($"{at}: the name is broken over two lines"); continue; }
                var laid = new Rect(first.TopLeft, last.BottomRight);
                var origin = bubble.Words.TranslatePoint(new Point(), bubble.Frame) + (Vector)new Point(bubble.Frame.Margin.Left, bubble.Frame.Margin.Top);
                Rect Box(List<(int X, int Y)> points) => new(new Point(points.Min(p => p.X) / scale - origin.X, points.Min(p => p.Y) / scale - origin.Y), new Point((points.Max(p => p.X) + 1) / scale - origin.X, (points.Max(p => p.Y) + 1) / scale - origin.Y));
                Rect all = Box(changed), room = laid; room.Inflate(1.5, 1.5);
                if (all.Top < room.Top || all.Bottom > room.Bottom || all.Left < room.Left) wrong.Add($"{at}: words before the name or in another line are drawn differently ({all}, the name at {laid})");
                // The name as drawn: what changed up to where it ends.
                var named = changed.Where(p => (p.X + 1) / scale - origin.X <= room.Right).ToList();
                if (named.Count == 0) { wrong.Add($"{at}: nothing changed at the name's place {laid}"); continue; }
                var drawn = Box(named);
                // In the link's color: nearer to it than to the color of the words or of the frame.
                var palette = new SettingsPalette(theme == SettingsTheme.Dark);
                Color ink = (Color)ColorConverter.ConvertFromString(palette.Link), text = (Color)ColorConverter.ConvertFromString(palette.Primary), ground = (Color)ColorConverter.ConvertFromString(palette.Popup);
                int inked = named.Count(p => Away(linked.Pixels, linked.Width, p, ink) is var far && far < Away(linked.Pixels, linked.Width, p, text) && far < Away(linked.Pixels, linked.Width, p, ground));
                if (inked < 8) wrong.Add($"{at}: only {inked} pixels of the name are in the link's color");
                if (drawn.Width < laid.Width * .8) wrong.Add($"{at}: only {drawn.Width:0.#} of the name's {laid.Width:0.#} DIPs changed color");
                // A click anywhere on the name as drawn is the link's; one on the words beside it is not.
                bool Hits(Point point) => bubble.Words.InputHitTest(point) is DependencyObject hit && (hit is Hyperlink || hit is FrameworkContentElement { Parent: Hyperlink });
                double middle = drawn.Top + drawn.Height / 2;
                // From side to side by its place: the first letter's edge is smoothed into the pixel before it.
                foreach (var point in new[] { new Point(laid.Left + .5, middle), new Point(drawn.Left + drawn.Width / 2, middle), new Point(laid.Right - .5, middle), new Point(drawn.Left + drawn.Width / 2, drawn.Top + .5), new Point(drawn.Left + drawn.Width / 2, drawn.Bottom - .5) })
                    if (!Hits(point)) wrong.Add($"{at}: a click at {point} on the name as drawn ({drawn}, laid out at {laid}) is not the link's");
                foreach (var point in new[] { new Point(laid.Left - 4, middle), new Point(laid.Right + 4, middle) })
                    if (Hits(point)) wrong.Add($"{at}: a click at {point} beside the name ({laid}) is the link's");
                // Underlined, as under the pointer or with the focus, it is as large.
                link.TextDecorations = TextDecorations.Underline; own.Lay(); under = own.Draw();
                if (bubble.Frame.RenderSize != size) wrong.Add($"{at}: underlined the pop-up is {bubble.Frame.RenderSize}, not {size}");
                if (folder is not null) Save(under.Picture, "linked-underlined");
            }
        }
        Check(wrong.Count == 0, string.Join(Environment.NewLine, wrong));

        static List<(int X, int Y)> Differ(byte[] a, byte[] b, int width)
        {
            var points = new List<(int, int)>();
            for (int i = 0; i < a.Length; i += 4) if (a[i] != b[i] || a[i + 1] != b[i + 1] || a[i + 2] != b[i + 2] || a[i + 3] != b[i + 3]) points.Add((i / 4 % width, i / 4 / width));
            return points;
        }
        static double Away(byte[] pixels, int width, (int X, int Y) point, Color color)
        {
            int i = (point.Y * width + point.X) * 4;
            return Math.Abs(pixels[i] - color.B) + Math.Abs(pixels[i + 1] - color.G) + Math.Abs(pixels[i + 2] - color.R);
        }
    }

    // ---- The keys
    // On a window far off every screen, with the frame inside the mark in place of the pop-up, so that what happens in it passes
    // through the mark as it does from a pop-up: Tab goes from the mark through the names and on, Esc closes, Enter opens a name, and
    // the description goes with the focus.
    private static void CheckHelpKeys()
    {
        var clicked = new List<string>();
        void Write(TextBlock line, LinkedText words)
        {
            line.Inlines.Clear(); int from = 0;
            foreach (var name in words.Names)
            {
                line.Inlines.Add(new Run(words.Text[from..name.At]));
                var link = new Hyperlink(new Run(words.Text.Substring(name.At, name.Length))); link.Click += (_, _) => clicked.Add(name.Row!); line.Inlines.Add(link);
                from = name.At + name.Length;
            }
            line.Inlines.Add(new Run(words.Text[from..]));
        }
        var bubble = new HelpBubble(() => new SettingsPalette(false), Write, window: false);
        Border Mark() => new() { Focusable = true, Width = 24, Height = 24, Background = Brushes.Transparent };
        var before = new TextBox { Width = 80 }; var mark = Mark(); var bare = Mark(); var after = new TextBox { Width = 80 };
        var inside = new Border { Child = bubble.Frame }; KeyboardNavigation.SetTabNavigation(inside, KeyboardNavigationMode.None);
        mark.Width = double.NaN; mark.Height = double.NaN; mark.Child = inside;
        var content = new StackPanel(); foreach (var child in new UIElement[] { before, mark, after, bare }) content.Children.Add(child);
        bubble.Attach(mark, () => (LinkedText)"甲[乙|one]丙[丁|two]", null); bubble.Attach(bare, () => new LinkedText("没有名称"), null);
        var window = new Window { Content = content, Width = 420, Height = 320, Left = -20000, Top = -20000, ShowActivated = false, ShowInTaskbar = false, WindowStyle = WindowStyle.None };
        try
        {
            window.Show();
            if (!mark.Focus() || !mark.IsKeyboardFocused) { Console.WriteLine("settings-help: the keys were not checked, no window here takes the keyboard"); return; }
            bool Press(IInputElement on, Key key, bool down = false)
            {
                var args = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(window)!, 0, key) { RoutedEvent = down ? Keyboard.KeyDownEvent : Keyboard.PreviewKeyDownEvent };
                on.RaiseEvent(args); return args.Handled;
            }
            Check(bubble.ShownFor(mark) && bubble.Links.Count == 2, "The focus on a mark does not show its description.");
            Check(Press(mark, Key.Tab) && bubble.Links[0].IsKeyboardFocused && bubble.ShownFor(mark), "Tab on the mark does not go to the first name.");
            Check(Press(bubble.Links[0], Key.Tab) && bubble.Links[1].IsKeyboardFocused && bubble.ShownFor(mark), "Tab on a name does not go to the next.");
            Check(Press(bubble.Links[1], Key.Tab) && after.IsKeyboardFocused && bubble.Mark is null, "Tab on the last name does not go on to what follows the mark, or the description stayed.");
            mark.Focus(); Press(mark, Key.Tab);
            Check(Press(bubble.Links[0], Key.Escape) && mark.IsKeyboardFocused && bubble.Mark is null, "Esc on a name does not close the description and give the focus back to the mark.");
            Check(!Press(mark, Key.Tab), "Tab on a mark whose description is closed is kept from going on.");
            after.Focus(); mark.Focus();
            Check(bubble.ShownFor(mark) && Press(mark, Key.Escape) && bubble.Mark is null && mark.IsKeyboardFocused, "Esc on the mark does not close its description.");
            after.Focus(); mark.Focus(); Press(mark, Key.Tab);
            Check(Press(bubble.Links[0], Key.Enter, down: true) && clicked is ["one"] && bubble.Mark is null, $"Enter on a name opened {string.Join(", ", clicked)} or left the description open.");
            mark.Focus(); after.Focus();
            Check(bubble.Mark is null, "The description stayed after the focus left its mark.");
            bare.Focus();
            Check(bubble.ShownFor(bare) && bubble.Links.Count == 0 && bubble.Words.Text == "没有名称" && !Press(bare, Key.Tab), "A description without a name keeps Tab, or does not show.");
            mark.Focus();
            Check(bubble.ShownFor(mark) && bubble.Links.Count == 2, "The focus on the next mark does not change the description to its own.");
        }
        finally { window.Close(); }
    }
}
