using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Microsoft.Win32;
using BrimDeck.Core;
using BrimDeck.Native;

namespace BrimDeck;

// General › 备份: exporting the settings to a file and importing one (ConfigBackup, App.Backup.cs). Each window is built from a view of plain data, so that every state of it can be
// drawn without the file or the PC it describes.
public sealed partial class SettingsWindow
{
    private static string BackupFilter => Loc.T("BrimDeck 配置 (*.brimbackup)|*.brimbackup", "BrimDeck settings (*.brimbackup)|*.brimbackup");

    private static string ExportTitle => Loc.T("导出全部设置", "Export all settings");
    private static string ImportTitle => Loc.T("导入全部设置", "Import all settings");

    private async void OpenFolder(string folder, string? select = null)
    {
        try
        {
            string arguments = select is null ? "\"" + folder + "\"" : "/select,\"" + select + "\"";
            await Task.Run(() => { Directory.CreateDirectory(folder); Process.Start(new ProcessStartInfo("explorer.exe", arguments) { UseShellExecute = true })?.Dispose(); });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        { SaveStatus(Loc.T("无法打开文件夹。", "The folder could not be opened."), true); }
    }

    // ---- Export ----

    internal sealed record BackupExportParts(StackPanel Root, CheckBox? Themes, CheckBox? Sounds, CheckBox? Prices, CheckBox? Keys, TextBlock Status, Button Export);

    // The export window: the settings always, a check box for each other part this PC has (themes, imported sounds, prices, keys), and
    // what stays out.
    private BackupExportParts BackupExportView(int themes, int sounds, int prices, int keys, bool customScripts)
    {
        var root = new StackPanel();
        var intro = BackupText(Loc.T("导出 BrimDeck 的全部设置，包括所有配置方案、自动切换规则和每台显示器使用的配置方案。可以在其他电脑上导入。",
            "Exports all of BrimDeck's settings, with every profile, the automatic switch rules and the profile each display uses. They can be imported on another PC."), TextPrimary);
        root.Children.Add(intro);
        var rows = new StackPanel { Margin = new Thickness(0, 10, 0, 0) };
        CheckBox? Part(string title, string count, bool on)
        {
            var words = TextLine(title, 13); words.Inlines.Add(new System.Windows.Documents.Run("  " + count) { FontSize = 12, Foreground = UI.Brush(TextSecondary) });
            var check = new CheckBox { Style = (Style)FindResource("SettingsCheck"), IsChecked = on, Content = words, Margin = new Thickness(0, 5, 0, 5), HorizontalAlignment = HorizontalAlignment.Left };
            AutomationProperties.SetName(check, title + ", " + count);
            rows.Children.Add(check);
            return check;
        }
        var themeSwitch = themes > 0 ? Part(Loc.T("自定义主题", "Custom themes"), Loc.T($"{themes} 个", themes == 1 ? "1 theme" : $"{themes} themes"), true) : null;
        var soundSwitch = sounds > 0 ? Part(Loc.T("导入的提示音", "Imported sounds"), Loc.T($"{sounds} 个文件", sounds == 1 ? "1 file" : $"{sounds} files"), true) : null;
        var priceSwitch = prices > 0 ? Part(Loc.T("手动添加的模型单价", "Model prices added by hand"), Loc.T($"{prices} 个模型", prices == 1 ? "1 model" : $"{prices} models"), true) : null;
        var keySwitch = keys > 0 ? Part(Loc.T("API 密钥", "API keys"), Loc.T($"{keys} 个来源", keys == 1 ? "1 source" : $"{keys} sources"), false) : null;
        if (rows.Children.Count > 0) root.Children.Add(rows);
        if (keySwitch is not null)
        {
            var warning = BackupText(Loc.T("密钥会以明文写入文件。不要把这个文件发给别人，也不要放在别人能看到的地方。",
                "The keys are written to the file as plain text. Do not send the file to anyone or keep it where others can see it."), "#F0A6AA", 12);
            warning.SetResourceReference(TextBlock.ForegroundProperty, "SettingsError");
            warning.Margin = new Thickness(26, 0, 0, 4);
            warning.Visibility = Visibility.Collapsed;
            keySwitch.Checked += (_, _) => warning.Visibility = Visibility.Visible;
            keySwitch.Unchecked += (_, _) => warning.Visibility = Visibility.Collapsed;
            root.Children.Add(warning);
        }
        var left = BackupText(Loc.T("账号登录状态和剪贴板同步的连接不会导出，导入后需要重新登录和连接。",
            "Sign-ins and the clipboard sync's connections are not exported; sign in and connect again after importing."), TextTertiary, 11.5);
        left.Margin = new Thickness(0, 14, 0, 0);
        root.Children.Add(left);
        var data = BackupText(Loc.T("剪贴板记录、文件中转、通知记录、日程、待办和便签也不会导出。",
            "The clipboard history, the file transfer, the notices, events, to-dos and notes are not exported either."), TextTertiary, 11.5);
        data.Margin = new Thickness(0, 4, 0, 0);
        root.Children.Add(data);
        if (customScripts)
        {
            var scripts = BackupText(Loc.T("自定义来源的脚本会原样导出，写在脚本里的密钥也会一起导出。",
                "The scripts of custom sources are exported as they are, with any key written in them."), TextTertiary, 11.5);
            scripts.Margin = new Thickness(0, 4, 0, 0);
            root.Children.Add(scripts);
        }
        var status = BackupStatus();
        root.Children.Add(status);
        var export = BackupButton(Loc.T("导出…", "Export…"));
        root.Children.Add(BackupButtons(BackupClose(Loc.T("取消", "Cancel")), export));
        return new(root, themeSwitch, soundSwitch, priceSwitch, keySwitch, status, export);
    }

    // After the file is written: where it is, and a button that shows it in its folder.
    private StackPanel BackupExportedView(string path, Action? show = null)
    {
        var root = new StackPanel();
        root.Children.Add(BackupText(Loc.T("已导出到：", "Exported to:"), TextPrimary));
        var file = BackupText(path, TextSecondary); file.Margin = new Thickness(0, 4, 0, 0);
        root.Children.Add(file);
        var open = BackupButton(Loc.T("在文件夹中显示", "Show in folder"), primary: false);
        if (show is not null) open.Click += (_, _) => show();
        root.Children.Add(BackupButtons(open, BackupClose(Loc.T("完成", "Done"), primary: true)));
        return root;
    }

    // Reads and writes files in the background. The window can be closed meanwhile: what was being read is dropped, and a file being
    // written is still finished, with a word in the settings window on how it went.
    private void ExportBackup()
    {
        if (_backupOpening) return;
        var settings = S.Copy();
        bool customScripts = settings.Apps.Any(app => app.QuotaSource == ProviderId.Custom && app.Script.Trim().Length > 0);
        var shell = SyncDialog(ExportTitle); bool closed = false; shell.Window.Closed += (_, _) => closed = true;
        shell.Body.Children.Add(BackupText(Loc.T("正在读取可以导出的内容…", "Reading what can be exported…"), TextSecondary));
        ShowOnceRead(shell.Window, Fill());

        async Task Fill()
        {
            var (themes, sounds, prices, keys) = await Task.Run(() => _app.CountExport(settings));
            if (closed) return;
            var view = BackupExportView(themes, sounds, prices, keys, customScripts);
            shell.Body.Children.Clear();
            shell.Body.Children.Add(view.Root);
            view.Export.Click += async (_, _) =>
            {
                bool withKeys = view.Keys?.IsChecked == true;
                var dialog = new SaveFileDialog { Title = ExportTitle, Filter = BackupFilter, DefaultExt = ConfigBackup.Extension, AddExtension = true,
                    OverwritePrompt = true, FileName = ConfigBackup.FileName(DateTime.Today, withKeys) };
                if (dialog.ShowDialog(shell.Window) != true) return;
                string path = dialog.FileName;
                var ready = BackupBusy(view.Root, view.Status, view.Export, Loc.T("正在导出…", "Exporting…"));
                try { await _app.ExportAsync(path, view.Themes?.IsChecked == true, view.Sounds?.IsChecked == true, view.Prices?.IsChecked == true, withKeys); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    if (closed) SaveStatus(Loc.T($"设置没有导出，无法写入 {path}", $"The settings were not exported: {path} could not be written"), true);
                    else ready(Loc.T("无法写入这个位置，请换一个文件夹再试。", "The file could not be written there. Try another folder."));
                    return;
                }
                catch (BackupException ex)
                {
                    if (closed) SaveStatus(Loc.T("设置没有导出：", "The settings were not exported: ") + BackupProblemText(ex), true); else ready(BackupProblemText(ex));
                    return;
                }
                if (closed) { Toast(Loc.T("设置已导出", "The settings were exported")); return; }
                shell.Body.Children.Clear();
                shell.Body.Children.Add(BackupExportedView(path, () => OpenFolder(Path.GetDirectoryName(path)!, path)));
            };
        }
    }

    // Opens a window that is filled from the background: whole when the reading is quick; otherwise it opens with the words it has, which
    // say what is waited for.
    private bool _backupOpening;
    private async void ShowOnceRead(Window dialog, Task filled)
    {
        _backupOpening = true;
        try { await Task.WhenAny(filled, Task.Delay(BackupReadSoon)); } finally { _backupOpening = false; }
        if (IsLoaded) dialog.ShowModal();
    }
    private const int BackupReadSoon = 200;

    // Shuts a view while its file is read or written, with what is being done on the button that started it. The result opens it again, with
    // what went wrong.
    private static Action<string> BackupBusy(StackPanel root, TextBlock status, Button button, string doing)
    {
        object words = button.Content;
        SetBackupStatus(status, ""); root.IsEnabled = false; button.Content = doing;
        return problem => { button.Content = words; root.IsEnabled = true; SetBackupStatus(status, problem); button.Focus(); };
    }

    // ---- Import ----

    internal sealed record BackupImportParts(StackPanel Root, IReadOnlyList<ComboBox> Displays, TextBlock Status, Button Import, Button Choose);

    // The import window: where the file comes from and what it holds, a choice of display here for each display of the file this PC
    // does not have, and what the import replaces. here: this PC's displays with their labels; guesses: the one each starts at.
    // keptAgents: whether the tools the file had turned on differ from this PC's; keptReading: the rows whose message reading
    // differs; keptCommands: whether the command line's reach does. All stay as this PC has them, and the window says so.
    private BackupImportParts BackupImportView(string fileName, BackupPackage package, IReadOnlyList<BackupDisplay> missing,
        IReadOnlyList<BackupDisplay> here, IReadOnlyList<string?> guesses, bool keptAgents = false, IReadOnlyList<string>? keptReading = null, bool keptCommands = false)
    {
        var root = new StackPanel();
        var name = TextLine(fileName, 13, TextPrimary, FontWeights.SemiBold); name.TextTrimming = TextTrimming.CharacterEllipsis; name.ToolTip = fileName;
        root.Children.Add(name);
        var manifest = package.Manifest;
        string time = manifest.Exported.Here().ToString("yyyy-MM-dd HH:mm", System.Globalization.CultureInfo.InvariantCulture);
        string origin = manifest.BeforeImport ? Loc.T($"导入前自动备份 · {time}", $"Saved automatically before an import · {time}")
            : manifest.Computer.Length > 0 ? Loc.T($"{manifest.Computer} 导出 · {time} · BrimDeck {manifest.Version}", $"Exported on {manifest.Computer} · {time} · BrimDeck {manifest.Version}")
            : Loc.T($"导出于 {time} · BrimDeck {manifest.Version}", $"Exported {time} · BrimDeck {manifest.Version}");
        var from = TextLine(origin, 11.5, TextTertiary); from.Margin = new Thickness(0, 3, 0, 0); from.TextTrimming = TextTrimming.CharacterEllipsis;
        root.Children.Add(from);

        // What it holds, one line each.
        var settings = package.Settings;
        int profiles = Math.Max(1, settings.Profiles.Count), rules = settings.ProfileRules.Count, sources = settings.Apps.Count;
        var lines = new List<(string, string)>
        {
            (Loc.T("设置", "Settings"), Loc.T($"{profiles} 套配置 · {rules} 条自动切换规则 · {sources} 个用量来源",
                $"{Plural(profiles, "profile")} · {Plural(rules, "switch rule")} · {Plural(sources, "source")}"))
        };
        int mailboxes = settings.MailAccounts.Count;
        if (mailboxes > 0)
        {
            // The backup made before an import carries the codes and sign-ins it had: all of them, some, or none.
            int codes = settings.MailAccounts.Count(account => package.Keys.ContainsKey(account.Id));
            string count = Plural(mailboxes, "mailbox", "mailboxes");
            lines.Add((Loc.T("邮箱", "Mailboxes"), codes == 0 ? Loc.T($"{mailboxes} 个", count)
                : codes == mailboxes ? Loc.T($"{mailboxes} 个，含授权码与登录", count + ", with their codes and sign-ins")
                : Loc.T($"{mailboxes} 个，其中 {codes} 个含授权码与登录", $"{count}, {codes} with their codes and sign-ins")));
        }
        if (package.Themes.Count > 0) lines.Add((Loc.T("自定义主题", "Custom themes"), Loc.T($"{package.Themes.Count} 个", Plural(package.Themes.Count, "theme"))));
        if (package.Sounds.Count > 0) lines.Add((Loc.T("提示音", "Sounds"), Loc.T($"{package.Sounds.Count} 个文件", Plural(package.Sounds.Count, "file"))));
        if (package.Prices.Count > 0) lines.Add((Loc.T("模型单价", "Model prices"), Loc.T($"{package.Prices.Count} 个模型", Plural(package.Prices.Count, "model"))));
        // The keys of source rows only: a backup made before an import carries the mailboxes' codes too, told on their own line.
        int keyed = package.Keys.Keys.Count(id => settings.Entry(id) is not null);
        lines.Add((Loc.T("API 密钥", "API keys"), keyed > 0 ? Loc.T($"{keyed} 个来源", Plural(keyed, "source")) : Loc.T("不包含", "None")));
        var table = new StackPanel { Margin = new Thickness(0, 10, 0, 0) };
        foreach (var (label, held) in lines)
        {
            var line = new Grid { MinHeight = 34 }; line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); line.ColumnDefinitions.Add(new ColumnDefinition());
            var kind = TextLine(label, 12.5); kind.VerticalAlignment = VerticalAlignment.Center; kind.Margin = new Thickness(0, 0, 16, 0); line.Children.Add(kind);
            var value = BackupText(held, TextSecondary, 12); value.TextAlignment = TextAlignment.Right; value.VerticalAlignment = VerticalAlignment.Center; value.Margin = new Thickness(0, 6, 0, 6); Grid.SetColumn(value, 1); line.Children.Add(value);
            table.Children.Add(line); table.Children.Add(new Border { Height = 1, Background = UI.Brush(_palette.RowDivider) });
        }
        root.Children.Add(table);

        var combos = new List<ComboBox>();
        if (missing.Count > 0)
        {
            var heading = TextLine(Loc.T("显示器", "Displays"), 13, TextPrimary, FontWeights.SemiBold); heading.Margin = new Thickness(0, 20, 0, 0);
            root.Children.Add(heading);
            var note = BackupText(missing.Count == 1
                ? Loc.T("文件里的这台显示器在这台电脑上没有找到。选择这台电脑上对应的显示器，它的设置会转到所选的显示器上：",
                    "This display from the file was not found on this PC. Choose the display here that takes its place; its settings move to it:")
                : Loc.T("文件里的这些显示器在这台电脑上没有找到。为每台选择这台电脑上对应的显示器，它们的设置会转到所选的显示器上：",
                    "These displays from the file were not found on this PC. Choose the display here that takes the place of each; their settings move to it:"), TextSecondary);
            note.Margin = new Thickness(0, 4, 0, 4);
            root.Children.Add(note);
            var options = here.Select(d => d.Name).Append(Loc.T("不对应", "None")).ToList();
            for (int i = 0; i < missing.Count; i++)
            {
                var old = missing[i];
                string label = old.Name.Length > 0 ? old.Name : Loc.T("显示器", "Display");
                int start = guesses.ElementAtOrDefault(i) is { } guess && here.ToList().FindIndex(d => d.Id == guess) is >= 0 and var at ? at : options.Count - 1;
                var combo = new ComboBox { Width = 270, Style = (Style)FindResource("SettingsCombo"), ItemsSource = options, SelectedIndex = start };
                AutomationProperties.SetName(combo, label); PopupMotion.Attach(combo);
                combos.Add(combo);
                var row = Row(label, combo); row.MinHeight = 40;
                if (row.Children[0] is StackPanel { Children: [TextBlock text] }) { text.FontWeight = FontWeights.Normal; text.TextTrimming = TextTrimming.CharacterEllipsis; text.ToolTip = label; }
                root.Children.Add(row);
            }
        }

        // What the file adds to this PC's own: its themes, sounds and prices, those it has.
        var added = new List<(string Zh, string En)>();
        if (package.Themes.Count > 0) added.Add(("主题", "themes"));
        if (package.Sounds.Count > 0) added.Add(("提示音", "sounds"));
        if (package.Prices.Count > 0) added.Add(("单价", "prices"));
        string replaced = Loc.T("导入后，这台电脑的设置、配置、自动切换规则和邮箱列表会被替换", "The settings, profiles, automatic switch rules and mailboxes on this PC are replaced");
        var replace = BackupText(added.Count > 0
            ? replaced + Loc.T($"；{Joined(added.Select(a => a.Zh).ToList(), "和")}会加入这台电脑，同名的会被替换。",
                $". The {Joined(added.Select(a => a.En).ToList(), "and")} are added to those here, replacing any of the same name.")
            : replaced + Loc.T("。", "."), TextTertiary, 11.5);
        replace.Margin = new Thickness(0, 18, 0, 0);
        root.Children.Add(replace);
        var kept = new List<string>();
        if (keptAgents) kept.Add(Loc.T("各 Agent 工具是否开启", "which agent tools are turned on"));
        if (keptReading is { Count: > 0 }) kept.Add(Loc.T(string.Join("、", keptReading) + "是否读取消息内容", $"whether {Joined(keptReading, "and")} {(keptReading.Count == 1 ? "reads" : "read")} message content"));
        if (keptCommands) kept.Add(Loc.T("命令行能否读取和删除所有通知", "whether the command line can list and remove all notices"));
        if (kept.Count > 0)
        {
            string all = Loc.IsEnglish ? Joined(kept, "and") + (kept.Count == 1 ? " stays as it is on this PC." : " stay as they are on this PC.") : string.Join("，", kept.Take(kept.Count - 1).Append((kept.Count > 1 ? "以及" : "") + kept[^1])) + "，导入后保持这台电脑原来的状态。";
            var local = BackupText(char.ToUpper(all[0], System.Globalization.CultureInfo.InvariantCulture) + all[1..], TextTertiary, 11.5);
            local.Margin = new Thickness(0, 4, 0, 0);
            root.Children.Add(local);
        }
        var undo = BackupText(Loc.T("导入前会自动备份当前配置，需要时可以导入这份备份来恢复。", "The current settings are backed up first; import that backup to go back."), TextTertiary, 11.5);
        undo.Margin = new Thickness(0, 4, 0, 0);
        root.Children.Add(undo);
        var status = BackupStatus();
        root.Children.Add(status);
        var import = BackupButton(Loc.T("导入", "Import")); var choose = BackupButton(Loc.T("选择其他文件", "Choose another file"), primary: false);
        root.Children.Add(BackupButtons(BackupClose(Loc.T("取消", "Cancel")), choose, import));
        return new(root, combos, status, import, choose);
    }

