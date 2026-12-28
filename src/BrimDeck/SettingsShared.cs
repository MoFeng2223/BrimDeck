using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using BrimDeck.Core;

namespace BrimDeck;

// Rows and frames that several pages share: what a row needs of its feature's switches, the size of a page of the panel, colors.
public sealed partial class SettingsWindow
{
    // A part's name as the feature switches list it.
    private static string FeatureName(CompactPart part) => part switch
    {
        CompactPart.Rings => Loc.T("AI 用量", "AI usage"), CompactPart.Music => Loc.T("音乐", "Music"), CompactPart.Equalizer => Loc.T("律动条", "Equalizer"),
        CompactPart.Monitor => Loc.T("系统监控", "System monitor"), CompactPart.Transfer => Loc.T("中转站", "Shelf"), CompactPart.Devices => Loc.T("设备电量", "Device batteries"),
        CompactPart.Weather => Loc.T("天气", "Weather"), CompactPart.Notices => Loc.T("通知", "Notices"), CompactPart.Agenda => Loc.T("计划", "Planner"), _ => Loc.T("时间", "Clock")
    };
    // The rows of the feature switches: "in.<CompactPart>" while collapsed, "page.<DeckPage>" while expanded.
    private static string InBar(CompactPart part) => "in." + part;
    private static string InPanel(DeckPage page) => "page." + page;
    // The row counts only while its feature shows on the collapsed island, or in the expanded panel.
    private static RowSpec NeedsBar(RowSpec row, CompactPart part) { row.Needs.Add(BarNeed(Features.All.First(feature => feature.Part == part))); return row; }
    private static RowSpec NeedsPanel(RowSpec row, DeckPage page) { row.Needs.Add(PanelNeed(Features.All.First(feature => feature.Page == page))); return row; }
    private static RowNeed BarNeed(Features.Feature feature) => new(feature.InPart, InBar(feature.Part), Loc.T($"需要先开启{FeatureName(feature.Part)}的“[收起时]”", $"Turn on {FeatureName(feature.Part)} for [Collapsed] first"));
    private static RowNeed PanelNeed(Features.Feature feature) => new(feature.InPanel!, InPanel(feature.Page!.Value), Loc.T($"需要先开启{FeatureName(feature.Part)}的“[展开时]”", $"Turn on {FeatureName(feature.Part)} for [Expanded] first"));
    // What switches on the feature a page sets up.
    private static RowNeed FeatureNeed(SettingsPage page) => Features.All.First(feature => feature.Settings == page) is { Page: not null } shown ? PanelNeed(shown) : BarNeed(Features.All.First(feature => feature.Settings == page));

