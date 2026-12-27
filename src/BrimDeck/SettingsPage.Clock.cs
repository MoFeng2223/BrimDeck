using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using BrimDeck.Core;
using BrimDeck.Core.Agenda;

namespace BrimDeck;

// "时间": the collapsed clock's style, colors, hour format and date, under a preview that shows them all together as they change.
public sealed partial class SettingsWindow
{
    private PageSpec ClockPage()
    {
        (ClockDateFormat, string)[] Formats() => [.. Enum.GetValues<ClockDateFormat>().Select(format => (format, ClockDates.Text(DeckTime.Today, format, ClockWeekday.Hidden, Loc.IsEnglish)))];
        RowSpec OfDate(RowSpec row) => row.Under().Need(s => s.ClockDate, "date");
        string gradient = Loc.T("渐变", "Gradient");
        return new()
        {
            Id = SettingsPage.Clock, Title = Loc.T("时间", "Clock"), Group = FeaturesGroup, Feature = SettingsPage.Clock, Icon = "M8 1.5A6.5 6.5 0 1 1 7.99 1.5M8 4.5V8L10.5 9.5",
            Words = ["时钟", "日期", "几点", "time", "date"],
            Sections =
            [
                new()
                {
                    Id = "look", Title = Loc.T("样式", "Style"), Words = ["星期", "年月日", "weekday"], Top = ClockPreview,
                    Rows =
                    [
                        new RowSpec("clockStyle", Loc.T("时间样式", "Clock style")) { Value = Bind(s => s.ClockStyle, (s, style) => s.ClockStyle = style), OptionText = now => ClockFace.Title((ClockStyle)now!), OptionWords = [.. Enum.GetValues<ClockStyle>().Select(ClockFace.Title)] }
                            .Default(s => ThemeClock(s).ClockStyle).Body(ClockCards, follows: true),
                        ColorRow("clockColor", Loc.T("颜色", "Color"), [ClockColor.White, ClockColor.Amber, ClockColor.Cyan, ClockColor.Pink, ClockColor.Lime, ClockColor.Gradient, ClockColor.Cover, ClockColor.Custom], () => ColorSwatchFill(ClockColor.White),
                            s => s.ClockColor, (s, color) => s.ClockColor = color, s => s.ClockCustomColor, (s, color) => s.ClockCustomColor = color).Default(s => ThemeClock(s) is var clock && clock.ClockColor == ClockColor.Custom ? new PickedColor(ClockColor.Custom, clock.ClockCustomColor) : new PickedColor(clock.ClockColor, "")).Words("时间颜色"),
                        ClockGradientRow("clockGradient", gradient).Under().ShowIf(s => s.ClockColor == ClockColor.Gradient, "clockColor", Loc.T("需要先将“[颜色]”设为“渐变”", "Set [Color] to Gradient first")),
                        CustomRow("clockStops", Loc.T("渐变的颜色", "Gradient colors"), ClockStops, Bind<List<string>>(s => s.ClockGradient, (s, stops) => s.ClockGradient = [.. stops])).Default(GradientStart).Within("clockGradient").DefaultText(Loc.T("所选预设的颜色", "The chosen preset's colors")).Now(() => string.Join(" ", S.ClockGradient)).Under().ShowIf(s => s.ClockColor == ClockColor.Gradient, "clockColor", Loc.T("需要先将“[颜色]”设为“渐变”", "Set [Color] to Gradient first")).Words("起始颜色", "中间颜色", "结束颜色"),
                        SwitchRow("hour24", Loc.T("24 小时制", "24-hour clock"), s => s.Clock24Hour, (s, on) => s.Clock24Hour = on).Words("12 小时制", "上午", "下午", "AM", "PM"),
                        SwitchRow("seconds", Loc.T("显示秒数", "Show seconds"), s => s.ClockSeconds, (s, on) => s.ClockSeconds = on),
                        SwitchRow("date", Loc.T("显示日期", "Show date"), s => s.ClockDate, (s, on) => s.ClockDate = on)
                            .Message(() => S.ClockDate && AgendaLocale.Current.Main is not CalendarSystem.Gregorian and var calendar
                                ? new(Loc.T($"日期按“计划 › 月历”中的{CalendarSystems.Name(calendar)}显示。", $"The date is written in the calendar chosen under Planner › Month: {CalendarSystems.Name(calendar)}."), MessageKind.Plain, (Loc.T("更改", "Change"), () => Go(new(SettingsPage.Planner, Row: "agMain")))) : null),
                        OfDate(ChoiceRow("datePos", Loc.T("日期位置", "Date position"),
                            [(ClockDatePosition.Left, Loc.T("左侧", "Left")), (ClockDatePosition.Right, Loc.T("右侧", "Right")), (ClockDatePosition.Above, Loc.T("上方", "Above")), (ClockDatePosition.Below, Loc.T("下方", "Below"))],
                            s => s.ClockDatePosition, (s, position) => s.ClockDatePosition = position)),
                        OfDate(ListRow("dateFormat", Loc.T("日期格式", "Date format"), Formats, Bind(s => s.ClockDateFormat, (s, format) => s.ClockDateFormat = format))),
                        OfDate(ChoiceRow("weekday", Loc.T("星期", "Weekday"), [(ClockWeekday.Hidden, Loc.T("不显示", "Hidden")), (ClockWeekday.Before, Loc.T("在日期前", "Before")), (ClockWeekday.After, Loc.T("在日期后", "After"))],
                            s => s.ClockWeekday, (s, weekday) => s.ClockWeekday = weekday)).Words("周几")
                    ]
                }
            ]
        };
    }

