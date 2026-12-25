using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Shapes;
using BrimDeck.Core;
using BrimDeck.Core.Agents;

namespace BrimDeck;

// "会话用量", the last part of the "Agent" page: which of a session's figures the notices page shows, and how they are laid out.
public sealed partial class SettingsWindow
{
    private SectionSpec AgentFiguresSection() => new()
    {
        Id = "figures", Title = Loc.T("会话用量", "Session figures"), Words = ["Token 速度", "费用", "缓存", "用量", "tokens", "cost", "speed", "cache"],
        Help = () => Loc.T("在通知页打开一个会话时，标题下方显示本轮的用量。工具没有记录的项目显示“—”。一个项目都不选时，不显示用量。",
            "Opening a session on the notices page shows the turn’s figures under its title. An item the tool does not record shows “—”. With none chosen, no figures are shown."),
        Rows =
        [
            new RowSpec("figShown", Loc.T("显示的项目", "Items shown"))
            {
                Value = Bind<List<AgentFigure>>(s => [.. s.AgentFiguresShown], (s, shown) => s.AgentFiguresShown = AgentFigures.Normalize(shown))
            }.Body(FigureChecks, follows: true).Words([.. AgentFigures.Order.Select(figure => AgentFigures.Name(figure))])
                .Now(() => FigureCount(S.AgentFiguresShown.Count)).DefaultText(FigureCount(AgentFigures.Default.Count)),
            StatusRow("figTable", Loc.T("布局", "Layout"), () => "", new() { Get = s => s.AgentFiguresTable, Set = (s, table) => s.AgentFiguresTable = table is true, Text = table => LayoutName(table is true) })
                .Body(FigureLayouts, follows: true).Words(LayoutName(false), LayoutName(true)).Need(s => s.AgentFiguresShown.Count > 0, "figShown", Loc.T("没有选择任何项目", "No item is chosen"))
        ]
    };
    private static string FigureCount(int count) => Loc.T($"{count} 项", Loc.Count(count, "item", "items"));
    private static string LayoutName(bool table) => table ? Loc.T("表格", "Table") : Loc.T("分格", "Cells");

    // Each kind at the left of its items, level with their first line; as many to a line as there is room for.
    private FrameworkElement FigureChecks()
    {
        var kinds = new StackPanel { Margin = new Thickness(0, 2, 0, 4) };
        foreach (var (kind, figures) in AgentFigures.Kinds)
        {
            var line = new Grid { Margin = new Thickness(0, 3, 0, 5) };
            line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Loc.IsEnglish ? 72 : 56) }); line.ColumnDefinitions.Add(new ColumnDefinition());
            var title = TextLine(AgentFigures.KindName(kind), 12.5, TextSecondary); title.VerticalAlignment = VerticalAlignment.Center;
            line.Children.Add(new Border { Height = 24, VerticalAlignment = VerticalAlignment.Top, Child = title });
            var items = new UniformGrid { Columns = 4 };
            items.SizeChanged += (_, e) => { int columns = Math.Clamp((int)(e.NewSize.Width / (Loc.IsEnglish ? 138 : 122)), 2, 6); if (items.Columns != columns) items.Columns = columns; };
            foreach (var figure in figures)
            {
                var check = CheckMark(AgentFigures.Name(figure), () => S.AgentFiguresShown.Contains(figure),
                    on => SetRow(_rows["figShown"], AgentFigures.Normalize(on ? S.AgentFiguresShown.Append(figure) : S.AgentFiguresShown.Where(other => other != figure))), out var show);
                check.MinHeight = 24; check.HorizontalAlignment = HorizontalAlignment.Left; _live.Add(show); items.Children.Add(check);
            }
            Grid.SetColumn(items, 1); line.Children.Add(items); kinds.Children.Add(line);
        }
        return kinds;
    }

    private FrameworkElement FigureLayouts()
    {
        var cards = new WrapPanel { Margin = new Thickness(0, 4, 0, 4) }; bool filling = false;
        foreach (bool table in new[] { false, true })
        {
            var card = new RadioButton { Style = (Style)FindResource("SettingsChoice"), Content = FiguresPreview(table), Width = 220, Margin = new Thickness(0, 0, 12, 0), Tag = LayoutName(table), GroupName = "AgentFiguresLayout" };
            AutomationProperties.SetName(card, Loc.T("布局", "Layout") + " · " + LayoutName(table));
            card.Checked += (_, _) => { if (!filling) SetRow(_rows["figTable"], table); };
            _live.Add(() => { filling = true; card.IsChecked = S.AgentFiguresTable == table; filling = false; });
            cards.Children.Add(card);
        }
        return cards;
    }

    // The diagram on a layout's card: bars stand for names and numbers. Fixed, as the other pages' diagrams are (NoticeLayoutPreview).
    private Viewbox FiguresPreview(bool table)
    {
        const double width = 360, height = 84;
        var (ground, number, name) = _palette.Dark ? ("#151517", "#5E5E67", "#3A3A41") : ("#ECEDF2", "#B4B8C2", "#D0D3DB");
        var canvas = new Canvas { Width = width, Height = height, Background = UI.Brush(ground), IsHitTestVisible = false, Clip = new RectangleGeometry(new Rect(0, 0, width, height), 6, 6) };
        void Bar(double x, double y, double w, double h, string color)
        {
            var bar = new Rectangle { Width = w, Height = h, RadiusX = h / 2, RadiusY = h / 2, Fill = UI.Brush(color) };
            Canvas.SetLeft(bar, x); Canvas.SetTop(bar, y); canvas.Children.Add(bar);
        }
        (double Name, double Number)[] bars = [(44, 30), (20, 12), (32, 32), (32, 56), (38, 36), (20, 34), (20, 42), (32, 16)];
        for (int i = 0; i < bars.Length; i++)
            if (table)
            {
                double x = i < 4 ? 24 : 192, y = 15 + i % 4 * 16;
                Bar(x, y, bars[i].Name, 5, name); Bar(x + 144 - bars[i].Number, y, bars[i].Number, 5, number);
            }
            else
            {
                double x = 24 + i % 4 * 82, y = 15 + i / 4 * 32;
                Bar(x, y, bars[i].Name, 5, name); Bar(x, y + 11, bars[i].Number, 8, number);
            }
        return new Viewbox { Child = canvas, Stretch = Stretch.Uniform };
    }
}