    // ---- The size of a page of the panel ----
    // While a size is changed here, the panel expands and follows; a press elsewhere lets it go (SettingsPreview).
    private SectionSpec PanelSize(DeckPage page, string? more = null)
    {
        string more2 = more is null ? "" : "\n" + more;
        string[] words = [Loc.T("宽度", "width"), Loc.T("高度", "height"), "大小", "面板大小", "展开后的尺寸", "快捷尺寸", "size", "quick size"];
        void Preview() { if (!DeckPages.Shown(S, page)) return; _preview = true; _app.PreviewDeck.Preview(true); _app.PreviewDeck.SelectPage(page, remember: false); }
        RowSpec Side(string id, string title, Func<DeckSettings, double> get, Action<DeckSettings, double> set, double min, double max, Func<(double, double)>? limits = null) => NeedsPanel(new RowSpec(id, title)
        {
            Value = Bind(get, set), OptionText = now => $"{now:0.##} DIP",
            Control = row => KeepPreviewOn(ScaleControl(title, min, max, 10, "DIP", () => get(S), now => { SetRow(row, now); Preview(); }, limits))
        }, page).Words(words);
        string wide = Loc.T("宽度", "Width"), high = Loc.T("高度", "Height"); var rows = new List<RowSpec>();
        void Sides(string id, Func<DeckSettings, double> width, Action<DeckSettings, double> setWidth, Func<DeckSettings, double> height, Action<DeckSettings, double> setHeight, Func<(double, double)>? limits = null)
        { rows.Add(Side("w." + id, wide, width, setWidth, 440, 1200, limits)); rows.Add(Side("h." + id, high, height, setHeight, 140, 400)); }
        void Presets(Func<PanelSize, (double Width, double Height)> of, Func<DeckSettings, PanelSize?> now, Action<PanelSize>? chosen = null)
        {
            (PanelSize, string)[] sizes = [.. Enum.GetValues<PanelSize>().Select(size => (size, PanelSizes.Name(size)))]; string title = Loc.T("推荐尺寸", "Suggested size");
            rows.Insert(0, NeedsPanel(new RowSpec("size." + page, title)
            {
                OptionWords = [.. sizes.Select(size => size.Item2)],
                Control = _ =>
                {
                    var (segments, show) = Segments(title, sizes, size =>
                    {
                        if (chosen is not null) { chosen(size); RefreshRows(); }
                        else { var (width, height) = of(size); SetRows([(_rows["w." + page], width), (_rows["h." + page], height)]); }
                        Preview();
                    });
                    KeepPreview(segments); return new(segments, () => show(now(S)));
                }
            }, page).Covering("w." + page, "h." + page).Words(words));
        }
        Func<DeckSettings, PanelSize?> Matching(Func<PanelSize, (double, double)> of, Func<DeckSettings, (double, double)> size) => s => Enum.GetValues<PanelSize>().Cast<PanelSize?>().FirstOrDefault(one => of(one!.Value) == size(s));
        switch (page)
        {
            case DeckPage.Usage:
                Sides("Usage", s => s.Width, (s, v) => { s.Width = v; s.QuickSize = null; }, s => s.Height, (s, v) => { s.Height = v; s.QuickSize = null; }, () => (S.MinimumWidth, 1200));
                // The width never goes under what the applications shown need, so that is the default where it is the greater one.
                rows[0].Default(s => Math.Max(new DeckSettings().Width, s.MinimumWidth));
                // The chosen size is written once; removing or adding applications later leaves it untouched.
                Presets(size => S.PresetSize(size), s => s.QuickSize ?? s.CurrentPreset, size => { var (width, height) = S.PresetSize(size); Change(s => { s.Width = width; s.Height = height; s.QuickSize = size; }); });
                break;
            case DeckPage.Music:
                Sides("Music", s => s.MusicWidth, (s, v) => s.MusicWidth = v, s => s.MusicHeight, (s, v) => s.MusicHeight = v);
                Presets(MusicSizes.For, Matching(MusicSizes.For, s => (s.MusicWidth, s.MusicHeight))); break;
            case DeckPage.Monitor:
                Sides("Monitor", s => s.MonitorWidth, (s, v) => s.MonitorWidth = v, s => s.MonitorHeight, (s, v) => s.MonitorHeight = v);
                Presets(MonitorSizes.For, Matching(MonitorSizes.For, s => (s.MonitorWidth, s.MonitorHeight))); break;
            case DeckPage.Clipboard:
                Sides("Clipboard", s => s.ClipboardWidth, (s, v) => s.ClipboardWidth = v, s => s.ClipboardHeight, (s, v) => s.ClipboardHeight = v);
                Presets(ShelfSizes.For, Matching(ShelfSizes.For, s => (s.ClipboardWidth, s.ClipboardHeight))); break;
            case DeckPage.Devices: Sides("Devices", s => s.DevicesWidth, (s, v) => s.DevicesWidth = v, s => s.DevicesHeight, (s, v) => s.DevicesHeight = v); break;
            case DeckPage.Notices: Sides("Notices", s => s.NoticesWidth, (s, v) => s.NoticesWidth = v, s => s.NoticesHeight, (s, v) => s.NoticesHeight = v); break;
            case DeckPage.Agenda: Sides("Agenda", s => s.AgendaWidth, (s, v) => s.AgendaWidth = v, s => s.AgendaHeight, (s, v) => s.AgendaHeight = v); break;
            case DeckPage.Weather:
                // Each style keeps a size of its own; the rows of the style in use show.
                Sides("Weather", s => s.WeatherWidth, (s, v) => s.WeatherWidth = v, s => s.WeatherHeight, (s, v) => s.WeatherHeight = v);
                Sides("WeatherDot", s => s.WeatherDotWidth, (s, v) => s.WeatherDotWidth = v, s => s.WeatherDotHeight, (s, v) => s.WeatherDotHeight = v);
                foreach (var row in rows) { bool dot = row.Id.EndsWith("Dot", StringComparison.Ordinal); row.ShowIf(s => (s.Weather.Style == WeatherViewStyle.DotMatrix) == dot); }
                break;
        }
        return new()
        {
            Id = "size", Title = Loc.T("面板尺寸", "Panel size"), Words = words, Rows = rows,
            Help = () => Loc.T("展开后面板的大小。也可以把鼠标移到展开面板的左右两边、底边或底角，直接拖动调整。在这里调整时，面板会自动展开并跟随变化。",
                "The size of the expanded panel. You can also point at its sides, bottom edge or bottom corners and drag. While you change it here, the panel expands and follows.") + more2
        };
    }
    private static RowControl KeepPreviewOn(RowControl control) { KeepPreview(control.Element); return control; }

