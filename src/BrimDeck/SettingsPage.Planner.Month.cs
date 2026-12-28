using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using BrimDeck.Core;
using BrimDeck.Core.Agenda;

namespace BrimDeck;

// "月历" of the planner's settings: a month as the choices make it, the first day of a week, the calendars, and the festivals and of
// which countries. Each follows the country of the chosen time zone unless another is chosen, and says what that comes to (AgendaLocale).
public sealed partial class SettingsWindow
{
    private SectionSpec MonthSection()
    {
        static string Country() => AgendaLocale.Current.Country;
        static string Follow(string now) => Loc.T($"跟随时区（{now}）", $"Follow time zone ({now})");
        CalendarSystem Main() => AgendaLocale.MainOf(S.AgendaMainCalendar, Country());
        string none = Loc.T("不显示", "None"), follows = Loc.T("跟随时区", "Follow time zone");
        AgendaWeekStart[] days = [AgendaWeekStart.Region, AgendaWeekStart.Monday, AgendaWeekStart.Sunday, AgendaWeekStart.Saturday];
        string Day(AgendaWeekStart choice) => AgendaText.Weekday(AgendaLocale.WeekStartOf(choice, Country()));
        string MainName(AgendaMainCalendar choice) => CalendarSystems.Name(AgendaLocale.MainOf(choice, Country()));
        string SecondName(AgendaSecondCalendar choice) => choice == AgendaSecondCalendar.None ? none
            : choice == AgendaSecondCalendar.Region ? Follow(AgendaLocale.SecondOf(choice, Country(), Main()) is { } own ? CalendarSystems.Name(own) : none)
            : CalendarSystems.Name(Enum.Parse<CalendarSystem>(choice.ToString()));
        // One the month is laid out in already says nothing more under the dates.
        bool Repeats(AgendaSecondCalendar choice) => choice is not (AgendaSecondCalendar.None or AgendaSecondCalendar.Region) && AgendaLocale.SecondOf(choice, Country(), Main()) is null;
        var regions = Bind<List<string>>(s => s.AgendaHolidayRegions, (s, codes) => s.AgendaHolidayRegions = [.. codes]);
        regions.Text = now => now is List<string> { Count: > 0 } codes ? string.Join(Loc.T("、", ", "), codes.Select(RegionName)) : Loc.T("未选择", "None chosen");
        return new()
        {
            Id = "month", Title = Loc.T("月历", "Month"), Words = ["日历", "节日", "农历", "假期", "历法", "calendar", "holidays", "lunar"], Top = MonthPreview,
            Help = () => Loc.T("“跟随时区”按“常规 › 时区”所在的国家或地区决定。多个国家或地区共用一个时区，或时区不属于任何国家时，按 Windows 设置的国家或地区决定。",
                "Follow time zone means the country or region of General › Time zone. Where several share a time zone, or it belongs to none, the country or region set in Windows decides."),
            Rows =
            [
                ListRow<AgendaWeekStart>("agWeek", Loc.T("每周第一天", "Week starts on"), () => [.. days.Select(day => (day, day == AgendaWeekStart.Region ? Follow(Day(day)) : Day(day)))], Bind(s => s.AgendaWeekStart, (s, v) => s.AgendaWeekStart = v))
                    .DefaultText(follows).Words("周一", "周日", "跟随地区", "Monday", "Sunday"),
                ListRow<AgendaMainCalendar>("agMain", Loc.T("历法", "Calendar"), () => [.. Enum.GetValues<AgendaMainCalendar>().Select(choice => (choice, choice == AgendaMainCalendar.Region ? Follow(MainName(choice)) : MainName(choice)))], Bind(s => s.AgendaMainCalendar, (s, v) => s.AgendaMainCalendar = v))
                    .DefaultText(follows).Words("日历", "跟随地区")
                    .Help(Loc.T("月历、日期选择和时钟旁的日期都按这种历法显示。已添加的日程不受影响，重复日程默认按公历计算。",
                        "The month, the date pickers and the date beside the clock use this calendar. Events already added are not affected; repeating events follow the Gregorian calendar unless another is chosen.")),
                ListRow<AgendaSecondCalendar>("agSecond", Loc.T("日期下方显示", "Under the dates"), () => [.. Enum.GetValues<AgendaSecondCalendar>().Select(choice => (choice, SecondName(choice)))], Bind(s => s.AgendaSecondCalendar, (s, v) => s.AgendaSecondCalendar = v),
                    blocked: choice => Repeats(choice) ? Loc.T("与上方选择的历法重复", "Same as the calendar above") : null).DefaultText(follows).Words("阴历", "节气", "副历", "跟随地区", "second calendar", "solar terms")
                    .Help(Loc.T("在日期下方用小字同时显示另一种历法。选择农历时，同时显示节气。", "Shows another calendar in small print under the dates. The Chinese lunar calendar shows the solar terms as well."))
                    .Message(() => Repeats(S.AgendaSecondCalendar) ? new(Loc.T($"{SecondName(S.AgendaSecondCalendar)}与上方选择的历法重复，日期下方不再显示。", $"{SecondName(S.AgendaSecondCalendar)} is the same as the calendar above, so it is not shown under the dates.")) : null),
                SwitchRow("agHoli", Loc.T("显示节日", "Show holidays"), s => s.AgendaHolidays, (s, v) => s.AgendaHolidays = v).Words("假期", "放假", "调休", "休", "班", "节假日", "days off")
                    .Help(Loc.T("有节日的日期，下方显示节日名称。中国的放假日期标“休”，补班日期标“班”。", "A day's holiday is named under its date. In China's calendar, days off are marked 休 and make-up workdays 班.")),
                CustomRow("agRegions", Loc.T("国家或地区", "Countries or regions"), () => (AddRegionButton(), null), regions).FoundAs(Loc.T("显示哪些国家或地区的节日", "Countries or regions of the holidays")).Holds(() => S.AgendaHolidayRegions.Where(code => code.Length > 0).Select(code => new Held(RegionName(code), code)))
                    .Options(() => _regions?.Select(region => region.Name) ?? []).Buttons(Loc.T("添加国家或地区", "Add a country or region")).DefaultText(follows).Under().Need(s => s.AgendaHolidays, "agHoli")
                    .Words("国家或地区", "节日", "节假日", "外国节日", "countries", "regions", "holidays")
                    .Help(Loc.T("可以添加多个。同一天有多个节日时，日期下方显示排在前面的国家或地区的节日，拖动可以调整顺序。",
                        "Several can be added. Where a day has more than one holiday, the one of the first country or region in this order stands under the date. Drag to reorder."))
                    .Message(() => S.AgendaHolidayRegions.Count > 0 ? null : new(Loc.T("没有选择国家或地区，不显示节日。", "No country or region is chosen, so no holidays show."), MessageKind.Plain,
                        (Loc.T("改为跟随时区", "Follow the time zone"), () => SetRow(_rows["agRegions"], new List<string> { "" })))).Body(RegionChips, follows: true)
            ]
        };
    }