    // The clock the panel theme suggests, which is what restoring goes back to.
    private DeckSettings ThemeClock(DeckSettings settings)
    {
        var clock = NewDefaults();
        PanelThemes.ApplyClock(ClockPalette(settings), clock);
        return clock;
    }
    private PanelPalette ClockPalette(DeckSettings settings) => settings.PanelTheme == S.PanelTheme ? PanelTheme.Current : PanelThemes.Resolve(PanelTheme.Find(settings.PanelTheme));

    private ClockFace ClockAsSet(ClockStyle style, double scale, bool date = true) => new(style, S.Clock24Hour, S.ClockSeconds, ClockFace.Palette(S, _app.PreviewDeck.CoverColor), DeckTime.Clock, scale, date: date ? ClockDate.Of(S) : null)
        { Dpi = VisualTreeHelper.GetDpi(this).DpiScaleX };
    // What the faces are drawn from: they are made again when it changes.
    private object ClockLook() => (S.ClockStyle, S.Clock24Hour, S.ClockSeconds, S.ClockColor, S.ClockCustomColor, string.Join(',', S.ClockGradient), ClockDate.Of(S), _app.PreviewDeck.CoverColor, PanelTheme.Main.Generation, DeckTime.Today, AgendaLocale.Current.Main);

    // The clock on the island at twice its size, running. It stays at the top of the page while the rows below it scroll.
    private FrameworkElement ClockPreview()
    {
        var host = new Border { Margin = new Thickness(12, 0, 12, 0) }; AutomationProperties.SetName(host, Loc.T("时间的预览", "Clock preview"));
        ClockFace? face = null; object? drawn = null; CompactStyle style = default;
        _live.Add(() =>
        {
            var look = ClockLook(); if (Equals(drawn, look) && style == S.Style) return;
            drawn = look; style = S.Style; face = ClockAsSet(S.ClockStyle, 2);
            var surface = CollapsedRowPreview.Surface(S.Style == CompactStyle.Capsule, face, 2);
            host.Child = new Viewbox { Child = surface, Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly, VerticalAlignment = surface.VerticalAlignment };
        });
        var frame = PreviewFrame(host, 92); frame.Margin = new Thickness(0); frame.Background = DesktopPreview.Desktop();
        var stay = new TranslateTransform();
        var top = new Border { Child = frame, Background = UI.Brush(Surface), Margin = new Thickness(-2, 0, -2, 0), Padding = new Thickness(2, 2, 2, 10), RenderTransform = stay }; Panel.SetZIndex(top, 1);
        var scroll = _scroll;
        void Stay(object sender, ScrollChangedEventArgs e)
        {
            if (!top.IsLoaded || !scroll.IsAncestorOf(top)) return;
            double above = stay.Y - top.TranslatePoint(new Point(), scroll).Y; stay.Y = Math.Max(0, above);
        }
        var tick = new DispatcherTimer(DispatcherPriority.Background);
        tick.Tick += (_, _) => { tick.Interval = TimeSpan.FromMilliseconds(1005 - DateTime.Now.Millisecond); if (face is not null && top.IsVisible) face.Time = DeckTime.Clock; };
        top.Loaded += (_, _) => { scroll.ScrollChanged -= Stay; scroll.ScrollChanged += Stay; tick.Interval = TimeSpan.FromMilliseconds(1005 - DateTime.Now.Millisecond); tick.Start(); };
        top.Unloaded += (_, _) => { scroll.ScrollChanged -= Stay; tick.Stop(); };
        return top;
    }

