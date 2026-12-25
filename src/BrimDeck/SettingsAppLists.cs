using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using BrimDeck.Core;
using Microsoft.Win32;

namespace BrimDeck;

// Rows that list applications: the music's ignored apps and the clipboard's apps not recorded. The row shows the count and the
// "Add app" button at the right; a click on the row or its arrow shows the apps under the title, as the app rules row does.
public partial class SettingsWindow
{
    // One listed app: its icon, its name, lighter its file or id, and the cross that takes it off the list. icon: one that is read later.
    private FrameworkElement AppLine(string name, string detail, string path, string tip, Action remove, FrameworkElement? icon = null)
    {
        var row = new Grid { MinHeight = 40, Background = Brushes.Transparent, ToolTip = tip.Length > 0 ? tip : null };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition());
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.Children.Add(icon ?? AppIcon(path));
        // Docked, so that a name longer than the row ends in dots.
        var labels = new DockPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) };
        var title = TextLine(name, 13, TextPrimary); title.VerticalAlignment = VerticalAlignment.Center; title.TextTrimming = TextTrimming.CharacterEllipsis;
        labels.Children.Add(title);
        if (detail.Length > 0 && !string.Equals(detail, name, StringComparison.OrdinalIgnoreCase))
        {
            var file = TextLine(detail, 11.5, TextTertiary);
            file.VerticalAlignment = VerticalAlignment.Center; file.Margin = new Thickness(8, 1, 0, 0); file.TextTrimming = TextTrimming.CharacterEllipsis;
            labels.Children.Add(file);
            // With next to no room left beside a long name, its first letter alone tells nothing.
            labels.SizeChanged += (_, _) => file.Opacity = labels.ActualWidth - title.ActualWidth < 36 ? 0 : 1;
        }
        Grid.SetColumn(labels, 1); row.Children.Add(labels);
        var cross = RemoveButton(name, remove);
        Grid.SetColumn(cross, 2); row.Children.Add(cross);
        return row;
    }

    // The menu's last entry, after a separator: choose an executable that is not running.
    private void AddBrowseItem(ContextMenu menu, string title, Action<string> chosen)
    {
        menu.Items.Add(new Separator());
        var browse = new MenuItem { Header = Loc.T("浏览可执行文件…", "Browse for an executable…") };
        browse.Click += (_, _) => { if (BrowseExecutable(title) is { } path) chosen(path); };
        menu.Items.Add(browse);
    }

    private string? BrowseExecutable(string title, Window? owner = null)
    {
        var dialog = new OpenFileDialog
        {
            Title = title,
            Filter = Loc.T("应用程序 (*.exe)|*.exe", "Applications (*.exe)|*.exe"),
            CheckFileExists = true
        };
        // The dialog's Desktop shows the user's own folder only; an application installed for everyone has its shortcut here.
        if (Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory) is { Length: > 0 } shared)
            dialog.CustomPlaces.Add(new FileDialogCustomPlace(shared));
        return dialog.ShowDialog(owner ?? this) == true ? dialog.FileName : null;
    }
}