    private static string Plural(int count, string noun, string? nouns = null) => count == 1 ? $"1 {noun}" : $"{count} {nouns ?? noun + "s"}";

    // "主题、提示音和单价", "themes, sounds and prices".
    private static string Joined(IReadOnlyList<string> parts, string and)
        => parts.Count == 1 ? parts[0] : string.Join(Loc.T("、", ", "), parts.Take(parts.Count - 1)) + Loc.T(and, " " + and + " ") + parts[^1];

    // A file that cannot be imported: why, and a button to choose another.
    private (StackPanel Root, Button Choose) BackupProblemView(string fileName, string message)
    {
        var root = new StackPanel();
        var name = TextLine(fileName, 13, TextPrimary, FontWeights.SemiBold); name.TextTrimming = TextTrimming.CharacterEllipsis; name.ToolTip = fileName;
        root.Children.Add(name);
        var text = BackupText(message, "#F0A6AA"); text.SetResourceReference(TextBlock.ForegroundProperty, "SettingsError"); text.Margin = new Thickness(0, 8, 0, 0);
        root.Children.Add(text);
        var choose = BackupButton(Loc.T("选择其他文件", "Choose another file"));
        root.Children.Add(BackupButtons(BackupClose(Loc.T("取消", "Cancel")), choose));
        return (root, choose);
    }