    // A card for each style, drawn as the clock is set. Where the date leaves the time too small to tell the styles apart, a card
    // shows the time alone; the preview above has the whole of it.
    private FrameworkElement ClockCards()
    {
        const double scale = 1.5, legible = 1.3, inside = 81;
        var cards = new CardGrid { Below = 8, Least = Loc.IsEnglish ? 130 : 100, Margin = new Thickness(0, 6, 0, 0) }; string group = "clock" + Guid.NewGuid().ToString("N"); bool filling = false;
        var all = new List<(ClockStyle Style, RadioButton Card, Border Face)>();
        foreach (var style in Enum.GetValues<ClockStyle>())
        {
            var face = new Border { Height = 50, CornerRadius = new CornerRadius(9), Background = UI.Brush(PanelTheme.Hex("surface")) };
            var card = CardButton(group, ClockFace.Title(style), face); card.Opacity = 1; // The row dims all of them together.
            OptionMark.SetSmall(card, true); // The usual tick covers the last digit.
            AutomationProperties.SetName(card, Loc.T("时间样式 · ", "Clock style · ") + ClockFace.Title(style)); AutomationProperties.SetAutomationId(card, "clockStyle." + style);
            card.Checked += (_, _) => { if (!filling) SetRow(_rows["clockStyle"], style); };
            all.Add((style, card, face)); cards.Children.Add(card);
        }
        object? drawn = null; int round = 0;
        _live.Add(() =>
        {
            filling = true; foreach (var (style, card, _) in all) card.IsChecked = S.ClockStyle == style; filling = false;
            // The style itself changes none of the cards.
            var look = (S.Clock24Hour, S.ClockSeconds, S.ClockColor, S.ClockCustomColor, string.Join(',', S.ClockGradient), ClockDate.Of(S), _app.PreviewDeck.CoverColor, PanelTheme.Main.Generation);
            if (Equals(drawn, look)) return;
            bool first = drawn is null; drawn = look; int now = ++round;
            foreach (var (style, _, face) in all)
            {
                void Draw()
                {
                    if (now != round) return;
                    using var fonts = OwnFonts();
                    var clock = ClockAsSet(style, scale); if (S.ClockDate && inside / clock.ReservedWidth * scale < legible) clock = ClockAsSet(style, scale, date: false);
                    face.Background = UI.Brush(PanelTheme.Hex("surface")); face.Child = new Viewbox { Child = clock, StretchDirection = StretchDirection.DownOnly, Margin = new Thickness(6, 0, 6, 0) };
                    if (first && IsVisible) Soft.Enter(face.Child, 0);
                }
                // One at a time after what waits to be drawn: neither the page nor the motion of the control that changed them waits.
                Dispatcher.BeginInvoke(DispatcherPriority.Background, Draw);
            }
        });
        return cards;
    }