    // ---- Colors ----
    // A color as chosen: one of the names, and the color of Custom.
    internal sealed record PickedColor(ClockColor Color, string Custom = "");
    // The clock's kind of colors: the theme's (theme says how it looks here), the presets, a color of the user's and the cover's.
    private RowSpec ColorRow(string id, string title, ClockColor[] choices, Func<Brush> theme, Func<DeckSettings, ClockColor> get, Action<DeckSettings, ClockColor> set, Func<DeckSettings, string> custom, Action<DeckSettings, string> setCustom)
    {
        var value = Bind<PickedColor>(s => new(get(s), get(s) == ClockColor.Custom ? custom(s) : ""), (s, picked) => { set(s, picked.Color); if (picked.Color == ClockColor.Custom && picked.Custom.Length > 0) setCustom(s, picked.Custom); });
        Brush Fill(ClockColor color) => color switch
        {
            ClockColor.Custom => ClockFace.Fill([ClockFace.Parse(custom(S))]), ClockColor.Cover => ClockFace.Fill([SampleCover]), ClockColor.White => theme(), ClockColor.Gradient => ColorSwatchFill(color),
            _ => ClockFace.Fill([PanelTheme.Readable(ClockFace.Preset(color))])
        };
        return new(id, title)
        {
            Value = value, OptionText = now => ColorName(((PickedColor)now!).Color), OptionWords = [.. choices.Select(ColorName)],
            Control = row => Swatches(title, [.. choices.Select(color => new Swatch(color, ColorName(color), () => Fill(color),
                color == ClockColor.Custom ? () => Pencil(ClockFace.Parse(custom(S))) : color == ClockColor.Cover ? () => MusicVisuals.Icon("music", 13, UI.Brush(SwatchInk(SampleCover))) : null))],
                () => ((PickedColor)ValueOf(row)!).Color, color => SetRow(row, new PickedColor((ClockColor)color!, custom(S))),
                ClockColor.Custom, () => custom(S), ClockColors.DefaultCustom, picked => SetRow(row, new PickedColor(ClockColor.Custom, picked)))
        };
    }
    // Colors written as "#RRGGBB" (a choice may also be "" or a word, such as the application's color), and one of the user's own.
    // standard: what the picker starts from and goes back to.
    private RowSpec HexColorRow(string id, string title, (string Value, string Name, Func<Brush> Fill)[] choices, RowValue value, string standard)
    {
        bool Known(string now) => choices.Any(choice => string.Equals(choice.Value, now, StringComparison.OrdinalIgnoreCase));
        const string own = "own";
        return new(id, title)
        {
            Value = value, OptionText = now => choices.FirstOrDefault(choice => string.Equals(choice.Value, now as string ?? "", StringComparison.OrdinalIgnoreCase)).Name ?? now as string ?? "", OptionWords = [.. choices.Select(choice => choice.Name), Loc.T("自定义颜色", "Custom color")],
            Control = row =>
            {
                string Now() => ValueOf(row) as string ?? ""; string Own() => Now() is { Length: > 0 } now && !Known(now) ? now : standard;
                return Swatches(title, [.. choices.Select(choice => new Swatch(choice.Value, choice.Name, choice.Fill)), new Swatch(own, Loc.T("自定义颜色", "Custom color"), () => ClockFace.Fill([ClockFace.Parse(Own())]), () => Pencil(ClockFace.Parse(Own())))],
                    () => Known(Now()) ? choices.First(choice => string.Equals(choice.Value, Now(), StringComparison.OrdinalIgnoreCase)).Value : own, picked => { if (picked as string is { } hex and not own) SetRow(row, hex); else RefreshRows(); }, own, Own, standard, hex => SetRow(row, hex));
            }
        };
    }

    // Mark: drawn over the color, such as the pencil of the one that can be edited.
    private sealed record Swatch(object Value, string Name, Func<Brush> Fill, Func<FrameworkElement>? Mark = null);
    // Round colors in a line. The one named by custom also opens the color picker.
    private RowControl Swatches(string title, IReadOnlyList<Swatch> choices, Func<object?> now, Action<object?> choose, object? custom, Func<string> ownColor, string standard, Action<string> pick)
    {
        var line = new StackPanel { Orientation = Orientation.Horizontal }; string group = "c" + Guid.NewGuid().ToString("N"); bool filling = false; var buttons = new List<(Swatch Choice, RadioButton Button)>();
        foreach (var choice in choices)
        {
            var swatch = new RadioButton { Style = (Style)FindResource("SettingsClockSwatch"), GroupName = group, ToolTip = choice.Name, Margin = new Thickness(line.Children.Count == 0 ? 0 : 4, 0, 0, 0) };
            AutomationProperties.SetName(swatch, title + " · " + choice.Name);
            swatch.Checked += (_, _) => { if (!filling) choose(choice.Value); };
            if (Equals(choice.Value, custom)) AttachClockPicker(swatch, ownColor, standard, pick);
            buttons.Add((choice, swatch)); line.Children.Add(swatch);
        }
        return new(line, () =>
        {
            filling = true; var value = now();
            foreach (var (choice, button) in buttons) { button.IsChecked = Equals(choice.Value, value); button.Background = choice.Fill(); button.Content = choice.Mark?.Invoke(); }
            filling = false;
        });
    }

    // The frame a preview of the collapsed island stands in, above the rows it follows, in the window's own colors.
    private Border PreviewFrame(UIElement child, double height = 56) => new() { Child = child, Height = height, Background = UI.Brush(Inset), CornerRadius = new CornerRadius(9), ClipToBounds = true, Margin = new Thickness(0, 2, 0, 10) };
}