    // ---- The preview ----
    // The month the preview shows, kept while the page is open; null for the one it starts with.
    private DateOnly? _monthShown;

    // A month as the preview shows it, worked out off the window's thread. The ones shown are kept while the calendars stay as they are.
    private sealed record MonthDay(string Number, bool Inside, bool Today, AgendaUnder? Under, bool? Off, string? Tip);
    private sealed record MonthShown(DateOnly Month, bool Under, MonthDay[] Days);
    private readonly record struct MonthAsked(int Generation, string Language, DateOnly? Month, DateOnly Today);
    private static readonly Dictionary<MonthAsked, MonthShown> _monthsKept = [];

    private static MonthShown MonthOf(AgendaLocale locale, DateOnly? about, DateOnly today)
    {
        var month = about is { } day ? locale.MonthStart(day) : FirstMonth(locale, today);
        var first = AgendaCalendar.FirstShown(month, locale.WeekStart); var end = locale.AddMonths(month, 1);
        return new(month, locale.HasUnder, [.. Enumerable.Range(0, 42).Select(i => (Day: first.AddDays(i), First: i == 0)).Select(at => new MonthDay(
            locale.Date(at.Day).Day.ToString(System.Globalization.CultureInfo.InvariantCulture), at.Day >= month && at.Day < end, at.Day == today,
            locale.Under(at.Day, at.First), locale.Holidays?.Break(at.Day)?.Off, locale.Festivals(at.Day) is null ? null : locale.Details(at.Day)))]);
    }