    // The current theme's gradients. The one its clock starts with is the default (PanelThemes.ClockGradient);
    // switching themes carries a chosen one over to the new theme's.
    private RowSpec ClockGradientRow(string id, string title)
    {
        int At(object? stops) => PanelTheme.Current.ClockGradients.ToList().FindIndex(preset => preset.Stops.SequenceEqual((IEnumerable<string>)stops!, StringComparer.OrdinalIgnoreCase));
        return new RowSpec(id, title)
        {
            Value = Bind<List<string>>(s => s.ClockGradient, (s, stops) => s.ClockGradient = [.. stops]), OptionText = now => At(now) is >= 0 and var at ? PanelTheme.Current.ClockGradients[at].DisplayName : Loc.T("自定义", "Custom"), OptionWords = [.. PanelTheme.Current.ClockGradients.Select(preset => preset.DisplayName)],
            Control = row => Swatches(title, [.. PanelTheme.Current.ClockGradients.Select((preset, i) => new Swatch(i, preset.DisplayName, () => ClockFace.Fill([.. preset.Stops.Select(ClockFace.Parse)])))], () => At(S.ClockGradient),
                chosen => SetRow(row, PanelTheme.Current.ClockGradients[(int)chosen!].Stops.ToList()), null, () => "", "", _ => { })
        }.Default(s => PanelThemes.ClockGradient(ClockPalette(s)));
    }
    // The gradient the colors in use were chosen from, which each of them goes back to: the one that has the most of them. Once none is
    // left of it, the last one known on this theme.
    private (PanelPalette Theme, List<string> Stops)? _gradientStart;
    private List<string> GradientStart(DeckSettings settings)
    {
        var palette = ClockPalette(settings);
        List<List<string>> offered = [PanelThemes.ClockGradient(palette), .. palette.ClockGradients.Select(preset => preset.Stops.ToList())];
        if (_gradientStart is { } kept && kept.Theme == palette) offered.Insert(0, kept.Stops);
        var start = offered.MaxBy(stops => stops.Zip(settings.ClockGradient).Count(pair => string.Equals(pair.First, pair.Second, StringComparison.OrdinalIgnoreCase)))!;
        if (settings == S) _gradientStart = (palette, start);
        return start;
    }
    // The three colors of the gradient in use, each with the color picker, whose default is that of the gradient it was chosen from.
    private (FrameworkElement, Action?) ClockStops()
    {
        var line = new StackPanel { Orientation = Orientation.Horizontal }; var buttons = new List<Button>();
        foreach (var name in new[] { Loc.T("起始", "Start"), Loc.T("中间", "Middle"), Loc.T("结束", "End") })
        {
            int at = buttons.Count;
            var words = TextLine(name, 12.5, TextSecondary); words.VerticalAlignment = VerticalAlignment.Center; words.Margin = new Thickness(at == 0 ? 0 : 14, 0, 6, 0); line.Children.Add(Inked(words));
            var stop = new Button { Style = (Style)FindResource("SettingsColorButton") }; AutomationProperties.SetName(stop, Loc.T($"渐变的{name}颜色", $"Gradient {name.ToLowerInvariant()} color"));
            AttachClockPicker(stop, () => S.ClockGradient[at], () => GradientStart(S)[at], color => Change(s => s.ClockGradient[at] = color));
            buttons.Add(stop); line.Children.Add(stop);
        }
        return (line, () => { for (int i = 0; i < buttons.Count; i++) buttons[i].Foreground = UI.Brush(S.ClockGradient[i]); });
    }
}