    private static string BackupProblemText(Exception problem) => problem switch
    {
        BackupException { Problem: BackupProblem.Newer } newer => Loc.T(
            $"这个文件由 BrimDeck {newer.Version} 导出，比这台电脑上的 {ApplicationVersion.Parse(ApplicationVersion.Current).ToString(3)} 新。请先把 BrimDeck 更新到 {newer.Version} 或更高版本，再导入。",
            $"This file was exported by BrimDeck {newer.Version}, newer than {ApplicationVersion.Parse(ApplicationVersion.Current).ToString(3)} on this PC. Update BrimDeck to {newer.Version} or later, then import it."),
        BackupException { Problem: BackupProblem.TooLarge } => Loc.T("内容超出一个配置文件的上限（最多 2000 个文件，提示音共 128 MB，单个主题 256 KB）。请减少主题、提示音或自定义脚本后重试。",
            "There is more than one settings file can hold (2,000 files, 128 MB of sounds, 256 KB per theme). Remove some themes, sounds or custom scripts, then try again."),
        BackupException => Loc.T("这个文件不是 BrimDeck 的配置文件，或者已经损坏。", "This is not a BrimDeck settings file, or it is damaged."),
        _ => Loc.T("无法读取这个文件。请确认它没有被其他程序占用，再试一次。", "The file could not be read. Make sure no other program is using it, then try again.")
    };

