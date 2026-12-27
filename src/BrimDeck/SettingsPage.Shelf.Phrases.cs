using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using BrimDeck.Core;

namespace BrimDeck;

// Everything in "常用", newest first: the phrases written here, and the texts and pictures added from the panel. A phrase exists only
// here, so it is deleted; anything else is taken out of "常用", back to its other categories or the history.
public sealed partial class SettingsWindow
{
    private IEnumerable<ClipEntry> FavoriteClips() => ShelfData.Clips.Where(clip => clip.Categories.Contains(ShelfData.Favorites));

    private RowSpec PhrasesRow() => ButtonRow("phrase", Loc.T("常用内容", "Favorites"), new RowButton(Loc.T("新建常用语", "New phrase"), () => EditPhrase(null)))
        .Free().Kind("").Words("常用", "常用语", "快捷短语", "模板", "phrases", "snippets")
        .Help(Loc.T("“常用”分类中的全部内容：手写的常用语，以及从剪贴板加入的文字和图片。", "Everything in Favorites: the phrases you write, and texts and pictures added from the clipboard."))
        .Body(() => ShowList(new ShelfList(this, () => ShelfData.GetHashCode() + string.Join("|", FavoriteClips().Select(clip => (clip.Id, RuntimeHelpers.GetHashCode(clip.Text)))), list =>
        {
            var entries = FavoriteClips().ToList(); var rows = new StackPanel(); list.Host.Children.Add(rows);
            list.Fill(rows, [.. entries.Select(entry => (Func<UIElement>)(() => new Border { Child = PhraseRow(entry, list), BorderBrush = UI.Brush(_palette.RowDivider) }))], 53, () => UpdateDividers(rows));
            if (entries.Count == 0) list.Host.Children.Add(EmptyLine(Loc.T("还没有内容。经常重复输入的文字可以保存在这里，单击即可粘贴。", "Nothing here yet. Keep text you type often here and paste it with a click.")));
        })));

