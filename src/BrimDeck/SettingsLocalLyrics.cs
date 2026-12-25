using System.Diagnostics;
using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using BrimDeck.Core;

namespace BrimDeck;

// Settings › Music › Local lyrics: the lyric folders BrimDeck reads, and the songs it found in them. The lyrics come from the
// files in the folders as they are now: Windows reports changes, each start checks again, and "Read again" reads every folder at
// once. The songs list is filtered by one search box over titles, artists and albums, or by a folder; each
// song's "⋯" menu chooses which of its files to use, opens the folder, or keeps the song on online lyrics.
public partial class SettingsWindow
{
    private const string LocalLyricsSub = "local";

    // The page's parts that change as the folders are read; null while another page is shown.
    private sealed class LyricPage
    {
        public required StackPanel Folders;
        public required FrameworkElement Songs;
        public required Button ReadAgain;
        public required TextBlock ListLabel;
        public required Button ShowAll;
        public required ShelfRowList List;
        public required TextBlock Empty;
        public required TextBlock Order;
        public required Grid ListHost;
        public string Query = "";
        public string? Folder;
        public string? Removing;
        public string Note = "";
        // The songs the list shows were chosen from these, for this search and folder.
        public (IReadOnlyList<LocalLyricSong> From, string Query, string? Folder)? Shown;
        // What the folders' rows were built from.
        public string FoldersShown = "\0";
    }
    private LyricPage? _lyricPage;

    // What the library held when it was last read, kept for the next time the page opens. Reading it goes over every song and may wait for
    // the library's own work, so it is done off the window's thread (ReadLyricLibrary).
    private sealed record LyricLook(LocalLyricsLibrary Library, IReadOnlyList<LocalLyricFolder> Folders, IReadOnlyList<LocalLyricSong> Songs);
    private static LyricLook? _lyricLook;
    private LyricLook? KnownLyrics => _lyricLook is { } look && ReferenceEquals(look.Library, _app.LocalLyrics) ? look : null;

    private string LyricFoldersText() => KnownLyrics?.Folders.Count switch
    {
        null => "", 0 => Loc.T("未添加文件夹", "No folders"), 1 => Loc.T("1 个文件夹", "1 folder"), { } folders => Loc.T($"{folders} 个文件夹", $"{folders} folders")
    };
    private SubSpec LocalLyricsPage() => new()
    {
        Id = LocalLyricsSub, Title = Loc.T("本地歌词", "Local lyrics"), Section = "lyrics",
        Sections =
        [
            new()
            {
                Rows =
                [
                    ButtonRow("lyricFolders", Loc.T("歌词文件夹", "Lyric folders"), new RowButton(Loc.T("添加文件夹…", "Add folders…"), ChooseLyricFolders)).Body(LocalLyricsBody).Words("歌曲", "lrc", "krc", "qrc", "ttml", "songs")
                        .Help(Loc.T("歌曲在这些文件夹中有歌词时，优先使用本地歌词。\n支持 .lrc、.krc、.qrc、.ttml 文件，以及 MP3、FLAC、M4A 内嵌的歌词。", "Songs with lyrics in these folders use them first.\nReads .lrc, .krc, .qrc and .ttml files, and lyrics embedded in MP3, FLAC and M4A files."))
                ]
            }
        ]
    };

