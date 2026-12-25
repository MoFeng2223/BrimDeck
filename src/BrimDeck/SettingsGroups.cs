using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Shell;
using System.Windows.Threading;
using Microsoft.Win32;
using BrimDeck.Core;

namespace BrimDeck;

// The building blocks of the window's content: titles, groups and the rows in them.
public sealed partial class SettingsWindow
{
    private static void UpdateDividers(Panel rows)
    {
        for (int i = 0; i < rows.Children.Count; i++)
            if (rows.Children[i] is Border border) border.BorderThickness = new Thickness(0, i == 0 ? 0 : 1, 0, 0);
    }

    // External links are plain text, so their right edge lines up with the values in the rows above.
    private Button Link(string text, string url)
    {
        var link = ActionButton(text, () => UI.OpenUrl(url)); link.Style = (Style)FindResource("SettingsLink"); link.ToolTip = Uri.UnescapeDataString(url); return link;
    }

    // Sections and groups are added to the page, or to the panel being collected while one is.
    private Panel? _target;
    private Panel Target => _target ?? _content;
    private StackPanel Collect(Action build)
    {
        var panel = new StackPanel();
        CollectInto(panel, build);
        return panel;
    }
    private void CollectInto(Panel panel, Action build)
    {
        var previous = _target; _target = panel;
        try { build(); } finally { _target = previous; }
    }

    // A section's title, 18 DIP and bold, with what can be done for the whole section at its right.
    private void SectionTitle(string title, FrameworkElement? action = null, Func<string>? help = null) => SectionHeading(title, action, help);
    private TextBlock SectionHeading(string title, FrameworkElement? action, Func<string>? help)
    {
        var row = new Grid { MinHeight = 32, Margin = new Thickness(0, 0, 0, 8) };
        row.ColumnDefinitions.Add(new ColumnDefinition()); row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var label = TextLine(title, 18, TextPrimary, FontWeights.SemiBold); label.VerticalAlignment = VerticalAlignment.Center;
        AutomationProperties.SetHeadingLevel(label, AutomationHeadingLevel.Level2);
        // An info icon right after the title, as the settings rows carry theirs.
        row.Children.Add(help is null ? label : new HelpHeading(label, HelpIcon(title, help, 15)) { HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center });
        if (action is not null) { action.VerticalAlignment = VerticalAlignment.Center; Grid.SetColumn(action, 1); row.Children.Add(action); }
        Target.Children.Add(row);
        return label;
    }

    private void Group(params FrameworkElement[] rows) => GroupInto(Target, rows);

    // Optional rows take their divider with them, including when hidden before the page is loaded.
    private void GroupShown(params FrameworkElement[] rows) => GroupInto(Target, rows, followVisibility: true);
    private void GroupInto(Panel host, FrameworkElement[] rows, bool followVisibility = false)
    {
        var panel = new StackPanel();
        foreach (var row in rows)
        {
            if (panel.Children.Count > 0)
            {
                var divider = new Border { Height = 1, Background = UI.Brush(_palette.RowDivider) };
                if (followVisibility) divider.SetBinding(VisibilityProperty, new System.Windows.Data.Binding(nameof(Visibility)) { Source = row });
                panel.Children.Add(divider);
            }
            var inset = new Border { Child = row, Padding = new Thickness(RowSide, 0, RowSide, 0) };
            if (followVisibility) inset.SetBinding(VisibilityProperty, new System.Windows.Data.Binding(nameof(Visibility)) { Source = row });
            panel.Children.Add(inset);
        }
        var card = CardFrame(panel); card.Margin = new Thickness(0, 0, 0, 28); host.Children.Add(card);
    }

    private Grid Row(string title, FrameworkElement control, TextBlock? subtitle = null, Func<string>? help = null)
    {
        var row = new Grid { MinHeight = 44, Margin = new Thickness(0) };
        row.ColumnDefinitions.Add(new ColumnDefinition()); row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var labels = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, subtitle is null ? 0 : 10, 12, subtitle is null ? 0 : 10) };
        labels.Children.Add(SettingLabel(title, help));
        if (subtitle is not null) labels.Children.Add(subtitle);
        row.Children.Add(labels);
        control.VerticalAlignment = VerticalAlignment.Center; Grid.SetColumn(control, 1); row.Children.Add(control);
        return row;
    }

    // keepPreview marks the switch alone as a preview control, so a press on the rest of the row still ends the preview.
    private FrameworkElement Toggle(string title, bool value, Action<bool> changed, bool enabled = true, string? help = null, bool keepPreview = false)
    {
        var toggle = new CheckBox { Content = TextLine(title, 13, TextPrimary, FontWeights.SemiBold), Style = (Style)FindResource("SettingsToggle"), IsChecked = value, IsEnabled = enabled, VerticalAlignment = VerticalAlignment.Center };
        if (keepPreview) KeepPreview(toggle);
        AutomationProperties.SetName(toggle, title); toggle.Checked += (_, _) => changed(true); toggle.Unchecked += (_, _) => changed(false);
        if (help is not null)
        {
            toggle.Content = null; toggle.Padding = new Thickness(0);
            return Row(title, toggle, help: () => help);
        }
        return new Border { Child = toggle, Padding = new Thickness(0), Height = 44 };
    }

    private Grid SliderRow(string title, double value, double min, double max, double tick, string unit, Action<double> changed, string? help = null)
        => SliderRow(title, value, min, max, tick, unit, changed, help, null);

    // A slider row through the given values only (NumericControls).
    private Grid StepsRow(string title, double value, double[] steps, string unit, Action<double> changed, string? help = null)
        => SliderRow(title, value, steps[0], steps[^1], 1, unit, changed, help, steps);

    private Grid SliderRow(string title, double value, double min, double max, double tick, string unit, Action<double> changed, string? help, double[]? steps)
    {
        var row=new Grid { Height=44 };
        row.ColumnDefinitions.Add(new ColumnDefinition {Width=new GridLength(174)});row.ColumnDefinitions.Add(new ColumnDefinition());row.ColumnDefinitions.Add(new ColumnDefinition {Width=GridLength.Auto});
        row.Children.Add(SettingLabel(title, help is null ? null : () => help));
        var controls=NumericControls(title,value,min,max,tick,unit,changed,steps);controls.Slider.Margin=new Thickness(0,0,18,0);Grid.SetColumn(controls.Slider,1);row.Children.Add(controls.Slider);Grid.SetColumn(controls.Number,2);controls.Number.VerticalAlignment=VerticalAlignment.Center;row.Children.Add(controls.Number);
        return row;
    }
}