    // The next month that has both a day off and a day worked instead, which shows the most; without one this month.
    private static DateOnly FirstMonth(AgendaLocale locale, DateOnly today)
    {
        var start = locale.MonthStart(today);
        if (locale.Holidays is not { } holidays) return start;
        for (var month = start; month < start.AddYears(1); month = locale.AddMonths(month, 1))
        {
            bool off = false, worked = false; var end = locale.AddMonths(month, 1);
            for (var day = month; day < end; day = day.AddDays(1)) if (holidays.Break(day) is { } at) { off |= at.Off; worked |= !at.Off; }
            if (off && worked) return month;
        }
        return start;
    }

    // The month as the planner has it with these choices (AgendaLocale): the dates, what stands under them, the days off and the days
    // worked instead. Its place is kept from the start; the days fade in once they are worked out, and change in place after that.
    private FrameworkElement MonthPreview()
    {
        const double cell = 58, height = 36;
        var title = TextLine("", 14, TextPrimary, FontWeights.SemiBold); title.VerticalAlignment = VerticalAlignment.Center; title.Margin = new Thickness(8, 0, 0, 0);
        Button Turn(string data, string name, int by)
        {
            var button = GlyphButton(data, 7, 12, name, () => { if (_monthShown is { } month) { _monthShown = AgendaLocale.Current.AddMonths(month, by); RefreshRows(); } });
            button.Width = button.Height = 28; button.Padding = new Thickness(0); DockPanel.SetDock(button, Dock.Right); return button;
        }
        var previous = Turn("M 6,1 L 1,6 L 6,11", Loc.T("上个月", "Previous month"), -1); var next = Turn("M 1,1 L 6,6 L 1,11", Loc.T("下个月", "Next month"), 1);
        var head = new DockPanel { Height = 32 }; head.Children.Add(next); head.Children.Add(previous); head.Children.Add(Inked(title));
        var names = new UniformGrid { Columns = 7, Height = 22 }; var grid = new UniformGrid { Columns = 7, Rows = 6, Height = height * 6 };
        var stack = new StackPanel { Width = cell * 7, HorizontalAlignment = HorizontalAlignment.Center }; stack.Children.Add(head); stack.Children.Add(names); stack.Children.Add(grid);
        var frame = new Border { Child = stack, Background = UI.Brush(Inset), CornerRadius = new CornerRadius(9), Padding = new Thickness(14, 8, 14, 12), Margin = new Thickness(0, 2, 0, 10) };
        var weekdays = new List<TextBlock>(); var cells = new List<MonthCell>(); MonthAsked? asked = null; MonthShown? shown = null; bool ready = false;
        FrameworkElement[] filled = [title, names, grid]; foreach (var part in filled) part.Opacity = 0;
        var rest = new RestOfList(this, MakeCell, ShowCells);
        void Draw(AgendaLocale locale, MonthShown month)
        {
            shown = month; title.Text = AgendaText.Month(month.Month);
            previous.IsEnabled = month.Month.Year > CalendarSystems.FirstYear; next.IsEnabled = month.Month.Year < CalendarSystems.LastYear;
            foreach (var turn in new[] { previous, next }) turn.Opacity = turn.IsEnabled ? 1 : .4;
            while (weekdays.Count < 7)
            {
                var name = TextLine("", 11, TextTertiary); name.HorizontalAlignment = HorizontalAlignment.Center; name.VerticalAlignment = VerticalAlignment.Center;
                weekdays.Add(name); names.Children.Add(Inked(name));
            }
            var order = AgendaCalendar.Weekdays(locale.WeekStart).ToList();
            for (int i = 0; i < 7; i++) weekdays[i].Text = Loc.IsEnglish ? AgendaText.Weekday(order[i]) : AgendaText.Weekday(order[i])[1..];
            if (ready) for (int i = 0; i < 42; i++) cells[i].Show(month.Days[i], month.Under);
            else rest.Go();
        }
        // The days are made a few at a time, and the month appears with the last of them.
        bool MakeCell()
        {
            var day = new MonthCell(this, cell, height); day.Show(shown!.Days[cells.Count], shown.Under); cells.Add(day); grid.Children.Add(day);
            return cells.Count < 42;
        }
        void ShowCells()
        {
            if (cells.Count < 42) return;
            ready = true; for (int i = 0; i < 42; i++) cells[i].Show(shown!.Days[i], shown.Under);
            foreach (var part in filled) { part.Opacity = 1; Soft.Enter(part, 0); }
        }
        async void Read(AgendaLocale locale, MonthAsked ask)
        {
            var month = await Task.Run(() => MonthOf(locale, ask.Month, ask.Today));
            if (_monthsKept.Count > 40 || _monthsKept.Keys.Any(kept => kept.Generation != ask.Generation)) _monthsKept.Clear();
            _monthsKept[ask] = month;
            // Another month was asked for meanwhile, or the page was left.
            if (asked == ask && _at.Page == SettingsPage.Planner) Take(locale, ask, month);
        }
        void Take(AgendaLocale locale, MonthAsked ask, MonthShown month) { _monthShown = month.Month; asked = ask with { Month = month.Month }; Draw(locale, month); }
        void Update()
        {
            var locale = AgendaLocale.Current;
            // Another calendar's month is the one that holds the middle of the month shown before.
            if (asked is { } was && was.Generation != locale.Generation) _monthShown = _monthShown?.AddDays(14);
            var ask = new MonthAsked(locale.Generation, Loc.Language, _monthShown, DateOnly.FromDateTime(DeckTime.Today));
            if (asked == ask) return;
            asked = ask;
            if (_monthsKept.TryGetValue(ask, out var month)) Take(locale, ask, month); else Read(locale, ask);
        }
        _live.Add(Update);
        return frame;
    }

