using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using BrimDeck.Core;
using BrimDeck.Core.Agenda;

namespace BrimDeck;

// "计划": what the collapsed part shows, the month's calendars and festivals (SettingsPage.Planner.Month.cs), new events, reminders,
// to-dos, and the planner's folder with its export and import (SettingsPage.Planner.Data.cs).
public sealed partial class SettingsWindow
{
    // The kinds the collapsed part may show, as one value of one row.
    private sealed record PlannerKinds(bool Events, bool Todos, bool Note);

    private PageSpec PlannerPage()
    {
        RowSpec InBar(RowSpec row) => NeedsBar(row, CompactPart.Agenda);
        RowSpec Notified(RowSpec row) => row.Need(s => s.NoticesEnabled, InPanel(DeckPage.Notices), Loc.T("[通知]已关闭", "[Notices] are off"));
        string events = Loc.T("日程", "Events"), todos = Loc.T("待办", "To-dos"), note = Loc.T("便签", "Note");
        var kinds = Bind<PlannerKinds>(s => new(s.AgendaStripEvents, s.AgendaStripTodos, s.AgendaStripNote), (s, now) => (s.AgendaStripEvents, s.AgendaStripTodos, s.AgendaStripNote) = now);
        kinds.Text = now => now is PlannerKinds { Events: var e, Todos: var t, Note: var n } && (e || t || n)
            ? string.Join(Loc.T("、", ", "), new[] { e ? events : "", t ? todos : "", n ? note : "" }.Where(name => name.Length > 0)) : Loc.T("不显示", "None");
        // A new event's reminder: none, or one of the kind's choices, in the words the event's form uses. One the settings hold that is
        // not among them is kept in the list.
        (int?, string)[] Reminders(bool allDay, int? now) => [.. new int?[] { null }.Concat(AgendaReminders.Choices(allDay).Select(minutes => (int?)minutes)).Append(now).Distinct().Select(choice => (choice, AgendaReminders.Text(choice, allDay)))];
        return new()
        {
            Id = SettingsPage.Planner, Title = Loc.T("计划", "Planner"), Group = FeaturesGroup,
            Icon = "M5.3 1.7V4M10.7 1.7V4M3.3 3H12.7A1.3 1.3 0 0 1 14 4.3V13A1.3 1.3 0 0 1 12.7 14.3H3.3A1.3 1.3 0 0 1 2 13V4.3A1.3 1.3 0 0 1 3.3 3ZM2 6.7H14M6 10.3L7.3 11.7 10 9",
            Words = ["日程与待办", "日程", "待办", "日历", "便签", "提醒", "calendar", "events", "to-dos", "notes", "reminders"],
            Feature = SettingsPage.Planner, Left = () => { _agendaResult = null; _monthShown = null; },
            Keeps = Loc.T("恢复默认不会删除日程、待办和便签。", "Events, to-dos and notes are kept."),
            Sections =
            [
                new()
                {
                    Id = "bar", Title = Loc.T("收起时", "Collapsed"), Top = PlannerBarPreview, Words = ["收起外观", "收起时显示", "collapsed view", "on the island"],
                    Rows =
                    [
                        InBar(CustomRow("agShow", Loc.T("显示的内容", "Shows"), () => PlannerKindChecks(events, todos, note), kinds)).Words("日程", "待办", "便签", "events", "to-dos", "note"),
                        InBar(ChoiceRow("agMode", Loc.T("同时显示几种", "How many at once"), [(AgendaStripMode.Auto, Loc.T("自动选择一种", "One, chosen automatically")), (AgendaStripMode.All, Loc.T("全部显示", "All"))], s => s.AgendaStripMode, (s, v) => s.AgendaStripMode = v)).Words("显示方式", "自动", "全部")
                            .Help(Loc.T("自动：依次是进行中或一小时内开始的日程、今日便签、未完成的待办、今天稍后的日程，没有内容的跳过。",
                                "Automatic: the first that has something of an event under way or starting within the hour, today's note, unfinished to-dos, and a later event today.")),
                        InBar(ChoiceRow("agEvent", Loc.T("日程的写法", "Events as"), [(AgendaStripEventForm.Title, Loc.T("时间和标题", "Time and title")), (AgendaStripEventForm.Time, Loc.T("只显示时间", "Time only"))], s => s.AgendaStripEventForm, (s, v) => s.AgendaStripEventForm = v))
                            .Need(s => s.AgendaStripEvents, "agShow", Loc.T("没有选择显示[日程]", "[Events] are not chosen above")),
                        InBar(ChoiceRow("agTodo", Loc.T("待办的写法", "To-dos as"), [(AgendaStripTodoForm.Count, Loc.T("未完成的数量", "Number unfinished")), (AgendaStripTodoForm.Text, Loc.T("第一条的文字", "First one's words"))], s => s.AgendaStripTodoForm, (s, v) => s.AgendaStripTodoForm = v))
                            .Need(s => s.AgendaStripTodos, "agShow", Loc.T("没有选择显示[待办]", "[To-dos] are not chosen above"))
                    ]
                },
                MonthSection(),
                new()
                {
                    Id = "events", Title = events, Words = ["会议", "meeting"],
                    Rows =
                    [
                        ListRow("agLength", Loc.T("新日程的默认时长", "A new event lasts"), [.. AgendaCalendar.EventLengths.Select(minutes => (minutes, AgendaText.Length(minutes)))], s => s.AgendaEventMinutes, (s, v) => s.AgendaEventMinutes = v),
                        Notified(SwitchRow("agFrom", Loc.T("从通知中识别日程时间", "Find event times in notices"), s => s.AgendaFromNotices, (s, v) => s.AgendaFromNotices = v)).Refresh(DeckRefresh.Notices).Words("加入日程", "add to events")
                            .Help(Loc.T("认出时间的通知上会出现“加入日程”按钮，点击后才加入。关闭后不再识别，仍可以手动填写后加入。",
                                "A notice whose time is recognized offers an \"Add to events\" button; nothing is added until it is clicked. When off, an event can still be filled in by hand and added."))
                    ]
                },
                new()
                {
                    Id = "remind", Title = Loc.T("提醒", "Reminders"),
                    Rows =
                    [
                        Notified(ListRow("agTimed", Loc.T("新日程的默认提醒", "A new event reminds"), () => Reminders(false, S.AgendaRemindTimed), Bind(s => s.AgendaRemindTimed, (s, v) => s.AgendaRemindTimed = v))),
                        Notified(ListRow("agAllDay", Loc.T("全天日程的默认提醒", "A new all-day event reminds"), () => Reminders(true, S.AgendaRemindAllDay), Bind(s => s.AgendaRemindAllDay, (s, v) => s.AgendaRemindAllDay = v))),
                        Notified(ListRow("agSnooze", Loc.T("点击“稍后提醒”后", "“Remind later” waits"), [.. AgendaReminders.SnoozeChoices.Select(minutes => (minutes, Loc.T($"{minutes} 分钟后", Loc.Count(minutes, "minute", "minutes"))))], s => s.AgendaSnoozeMinutes, (s, v) => s.AgendaSnoozeMinutes = v)).Words("稍后提醒", "snooze"),
                        Notified(SwitchRow("agOthers", Loc.T("提醒其他日历中的日程", "Remind of other calendars' events"), s => s.AgendaRemindOthers, (s, v) => s.AgendaRemindOthers = v)).Refresh(DeckRefresh.None).Words("提醒其他日历的日程", "同步", "sync")
                            .Help(Loc.T("同步工具放进计划文件夹的其他日历中的日程也发出提醒。关闭时只提醒在 BrimDeck 中添加的日程。",
                                "Events of the other calendars a sync tool keeps in the planner's folder remind too. When off, only events added in BrimDeck remind."))
                    ]
                },
                new()
                {
                    Id = "todos", Title = todos,
                    Rows =
                    [
                        ChoiceRow("agLeft", Loc.T("以前未完成的待办", "Unfinished to-dos of earlier days"), [(AgendaLeftTodos.Stay, Loc.T("留在原来那天", "Stay on their day")), (AgendaLeftTodos.Move, Loc.T("自动移到今天", "Move to today"))], s => s.AgendaLeftTodos, (s, v) => s.AgendaLeftTodos = v)
                            .Help(Loc.T("留在原来那天：月历上那天显示空心圈，在那一条上点击“改日期”可以移动。", "Stay on their day: the day shows a ring in the month; move one with \"Change date\" on it.")),
                        ChoiceRow("agDone", Loc.T("已完成的待办", "Ticked to-dos"), [(AgendaDoneTodos.Stay, Loc.T("留在原处", "Stay in place")), (AgendaDoneTodos.Last, Loc.T("移到末尾", "Move to the end")), (AgendaDoneTodos.Hidden, Loc.T("不显示", "Hide"))], s => s.AgendaDoneTodos, (s, v) => s.AgendaDoneTodos = v)
                    ]
                },
                PlannerDataSection(),
                PanelSize(DeckPage.Agenda)
            ]
        };
    }
    // The kinds side by side, each with what it shows on hover.
    private (FrameworkElement, Action?) PlannerKindChecks(string events, string todos, string note)
    {
        var line = new StackPanel { Orientation = Orientation.Horizontal }; var updates = new List<Action>(); bool filling = false;
        void Add(string name, string tip, Func<PlannerKinds, bool> get, Func<PlannerKinds, bool, PlannerKinds> with)
        {
            var row = _rows["agShow"]; PlannerKinds Now() => (PlannerKinds)ValueOf(row)!;
            var words = TextLine(name, 13); words.VerticalAlignment = VerticalAlignment.Center;
            var check = new CheckBox { Style = (Style)FindResource("SettingsCheck"), Content = Inked(words), VerticalContentAlignment = VerticalAlignment.Stretch, ToolTip = tip, Margin = new Thickness(line.Children.Count == 0 ? 0 : 18, 0, 0, 0) };
            AutomationProperties.SetName(check, name); AutomationProperties.SetHelpText(check, tip);
            void Changed(object sender, RoutedEventArgs e) { if (!filling) SetRow(row, with(Now(), check.IsChecked == true)); }
            check.Checked += Changed; check.Unchecked += Changed;
            updates.Add(() => check.IsChecked = get(Now())); line.Children.Add(check);
        }
        Add(events, Loc.T("今天的下一个日程，进行中时写还剩多久。今天没有更多日程时不显示。", "Today's next event; while it is under way, how long is left. Not shown when today has no more events."), now => now.Events, (now, on) => now with { Events = on });
        Add(todos, Loc.T("今天未完成的待办。全部完成或没有待办时不显示。", "Today's unfinished to-dos. Not shown when all are done or there are none."), now => now.Todos, (now, on) => now with { Todos = on });
        Add(note, Loc.T("今日便签开头的文字。今天没写便签时不显示。", "The start of today's note. Not shown when today has no note."), now => now.Note, (now, on) => now with { Note = on });
        return (line, () => { filling = true; foreach (var update in updates) update(); filling = false; });
    }

