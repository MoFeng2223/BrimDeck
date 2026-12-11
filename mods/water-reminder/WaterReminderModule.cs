using System.IO;
using BrimDeck.Modules;

namespace BrimDeck.WaterReminder;

public sealed class WaterReminderModule : IModule
{
    public const string Id = "sample-water-reminder";
    public const string PageId = Id + ":today";
    internal static readonly string Drop = LoadDrop();
    private static string LoadDrop()
    {
        using var stream = typeof(WaterReminderModule).Assembly.GetManifestResourceStream("Icon.water-drop.svg")!;
        return (string)System.Xml.Linq.XDocument.Load(stream).Root!.Element(System.Xml.Linq.XName.Get("path", "http://www.w3.org/2000/svg"))!.Attribute("d")!;
    }
    private readonly TimeProvider _time;
    private IModuleContext _context = null!;
    private IModuleLiveNotifications _notices = null!;
    private IModulePresentation _presentation = null!;
    private bool _writable;
    private bool _retrySave;
    internal WaterData Data { get; private set; } = new();
    internal event Action? Changed;
    internal void Report(Exception error) => _context.Report("water view action", error);

    public WaterReminderModule() : this(TimeProvider.System) { }
    public WaterReminderModule(TimeProvider time) => _time = time;
    internal Task<ModuleCommandResult> Invoke(string id, CancellationToken cancellation) =>
        _context.GetService<IModuleCommands>().InvokeAsync(Id + ":" + id, cancellation: cancellation);

    private DateTimeOffset Now => _time.GetUtcNow();
    private TimeZoneInfo Zone => _time.LocalTimeZone;

    public ValueTask ActivateAsync(IModuleContext context, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _context = context;
        var read = context.Storage.ReadResult<WaterData>("water");
        _writable = read.Status is ModuleReadStatus.Missing or ModuleReadStatus.Value;
        var now = Now;
        var saved = read.Value ?? new WaterData();
        var options = (saved.Options ?? new WaterOptions()).Normalize();
        var day = WaterSchedule.DayAt(now, options.ResetTime, Zone);
        Data = saved with { Options = options, Day = saved.Day == default ? day : saved.Day,
            FixedThrough = saved.FixedThrough == default ? now : saved.FixedThrough,
            CarryoverDrink = saved.CarryoverDrink is { Amount: >= 1 and <= 2000, Reminded: false } carryover ? carryover : null,
            Drinks = (saved.Drinks ?? []).Where(drink => drink is { Amount: >= 1 and <= 2000 }).TakeLast(10_000).ToArray() };
        if (!_writable) context.Report("read water data", new InvalidDataException("The original water data is unreadable and was preserved."));
        _notices = context.GetService<IModuleLiveNotifications>();
        _presentation = context.GetService<IModulePresentation>();
        var active = Data.Roll(now, Zone);
        if (active != Data) Save(active);
        context.Register("today", new ModulePage("今日饮水", "Today's water", view => new WaterPage(this, view), 450)
        {
            IconPath = Drop, Size = new ModulePageSize(480, 270, 320, 900, 190, 500)
        });
        context.Register<IModuleCompactPart>("progress", new WaterPart(this));
        context.Register<IModuleSettings>("preferences", new WaterSettings(this));
        Register("record-drink", "饮水：记一次", "Water: log a drink", Record);
        Register("undo-drink", "饮水：撤销一次", "Water: undo a drink", Undo, () => Data.Drinks.Length > 0);
        Register("reset-today", "饮水：重置今日记录", "Water: reset today's intake", Reset, () => Data.Drinks.Length > 0);
        Register("test-reminder", "饮水：测试提醒", "Water: test reminder", Test);
        context.Every(TimeSpan.FromSeconds(10), Tick);
        return ValueTask.CompletedTask;
    }

    private void Register(string id, string name, string english, Func<ModuleCommandResult> run, Func<bool>? canRun = null) =>
        _context.Register<IModuleCommand>(id, new WaterCommand(new(name, english), run, canRun));

    private ModuleCommandResult Record()
    {
        var now = Now;
        var current = Data.Roll(now, Zone);
        if (current.Drinks.Length >= 10_000) return ModuleCommandResult.Rejected("请先重置饮水记录。", "Reset the intake before adding more entries.");
        if (!Save(current with { Drinks = [.. current.Drinks, new Drink(current.Options.DrinkAmount, now)], IntervalPending = true }))
            return SaveRejected();
        _notices.Cancel("reminder");
        _notices.Cancel("test");
        return ModuleCommandResult.Completed;
    }

    private ModuleCommandResult Undo()
    {
        var current = Data.Roll(Now, Zone);
        if (current.Drinks.Length == 0) return ModuleCommandResult.Rejected("没有可撤销的饮水记录。", "There is no drink to undo.");
        if (!Save(current with { Drinks = current.Drinks[..^1],
            IntervalPending = current.Drinks.Length > 1 || current.CarryoverDrink is not null })) return SaveRejected();
        _notices.Cancel("reminder");
        return ModuleCommandResult.Completed;
    }

