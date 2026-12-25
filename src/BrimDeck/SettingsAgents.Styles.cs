using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Shapes;
using BrimDeck.Core;
using BrimDeck.Core.Notices;

namespace BrimDeck;

// The form of a look of its own for one kind of an application's notices ("提示样式 › 自定义" on the "应用" page): the kind's line,
// and under it its controls in two columns.
public sealed partial class SettingsWindow
{
    // The kinds' names take a column of their own, the words after them lining up; the "发送示例" button takes the last one.
    private static double MomentNameWidth => Loc.IsEnglish ? 120 : 88;
    private const double MomentGap = 14, MomentSampleWidth = 28, LookSliderWidth = 220;

    // "发送示例": a play mark at the right of a moment's or a kind's line. name: what it sends an example of.
    private Button SampleButton(string name, Action send)
    {
        var button = GlyphButton("M 1.5,1 L 10.5,6.5 L 1.5,12 Z", 12, 13, Loc.T("发送示例：", "Send an example: ") + name, send);
        if (button.Content is Shape mark) mark.StrokeLineJoin = PenLineJoin.Round;
        button.Width = MomentSampleWidth; button.Height = MomentSampleWidth; button.HorizontalAlignment = HorizontalAlignment.Right; button.VerticalAlignment = VerticalAlignment.Center;
        button.ToolTip = Loc.T("发送示例", "Send an example");
        return button;
    }

    // One kind of an application's notices in its own looks ("提示样式 › 自定义" on the "应用" page), laid out as a moment's line:
    // its name, what it is, and "发送示例". Its form follows under it (LookForm).
    private Grid LookKindRow(string name, string about, Action send)
    {
        var row = new Grid { MinHeight = 46 };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(MomentNameWidth + MomentGap) });
        row.ColumnDefinitions.Add(new ColumnDefinition());
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(MomentSampleWidth + MomentGap) });
        var title = TextLine(name, 13, TextPrimary, FontWeights.SemiBold); title.VerticalAlignment = VerticalAlignment.Center;
        row.Children.Add(title);
        var words = TextLine(about, 12, TextSecondary);
        words.TextWrapping = TextWrapping.Wrap; words.VerticalAlignment = VerticalAlignment.Center; words.Margin = new Thickness(0, 6, MomentGap, 6);
        Grid.SetColumn(words, 1); row.Children.Add(words);
        var button = SampleButton(name, send);
        Grid.SetColumn(button, 2); row.Children.Add(button);
        return row;
    }

    // The form of a look of its own, two to a line, each control with its label above it: time (how long it shows, a cell made by
    // the caller; none for a kind that stays until handled), the effect, the glow's color (not for the liquid alone, the others
    // moving up into its place) and the sound of level's kind. Coding agents' moments and an application's own looks share it.
    // A change is saved through edit without building the form again, so the control keeps its focus. group names the radio
    // groups apart; name names the controls for screen readers; appColor is the last swatch's name.
    private UniformGrid LookForm(FrameworkElement? time, NoticeStyle look, NoticeLevel level, Action<Action<NoticeStyle>> edit, string group, string name, string appColor)
    {
        // Each cell keeps the gap between the columns at its right, which the form's right margin takes back.
        var form = new UniformGrid { Columns = 2, Margin = new Thickness(MomentNameWidth + MomentGap, 2, MomentSampleWidth + MomentGap - 40, 4) };
        if (time is not null) form.Children.Add(time);
        string colorTitle = Loc.T("辉光颜色", "Glow color");
        var colors = LookCell(colorTitle, LightSwatches(look, edit, group, name + " " + colorTitle, appColor));
        string effect = Loc.T("形态", "Motion"), glowTitle = Loc.T("辉光", "Glow");
        double motionWidth = Loc.IsEnglish ? 260 : 230;
        var (motion, glow) = MotionAndGlow(level, look, edit, name + " " + effect, group + "Motion", name + " " + glowTitle, colors, motionWidth);

        form.Children.Add(LookCell(effect, motion));
        form.Children.Add(LookCell(glowTitle, glow));
        form.Children.Add(colors);
        string sound = Loc.T("提示音", "Sound");
        form.Children.Add(LookCell(sound, SoundCombo(level, look, edit, name + " " + sound, 160)));
        // Two to a line while each cell holds its widest control (the effect, the slider with its value, or the eight color
        // swatches of 32 DIP, 6 apart), else one: a narrow window would cut them off.
        double need = Math.Max(Math.Max(motionWidth, LookSliderWidth + 12 + 56), 8 * 32 + 7 * 6);
        form.SizeChanged += (_, e) =>
        {
            int columns = e.NewSize.Width / 2 - 40 >= need ? 2 : 1;
            if (form.Columns != columns) form.Columns = columns;
        };
        return form;
    }

    // One control of a look of its own: its label (and an info mark when help is given) above it.
    private FrameworkElement LookCell(string title, FrameworkElement control, string? help = null)
    {
        var cell = new StackPanel { Margin = new Thickness(0, 0, 40, 14) };
        var label = TextLine(title, 11.5, TextSecondary);
        cell.Children.Add(help is null ? label : new HelpHeading(label, HelpIcon(title, () => help, 12)) { LabelHeight = true, HorizontalAlignment = HorizontalAlignment.Left });
        control.HorizontalAlignment = HorizontalAlignment.Left; control.VerticalAlignment = VerticalAlignment.Center;
        cell.Children.Add(new Border { Child = control, MinHeight = 30, Margin = new Thickness(0, 6, 0, 0) });
        return cell;
    }

    // A slider through steps, with the chosen one written after it.
    private FrameworkElement LookSlider(string title, double value, double[] steps, Func<double, string> text, Action<double> changed)
    {
        var shown = TextLine(text(steps.MinBy(step => Math.Abs(step - value))), 12.5, TextPrimary);
        shown.VerticalAlignment = VerticalAlignment.Center; shown.MinWidth = 56; shown.Margin = new Thickness(12, 0, 0, 0);
        var (slider, _) = NumericControls(title, value, 0, 0, 1, "", number => { shown.Text = text(number); changed(number); }, steps);
        slider.Width = LookSliderWidth; slider.VerticalAlignment = VerticalAlignment.Center;
        var line = new StackPanel { Orientation = Orientation.Horizontal };
        line.Children.Add(slider); line.Children.Add(shown);
        return line;
    }
}