    // One day of the preview's month: the date, what stands under it, and to the right of the figures whether it is a day off or worked.
    private sealed class MonthCell : Grid
    {
        private readonly SettingsWindow _window; private readonly StackPanel _words = new() { Margin = new Thickness(2, 0, 2, 0) };
        private readonly TextBlock _date; private TextBlock? _under, _mark;
        private MonthDay? _shown; private bool _room;
        public MonthCell(SettingsWindow window, double width, double height)
        {
            _window = window; Width = width; Height = height; Background = Brushes.Transparent;
            _date = window.TextLine("", 13); _date.LineHeight = 16; _date.LineStackingStrategy = LineStackingStrategy.BlockLineHeight; _date.HorizontalAlignment = HorizontalAlignment.Center;
            _words.Children.Add(_date); Children.Add(_words); TextSurface.SetFadesOnGround(this, true); // Paler outside the month shown.
        }
        // room: the month has something under its dates.
        public void Show(MonthDay day, bool room)
        {
            if (day == _shown && room == _room) return;
            _shown = day; _room = room; var palette = _window._palette;
            _words.VerticalAlignment = room ? VerticalAlignment.Top : VerticalAlignment.Center; _words.Margin = new Thickness(2, room ? 3 : 0, 2, 0);
            _date.Text = day.Number; _date.Foreground = UI.Brush(day.Today ? palette.Link : day.Inside ? _window.TextPrimary : _window.TextTertiary); _date.FontWeight = day.Today ? FontWeights.Bold : FontWeights.Normal;
            if (day.Under is { } under)
            {
                if (_under is null)
                {
                    _under = _window.TextLine("", 10); _under.LineHeight = 13; _under.LineStackingStrategy = LineStackingStrategy.BlockLineHeight; _under.TextTrimming = TextTrimming.CharacterEllipsis;
                    _under.HorizontalAlignment = HorizontalAlignment.Center; _words.Children.Add(_under);
                }
                _under.Text = under.Text; _under.Foreground = UI.Brush(under.Kind == AgendaUnderKind.Date ? _window.TextTertiary : _window.TextSecondary);
            }
            if (_under is not null) _under.Visibility = day.Under is null ? Visibility.Collapsed : Visibility.Visible;
            if (day.Off is { } off)
            {
                if (_mark is null)
                {
                    _mark = _window.TextLine("", 10); _mark.HorizontalAlignment = HorizontalAlignment.Left; _mark.VerticalAlignment = VerticalAlignment.Top; _mark.Margin = new Thickness(Width / 2 + 11, 0, 0, 0);
                    Children.Insert(0, _mark); // Under the words in the tree: their panel is wider than the date, and the mark stands beside that.
                }
                _mark.Text = off ? "休" : "班"; _mark.Foreground = UI.Brush(off ? palette.Dark ? "#6FA0F2" : "#2F6BD6" : palette.Dark ? "#E8986A" : "#B8571B");
            }
            if (_mark is not null) _mark.Visibility = day.Off is null ? Visibility.Collapsed : Visibility.Visible;
            Opacity = day.Inside ? 1 : .62; ToolTip = day.Tip;
        }
    }

