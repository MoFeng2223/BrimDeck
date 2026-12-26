using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using BrimDeck.Core;

namespace BrimDeck;

// "时区" on the General page: the zone BrimDeck shows times in (DeckTime). It follows Windows unless another is chosen.
public sealed partial class SettingsWindow
{
    // The zones as named in a language. Reading them takes a moment, so it begins with the page and off the UI thread.
    private static (string Language, Task<TimeZoneList> List)? _timeZones;
    private static Task<TimeZoneList> TimeZones()
    {
        if (_timeZones is { } kept && kept.Language == Loc.Language && !kept.List.IsFaulted) return kept.List;
        var culture = Loc.Culture;
        var reading = Task.Run(() => TimeZoneList.Read(culture));
        _timeZones = (Loc.Language, reading);
        return reading;
    }

    // Off-peak hours are Windows' own; said beside them while the times are shown in another zone.
    private static string WindowsZoneNote => DeckTime.Zone.Id == TimeZoneInfo.Local.Id ? "" : Loc.T("按 Windows 时区计算。", " In Windows' time zone.");

    private RowSpec TimeZoneRow()
    {
        string title = Loc.T("时区", "Time zone"), follow = Loc.T("跟随 Windows", "Follow Windows");
        // Named from the list, which is read once; a zone this PC does not have is not followed (DeckTime). Null until the list is there.
        string? Named(string id) => id.Length == 0 ? follow : TimeZones() is { IsCompletedSuccessfully: true, Result: var list } ? list.Label(id, DateTimeOffset.UtcNow) ?? follow : null;
        return new RowSpec("timeZone", title)
        {
            Value = Bind(s => s.TimeZone, (s, id) => s.TimeZone = id), OptionText = id => Named(id as string ?? "") ?? (string)id!,
            Control = row =>
            {
                var zones = TimeZones(); bool waiting = false;
                var words = TextLine("", 12.5); words.VerticalAlignment = VerticalAlignment.Center; words.TextTrimming = TextTrimming.CharacterEllipsis;
                var select = PickButton(title, words); AutomationProperties.SetAutomationId(select, "time-zone");
                void Show()
                {
                    string text = (waiting ? null : Named(S.TimeZone)) ?? Loc.T("正在读取时区…", "Reading the time zones…");
                    if (words.Text == text) return;
                    words.Text = text;
                    // As wide as its words, within the widths of the other lists.
                    words.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity)); select.Width = Math.Clamp(Math.Ceiling(words.DesiredSize.Width) + 44, 150, 280);
                }
                if (!zones.IsCompleted) NameWhenRead();
                async void NameWhenRead() { try { await zones; } catch (Exception) { } Show(); }
                select.Click += async (_, _) =>
                {
                    if (select.CloseMenu is { } close) { close(); return; }
                    if (waiting) return;
                    TimeZoneList list;
                    if (zones.IsCompletedSuccessfully) list = zones.Result;
                    else
                    {
                        waiting = true; Show();
                        try { list = await zones; } finally { waiting = false; Show(); }
                    }
                    if (!select.IsLoaded || select.CloseMenu is not null) return;
                    // Built each time: the offsets are those of the moment, and the choice made last is the one marked.
                    using (OwnFonts()) TimeZoneMenu(select, list, follow, id => SetRow(row, id))();
                };
                return new(select, Show);
            }
        }.Words("时差", "时间不对", "当地时间", "local time", "UTC", "GMT")
            .Help(Loc.T("时钟、日程、提醒、通知和用量统计按这里的时区显示。日程的时间不会换算：8:00 的日程换时区后仍是 8:00。\n计划页的历法、节日和每周第一天默认跟随这里的时区。\n天气仍按城市的当地时间显示；AI 工具的低峰时间和主题的昼夜切换仍按 Windows 的时区。",
                "The clock, events, reminders, notices and usage statistics are shown in this time zone. Events are not converted: one at 8:00 stays at 8:00 in the new zone.\nThe planner’s calendar, holidays and first day of the week follow it unless chosen there.\nWeather stays in the city’s own time; AI tools’ off-peak hours and a theme’s day and night stay in Windows’ time zone."));
    }

    private Action TimeZoneMenu(DropDownButton select, TimeZoneList list, string follow, Action<string> choose)
    {
        var now = DateTimeOffset.UtcNow;
        var items = new StackPanel();
        var options = new Dictionary<string, Button>(StringComparer.Ordinal);
        Button? current = null;
        Button Add(string id, string text)
        {
            bool selected = id == S.TimeZone;
            var item = MenuEntry(text, "", true, selected);
            if (((DockPanel)item.Content).Children[0] is FrameworkElement label)
            {
                if (label is TextBlock line) line.TextTrimming = TextTrimming.CharacterEllipsis;
                // A name cut short is given in full.
                label.SizeChanged += (_, _) =>
                {
                    label.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                    item.ToolTip = label.DesiredSize.Width > label.ActualWidth + 0.5 ? text : null;
                };
            }
            AutomationProperties.SetName(item, text);
            item.Click += (_, _) =>
            {
                select.CloseMenu?.Invoke();
                if (id == S.TimeZone) return;
                PopupMotion.AfterClose(() => choose(id));
            };
            if (selected) current = item;
            items.Children.Add(item);
            return item;
        }
        var own = Add("", follow);
        items.Children.Add(new Border { Height = 1, Background = UI.Brush(_palette.RowDivider), Margin = new Thickness(4, 4, 4, 4) });
        foreach (var zone in list.All(now)) options[zone.Id] = Add(zone.Id, zone.Label(now));
        return SearchMenu(select, Loc.T("搜索城市、地区或时差", "Search a city, region or offset"), 320, items, current,
            text => (follow.Contains(text.Trim(), StringComparison.OrdinalIgnoreCase) ? new[] { own } : []).Concat(list.Find(text, now).Select(zone => options[zone.Id])));
    }
}