    private Grid PhraseRow(ClipEntry entry, ShelfList list)
    {
        bool picture = entry.Kind == ClipKind.Image; var (first, more) = picture ? (Loc.T("图片", "Picture"), 0) : Shelf.FirstLine(entry.Text);
        var row = new Grid { MinHeight = 52, Background = Brushes.Transparent };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); row.ColumnDefinitions.Add(new ColumnDefinition()); row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        // A 44 x 28 window on the picture, filled and cropped, so a long thin one does not shrink to a line.
        if (picture)
        {
            var window = new Border { CornerRadius = new CornerRadius(5) };
            void Show(BitmapSource? image) { if (image is not null) window.Background = new ImageBrush(image) { Stretch = Stretch.UniformToFill }; }
            Show(_app.Shelf.Thumb(entry.Id, 96, image => { Show(image); Soft.Enter(window, 0); }));
            row.Children.Add(new Border { Width = 44, Height = 28, CornerRadius = new CornerRadius(5), Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center, Background = UI.Brush(Inset), Child = window });
        }
        var title = TextLine(first, 14); title.TextTrimming = TextTrimming.CharacterEllipsis;
        var under = TextLine("", 12, TextSecondary); under.TextTrimming = TextTrimming.CharacterEllipsis; under.Margin = new Thickness(0, 2, 0, 0);
        // Where it came from: a phrase written here, or the application and the time it was copied.
        list.Live.Add(() => under.Text = string.Join(" · ", new[]
        {
            entry.Manual ? Loc.T("常用语", "Phrase") : entry.Source, picture ? $"{entry.PixelWidth} × {entry.PixelHeight}" : "",
            entry.Manual ? "" : Shelf.When(entry.Copied, DateTimeOffset.Now), more > 0 ? Loc.T($"+{more} 行", more == 1 ? "+1 line" : $"+{more} lines") : ""
        }.Where(part => part.Length > 0)));
        var words = new StackPanel { Children = { title, under }, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 6, 12, 7) }; Grid.SetColumn(words, 1); row.Children.Add(words);
        var actions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center }; Grid.SetColumn(actions, 2); row.Children.Add(actions);
        if (!picture) { var edit = IconAction(PencilIcon, Loc.T("编辑 ", "Edit ") + Shelf.Cut(first, 24), () => EditPhrase(entry), last: false); edit.Margin = new Thickness(0, 0, 6, 0); edit.ToolTip = Loc.T("编辑", "Edit"); actions.Children.Add(edit); }
        if (entry.Manual) { var remove = IconAction(BinIcon, Loc.T("删除常用语 ", "Delete phrase ") + Shelf.Cut(first, 24), () => DeletePhrase(entry, first)); remove.ToolTip = Loc.T("删除常用语", "Delete phrase"); actions.Children.Add(remove); }
        else { var leave = PlainButton(Loc.T("移出常用", "Remove"), () => LeaveFavorites(entry)); AutomationProperties.SetName(leave, Loc.T("移出常用 ", "Remove from favorites ") + Shelf.Cut(first, 24)); actions.Children.Add(leave); }
        return row;
    }
    private void DeletePhrase(ClipEntry entry, string first)
    {
        if (!Confirm(Loc.T("删除常用语", "Delete phrase"), Loc.T($"将删除常用语“{Shelf.Cut(first, 24)}”。", $"This deletes the phrase “{Shelf.Cut(first, 24)}”."), Loc.T("删除", "Delete"))) return;
        int at = ShelfData.Clips.IndexOf(entry);
        _app.Shelf.Remove([entry]);
        Toast(Loc.T("已删除常用语", "Phrase deleted"), () => { if (ShelfData.Clips.Any(clip => clip.Id == entry.Id)) return; ShelfData.Clips.Insert(Math.Clamp(at, 0, ShelfData.Clips.Count), entry); _app.Shelf.Edited(); });
    }
    private void LeaveFavorites(ClipEntry entry)
    {
        entry.Categories.Remove(ShelfData.Favorites); _app.Shelf.Edited();
        Toast(Loc.T("已移出常用", "Removed from favorites"), () => { if (!ShelfData.Clips.Contains(entry) || entry.Categories.Contains(ShelfData.Favorites)) return; entry.Categories.Add(ShelfData.Favorites); _app.Shelf.Edited(); });
    }

    // A phrase written or changed in a small window; Ctrl+Enter saves, Esc cancels.
    private void EditPhrase(ClipEntry? entry)
    {
        var shell = SyncDialog(entry is null ? Loc.T("新建常用语", "New phrase") : entry.Manual ? Loc.T("编辑常用语", "Edit phrase") : Loc.T("编辑内容", "Edit text"), 460);
        shell.Body.Children.Add(PhraseEditor(shell.Window, entry, text =>
        {
            shell.Window.Close();
            // Deleted meanwhile, or the list read anew: what was written is kept as a phrase of its own.
            if (entry is null || ShelfData.Clips.FirstOrDefault(clip => clip.Id == entry.Id) is not { } now) Shelf.AddPhrase(ShelfData, text, DateTimeOffset.Now);
            else { now.Text = text; now.Kind = Shelf.Classify(text); _app.Shelf.DropRich(now.Id); }
            _app.Shelf.Edited();
        }, shell.Window.Close));
        shell.Window.ShowModal();
    }
    private StackPanel PhraseEditor(FrameworkElement styles, ClipEntry? entry, Action<string> save, Action cancel)
    {
        string before = entry?.Text ?? "";
        var box = new TextBox { Style = (Style)styles.FindResource("SettingsField"), Height = 130, AcceptsReturn = true, AcceptsTab = true, TextWrapping = TextWrapping.Wrap, VerticalContentAlignment = VerticalAlignment.Top, Padding = new Thickness(10, 8, 10, 8), Text = before };
        box.SetValue(ScrollViewer.VerticalScrollBarVisibilityProperty, ScrollBarVisibility.Auto); AutomationProperties.SetName(box, Loc.T("常用语内容", "Phrase text"));
        var note = TextLine(Loc.T("按 Ctrl + Enter 保存。", "Ctrl + Enter saves."), 12, TextSecondary); note.VerticalAlignment = VerticalAlignment.Center;
        var leave = ActionButton(Loc.T("取消", "Cancel"), cancel); leave.Style = (Style)styles.FindResource("SettingsOutlineButton");
        var keep = ActionButton(Loc.T("保存", "Save"), () => { }, primary: true); keep.Click += (_, _) => Save(); keep.Margin = new Thickness(8, 0, 0, 0); keep.IsEnabled = false;
        foreach (var button in new[] { leave, keep }) { button.MinWidth = 84; button.Padding = new Thickness(14, 6, 14, 6); }
        void Save() { if (keep.IsEnabled) save(box.Text); }
        box.TextChanged += (_, _) => keep.IsEnabled = box.Text.Trim().Length > 0 && box.Text != before;
        box.PreviewKeyDown += (_, e) => { if (e.Key == Key.Enter && Keyboard.Modifiers.HasFlag(ModifierKeys.Control)) { Save(); e.Handled = true; } };
        box.Loaded += (_, _) => { box.Focus(); box.CaretIndex = box.Text.Length; };
        var foot = new DockPanel { Margin = new Thickness(0, 16, 0, 0) }; var buttons = new StackPanel { Orientation = Orientation.Horizontal, Children = { leave, keep } };
        DockPanel.SetDock(buttons, Dock.Right); foot.Children.Add(buttons); foot.Children.Add(Inked(note));
        return new() { Children = { box, foot } };
    }
}