    // ---- The countries and regions ----
    // By code; "" follows the time zone: "跟随时区（中国）", and without a country for the zone "跟随时区".
    private static string RegionName(string code)
    {
        if (code.Length > 0) return NameOf(code);
        string country = AgendaLocale.Current.Country, follow = Loc.T("跟随时区", "Follow time zone");
        return country.Length == 0 ? follow : follow + Loc.T($"（{NameOf(country)}）", $" ({NameOf(country)})");
        static string NameOf(string code) => _regions?.FirstOrDefault(region => region.Code == code)?.Name ?? SystemNameOf(code);
        // Windows' name for it until the regions are read.
        static string SystemNameOf(string code) { try { return new System.Globalization.RegionInfo(code).DisplayName; } catch (ArgumentException) { return code; } }
    }
    // Every region with festivals, read once and off the window's thread, as the file is long.
    private static IReadOnlyList<HolidayCalendar.Region>? _regions;
    private static (string Language, Task Read)? _regionsRead;
    private static Task ReadRegions()
    {
        // They come in the order of their names in the interface language.
        if (_regionsRead is not { } read || read.Language != Loc.Language) _regionsRead = read = (Loc.Language, Read());
        return read.Read;
        static async Task Read() => _regions = await Task.Run(HolidayCalendar.Regions);
    }

    // "添加": the regions not chosen yet, searched by either name or by code.
    private Button AddRegionButton()
    {
        var select = new DropDownButton { Style = (Style)FindResource("SettingsOutlineButton"), Content = Loc.T("添加", "Add"), Value = () => "", FontSize = 12.5, MinHeight = 30, Padding = new Thickness(13, 0, 13, 0) };
        AutomationProperties.SetName(select, Loc.T("添加国家或地区", "Add a country or region")); AutomationProperties.SetAutomationId(select, "holiday-region-add");
        select.Click += async (_, _) =>
        {
            if (select.CloseMenu is { } close) { close(); return; }
            await ReadRegions();
            if (_at.Page != SettingsPage.Planner || select.CloseMenu is not null) return;
            using (OwnFonts()) RegionMenu(select, _regions!)();
        };
        return select;
    }