    // After an import: the backup of what it replaced, and what is left to do here. written: whether the settings reached their file.
    private StackPanel BackupDoneView(string backupPath, IReadOnlyList<ImportNote> notes, Action? showBackup = null, bool written = true)
    {
        var root = new StackPanel();
        if (!written) { var lost = BackupText(NotWritten, "#F0A6AA"); lost.SetResourceReference(TextBlock.ForegroundProperty, "SettingsError"); root.Children.Add(lost); }
        else root.Children.Add(BackupText(notes.Count == 0 ? Loc.T("配置已导入，不需要再做其他设置。", "The settings were imported. Nothing else needs to be set.")
            : Loc.T("配置已导入。还有几项需要在这台电脑上处理：", "The settings were imported. A few things still need doing on this PC:"), TextPrimary));
        foreach (var note in notes)
        {
            var text = BackupText(note.Text, TextPrimary); text.Margin = new Thickness(0, 14, 0, 0);
            root.Children.Add(text);
            if (note.Names.Count == 0) continue;
            var names = BackupText(string.Join(Loc.T("、", ", "), note.Names), TextSecondary); names.Margin = new Thickness(0, 3, 0, 0);
            root.Children.Add(names);
        }
        var backup = BackupText(Loc.T("导入前的配置已备份，需要恢复时导入这个文件：", "The settings before the import were backed up. To go back, import this file:"), TextTertiary, 11.5);
        backup.Margin = new Thickness(0, 18, 0, 0);
        root.Children.Add(backup);
        var file = BackupText(Path.GetFileName(backupPath), TextSecondary, 11.5); file.Margin = new Thickness(0, 2, 0, 0);
        root.Children.Add(file);
        var open = BackupButton(Loc.T("打开备份文件夹", "Open the backup folder"), primary: false);
        if (showBackup is not null) open.Click += (_, _) => showBackup();
        root.Children.Add(BackupButtons(open, BackupClose(Loc.T("完成", "Done"), primary: true)));
        return root;
    }

