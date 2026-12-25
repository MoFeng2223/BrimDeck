using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace BrimDeck;

public sealed partial class SettingsWindow
{
    // A drop-down list by the position of its choices, for the pages not yet described by rows.
    private ComboBox ProfileCombo(string name, IReadOnlyList<string> options, int selected, Action<int> chosen, double width = 200)
    {
        var combo = new ComboBox { Width = width, Style = (Style)FindResource("SettingsCombo"), ItemsSource = options.ToList(), SelectedIndex = Math.Clamp(selected, 0, options.Count - 1) };
        AutomationProperties.SetName(combo, name); PopupMotion.Attach(combo);
        int last = combo.SelectedIndex;
        combo.SelectionChanged += (_, _) => { if (combo.SelectedIndex < 0 || combo.SelectedIndex == last) return; last = combo.SelectedIndex; chosen(last); };
        return combo;
    }

    // The displays are items under a heading, so their names are not set as headings.
    private static Grid DisplayLine(Grid line)
    {
        if (line.Children[0] is StackPanel { Children: [HelpHeading or TextBlock] } labels && labels.Children[0] is TextBlock plain) plain.FontWeight = FontWeights.Normal;
        return line;
    }
}