    // There are some two hundred, each made when it is first shown.
    private Action RegionMenu(DropDownButton select, IReadOnlyList<HolidayCalendar.Region> regions)
    {
        var options = new List<(string[] Terms, Lazy<Button> Item)>();
        void Add(string code, params string[] terms) { if (!S.AgendaHolidayRegions.Contains(code)) options.Add((terms, new(() => Entry(code)))); }
        Button Entry(string code)
        {
            var item = MenuEntry(RegionName(code), "", true, false); AutomationProperties.SetName(item, RegionName(code));
            item.Click += (_, _) =>
            {
                select.CloseMenu?.Invoke();
                PopupMotion.AfterClose(() => { if (!S.AgendaHolidayRegions.Contains(code)) SetRow(_rows["agRegions"], new List<string>([.. S.AgendaHolidayRegions, code])); });
            };
            return item;
        }
        Add("", RegionName(""));
        foreach (var region in regions) Add(region.Code, region.Chinese, region.English, region.Code);
        // Names that begin with the words come first.
        return SearchMenu(select, Loc.T("搜索国家或地区", "Search countries or regions"), 260, new StackPanel(), null, text =>
        {
            string query = text.Trim();
            return options.Select(option => (option.Item, Rank: option.Terms.Min(term => term.StartsWith(query, StringComparison.OrdinalIgnoreCase) ? 0 : term.Contains(query, StringComparison.OrdinalIgnoreCase) ? 1 : 2)))
                .Where(option => option.Rank < 2).OrderBy(option => option.Rank).Select(option => option.Item.Value);
        }, options.Select(option => option.Item.Value));
    }

    // The chosen ones in their order, moved by dragging or with the arrow keys. The chips stand as long as they show the same regions, so
    // one dropped in its new place glides there.
    private FrameworkElement RegionChips()
    {
        var chips = new WrapPanel { Margin = new Thickness(0, 4, 0, -4) };
        void Put(IEnumerable<string> codes) => SetRow(_rows["agRegions"], codes.ToList());
        void Name()
        {
            for (int i = 0; i < chips.Children.Count; i++)
            {
                var chip = (Border)chips.Children[i]; string name = RegionName((string)chip.Tag); var line = (StackPanel)chip.Child;
                line.Children.OfType<InkCentredText>().Single().Text.Text = name; AutomationProperties.SetName(line.Children.OfType<Button>().First(), Loc.T("移除", "Remove ") + name);
                AutomationProperties.SetName(chip, chips.Children.Count < 2 ? name : Loc.T($"{name}，第 {i + 1} 项，按左右方向键移动", $"{name}, number {i + 1}; press Left or Right to move it"));
            }
        }
        void Fill()
        {
            var codes = S.AgendaHolidayRegions;
            if (!chips.Children.OfType<Border>().Select(chip => (string)chip.Tag).SequenceEqual(codes))
            {
                chips.Children.Clear();
                foreach (var code in codes) chips.Children.Add(Chip(code, codes.Count > 1));
            }
            Name(); chips.Visibility = codes.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        }
        Border Chip(string code, bool several)
        {
            var line = new StackPanel { Orientation = Orientation.Horizontal };
            if (several) { var grip = Grip(TextTertiary); grip.Margin = new Thickness(0, 0, 7, 0); line.Children.Add(grip); }
            var words = TextLine("", 13); words.VerticalAlignment = VerticalAlignment.Center; line.Children.Add(Inked(words));
            Button remove = null!;
            remove = GlyphButton("M 0,0 L 7,7 M 7,0 L 0,7", 7, 7, Loc.T("移除", "Remove"), () =>
            {
                var before = S.AgendaHolidayRegions.ToList(); int at = before.IndexOf(code); bool keyboard = remove.IsKeyboardFocused;
                Put(before.Where(other => other != code));
                Toast(Loc.T($"已移除“{RegionName(code)}”", $"{RegionName(code)} removed"), () => Put(before));
                if (keyboard && chips.Children.Count > 0) chips.Children[Math.Min(at, chips.Children.Count - 1)].Focus();
            });
            remove.Width = remove.Height = 24; remove.Padding = new Thickness(0); remove.Margin = new Thickness(3, 0, 0, 0); remove.VerticalAlignment = VerticalAlignment.Center; line.Children.Add(remove);
            var chip = new GripHandle { Child = line, Tag = code, Height = 32, Padding = new Thickness(several ? 8 : 11, 0, 3, 0), Margin = new Thickness(0, 0, 8, 8), CornerRadius = new CornerRadius(7), BorderThickness = new Thickness(1),
                BorderBrush = UI.Brush(_palette.Border), Background = UI.Brush(_palette.Input), Cursor = several ? Cursors.SizeAll : null, RenderTransform = new TranslateTransform(), Focusable = several, FocusVisualStyle = (Style)FindResource("SettingsFocus") };
            chip.MouseEnter += (_, _) => chip.BorderBrush = UI.Brush(_palette.InputBorder); chip.MouseLeave += (_, _) => { if (!chip.IsMouseCaptured) chip.BorderBrush = UI.Brush(_palette.Border); };
            if (several) ChipDrag.Attach(chip, chips, order => Put(order.Cast<string>()));
            return chip;
        }
        async void Named() { await ReadRegions(); Name(); chips.Opacity = 1; Soft.Enter(chips, 0); }
        if (_regions is null) { chips.Opacity = 0; Named(); }
        Fill(); _live.Add(Fill);
        return chips;
    }
}