    private static string NotWritten => Loc.T("导入的设置已经生效，但无法写入设置文件，退出 BrimDeck 后会丢失。请检查数据文件夹的权限和磁盘空间，然后重新导入。",
        "The imported settings are in use but could not be written to the settings file, so they are lost when BrimDeck exits. Check the data folder's permissions and the free disk space, then import again.");

    private void ImportBackup()
    {
        if (_backupOpening) return;
        string? Pick(Window owner)
        {
            var dialog = new OpenFileDialog { Title = ImportTitle, Filter = BackupFilter, CheckFileExists = true };
            return dialog.ShowDialog(owner) == true ? dialog.FileName : null;
        }
        if (Pick(this) is not { } first) return;
        var shell = SyncDialog(ImportTitle, 460); bool closed = false; shell.Window.Closed += (_, _) => closed = true;
        void Show(string title, FrameworkElement view)
        {
            var body = new StackPanel(); body.Children.Add(view);
            shell.Window.Title = title;
            shell.Window.Content = SyncDialogFrame(title, body, shell.Window.Close);
        }
        void Reading(string path) => Show(ImportTitle, BackupText(Loc.T($"正在读取 {Path.GetFileName(path)}…", $"Reading {Path.GetFileName(path)}…"), TextSecondary));
        async Task Open(string path)
        {
            BackupPackage package; bool keptAgents;
            var reading = Task.Run(() => { var read = App.OpenPackage(path); return (read, App.AgentsToTurnOn(read.Settings).Count > 0); });
            try
            {
                if (await Task.WhenAny(reading, Task.Delay(BackupReadSoon)) != reading && !closed) Reading(path);
                (package, keptAgents) = await reading;
                if (closed) return;
            }
            // Whatever is wrong with the file, the window says that it cannot be used.
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                if (closed) return;
                var (problem, choose) = BackupProblemView(Path.GetFileName(path), BackupProblemText(ex));
                choose.Click += (_, _) => Another(problem);
                Show(ImportTitle, problem);
                return;
            }
            var displays = _app.Displays;
            var missing = ConfigBackup.DisplaysToMatch(package.Settings, displays.Select(d => d.Id));
            var named = package.Settings.DisplayMonitors.Select(d => d.Id).Concat(package.Settings.ProfileRules.SelectMany(r => r.Displays).Select(d => d.Id));
            var guesses = ConfigBackup.GuessDisplays(missing, [.. displays.Select(d => new BackupDisplay(d.Id, d.Name))], named);
            var shortened = displays.Select(d => d with { Name = ShortName(d.Name) }).ToList();
            var here = shortened.Select(d => new BackupDisplay(d.Id, Native.Displays.Label(d, shortened) + (d.Primary ? Loc.T(" · 主显示器", " · primary") : ""))).ToList();
            var keptReading = ConfigBackup.ReadContentDiffers(package.Settings, S).Select(rule => rule.Name).ToList();
            var view = BackupImportView(Path.GetFileName(path), package, missing, here, guesses, keptAgents, keptReading, package.Settings.NoticeCommandAccess != S.NoticeCommandAccess);
            view.Choose.Click += (_, _) => Another(view.Root);
            view.Import.Click += async (_, _) =>
            {
                var map = new Dictionary<string, BackupDisplay?>(StringComparer.OrdinalIgnoreCase);
                for (int i = 0; i < missing.Count; i++)
                    map[missing[i].Id] = view.Displays[i].SelectedIndex is >= 0 and var at && at < displays.Count ? new BackupDisplay(displays[at].Id, displays[at].Name, Native.Displays.HardwareKey(displays[at].Id)) : null;
                var ready = BackupBusy(view.Root, view.Status, view.Import, Loc.T("正在导入…", "Importing…"));
                App.ImportOutcome outcome;
                try { outcome = await _app.ImportAsync(package, map); }
                catch (Exception ex) when (SaveQueue.IsFault(ex) || ex is BackupException)
                {
                    string refused = ex is BackupException ? Loc.T("无法完整备份当前配置，没有导入。", "The current settings could not be backed up in full, so nothing was imported. ") + BackupProblemText(ex)
                        : Loc.T("无法完整备份当前配置，没有导入。请检查数据文件夹的权限，并确认其中的文件没有被其他程序占用。",
                            "The current settings could not be backed up in full, so nothing was imported. Check the data folder's permissions, and that no other program is using its files.");
                    if (closed) SaveStatus(refused, true); else ready(refused);
                    return;
                }
                if (IsLoaded) RebuildTheme();
                if (closed) { if (outcome.Written) Toast(Loc.T("设置已导入，原来的设置已备份", "The settings were imported; the earlier ones are backed up")); else SaveStatus(NotWritten, true); return; }
                Show(outcome.Written ? Loc.T("导入完成", "Import complete") : Loc.T("导入没有完成", "Import not completed"), BackupDoneView(outcome.BackupPath, outcome.Notes,
                    () => OpenFolder(Path.GetDirectoryName(outcome.BackupPath)!, outcome.BackupPath), outcome.Written));
            };
            Show(ImportTitle, view.Root);
        }
        // Another file is read with the view before shut, so that nothing of it is imported meanwhile.
        void Another(StackPanel before) { if (Pick(shell.Window) is { } next) { before.IsEnabled = false; _ = Open(next); } }
        Reading(first);
        ShowOnceRead(shell.Window, Open(first));
    }

    // ---- Parts ----

    // A line for what went wrong, shown only while there is something to say.
    private TextBlock BackupStatus()
    {
        var status = BackupText("", TextSecondary); status.Margin = new Thickness(0, 12, 0, 0); status.Visibility = Visibility.Collapsed;
        AutomationProperties.SetLiveSetting(status, AutomationLiveSetting.Polite);
        return status;
    }
    private static void SetBackupStatus(TextBlock status, string text)
    {
        status.Text = text; status.Visibility = text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        status.SetResourceReference(TextBlock.ForegroundProperty, "SettingsError");
    }

    // A display's name cut short enough that its resolution still shows in the list.
    private static string ShortName(string name) => name.Length <= 24 ? name : name[..23].TrimEnd() + "…";

    private TextBlock BackupText(string text, string color, double size = 12.5)
    {
        var block = TextLine(text, size, color); block.TextWrapping = TextWrapping.Wrap; block.LineHeight = size + 6.5;
        return block;
    }

    private Button BackupButton(string text, bool primary = true)
    {
        var button = ActionButton(text, () => { }, primary);
        if (!primary) button.Style = (Style)FindResource("SettingsOutlineButton");
        button.MinWidth = 84; button.Padding = new Thickness(14, 6, 14, 6);
        return button;
    }
    // Closes the window it is shown in.
    private Button BackupClose(string text, bool primary = false)
    {
        var button = BackupButton(text, primary); button.Click += (_, _) => Window.GetWindow(button)?.Close(); return button;
    }
    private static StackPanel BackupButtons(params Button[] buttons)
    {
        var line = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 20, 0, 0) };
        foreach (var button in buttons) { if (line.Children.Count > 0) button.Margin = new Thickness(8, 0, 0, 0); line.Children.Add(button); }
        return line;
    }
}
