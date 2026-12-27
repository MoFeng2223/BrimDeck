using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Threading;
using BrimDeck.Core;

namespace BrimDeck;

// The What's new window: the notes built into this copy (ReleaseHistory), newest first. It opens from the About page, and
// from the panel's gear after an update, which marks the versions the update brought.
public sealed partial class SettingsWindow
{
    private Window? _notesDialog;

    internal async Task ShowReleaseNotesAsync()
    {
        int generation = ++_updateOpenGeneration;
        Go(new(SettingsPage.About, "info"));
        await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Loaded);
        if (generation != _updateOpenGeneration || !IsLoaded || !IsVisible || _app.Exiting) return;
        ShowReleaseNotes();
    }

    private void ShowReleaseNotes()
    {
        if (_notesDialog is not null || _updateDialog is not null || !IsVisible) return;
        var updates = _app.Updates;
        var dialog = new Window { Title = Loc.T("BrimDeck 更新内容", "What's new in BrimDeck"), Owner = this, Width = 560, SizeToContent = SizeToContent.Height,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false, FontFamily = SettingsFont(UiFontRole.Panel),
            Background = UI.Brush(Surface), Foreground = UI.Brush(TextPrimary), ResizeMode = ResizeMode.NoResize };
        dialog.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("/BrimDeck;component/SettingsResources.xaml", UriKind.Relative) });
        _palette.Apply(dialog.Resources); Native.SettingsChrome.Apply(dialog);
        dialog.SourceInitialized += (_, _) => Native.SettingsChrome.SetTheme(dialog, _palette.Dark);
        void Theme()
        {
            _palette.Apply(dialog.Resources); dialog.Background = UI.Brush(Surface); dialog.Foreground = UI.Brush(TextPrimary);
            Native.SettingsChrome.SetTheme(dialog, _palette.Dark);
        }
        PaletteChanged += Theme;
        dialog.Closed += (_, _) => { PaletteChanged -= Theme; _notesDialog = null; };
        dialog.Content = ReleaseNotesFrame(ReleaseHistory.Shown(ReleaseHistory.Bundled, updates.CurrentVersion, updates.Beta), updates.UpdatedFrom, dialog.Close);
        _notesDialog = dialog; updates.MarkNotesSeen(); dialog.ShowModal();
    }

    // The window's content, apart from its window so that the rendering of it for checking can draw it.
    private FrameworkElement ReleaseNotesFrame(IReadOnlyList<ReleaseEntry> entries, string? updatedFrom, Action close)
    {
        var title = TextLine(Loc.T("更新内容", "What's new"), 21, TextPrimary, FontWeights.SemiBold);
        var list = new StackPanel { Margin = new Thickness(0, 0, 14, 0) };
        foreach (var entry in entries)
        {
            if (list.Children.Count > 0) list.Children.Add(new Border { Height = 1, Background = UI.Brush(_palette.RowDivider), Margin = new Thickness(0, 18, 0, 18) });
            list.Children.Add(ReleaseSection(entry, ReleaseHistory.IsNew(entry.Version, updatedFrom, _app.Updates.CurrentVersion)));
        }
        if (entries.Count == 0) list.Children.Add(TextLine(Loc.T("这个版本没有附带更新说明。", "This version has no release notes."), 12, TextSecondary));
        var scroll = new ScrollViewer { Content = list, MaxHeight = 480, Style = (Style)FindResource("SettingsScrollViewer") };
        AutomationProperties.SetName(scroll, Loc.T("更新内容", "What's new"));
        // The notes scroll under the title and the close button, which stay.
        return SyncDialogFrame("", new StackPanel { Children = { scroll } }, close, new InkCentredText(title) { Height = 34 }, side: 26, top: 19, under: 14);
    }

    // One version: its number, a mark when the last update brought it, then its notes.
    private StackPanel ReleaseSection(ReleaseEntry entry, bool fresh)
    {
        var section = new StackPanel();
        var header = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 4) };
        header.Children.Add(Inked(TextLine(entry.Version, 15, TextPrimary, FontWeights.SemiBold)));
        if (fresh)
        {
            var badge = new Border { CornerRadius = new CornerRadius(4), Height = 16, Padding = new Thickness(5, 0, 5, 0), Margin = new Thickness(9, 0, 0, 0),
                Background = UI.Brush(Inset), VerticalAlignment = VerticalAlignment.Center, Child = Inked(TextLine(Loc.T("本次更新", "Just updated"), 9, _palette.Accent, FontWeights.Medium)) };
            header.Children.Add(badge);
        }
        section.Children.Add(header);
        var body = new StackPanel { Margin = new Thickness(0, 8, 0, 0) }; FillNotes(body, entry.Notes.For(Loc.Language)); section.Children.Add(body);
        return section;
    }

    // Release notes as they are written in releases/<version>.md, for this window and the update dialog. A line starting
    // with "- " or "* " is an item, indented two spaces per level below another; any other line is a heading, with or
    // without leading "#". **text** is bold. Everything stays text, so notes from the update server cannot run anything.
    private void FillNotes(Panel target, string text)
    {
        target.Children.Clear();
        foreach (var raw in text.Replace("\r\n", "\n").Split('\n'))
        {
            var line = raw.TrimEnd();
            var content = line.TrimStart();
            if (content.Length == 0) continue;
            if (content.StartsWith("- ", StringComparison.Ordinal) || content.StartsWith("* ", StringComparison.Ordinal))
            {
                int level = (line.Length - content.Length) / 2;
                var item = new Grid { Margin = new Thickness(level * 14, 3, 0, 0) };
                item.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(14) }); item.ColumnDefinitions.Add(new ColumnDefinition());
                item.Children.Add(TextLine(level == 0 ? "•" : "◦", 12, TextSecondary));
                var words = Inline(content[2..].Trim(), 12, TextSecondary); words.LineHeight = 18;
                Grid.SetColumn(words, 1); item.Children.Add(words);
                target.Children.Add(item);
            }
            else
            {
                var heading = Inline(content.TrimStart('#').Trim(), 12.5, TextPrimary, FontWeights.SemiBold);
                heading.Margin = new Thickness(0, target.Children.Count == 0 ? 0 : 12, 0, 2); target.Children.Add(heading);
            }
        }
        if (target.Children.Count > 0) target.Children[0].SetValue(MarginProperty, ((FrameworkElement)target.Children[0]).Margin with { Top = 0 });
    }

    // Wrapped text whose **marked** parts are bold. An unpaired "**" stays as written.
    private TextBlock Inline(string text, double size, string color, FontWeight? weight = null)
    {
        var block = TextLine("", size, color, weight); block.TextWrapping = TextWrapping.Wrap;
        var parts = text.Split("**");
        for (int i = 0; i < parts.Length; i++)
        {
            bool bold = i % 2 == 1 && i < parts.Length - 1;
            string part = i % 2 == 1 && !bold ? "**" + parts[i] : parts[i];
            if (part.Length > 0) block.Inlines.Add(new System.Windows.Documents.Run(part) { FontWeight = bold ? FontWeights.SemiBold : block.FontWeight });
        }
        return block;
    }
}
