using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using Microsoft.Win32;
using BrimDeck.Core;
using BrimDeck.Core.Agenda;

namespace BrimDeck;

// "数据" of the planner's settings: copies of everything out and in, and the folder it is kept in. Both work while the planner is off.
public sealed partial class SettingsWindow
{
    // What the last export or import did, said under its row until another page is opened.
    private (string Text, MessageKind Kind)? _agendaResult;
    // An export or import under way, which runs off the window's thread.
    private bool _agendaBusy;

    // Without the planner's data (the README renderer) the buttons are off.
    private SectionSpec PlannerDataSection()
    {
        bool Here() => _app.Agenda is not null; bool Idle() => Here() && !_agendaBusy;
        return new()
        {
            Id = "data", Title = Loc.T("数据", "Data"), Words = ["导出", "导入", "日历文件", "ics", "export", "import"],
            Rows =
            [
                ButtonRow("agIo", Loc.T("备份", "Backup"), new RowButton(Loc.T("导出…", "Export…"), ExportAgenda, Enabled: Idle), new RowButton(Loc.T("导入…", "Import…"), ImportAgenda, Enabled: Idle)).Free().Words("导出与导入", "日历文件", "ics", "iCalendar", "export", "import")
                    .Help(Loc.T("导入会与现有内容合并，不会删除已有的日程和待办。", "Importing adds to what is here; no event or to-do already here is removed."))
                    .Message(() => _agendaResult is { } done ? new(done.Text, done.Kind) : null),
                ButtonRow("agFolder", Loc.T("计划文件夹", "Planner folder"), new RowButton(Loc.T("打开", "Open"), () =>
                    {
                        if (_app.Agenda is { FolderPath: var folder }) OpenPlannerFolder(folder);
                    }, Enabled: Here)).Free().Words("数据文件夹", "存储位置", "同步", "data folder", "sync")
                    .Help(() => Loc.T("日程、待办和便签采用标准日历格式（iCalendar），每条一个文件，可以用同步工具与日历服务器同步。不包含在配置备份里。",
                        "Events, to-dos and notes are kept in the standard calendar format (iCalendar), one file each, which a sync tool can keep in step with a calendar server. They are not part of the settings backup.")
                        + (_app.Agenda is { } agenda ? "\n" + Loc.T("位置：", "Folder: ") + agenda.FolderPath : ""))
                    .Message(() => _app.Agenda is { Unreadable: > 0 and var count } ? new(Loc.T($"有 {count} 个文件无法读取，未显示。", Loc.Count(count, "file", "files") + " cannot be read and are not shown."), MessageKind.Caution) : null)
            ]
        };
    }

    private async void OpenPlannerFolder(string folder) => OpenFolder(await Task.Run(() => Directory.Exists(folder)) ? folder : Path.GetDirectoryName(folder)!);

    // Said under the row; once the page was left, at the foot of the window.
    private void AgendaResult(string text, MessageKind kind = MessageKind.Plain)
    {
        _agendaBusy = false;
        if (_at.Page == SettingsPage.Planner) _agendaResult = (text, kind); else Toast(text);
        RefreshRows();
    }
    private void AgendaStarted(string text) { _agendaBusy = true; _agendaResult = (text, MessageKind.Plain); RefreshRows(); }

    private async void ExportAgenda()
    {
        if (_app.Agenda is not { } agenda) return;
        var dialog = new SaveFileDialog { Title = Loc.T("导出日程与待办", "Export events and to-dos"), Filter = ExportFilter, DefaultExt = "ics", AddExtension = true,
            OverwritePrompt = true, FileName = "BrimDeck-agenda-" + DeckTime.Today.ToString("yyyyMMdd", CultureInfo.InvariantCulture) + ".ics" };
        if (dialog.ShowDialog(this) != true) return;
        var data = agenda.Book.Snapshot(); var pictures = agenda.PictureReader(data); var zone = DeckTime.Zone;
        AgendaStarted(Loc.T("正在导出…", "Exporting…"));
        try { await Task.Run(() => File.WriteAllText(dialog.FileName, AgendaIcsItems.Export(data, zone, DateTime.UtcNow, pictures), new UTF8Encoding(false))); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        { AgendaResult(Loc.T("无法写入这个文件。", "The file could not be written."), MessageKind.Bad); return; }
        AgendaResult(Loc.T($"已导出到 {dialog.FileName}", $"Exported to {dialog.FileName}"), MessageKind.Good);
    }

    // The file's events and to-dos join the planner's (AgendaBook.Import); AgendaCenter saves the change by itself.
    private async void ImportAgenda()
    {
        if (_app.Agenda is not { } agenda) return;
        var dialog = new OpenFileDialog { Title = Loc.T("导入日程与待办", "Import events and to-dos"), Filter = AgendaFilter, CheckFileExists = true };
        if (dialog.ShowDialog(this) != true) return;
        AgendaData data; var zone = DeckTime.Zone;
        AgendaStarted(Loc.T("正在导入…", "Importing…"));
        // An iCalendar file (an export, another application's calendar) or an earlier version's agenda.json. The failures: the file
        // cannot be read, or its text is neither.
        try
        {
            data = await Task.Run(() =>
            {
                var bytes = File.ReadAllBytes(dialog.FileName);
                return Encoding.UTF8.GetString(bytes).TrimStart('\uFEFF', ' ', '\r', '\n', '\t').StartsWith("BEGIN:VCALENDAR", StringComparison.OrdinalIgnoreCase)
                    ? AgendaIcsItems.Import(bytes, zone) : AgendaStore.Parse(Encoding.UTF8.GetString(bytes));
            });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException
            or JsonException or InvalidOperationException or FormatException or ArgumentException)
        { AgendaResult(Loc.T("无法读取这个文件。", "The file could not be read."), MessageKind.Bad); return; }
        var taken = agenda.Book.Import(data);
        if (taken.Any) AgendaResult(ImportedText(taken), MessageKind.Good); else AgendaResult(Loc.T("没有新的内容。", "Nothing new."));
    }

    private static string ExportFilter => Loc.T("日历文件 (*.ics)|*.ics|所有文件 (*.*)|*.*", "Calendar files (*.ics)|*.ics|All files (*.*)|*.*");
    private static string AgendaFilter => Loc.T("日历文件或 JSON 文件 (*.ics;*.json)|*.ics;*.json|所有文件 (*.*)|*.*", "Calendar or JSON files (*.ics;*.json)|*.ics;*.json|All files (*.*)|*.*");

    // "已导入 2 个日程、3 条待办、1 天的便签。"; the kinds of which nothing was added are left out.
    private static string ImportedText(AgendaImport taken)
    {
        var parts = new List<string>();
        if (taken.Events > 0) parts.Add(Loc.T($"{taken.Events} 个日程", Loc.Count(taken.Events, "event", "events")));
        if (taken.Todos > 0) parts.Add(Loc.T($"{taken.Todos} 条待办", Loc.Count(taken.Todos, "to-do", "to-dos")));
        if (taken.Notes > 0) parts.Add(Loc.T($"{taken.Notes} 天的便签", "notes of " + Loc.Count(taken.Notes, "day", "days")));
        if (Loc.IsEnglish)
            return "Imported " + (parts.Count == 1 ? parts[0] : string.Join(", ", parts[..^1]) + " and " + parts[^1]) + ".";
        return "已导入 " + string.Join("、", parts) + "。";
    }
}
