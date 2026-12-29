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

    // Sections and groups are added to the page, or to the panel being collected while one is.
    private Panel? _target;
    private Panel Target => _target ?? _content;

    private TextBlock SectionHeading(string title, FrameworkElement? action, Func<string>? help, string? demo = null, FrameworkElement? beside = null, Func<LinkedText>? linked = null)
    {
        var row = new Grid { MinHeight = 32, Margin = new Thickness(0, 0, 0, 8) };
        row.ColumnDefinitions.Add(new ColumnDefinition()); row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var label = TextLine(title, 18, TextPrimary, FontWeights.SemiBold); label.VerticalAlignment = VerticalAlignment.Center;
        AutomationProperties.SetHeadingLevel(label, AutomationHeadingLevel.Level2);
        // An info icon right after the title, as the settings rows carry theirs.
        FrameworkElement name = help is null ? Inked(label) : new HelpHeading(label, beside is null ? [HelpIcon(title, help, 15, linked)] : [HelpIcon(title, help, 15, linked), beside]) { HorizontalAlignment = HorizontalAlignment.Left };
        // The demonstration's button follows, as on a row.
        if (demo is not null)
        {
            var line = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Left }; line.Children.Add(name); line.Children.Add(DemoButton(title, () => OpenDemo(demo, null, null), help is null ? 8 : 4));
            FillLine(line); name = line;
        }
        if (beside is not null && help is null)
        {
            var line = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Left }; line.Children.Add(name); line.Children.Add(beside);
            FillLine(line); name = line;
        }
        row.Children.Add(name);
        if (action is not null) { FillLine(action); Grid.SetColumn(action, 1); row.Children.Add(action); }
        Target.Children.Add(row);
        return label;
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
}