    private FrameworkElement LocalLyricsBody()
    {
        var before = _lyricPage; var folders = new StackPanel();
        var count = TextLine("", 12.5, TextSecondary); count.VerticalAlignment = VerticalAlignment.Center; count.Margin = new Thickness(8, 0, 12, 0); count.TextTrimming = TextTrimming.CharacterEllipsis;
        var showAll = ActionButton(Loc.T("显示全部", "Show all"), () => { if (_lyricPage is { } page) { page.Folder = null; RefreshLyrics(); } });
        var readAgain = ActionButton(Loc.T("重新读取", "Read again"), () => { var library = _app.LocalLyrics; Task.Run(library.ReadAgain); }); readAgain.Margin = new Thickness(0, 0, -11, 0);
        var heading = TextLine(Loc.T("歌曲", "Songs"), 14, TextPrimary, FontWeights.SemiBold); heading.VerticalAlignment = VerticalAlignment.Center;
        var head = new DockPanel { Height = 32, Margin = new Thickness(0, 14, 0, 4) };
        foreach (var button in new[] { readAgain, showAll }) { button.FontSize = 12.5; button.VerticalAlignment = VerticalAlignment.Center; DockPanel.SetDock(button, Dock.Right); head.Children.Add(button); }
        DockPanel.SetDock(heading, Dock.Left); head.Children.Add(heading); head.Children.Add(count);
        var list = new ShelfRowList(item => LyricSongRow((LocalLyricSong)item));
        list.Viewer.Style = (Style)FindResource("SettingsScrollViewer");
        var empty = TextLine("", 13, TextSecondary);
        empty.HorizontalAlignment = HorizontalAlignment.Center; empty.VerticalAlignment = VerticalAlignment.Top; empty.Margin = new Thickness(8, 28, 8, 0);
        empty.TextWrapping = TextWrapping.Wrap; empty.TextAlignment = TextAlignment.Center;
        // Until the page is laid out and the list fitted (FitLyricList), a height of its own keeps it from building every row.
        var host = new Grid { Height = 420, Margin = new Thickness(0, 6, 0, 0) };
        host.Children.Add(list); host.Children.Add(empty);
        var order = TextLine(Loc.T("按发现时间排列，最新的在前。", "Newest first."), 12, TextSecondary); order.Margin = new Thickness(0, 8, 0, 2);
        var songs = new StackPanel(); songs.Children.Add(head); songs.Children.Add(LyricSearch(before?.Query ?? "")); songs.Children.Add(host); songs.Children.Add(order);
        // The page built again in place (another theme or language) goes on with the search and the folder shown.
        _lyricPage = new LyricPage
        {
            Folders = folders, Songs = songs, ReadAgain = readAgain, ListLabel = count, ShowAll = showAll, List = list, Empty = empty, Order = order, ListHost = host,
            Query = before?.Query ?? "", Folder = before?.Folder, Removing = before?.Removing, Note = before?.Note ?? ""
        };
        ShowLyricFolders(_lyricPage);
        if (KnownLyrics is { } known && _lyricPage is { Folder: null, Query: "" }) ShowLyricSongs(_lyricPage, known, known.Songs);
        var body = new StackPanel(); body.Children.Add(folders); body.Children.Add(songs);
        return body;
    }