// Moves the chips of a WrapPanel: the one dragged follows the pointer, the others make room at once, and Esc takes it back. The order,
// by the chips' tags, is given when it is let go. Left and Right move the focused one.
internal static class ChipDrag
{
    public static void Attach(Border chip, WrapPanel panel, Action<IReadOnlyList<object>> dropped)
    {
        Point grabbed = default; bool pressed = false, moving = false; List<UIElement> before = [];
        TranslateTransform Shift(UIElement element) => (TranslateTransform)element.RenderTransform;
        Point Slot(UIElement element) { var at = VisualTreeHelper.GetOffset(element); return new(at.X, at.Y); }
        void Glide(UIElement element, double x, double y, Action? done = null)
        {
            var shift = Shift(element);
            shift.BeginAnimation(TranslateTransform.XProperty, null); shift.BeginAnimation(TranslateTransform.YProperty, null); shift.X = shift.Y = 0;
            if (!Soft.Enabled || x == 0 && y == 0) { done?.Invoke(); return; }
            DoubleAnimation From(double from) => new(from, 0, TimeSpan.FromMilliseconds(Soft.Choose)) { EasingFunction = Soft.Out, FillBehavior = FillBehavior.Stop };
            var across = From(x); if (done is not null) across.Completed += (_, _) => done();
            shift.BeginAnimation(TranslateTransform.XProperty, across); shift.BeginAnimation(TranslateTransform.YProperty, From(y));
        }
        // The others change places around the chip: taken out of the panel itself it would lose the mouse and the focus.
        void Rearrange(Action change)
        {
            var others = panel.Children.OfType<UIElement>().Where(other => other != chip).Select(other => (other, At: Slot(other) + new Vector(Shift(other).X, Shift(other).Y))).ToList();
            change(); panel.UpdateLayout();
            foreach (var (other, at) in others) { var to = Slot(other); Glide(other, at.X - to.X, at.Y - to.Y); }
        }
        void MoveTo(int to)
        {
            for (int at = panel.Children.IndexOf(chip); at != to; at += Math.Sign(to - at))
            {
                int next = at + Math.Sign(to - at); var other = panel.Children[next];
                panel.Children.RemoveAt(next); panel.Children.Insert(at, other);
            }
        }
        IReadOnlyList<object> Order() => [.. panel.Children.OfType<Border>().Select(one => one.Tag)];
        void Settle()
        {
            pressed = false; if (!moving) return;
            moving = false; Glide(chip, Shift(chip).X, Shift(chip).Y, () => { if (!moving) Panel.SetZIndex(chip, 0); });
        }
        void Cancel()
        {
            if (moving)
            {
                var held = Slot(chip) + new Vector(Shift(chip).X, Shift(chip).Y);
                Rearrange(() => MoveTo(before.IndexOf(chip))); var home = Slot(chip);
                Shift(chip).X = held.X - home.X; Shift(chip).Y = held.Y - home.Y;
            }
            Settle();
        }
        chip.MouseLeftButtonDown += (_, e) =>
        {
            chip.Focus(); grabbed = e.GetPosition(chip); before = [.. panel.Children.OfType<UIElement>()]; pressed = chip.CaptureMouse(); e.Handled = true;
        };
        chip.MouseMove += (_, e) =>
        {
            if (!pressed) return;
            var pointer = e.GetPosition(panel);
            if (!moving)
            {
                var from = Slot(chip) + (Vector)grabbed;
                if ((pointer - from).Length < 4) return;
                moving = true; Panel.SetZIndex(chip, 1); Glide(chip, 0, 0);
            }
            var top = new Point(Math.Clamp(pointer.X - grabbed.X, -8, Math.Max(-8, panel.ActualWidth - chip.ActualWidth + 8)), Math.Clamp(pointer.Y - grabbed.Y, -8, Math.Max(-8, panel.ActualHeight - chip.ActualHeight)));
            var middle = top + new Vector(chip.ActualWidth / 2, chip.ActualHeight / 2); int mine = panel.Children.IndexOf(chip); var slot = Slot(chip);
            for (int i = 0; i < panel.Children.Count; i++)
            {
                if (i == mine || panel.Children[i] is not Border other) continue;
                var at = Slot(other);
                if (middle.X < at.X || middle.X > at.X + other.ActualWidth || middle.Y < at.Y || middle.Y > at.Y + other.ActualHeight) continue;
                // On its own line it changes places past the other's middle, so chips of different widths do not jump back and forth.
                if (Math.Abs(at.Y - slot.Y) < 4 && (i > mine ? middle.X < at.X + other.ActualWidth / 2 : middle.X > at.X + other.ActualWidth / 2)) break;
                int to = i; Rearrange(() => MoveTo(to)); slot = Slot(chip); break;
            }
            Shift(chip).X = top.X - slot.X; Shift(chip).Y = top.Y - slot.Y;
        };
        chip.MouseLeftButtonUp += (_, e) =>
        {
            if (!pressed) return;
            bool moved = moving && panel.Children.IndexOf(chip) != before.IndexOf(chip);
            Settle(); chip.ReleaseMouseCapture(); e.Handled = true;
            if (moved) dropped(Order());
        };
        chip.LostMouseCapture += (_, _) => { if (pressed) Cancel(); };
        chip.KeyDown += (_, e) =>
        {
            if (e.OriginalSource != chip) return;
            if (e.Key == Key.Escape && moving) { Cancel(); chip.ReleaseMouseCapture(); e.Handled = true; return; }
            if (pressed || e.Key is not (Key.Left or Key.Right) || Keyboard.Modifiers != ModifierKeys.None) return;
            int to = panel.Children.IndexOf(chip) + (e.Key == Key.Left ? -1 : 1); e.Handled = true;
            if (to < 0 || to >= panel.Children.Count) return;
            var from = Slot(chip); Rearrange(() => MoveTo(to)); var home = Slot(chip); Glide(chip, from.X - home.X, from.Y - home.Y);
            dropped(Order());
        };
    }
}