    private ModuleCommandResult Reset()
    {
        if (!Save(Data.Reset(Now, Zone))) return SaveRejected();
        _notices.Cancel("reminder");
        return ModuleCommandResult.Completed;
    }

    internal void Configure(WaterOptions options)
    {
        var now = Now;
        var current = Data.Roll(now, Zone);
        options = options.Normalize();
        if (current.Options == options) return;
        var modeChanged = options.Mode != current.Options.Mode;
        var fixedChanged = options.FixedTimes != current.Options.FixedTimes;
        var intervalChanged = options.IntervalMinutes != current.Options.IntervalMinutes;
        var resetChanged = options.ResetTime != current.Options.ResetTime || options.AutoReset != current.Options.AutoReset;
        if (!Save(current with { Options = options, Day = resetChanged ? WaterSchedule.DayAt(now, options.ResetTime, Zone) : current.Day,
            FixedThrough = modeChanged || fixedChanged ? now : current.FixedThrough }))
            throw new IOException("饮水设置无法保存。");
        if (modeChanged || fixedChanged || intervalChanged) _notices.Cancel("reminder");
    }

    private void Tick()
    {
        if (!_writable) return;
        var now = Now;
        var current = Data.Roll(now, Zone);
        if ((current != Data || _retrySave) && !Save(current)) return;
        if (current.Options.Mode == ReminderMode.FixedTimes && WaterSchedule.LatestFixed(current, now, Zone) is { } fixedTime
            && Delivered(Send("reminder")))
        {
            Save(current with { FixedThrough = fixedTime }, rememberIfFailed: true);
        }
        else if (current.Options.Mode == ReminderMode.Interval && WaterSchedule.AfterDrink(current) is { } next && next <= now
            && Delivered(Send("reminder")))
        {
            Save(current.FinishInterval(), rememberIfFailed: true);
        }
    }

    private ModuleCommandResult Test() => Send("test") switch
    {
        ModuleLiveNoticeResult.Accepted or ModuleLiveNoticeResult.Updated => ModuleCommandResult.Completed,
        ModuleLiveNoticeResult.Filtered => ModuleCommandResult.Rejected("BrimDeck 通知设置已过滤此提醒。", "BrimDeck notification settings filtered this reminder."),
        _ => ModuleCommandResult.Rejected("提醒暂时无法发送。", "The reminder is currently unavailable.")
    };

    private ModuleLiveNoticeResult Send(string key)
    {
        bool chinese = System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName != "en";
        string current = Data.Options.Format(Data.Total, chinese);
        string goal = Data.Options.Format(Data.Options.Goal, chinese);
        string title = key == "test" ? (chinese ? "饮水提醒 · 测试" : "Water reminder · Test") : (chinese ? "该喝水了" : "Time for a drink");
        // Withdraw the previous occurrence so the host presents this one as a fresh reminder.
        _notices.Cancel(key);
        return _notices.Send(new(key, title, chinese ? $"今天已喝 {current}，目标 {goal}。" : $"Today: {current} of {goal}.")
        {
            Category = ModuleNoticeCategory.Message,
            Buttons = [new("record-drink", chinese ? "记一次饮水" : "Log a drink", "record-drink")]
        });
    }

    private static bool Delivered(ModuleLiveNoticeResult result) =>
        result is ModuleLiveNoticeResult.Accepted or ModuleLiveNoticeResult.Updated or ModuleLiveNoticeResult.Filtered;

    private bool Save(WaterData next, bool rememberIfFailed = false)
    {
        if (!_writable) return false;
        bool written;
        try { _context.Storage.Write("water", next); written = true; _retrySave = false; }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            _context.Report("save water data", error); written = false; _retrySave |= rememberIfFailed;
        }
        if (written || rememberIfFailed)
        {
            bool widthMayChange = Data.Total != next.Total || Data.Options.Unit != next.Options.Unit
                || Data.Options.DrinkAmount != next.Options.DrinkAmount;
            Data = next;
            Changed?.Invoke();
            if (widthMayChange) _presentation.Invalidate();
        }
        return written;
    }

    private static ModuleCommandResult SaveRejected() => ModuleCommandResult.Rejected("无法保存饮水记录。", "The intake could not be saved.");

    private sealed class WaterCommand(ModuleCommand descriptor, Func<ModuleCommandResult> run, Func<bool>? canRun) : IModuleCommand
    {
        public ModuleCommand Descriptor => descriptor;
        public bool CanExecute => canRun?.Invoke() ?? true;
        public Task<ModuleCommandResult> ExecuteAsync(IReadOnlyDictionary<string, string>? parameters, CancellationToken cancellation)
        {
            cancellation.ThrowIfCancellationRequested();
            return Task.FromResult(run());
        }
    }
}