    private bool _lyricsWatched, _lyricsReading, _lyricsAsked;
    private void WatchLocalLyrics()
    {
        if (!_lyricsWatched) { _lyricsWatched = true; _app.LocalLyrics.Changed += LocalLyricsChanged; _scroll.SizeChanged += FitLyricList; }
        ReadLyricLibrary();
    }
    // Leaving the page (another page, or the window closing) stops listening to the library.
    private void LeaveLocalLyrics()
    {
        if (!_lyricsWatched) return;
        _lyricsWatched = false; _app.LocalLyrics.Changed -= LocalLyricsChanged; _scroll.SizeChanged -= FitLyricList;
        _lyricPage = null;
    }
    // Raised on the library's worker thread, often while a folder is read.
    private void LocalLyricsChanged() => Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, ReadLyricLibrary);

    // Reads the library and picks the songs to list, one reading at a time; what is asked for meanwhile is taken by the next.
    private async void ReadLyricLibrary()
    {
        _lyricsAsked = true;
        if (_lyricsReading) return;
        _lyricsReading = true;
        try
        {
            while (_lyricsAsked && _lyricsWatched)
            {
                _lyricsAsked = false;
                var library = _app.LocalLyrics; var page = _lyricPage; string query = page?.Query.Trim() ?? ""; string? folder = page?.Folder;
                var (look, songs) = await Task.Run(() =>
                {
                    var now = new LyricLook(library, library.Folders, library.Songs);
                    return (now, page is null ? now.Songs : ChooseLyricSongs(now.Songs, folder, query));
                });
                if (!_lyricsWatched) return;
                int? folders = KnownLyrics?.Folders.Count; bool first = folders is null;
                _lyricLook = look;
                if (folders != look.Folders.Count) RefreshRows();
                // The page was left or built again, or shows something else by now.
                if (page is null || !ReferenceEquals(page, _lyricPage) || page.Query.Trim() != query || page.Folder != folder) { _lyricsAsked |= _lyricPage is not null; continue; }
                if (folder is not null && !look.Folders.Any(known => LocalLyricsLibrary.Same(known.Path, folder))) { page.Folder = null; _lyricsAsked = true; continue; }
                ShowLyricFolders(page); ShowLyricSongs(page, look, songs);
                if (first) { ComeIn(page.Folders); ComeIn(page.Songs); }
            }
        }
        finally { _lyricsReading = false; }
    }
    // After a choice on the page: the folders at once, the songs as soon as they are picked.
    private void RefreshLyrics() { if (_lyricPage is { } page) ShowLyricFolders(page); ReadLyricLibrary(); }

    private async void ChooseLyricFolders()
    {
        var dialog = new Microsoft.Win32.OpenFolderDialog { Multiselect = true, Title = Loc.T("选择歌词文件夹", "Choose lyric folders") };
        if (dialog.ShowDialog(this) != true || dialog.FolderNames.Length == 0) return;
        var library = _app.LocalLyrics; var page = _lyricPage;
        var notes = await Task.Run(() => library.Add(dialog.FolderNames));
        if (page is null || !ReferenceEquals(page, _lyricPage)) return;
        page.Note = string.Join("\n", notes.Select(note => note.Merged.Count > 0
            ? Loc.T($"已将 {string.Join("、", note.Merged)} 并入 {note.Folder}。", $"Merged {string.Join(", ", note.Merged)} into {note.Folder}.")
            : LocalLyricsLibrary.Same(note.Folder, note.Parent)
                ? Loc.T($"{note.Folder} 已在列表中。", $"{note.Folder} is already listed.")
                : Loc.T($"{note.Folder} 已包含在 {note.Parent} 中，没有重复添加。", $"{note.Folder} is already in {note.Parent}.")));
        page.Folder = null;
        RefreshLyrics();
    }

    private void ShowLyricFolders(LyricPage page)
    {
        var shown = KnownLyrics?.Folders;
        // The library tells of every file it reads; the rows are made again only for what they show.
        string now = shown is null ? "" : string.Join('\n', shown.Select(folder => folder.ToString()).Append(page.Folder).Append(page.Removing).Append(page.Note));
        if (now == page.FoldersShown) return;
        page.FoldersShown = now; RememberFocus(); page.Folders.Children.Clear();
        foreach (var folder in shown ?? [])
        {
            page.Folders.Children.Add(LyricFolderRow(page, folder));
            page.Folders.Children.Add(new Border { Height = 1, Background = UI.Brush(_palette.RowDivider) });
        }
        bool none = shown is not { Count: > 0 };
        string note = shown is null ? Loc.T("正在读取…", "Reading…")
            : none ? Loc.T("还没有添加文件夹。单击“添加文件夹…”，选择存放歌词的文件夹，可以一次选多个。", "No folders yet. Click Add folders… and choose the folders that hold lyrics; several can be chosen at once.")
            : page.Note;
        if (note.Length > 0)
        {
            var text = TextLine(note, none ? 13 : 12, TextSecondary); text.TextWrapping = TextWrapping.Wrap; text.LineHeight = 20;
            text.Margin = none ? new Thickness(8, 26, 8, 26) : new Thickness(0, 9, 0, 0);
            if (none) text.TextAlignment = TextAlignment.Center;
            page.Folders.Children.Add(text);
        }
        RestoreFocus();
    }

    // One folder: its path and, under it, what it holds or is doing; a click on it shows only its songs. At the right, the remove
    // button, which asks in the row first when the folder holds songs.
    private FrameworkElement LyricFolderRow(LyricPage page, LocalLyricFolder folder)
    {
        bool selected = page.Folder is { } only && LocalLyricsLibrary.Same(only, folder.Path);
        var row = new Grid { MinHeight = 54 }; row.ColumnDefinitions.Add(new ColumnDefinition()); row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        string songs = folder.Songs > 0 ? Loc.T($"{folder.Songs} 首", folder.Songs == 1 ? "1 song" : $"{folder.Songs} songs") : Loc.T("没有找到歌词", "No lyrics found");
        var (detail, color) = folder.State switch
        {
            LocalFolderState.Reading => (Loc.T($"正在读取 {folder.Done} / {folder.Total}", $"Reading {folder.Done} of {folder.Total}"), TextSecondary),
            LocalFolderState.Waiting => (Loc.T("等待读取", "Waiting"), TextSecondary),
            LocalFolderState.Looking => (Loc.T($"正在查找歌词文件… 已查看 {folder.Looked.ToString("N0", CultureInfo.InvariantCulture)} 个文件",
                $"Looking for lyric files… {folder.Looked.ToString("N0", CultureInfo.InvariantCulture)} files checked"), TextSecondary),
            LocalFolderState.Missing => (Loc.T("找不到这个文件夹，接回后自动恢复", "Folder not found; read again when it is back"), _palette.CautionText),
            LocalFolderState.Denied => (Loc.T("没有读取权限", "No permission to read"), _palette.Negative),
            _ => (songs + (folder.Watched ? "" : Loc.T(" · 不能自动更新，每次启动时检查", " · Checked at start only")) + (selected ? Loc.T("，下面只列出其中的歌曲", ", the only ones listed below") : ""), selected ? _palette.Link : TextSecondary)
        };
        var name = TextLine(folder.Path, 14); name.TextTrimming = TextTrimming.CharacterEllipsis;
        var state = TextLine(detail, 12, color); state.TextTrimming = TextTrimming.CharacterEllipsis; state.Margin = new Thickness(0, 2, 0, 0);
        var lines = new StackPanel { VerticalAlignment = VerticalAlignment.Center }; lines.Children.Add(name); lines.Children.Add(state);
        if (folder.Songs > 0 && folder.State is LocalFolderState.Ready)
        {
            var pick = ActionButton("", () => { page.Folder = selected ? null : folder.Path; page.Query = page.Folder is null ? page.Query : ""; if (page.Folder is not null) ClearLyricSearch(); RefreshLyrics(); });
            pick.Content = lines; pick.Height = 44; pick.HorizontalContentAlignment = HorizontalAlignment.Stretch; pick.Padding = new Thickness(7, 0, 7, 0); pick.Margin = new Thickness(-8, 0, 8, 0);
            if (selected) pick.SetResourceReference(BackgroundProperty, "SettingsAccentTint");
            pick.ToolTip = selected ? Loc.T("显示全部歌曲", "Show all songs") : Loc.T("只看这个文件夹中的歌", "Show only the songs in this folder");
            AutomationProperties.SetName(pick, folder.Path); AutomationProperties.SetHelpText(pick, detail);
            row.Children.Add(pick);
        }
        else { lines.Margin = new Thickness(0, 0, 16, 0); row.Children.Add(lines); }
        void RemoveFolder() { var library = _app.LocalLyrics; Task.Run(() => library.Remove(folder.Path)); }
        var right = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        if (page.Removing is { } removing && LocalLyricsLibrary.Same(removing, folder.Path))
        {
            var ask = TextLine(Loc.T($"移除后不再使用其中的 {folder.Songs} 首歌词", folder.Songs == 1 ? "Its lyrics will no longer be used" : $"Its {folder.Songs} lyrics will no longer be used"), 12.5, TextSecondary);
            ask.VerticalAlignment = VerticalAlignment.Center; ask.Margin = new Thickness(0, 0, 10, 0); right.Children.Add(ask);
            var cancel = ActionButton(Loc.T("取消", "Cancel"), () => { page.Removing = null; ShowLyricFolders(page); }); cancel.Style = (Style)FindResource("SettingsOutlineButton");
            var remove = ActionButton(Loc.T("移除", "Remove"), () => { page.Removing = null; page.Note = ""; ShowLyricFolders(page); RemoveFolder(); }); remove.Style = (Style)FindResource("SettingsDangerButton"); remove.Margin = new Thickness(8, 0, 0, 0);
            foreach (var button in new[] { cancel, remove }) { button.FontSize = 12.5; button.MinHeight = 30; button.Padding = new Thickness(13, 0, 13, 0); right.Children.Add(button); }
        }
        else
        {
            var remove = RemoveButton(folder.Path, () =>
            {
                // A folder with no songs in it goes at once: there is nothing to lose.
                if (folder.Songs == 0) { page.Note = ""; RemoveFolder(); return; }
                page.Removing = folder.Path; ShowLyricFolders(page);
            });
            remove.Margin = new Thickness(0, 0, -8, 0); right.Children.Add(remove);
        }
        Grid.SetColumn(right, 1); row.Children.Add(right);
        return row;
    }

    private TextBox? _lyricSearch;
    private void ClearLyricSearch() { if (_lyricSearch is { Text.Length: > 0 } box) box.Clear(); }
    private FrameworkElement LyricSearch(string text)
    {
        var field = SearchField(Loc.T("搜索歌名、歌手或专辑", "Search titles, artists or albums"), out var box); _lyricSearch = box; box.Text = text;
        box.TextChanged += (_, _) =>
        {
            if (_lyricPage is not { } page) return;
            page.Query = box.Text;
            if (box.Text.Trim().Length > 0) page.Folder = null;
            RefreshLyrics();
        };
        return field;
    }

    private static IReadOnlyList<LocalLyricSong> ChooseLyricSongs(IReadOnlyList<LocalLyricSong> all, string? folder, string query)
    {
        if (folder is null && query.Length == 0) return all;
        IEnumerable<LocalLyricSong> songs = all;
        if (folder is not null) songs = songs.Where(song => song.Files.Any(file => LocalLyricsLibrary.Inside(file.Path, folder)));
        if (query.Length > 0)
        {
            // Titles first, then artists, then albums; the newest first within each.
            static int Score(LocalLyricEntry entry, string query) =>
                entry.Title.Contains(query, StringComparison.CurrentCultureIgnoreCase) ? 0 : entry.Artist.Contains(query, StringComparison.CurrentCultureIgnoreCase) ? 1
                : entry.Album.Contains(query, StringComparison.CurrentCultureIgnoreCase) ? 2 : 9;
            songs = songs.Select(song => (Song: song, Score: Score(song.Use, query))).Where(row => row.Score < 9).OrderBy(row => row.Score).Select(row => row.Song);
        }
        return songs.ToList();
    }

    private void ShowLyricSongs(LyricPage page, LyricLook look, IReadOnlyList<LocalLyricSong> shown)
    {
        string query = page.Query.Trim(); bool busy = look.Folders.Any(folder => folder.State is LocalFolderState.Waiting or LocalFolderState.Looking or LocalFolderState.Reading);
        page.Songs.Visibility = look.Folders.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        page.ReadAgain.IsEnabled = !busy; page.ReadAgain.Content = busy ? Loc.T("正在读取…", "Reading…") : Loc.T("重新读取", "Read again");
        // The library hands out the same songs until they change.
        if (page.Shown is not { } before || !ReferenceEquals(before.From, look.Songs) || before.Query != query || before.Folder != page.Folder)
        {
            // Songs that came or went leave the reader where they were; another search or folder starts at the top.
            double offset = page.Shown is { } same && same.Query == query && same.Folder == page.Folder ? page.List.Viewer.VerticalOffset : 0;
            page.Shown = (look.Songs, query, page.Folder); page.List.ItemsSource = shown;
            if (offset > 0) Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, () => page.List.Viewer.ScrollToVerticalOffset(offset));
            else page.List.Viewer.ScrollToTop();
        }
        page.ListLabel.Text = page.Folder is { } only ? Loc.T($"{only} 中的 {shown.Count} 首", $"{shown.Count} in {only}")
            : query.Length > 0 ? Loc.T($"找到 {shown.Count} 首", $"{shown.Count} found")
            : shown.Count > 0 ? Loc.T($"{shown.Count} 首", shown.Count == 1 ? "1 song" : $"{shown.Count} songs") : "";
        page.Order.Visibility = query.Length == 0 && shown.Count > 6 ? Visibility.Visible : Visibility.Collapsed;
        page.ShowAll.Visibility = page.Folder is not null ? Visibility.Visible : Visibility.Collapsed;
        page.Empty.Text = query.Length > 0 ? Loc.T($"没有找到与“{query}”相关的歌曲。", $"Nothing matches “{query}”.") : busy ? "" : Loc.T("这些文件夹中没有找到歌词。", "No lyrics were found in these folders.");
        page.Empty.Visibility = shown.Count == 0 && page.Empty.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, () => FitLyricList(null, null));
    }

    // The list fills the window below the search box, or is as high as its songs, so the page itself does not scroll unless the folders
    // take the room.
    private const double LyricSongHeight = 52;
    private void FitLyricList(object? sender, SizeChangedEventArgs? e)
    {
        if (_lyricPage is not { } page || _scroll.ViewportHeight <= 0) return;
        double top;
        try { top = page.ListHost.TranslatePoint(new Point(0, 0), _content).Y; }
        catch (InvalidOperationException) { return; }
        // Under the list: the order, the card's edge and the page's own margins.
        double room = Math.Max(260, _scroll.ViewportHeight - top - _content.Margin.Top - _content.Margin.Bottom - 11 - (page.Order.Visibility == Visibility.Visible ? 28 : 0));
        double height = page.List.Items.Count == 0 ? 90 : Math.Min(room, page.List.Items.Count * LyricSongHeight);
        if (Math.Abs(page.ListHost.Height - height) > .5 || double.IsNaN(page.ListHost.Height)) page.ListHost.Height = height;
    }

    private static string KindName(LocalLyricKind kind) => kind switch
    {
        LocalLyricKind.Word => Loc.T("逐字", "Word timed"),
        LocalLyricKind.Line => Loc.T("逐行", "Line timed"),
        _ => Loc.T("无时间", "No timing"),
    };

    // One song: its title over its artist and album; at the right the count of its files when it has more than one, how its lyrics are
    // timed, and the "⋯" menu. Pointed at, it tells the file it uses.
    private FrameworkElement LyricSongRow(LocalLyricSong song)
    {
        string query = _lyricPage?.Query.Trim() ?? ""; var use = song.Use;
        var row = new Grid { Background = Brushes.Transparent, ToolTip = use.Path };
        row.ColumnDefinitions.Add(new ColumnDefinition()); row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var text = new StackPanel { Margin = new Thickness(0, 0, 16, 0), VerticalAlignment = VerticalAlignment.Center };
        var title = TextLine("", 14, song.Off ? TextTertiary : TextPrimary); title.TextTrimming = TextTrimming.CharacterEllipsis;
        AddMarked(title.Inlines, use.Title.Length > 0 ? use.Title : System.IO.Path.GetFileNameWithoutExtension(use.Path), query); text.Children.Add(title);
        string about = use.Artist + (use.Album.Length > 0 && use.Artist.Length > 0 ? " · " : "") + use.Album;
        if (about.Length > 0) { var meta = TextLine("", 12, song.Off ? TextTertiary : TextSecondary); meta.TextTrimming = TextTrimming.CharacterEllipsis; meta.Margin = new Thickness(0, 2, 0, 0); AddMarked(meta.Inlines, about, query); text.Children.Add(meta); }
        row.Children.Add(text);
        string files = song.Files.Count > 1 && !song.Off ? Loc.T($"{song.Files.Count} 份", $"{song.Files.Count} files") + "　" : "";
        var kind = TextLine(files + (song.Off ? Loc.T("不使用", "Not used") : KindName(use.Kind)), 12.5, TextSecondary);
        kind.VerticalAlignment = VerticalAlignment.Center; kind.Margin = new Thickness(0, 0, 8, 0); Grid.SetColumn(kind, 1); row.Children.Add(kind);
        var dots = Stroke("M 3,8 V 8.1 M 8,8 V 8.1 M 13,8 V 8.1", 16, 16, TextSecondary); dots.StrokeThickness = 2.2;
        dots.SetBinding(Shape.StrokeProperty, new System.Windows.Data.Binding("Foreground") { RelativeSource = new System.Windows.Data.RelativeSource(System.Windows.Data.RelativeSourceMode.FindAncestor, typeof(Button), 1) });
        // The dots themselves end where the buttons above do.
        var more = new Button { Style = (Style)FindResource("SettingsGlyphButton"), Content = dots, Width = 28, Height = 28, Padding = new Thickness(0), Margin = new Thickness(0, 0, -7, 0), VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(more, Loc.T("更多操作：", "More: ") + use.Title);
        more.Click += (_, _) => LyricSongMenu(more, song).IsOpen = true; Grid.SetColumn(more, 2); row.Children.Add(more);
        return new Border { Child = row, Height = LyricSongHeight, BorderBrush = UI.Brush(_palette.RowDivider), BorderThickness = new Thickness(0, 0, 0, 1), Padding = new Thickness(0, 0, 7, 0) };
    }

    // The words with each part that matches the search in the accent color.
    private void AddMarked(InlineCollection inlines, string words, string query)
    {
        int at = 0;
        while (query.Length > 0 && at < words.Length && words.IndexOf(query, at, StringComparison.CurrentCultureIgnoreCase) is >= 0 and var found)
        {
            if (found > at) inlines.Add(new Run(words[at..found]));
            inlines.Add(new Run(words.Substring(found, query.Length)) { Foreground = UI.Brush(_palette.Link) });
            at = found + query.Length;
        }
        if (at < words.Length) inlines.Add(new Run(words[at..]));
    }

    private ContextMenu LyricSongMenu(Button anchor, LocalLyricSong song)
    {
        var menu = AppMenu(anchor); var library = _app.LocalLyrics;
        if (song.Files.Count > 1)
        {
            var heading = new MenuItem { Header = new BrowserLabel { Text = Loc.T("使用哪一份歌词", "Lyrics to use"), FontSize = 11.5 }, IsEnabled = false };
            menu.Items.Add(heading);
            var folders = KnownLyrics?.Folders ?? [];
            foreach (var file in song.Files)
            {
                // One line each: a tick on the file used, its name, then how it is timed and its folder.
                string folder = folders.FirstOrDefault(f => LocalLyricsLibrary.Inside(file.Path, f.Path))?.Path ?? "";
                var line = new StackPanel { Orientation = Orientation.Horizontal };
                var tick = Stroke("M 2,6.2 L 4.8,9 L 10,3", 12, 12, _palette.Accent);
                tick.StrokeThickness = 1.6; tick.Margin = new Thickness(0, 0, 10, 0);
                tick.Visibility = file.Path == song.Use.Path ? Visibility.Visible : Visibility.Hidden;
                line.Children.Add(tick);
                line.Children.Add(new BrowserLabel { Text = System.IO.Path.GetFileName(file.Path), TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 300, VerticalAlignment = VerticalAlignment.Center });
                line.Children.Add(new BrowserLabel { Text = KindName(file.Kind) + (folder.Length > 0 ? " · " + folder : ""), Opacity = .6, FontSize = 11.5, Margin = new Thickness(10, 1, 0, 0),
                    TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 240, VerticalAlignment = VerticalAlignment.Center });
                var item = new MenuItem { Header = line, ToolTip = file.Path };
                AutomationProperties.SetName(item, file.Path);
                item.Click += (_, _) => Task.Run(() => library.Choose(song.Key, file.Path));
                menu.Items.Add(item);
            }
            menu.Items.Add(new Separator());
        }
        // With the files listed, the actions line up with their names, past the ticks' column.
        var indent = new Thickness(song.Files.Count > 1 ? 22 : 0, 0, 0, 0);
        var open = new MenuItem { Header = new BrowserLabel { Text = Loc.T("打开所在文件夹", "Show in folder"), Margin = indent } };
        open.Click += (_, _) => Task.Run(() =>
        {
            try { Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{song.Use.Path}\"") { UseShellExecute = false })?.Dispose(); }
            catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException) { }
        });
        menu.Items.Add(open);
        var off = new MenuItem { Header = new BrowserLabel { Text = song.Off ? Loc.T("使用本地歌词", "Use local lyrics") : Loc.T("这首歌不使用本地歌词", "Do not use local lyrics for this song"), Margin = indent } };
        off.Click += (_, _) => Task.Run(() => library.SetOff(song.Key, !song.Off));
        menu.Items.Add(off);
        return menu;
    }
}
