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
                CheckHelpWords(app); CheckSectionHelp(app, folder); CheckHelpLooks(app, folder);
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
        // Words that change with what is set are asked each time, with and without the marks.
        string now = "甲"; var changing = new RowSpec("c", "C").LinkedHelp(() => $"{now}见[名称|row]。");
        Check(changing.HelpText!() == "甲见名称。" && Names(changing.HelpLinks!()) == "2+2>row", $"A changing description reads \"{changing.HelpText!()}\".");
        now = "乙丙";
        Check(changing.HelpText!() == "乙丙见名称。" && Names(changing.HelpLinks!()) == "3+2>row" && changing.HelpLinks!().Text == "乙丙见名称。", $"A changed description reads \"{changing.HelpText!()}\".");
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

        // Off them, the pointer is on its way to the pop-up within what the point it left them at and the pop-up span. That point
        // counts as a square of one pixel to each side, so the lines to the pop-up's corners start at the square's.
        void Heads(bool expected, Rect bubble, (double X, double Y) from, (double X, double Y) to, string what) =>
            Check(HelpBubble.Toward(new Point(from.X, from.Y), bubble, new Point(to.X, to.Y)) == expected, $"A pointer {what}, from ({from.X}, {from.Y}) at ({to.X}, {to.Y}), {(expected ? "is not" : "is")} on its way to the pop-up.");
        Heads(true, below, (112, 112), (112, 120), "straight down"); Heads(true, below, (112, 112), (130, 120), "down and across"); Heads(true, below, (112, 112), (111, 120), "down to the pop-up's left part");
        Heads(false, below, (112, 112), (130, 112), "along the mark's row"); Heads(false, below, (112, 112), (112, 105), "up"); Heads(false, below, (112, 112), (90, 112), "to the left");
        // The line to the far corner goes from (113, 111) to (398, 130): 99 across, it is 6.6 down, at 117.6.
        Heads(true, below, (112, 112), (212, 118), "under the line to the pop-up's far corner"); Heads(false, below, (112, 112), (212, 117), "over the line to the pop-up's far corner");
        // The line to the near corner goes from (111, 111) to (98, 130): 7 down, it is 4.8 to the left, at 106.2.
        Heads(false, below, (112, 112), (104, 118), "left of the line to the pop-up's near corner"); Heads(true, below, (112, 112), (108, 118), "right of the line to the pop-up's near corner");
        // Within the square, any way; beyond the pop-up, none.
        Heads(true, below, (112, 112), (113, 111), "at the square's corner"); Heads(false, below, (112, 112), (114, 111), "past the square's corner");
        Heads(false, below, (112, 112), (112, 171), "past the pop-up"); Heads(true, below, (112, 112), (112, 112), "where it was"); Heads(true, below, (112, 112), (300, 150), "on the pop-up");
        Heads(true, below, (200, 150), (250, 160), "inside the pop-up"); Heads(false, below, (200, 150), (200, 171), "out of the pop-up");
        // From beside the pop-up, level with it or with one of its edges.
        Heads(true, below, (50, 150), (80, 150), "level with the pop-up toward it"); Heads(false, below, (50, 150), (40, 150), "level with the pop-up away from it");
        Heads(true, below, (98, 100), (98, 120), "down along the line of the pop-up's left edge"); Heads(false, below, (98, 100), (96, 120), "left of the line of the pop-up's left edge");
        Heads(true, above, (112, 112), (130, 95), "up and across to the pop-up above"); Heads(false, above, (112, 112), (130, 120), "down from under the pop-up above");

        // The pointer's whole way through some points, pixel by pixel, as the pop-up follows it. Returns where the description went,
        // or null while it stays.
        static Point? Goes(Rect mark, Rect bubble, params (double X, double Y)[] way)
        {
            var left = new Point(way[0].X, way[0].Y);
            for (int part = 1; part < way.Length; part++)
            {
                var (from, to) = (way[part - 1], way[part]); int steps = (int)Math.Max(Math.Abs(to.X - from.X), Math.Abs(to.Y - from.Y));
                for (int step = 1; step <= steps; step++)
                {
                    // Whole pixels, as the pointer's place on the screen is.
                    var at = new Point(Math.Round(from.X + (to.X - from.X) * step / steps), Math.Round(from.Y + (to.Y - from.Y) * step / steps));
                    if (HelpBubble.Within(mark, bubble, at)) left = at;
                    else if (!HelpBubble.Toward(left, bubble, at)) return at;
                }
            }
            return null;
        }
        // The mark of "指示条展开为" at 150 % and its description, as they were measured: the name's middle lies at (77, 59).
        var icon = new Rect(0, 0, 23, 24); var words = new Rect(-2, 30, 339, 43);
        static double Off(Rect box, Point at) => Math.Max(Math.Max(box.Left - at.X, at.X - box.Right), Math.Max(box.Top - at.Y, at.Y - box.Bottom));
        void Stays(string what, params (double X, double Y)[] way) { var gone = Goes(icon, words, way); Check(gone is null, $"The description went at {gone} on the way {what}."); }
        // within: how far from the mark and the pop-up it goes at the latest, in pixels.
        void Leaves(string what, double within, params (double X, double Y)[] way)
        {
            var gone = Goes(icon, words, way);
            Check(gone is { } at && Math.Min(Off(icon, at), Off(words, at)) <= within, $"On the way {what} the description {(gone is null ? "stayed" : $"went only at {gone}")}.");
        }
        Stays("from the mark's middle to the name", (11, 12), (77, 59)); Stays("from the mark's corner to the pop-up's far end", (22, 1), (330, 70)); Stays("straight down", (11, 12), (11, 50)); Stays("down the left side", (1, 23), (0, 60));
        Stays("to the pop-up's far upper corner", (22, 12), (336, 31)); Stays("to the pop-up's near lower corner", (1, 12), (-1, 72)); Stays("back from the name to the mark", (77, 59), (11, 27), (11, 12));
        // Along the row, to what lies beside the mark, it goes a few pixels off the mark; up and to the left at once.
        Leaves("along the row", 20, (11, 12), (120, 12)); Leaves("to something beside the mark in its row", 40, (11, 12), (140, 16)); Leaves("up", 2, (11, 12), (11, -30)); Leaves("to the left", 2, (11, 12), (-40, 12));
        Check(Goes(icon, words, (11, 12), (120, 12)) == new Point(41, 12), $"Along the row the description went at {Goes(icon, words, (11, 12), (120, 12))}, not 18 pixels off the mark.");
        // Toward the pop-up and then down onto it, or away from it: at (60, 23) the line to the far corner lies at 17.6.
        Stays("beside the mark and then down", (20, 16), (60, 23), (60, 40));
        Check(Goes(icon, words, (20, 16), (60, 23), (60, 5)) == new Point(60, 17), $"A pointer that turned away beside the mark lost the description at {Goes(icon, words, (20, 16), (60, 23), (60, 5))}.");
        // Out of the pop-up anywhere but toward the mark. Above it, the way between the two is as high as the gap, 6 pixels.
        Leaves("out of the pop-up's lower edge", 2, (100, 50), (100, 90)); Leaves("out of the pop-up's side", 2, (300, 50), (360, 50)); Leaves("out of the pop-up's upper edge, away from the mark", 6, (200, 50), (200, 0));

        // Some of the mark shows in the scrolled part: more than a shared edge.
        var view = new Rect(0, 0, 400, 300);
        void Seen(bool expected, Rect box, string what) => Check(HelpBubble.Shows(box, view) == expected, $"A mark {what} {(expected ? "counts as out of" : "counts as in")} view.");
        Seen(true, new Rect(10, 10, 15, 15), "inside the view"); Seen(true, new Rect(10, 299, 15, 15), "one pixel inside the lower edge"); Seen(true, new Rect(-14, 10, 15, 15), "one pixel inside the left edge");
        Seen(false, new Rect(10, 300, 15, 15), "touching the lower edge from outside"); Seen(false, new Rect(10, -15, 15, 15), "touching the upper edge from outside"); Seen(false, new Rect(400, 10, 15, 15), "touching the right edge from outside");
        Seen(false, new Rect(10, 400, 15, 15), "below the view"); Seen(false, new Rect(10, 10, 0, 15), "of no width");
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

    // The descriptions of sections that name settings: each name leads to its row, and the mark after the section's title tells it.
    private static void CheckSectionHelp(App app, string? folder)
    {
        using var shown = new ReasonsWindow(app); var window = shown.Window; int linked = 0;
        _ = ((IEnumerable<RowSpec>)Call(window, "Everything")!).ToList();
        var pages = ((System.Collections.IDictionary)typeof(SettingsWindow).GetField("_pages", Fields)!.GetValue(window)!).Values.Cast<PageSpec>().ToList();
        var bubble = Bubble(window, popup: true);
        foreach (var (page, section) in pages.SelectMany(page => page.Sections.Select(section => (page, section))).Where(one => one.section.LinkedHelp is not null).ToList())
        {
            linked++; var words = section.LinkedHelp!(); string said = words.Text;
            Check(section.Help!() == said && said.IndexOfAny(['[', ']', '|']) < 0, $"{section.Title}: a screen reader has \"{section.Help!()}\", the pop-up \"{said}\".");
            shown.Go(new(page.Id, section.Id)); shown.Unmark();
            Check(Tree(shown.Root).OfType<FrameworkElement>().Any(element => element.GetType().Name == "HelpMark" && AutomationProperties.GetHelpText(element) == said), $"{section.Title}: no mark tells \"{said}\".");
            // The displays have a row only while there is something to choose.
            var there = words.Names.Where(name => shown.Rows.ContainsKey(name.Row!)).ToList();
            Check(words.Names.Except(there).All(name => name.Row == "display"), $"{section.Title}: \"{string.Join(", ", words.Names.Except(there).Select(name => name.Row))}\" lead nowhere.");
            for (int i = 0; i < there.Count; i++)
            {
                bubble.Fill(words, null); string name = said.Substring(there[i].At, there[i].Length); var target = shown.Rows[there[i].Row!];
                Check(bubble.Links.Count == there.Count && Words(bubble.Links[i]) == name, $"{section.Title}: link {i + 1} of {bubble.Links.Count} is not \"{name}\".");
                bubble.Links[i].DoClick(); shown.Settle();
                Check(window.Place.Page == target.Page && window.Place.Section == target.Section && window.Place.Sub == target.Sub, $"{section.Title}: \"{name}\" led to {window.Place}, not to {target.Page}/{target.Section}/{target.Sub}.");
                Console.WriteLine($"{section.Title}: {name} -> {target.Page}/{target.Section}/{target.Id}");
            }
            if (folder is null) continue;
            Directory.CreateDirectory(folder); FontFamily font; using (BrimDeck.Fonts.Plain()) font = BrimDeck.Fonts.Panel;
            var own = Bubble(window, popup: false); using var stage = new HelpStage(window, own.Frame, 2); own.Fill(words, font); stage.Lay();
            var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(stage.Draw().Picture)); using var file = File.Create(Path.Combine(folder, $"section-{(Loc.IsEnglish ? "en" : "zh")}-{section.Id}.png")); encoder.Save(file);
        }
        Check(linked >= 1, "No section's description names a setting.");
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

            // One pop-up for all marks: the words of a mark under the pointer take the place of those of the mark with the focus, which
            // come back as the pointer leaves, and Tab still reaches their names. No pointer is on this window, so a mark it has
            // "entered" is one it is off at once.
            void Hover(UIElement on, bool enter) => on.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, 0) { RoutedEvent = enter ? Mouse.MouseEnterEvent : Mouse.MouseLeaveEvent });
            void Rest() => Pump(HelpBubble.GraceTime + 200);
            Hover(bare, true);
            Check(bubble.ShownFor(bare) && mark.IsKeyboardFocused, "The pointer on another mark does not show that mark's description, or took the focus.");
            Hover(bare, false);
            Check(bubble.ShownFor(mark) && bubble.Links.Count == 2, "The description of the mark with the focus does not come back as the pointer leaves another mark.");
            Hover(bare, true);
            Check(Press(mark, Key.Tab) && bubble.ShownFor(mark) && bubble.Links[0].IsKeyboardFocused, "Tab on the mark with the focus skips its names while another mark's description shows.");
            Hover(bare, true);
            Check(bubble.ShownFor(bare) && mark.IsKeyboardFocused, "The pointer on another mark does not give the focus on a name back to its mark.");
            Hover(bare, false);
            Check(bubble.ShownFor(mark), "The description does not come back to a mark whose name had the focus.");
            // Esc sends the words away until the focus comes anew: the pointer brings them only while it is there.
            Press(mark, Key.Escape); Hover(bare, true); Hover(bare, false);
            Check(bubble.Mark is null && !Press(mark, Key.Tab) && bubble.Mark is null, "A description that Esc closed came back as the pointer left another mark, or for Tab.");
            Hover(mark, true);
            Check(bubble.ShownFor(mark), "The pointer does not show a description that Esc closed.");
            Hover(mark, false); Rest();
            Check(bubble.Mark is null, "A description that Esc closed stayed after the pointer left its mark.");
            // With a name, the focus keeps the words when the pointer leaves; without it they stay for a while and then go.
            after.Focus(); mark.Focus(); Hover(mark, true); Hover(mark, false); Rest();
            Check(bubble.ShownFor(mark), "The description of the mark with the focus went as the pointer left it.");
            after.Focus(); Hover(mark, true);
            Check(bubble.ShownFor(mark), "The pointer on a mark does not show its description.");
            Hover(mark, false);
            Check(bubble.ShownFor(mark), "A description with a name went at once as the pointer left its mark.");
            Pump(HelpBubble.GraceTime / 2);
            Check(bubble.ShownFor(mark), "A description with a name went before the time the pointer has to reach it ended.");
            Rest();
            Check(bubble.Mark is null, "A description with a name stayed after the time the pointer has to reach it.");
            // In that time the pointer comes back to the mark, or goes on to another one, whose words show at once.
            Hover(mark, true); Hover(mark, false); Hover(mark, true);
            Check(bubble.ShownFor(mark), "The description went as the pointer came back to its mark.");
            Hover(mark, false); Hover(bare, true);
            Check(bubble.ShownFor(bare) && bubble.Links.Count == 0, "The pointer on the next mark does not show that mark's description at once.");
            Hover(bare, false);
            Check(bubble.Mark is null, "A description without a name stayed after the pointer left its mark.");
            // Without a name, as a tooltip did: the words go as the pointer leaves, also from the mark with the focus.
            bare.Focus(); Hover(bare, true); Hover(bare, false);
            Check(bubble.Mark is null && bare.IsKeyboardFocused, "A description without a name stayed after the pointer left its mark.");
            Hover(bare, true); Check(bubble.ShownFor(bare), "The pointer does not show the description of the mark with the focus again."); Hover(bare, false);
            Check(bubble.Mark is null, "A description without a name came back to its own mark as the pointer left it.");
            // Shown for the focus alone, it goes as well when the pointer leaves the mark: a tooltip closed whenever it did.
            after.Focus(); bare.Focus();
            Check(bubble.ShownFor(bare), "The focus does not show a description without a name.");
            Hover(bare, false);
            Check(bubble.Mark is null && bare.IsKeyboardFocused, "A description without a name that the focus showed stayed after the pointer left its mark.");
            // Esc on the mark with the focus closes the words of the mark under the pointer too, and its own stay away.
            mark.Focus(); Hover(bare, true);
            Check(bubble.ShownFor(bare) && Press(mark, Key.Escape) && bubble.Mark is null, "Esc does not close the description of the mark under the pointer.");
            Hover(bare, false);
            Check(bubble.Mark is null, "The description of the mark with the focus came back after Esc.");
            // A turn of the wheel anywhere in the window closes them: the page scrolls.
            after.Focus(); mark.Focus();
            Check(bubble.ShownFor(mark), "The focus does not show the description again after Esc.");
            after.RaiseEvent(new MouseWheelEventArgs(Mouse.PrimaryDevice, 0, -120) { RoutedEvent = Mouse.PreviewMouseWheelEvent });
            Check(bubble.Mark is null && mark.IsKeyboardFocused, "The description stayed while the wheel turned.");
        }
        finally { window.Close(); }
    }
}