    // The part with invented content: an event twenty minutes away, three to-dos and a note.
    private FrameworkElement PlannerBarPreview() => AlonePreview(() => (S.AgendaStripMode, S.AgendaStripEvents, S.AgendaStripTodos, S.AgendaStripNote, S.AgendaStripEventForm, S.AgendaStripTodoForm), () =>
    {
        var now = new DateTime(2026, 11, 22, 16, 10, 0);
        var parcel = new AgendaEvent { Id = "preview", Title = Loc.T("取快递", "Pick up the parcel"), Start = now.AddMinutes(20), End = now.AddMinutes(50) };
        var content = new AgendaStripContent(new AgendaStripEvent(parcel, AgendaStripState.Soon, 0), new AgendaStripTodos(3, 0, Loc.T("交房租", "Pay the rent"), 0), Loc.T("周报发给老陈", "Report to Chen"));
        var shown = AgendaStrip.Shown(content, S.AgendaStripMode, S.AgendaStripEvents, S.AgendaStripTodos, S.AgendaStripNote);
        return shown.Count == 0 ? (null, Loc.T("收起时不显示计划的内容", "Nothing of the planner shows on the island"))
            : (AgendaStripView.Row(content, shown, now, S.AgendaStripEventForm, S.AgendaStripTodoForm, 0, 0, 1, VisualTreeHelper.GetDpi(this).DpiScaleX, PanelTheme.Main).Element, "");
    });
}
