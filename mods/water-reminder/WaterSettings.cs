using BrimDeck.Modules;

namespace BrimDeck.WaterReminder;

internal sealed class WaterSettings(WaterReminderModule module) : IModuleSettingsNavigation
{
    public string Name => "饮水提醒";
    public string NameEn => "Water reminder";
    public bool Visible => true;
    public string IconPath => WaterReminderModule.Drop;
    public ModuleSettingsPlacement Placement => ModuleSettingsPlacement.Modules;

    public IReadOnlyList<ModuleSetting> Fields { get; } =
    [
        new("goal", "今日饮水目标", "Daily water goal", ModuleSettingKind.Number, 1, 20_000, "ml", "mL")
            { Group = "饮水目标", GroupEn = "Water goal" },
        new("unit", "记录单位", "Logging unit", ModuleSettingKind.Choice)
            { Group = "饮水目标", GroupEn = "Water goal", Options = [new(0, "一口", "Sip"), new(1, "一杯", "Cup"), new(2, "自定义毫升", "Custom mL")] },
        new("sip", "一口的容量", "Volume per sip", ModuleSettingKind.Number, 1, 2_000, "ml", "mL")
            { Group = "饮水目标", GroupEn = "Water goal" },
        new("cup", "一杯的容量", "Volume per cup", ModuleSettingKind.Number, 1, 2_000, "ml", "mL")
            { Group = "饮水目标", GroupEn = "Water goal" },
        new("amount", "每次记录的毫升数", "Custom volume per drink", ModuleSettingKind.Number, 1, 2_000, "ml", "mL")
            { Group = "饮水目标", GroupEn = "Water goal" },
        new("mode", "提醒方式", "Reminder mode", ModuleSettingKind.Choice)
            { Group = "饮水提醒", GroupEn = "Reminders", Options = [new(0, "关闭", "Off"), new(1, "饮水后间隔", "After a drink"), new(2, "每天固定时间", "Fixed daily times")] },
        new("interval", "饮水后多久提醒", "Time after a drink", ModuleSettingKind.Number, 1, 1440, "分钟", "min")
            { Group = "饮水提醒", GroupEn = "Reminders" },
        new("times", "固定提醒时间", "Fixed reminder times", ModuleSettingKind.Text)
        {
            Group = "饮水提醒", GroupEn = "Reminders", Placeholder = "09:00, 13:00, 16:00", PlaceholderEn = "09:00, 13:00, 16:00",
            Description = "用 24 小时制，多个时间以逗号分隔。", DescriptionEn = "Use 24-hour times separated by commas."
        },
        new("auto-reset", "每天自动重置", "Reset automatically each day", ModuleSettingKind.Toggle)
            { Group = "重置", GroupEn = "Reset" },
        new("reset-time", "每日重置时间", "Daily reset time", ModuleSettingKind.Text)
        {
            Group = "重置", GroupEn = "Reset", MaximumLength = 5, Placeholder = "00:00", PlaceholderEn = "00:00",
            Description = "使用本机时间。关闭自动重置后可在饮水页手动重置。", DescriptionEn = "Uses local time. Manual reset is available on the water page."
        }
    ];

    public object Read(string key)
    {
        var options = module.Data.Options;
        return key switch
        {
            "goal" => (double)options.Goal, "unit" => (int)options.Unit,
            "sip" => (double)options.SipAmount, "cup" => (double)options.CupAmount, "amount" => (double)options.CustomAmount,
            "mode" => (int)options.Mode, "interval" => (double)options.IntervalMinutes, "times" => options.FixedTimes,
            "auto-reset" => options.AutoReset, "reset-time" => options.ResetTime,
            _ => throw new ArgumentException("Unknown water setting.", nameof(key))
        };
    }

    public void Write(string key, object value)
    {
        var options = module.Data.Options;
        module.Configure(key switch
        {
            "goal" => options with { Goal = Number(value, 20_000) },
            "unit" when value is int unit and >= 0 and <= 2 => options with { Unit = (WaterUnit)unit },
            "sip" => options with { SipAmount = Number(value, 2_000) },
            "cup" => options with { CupAmount = Number(value, 2_000) },
            "amount" => options with { CustomAmount = Number(value, 2_000) },
            "mode" when value is int mode and >= 0 and <= 2 => options with { Mode = (ReminderMode)mode },
            "interval" => options with { IntervalMinutes = Number(value, 1440) },
            "times" when value is string text && WaterSchedule.ValidTimes(text) => options with { FixedTimes = text },
            "reset-time" when value is string text && WaterSchedule.TryTime(text, out _) => options with { ResetTime = text },
            "auto-reset" when value is bool enabled => options with { AutoReset = enabled },
            _ => throw new ArgumentException("时间请使用 HH:mm 格式，最多 24 个固定时间。")
        });
    }

    public void Reset() => module.Configure(new WaterOptions());

    private static int Number(object value, int maximum) => value is double number && double.IsFinite(number)
        ? (int)Math.Round(Math.Clamp(number, 1, maximum), MidpointRounding.AwayFromZero)
        : throw new ArgumentException("请输入有效的数字。");
}
