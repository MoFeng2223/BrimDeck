using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Threading;
using BrimDeck.Core;
using BrimDeck.Core.Notices;

namespace BrimDeck;

// "提示方式": how the three kinds of notices look and sound, one kind shown at a time, and the same rows for an application with a
// style of its own.
public sealed partial class SettingsWindow
{
    // The kind whose rows show: the window's state, not a setting.
    private NoticeLevel _levelShown = NoticeLevel.Glow;

    private static string LevelTitle(NoticeLevel level) => level switch
    {
        NoticeLevel.Plain => Loc.T("轻提示", "Subtle"),
        NoticeLevel.Persistent => Loc.T("常驻", "Stay"),
        _ => Loc.T("闪动", "Flash")
    };

    private FrameworkElement LevelSwitch()
    {
        var (segments, show) = Segments(Loc.T("提示方式", "Notice styles"), [.. new[] { NoticeLevel.Plain, NoticeLevel.Glow, NoticeLevel.Persistent }.Select(level => (level, LevelTitle(level)))], level => { _levelShown = level; RefreshRows(); });
        _live.Add(() => show(_levelShown));
        return segments;
    }

    private List<RowSpec> LevelRows()
    {
        List<RowSpec> rows = [ButtonRow("levels", Loc.T("三种提示方式", "The three kinds"), new RowButton(Loc.T("发送示例", "Send a sample"), () => Center?.SendTest(_levelShown), Plain: true)).Demo("levels").Words("发送示例", "send a sample", "区别", "测试通知", "试一下", "轻提示", "闪动", "常驻", "test notice")];
        foreach (var (prefix, level) in new[] { ("txt", NoticeLevel.Plain), ("fl", NoticeLevel.Glow), ("st", NoticeLevel.Persistent) })
        {
            var look = new LookSource(prefix, level, s => s.NoticeStyles.For(level), (s, edit) => edit(s.NoticeStyles.For(level)), DeckRefresh.All);
            var made = LookRows(look, under: true);
            if (level != NoticeLevel.Plain) made[0].Demo("motion");
            if (level == NoticeLevel.Persistent)
                made.Insert(3, ScaleRow("stSec", Loc.T("最长停留时间", "Stays at most"), s => s.NoticeStaySeconds, (s, v) => s.NoticeStaySeconds = (int)Math.Round(v), DeckSettings.MinNoticeStay, DeckSettings.MaxNoticeStay, 10, Loc.T("秒", "s")).Words("来电显示多久", "一直不消失", "最长停留"));
            foreach (var row in made) rows.Add(row.Kind(LevelTitle(level)).ShowIf(_ => _levelShown == level).RevealBy(() => { _levelShown = level; RefreshRows(); }));
        }
        rows.Add(ScaleRow("volume", Loc.T("提示音音量", "Sound volume"), s => s.NoticeSoundVolume, (s, v) => s.NoticeSoundVolume = (int)Math.Round(v), 0, 100, 5, "%").Refresh(DeckRefresh.None).Words("声音", "静音", "音量", "通知音量", "mute", "volume")
            .After(TryVolume).Message(() => HeardAt("volume")));
        rows.Add(ButtonRow("soundFolder", Loc.T("导入的提示音", "Imported sounds"), new RowButton(Loc.T("打开文件夹", "Open folder"), () => { if (Center is { } center) OpenFolder(center.SoundFolder); })).Words("打开文件夹", "open folder", "自己的提示音", "导入", "删除铃声", "import a sound")
            // The name leads to the sound of the kind of notice now shown above.
            .LinkedHelp(() =>
            {
                string sound = (_levelShown == NoticeLevel.Persistent ? "st" : _levelShown == NoticeLevel.Plain ? "txt" : "fl") + "Sound";
                return Loc.T($"在“[提示音|{sound}]”列表的末尾选择“导入文件…”，可以添加 WAV、MP3、M4A、AAC、FLAC、WMA 文件，不超过 50 MB。文件按闪动、常驻分别保存在 flash、stay 文件夹中，删除文件即可移除。",
                    $"Choose Import a file… at the end of a [Sound|{sound}] list to add a WAV, MP3, M4A, AAC, FLAC or WMA file of at most 50 MB. The files are kept in the flash and stay folders; delete a file there to remove it.");
            }));
        return rows;
    }

    // ---- The rows of one look ----
    // Where a look is kept: Read gives null while there is none (an application that follows the general styles), whose rows then
    // stand at the defaults of the general look of their kind. Edit does nothing where there is none, not even one put aside.
    private sealed record LookSource(string Id, NoticeLevel Level, Func<DeckSettings, NoticeStyle?> Read, Action<DeckSettings, Action<NoticeStyle>> Edit, DeckRefresh Refresh);

    // The motion, the glow with its color, how long it shows and its sound; for the subtle kind the motion and the time alone.
    // under: the color stands under the glow it belongs to.
    private List<RowSpec> LookRows(LookSource look, bool under)
    {
        bool plain = look.Level == NoticeLevel.Plain, stay = look.Level == NoticeLevel.Persistent; var standard = _defaults.NoticeStyles.For(look.Level);
        RowValue Of<T>(Func<NoticeStyle, T> get, Action<NoticeStyle, T> set) => new()
        {
            Get = s => get(look.Read(s) ?? standard), Set = (s, value) => look.Edit(s, style => set(style, (T)value!)),
            Default = _ => get(standard), Refresh = look.Refresh
        };
        // A look that stays needs something that plays again: with neither a motion nor the glow the other one comes on, which is said.
        bool Lit(NoticeStyle style) => style.Light || stay && style.EffectiveMotion == NoticeShapeMotion.None;
        void Kept(Action write)
        {
            var before = look.Read(S)?.Copy(); write();
            if (!stay || before is null || look.Read(S) is not { } now) return;
            if (!before.Light && now.Light && now.EffectiveMotion == NoticeShapeMotion.None) Toast(Loc.T("常驻提示至少需要一种效果，已保留“辉光”", "A notice that stays needs an effect, so the glow is kept on"));
            else if (Lit(before) && !now.Light && before.EffectiveMotion == NoticeShapeMotion.None && now.EffectiveMotion == NoticeShapeMotion.Liquid) Toast(Loc.T("常驻提示至少需要一种效果，形态已改为“液态”", "A notice that stays needs an effect, so the motion is now Liquid"));
        }
        (NoticeShapeMotion, string)[] motions = [(NoticeShapeMotion.None, Loc.T("无", "None")), (NoticeShapeMotion.Liquid, Loc.T("液态", "Liquid")), (NoticeShapeMotion.Rebound, Loc.T("回弹", "Rebound"))];
        var motion = ChoiceRow(look.Id + "Motion", Loc.T("形态", "Motion"), plain ? [motions[0], motions[2]] : motions, Of(style => plain && style.EffectiveMotion != NoticeShapeMotion.Rebound ? NoticeShapeMotion.None : style.EffectiveMotion, (style, value) =>
        {
            style.Motion = value;
            if (plain) style.Light = false; else if (stay && value == NoticeShapeMotion.None) style.Light = true;
        })).Around(Kept).Words("通知动画", "水波", "弹跳", "animation");
        var time = ScaleRow(look.Id + "Sec", Loc.T("停留时间", "Shown for"), Of(style => style.Seconds, (style, value) => style.Seconds = NoticeStyle.Move(style.Seconds, value)), NoticeStyle.SecondsSteps[0], NoticeStyle.SecondsSteps[^1], .5, Loc.T("秒", "s")).Words("显示多久", "通知时长", "消失太快", "duration");
        if (plain) return [motion, time];
        var light = SwitchRow(look.Id + "Light", Loc.T("辉光", "Glow"), Of(Lit, (style, value) =>
        {
            style.Light = value;
            if (stay && !value && style.EffectiveMotion == NoticeShapeMotion.None) style.Motion = NoticeShapeMotion.Liquid;
        })).Around(Kept).Words("发光", "背光", "光晕", "光效", "backlight");
        var color = GlowColorRow(look, Of(style => style.Color, (style, value) => { style.Color = value; if (style.IsCustom) style.CustomColor = value; }));
        color.Need(s => Lit(look.Read(s) ?? standard), look.Id + "Light");
        if (under) color.Under();
        var sound = SoundRow(look.Id + "Sound", () => look.Level, Of(style => NoticeSounds.Of(style.Sound, look.Level), (style, value) => style.Sound = value));
        return stay ? [motion, light, color, sound] : [motion, light, color, time, sound];
    }

    // White (the island's own light), five colors, the application's color, and a color of the user's, which is kept while another
    // is chosen (NoticeStyle.CustomColor).
    private RowSpec GlowColorRow(LookSource look, RowValue value)
    {
        const string own = "own"; string title = Loc.T("辉光颜色", "Glow color");
        (string Value, string Name)[] colors = [("", Loc.T("白色", "White")), .. NoticeStyle.Swatches.Select(color => (color, ColorWord(color))), (NoticeStyle.AppColor, Loc.T("跟随应用图标的颜色", "The app icon's color"))];
        string Own() => look.Read(S)?.Custom ?? NoticeStyle.DefaultCustom;
        System.Windows.Media.Brush Fill(string color) => color switch { "" => UI.Brush(IslandNotice.DefaultLight), NoticeStyle.AppColor => AppColorBrush(), _ => UI.Brush(color) };
        return new(look.Id + "Color", title)
        {
            Value = value, OptionText = now => colors.FirstOrDefault(color => color.Value == (string)now!).Name ?? (string)now!, OptionWords = [.. colors.Select(color => color.Name)],
            Control = row => Swatches(title, [.. colors.Select(color => new Swatch(color.Value, color.Name, () => Fill(color.Value))), new Swatch(own, Loc.T("自定义颜色", "Custom color"), () => UI.Brush(Own()), () => Pencil(ClockFace.Parse(Own())))],
                () => ValueOf(row) is string now && colors.Any(color => color.Value == now) ? now : own, picked => SetRow(row, Equals(picked, own) ? Own() : picked), own, Own, NoticeStyle.DefaultCustom, picked => SetRow(row, picked))
        };
    }

    // ---- Sounds ----
    // The sound of a notice that flashes (played once) or stays (a loop): none, a built-in one of its kind, a file in the sounds
    // folder, or a file to import into it. Choosing one plays it once. Importing takes a while: a sound chosen meanwhile, here or by a
    // restore, stays, and one that comes after the page was left is not played.
    // level: how the notice shows, which a coding agent's moment can change; of: whose sound it is now, where the same row stands for several.
    private readonly Dictionary<string, int> _soundPicks = new(StringComparer.Ordinal);
    private RowSpec SoundRow(string id, Func<NoticeLevel> level, RowValue value, Func<string>? of = null)
    {
        const string import = "+"; string title = Loc.T("提示音", "Sound");
        NoticeSoundKind Kind() => NoticeSounds.KindOf(level()) ?? NoticeSoundKind.Short;
        string Name(string sound) => sound.Length == 0 ? Loc.T("无", "None") : NoticeSounds.BuiltIn.FirstOrDefault(one => one.Id == sound)?.Name ?? NoticeSounds.Imported(sound)?.Name ?? sound;
        (string Value, string Name)[] Choices(string chosen) => [.. SoundChoices(Kind(), chosen), (import, Loc.T("导入文件…", "Import a file…"))];
        return new RowSpec(id, title)
        {
            Value = value, OptionText = now => Name((string)now!), OptionWords = [.. NoticeSounds.BuiltIn.Where(sound => sound.Kind == Kind()).Select(sound => sound.Name)],
            Control = row =>
            {
                string Now() => (string)ValueOf(row)!;
                var (list, show) = DropDown(title, () => Choices(Now()), async picked =>
                {
                    int pick = _soundPicks[id] = _soundPicks.GetValueOrDefault(id) + 1; var before = (of?.Invoke(), Kind(), Now()); var here = ThisPage();
                    if (picked == import)
                    {
                        // Not a choice to keep: the list shows the saved sound again while the file is picked.
                        await Dispatcher.Yield(DispatcherPriority.Background); RefreshRows();
                        if (Center is not { } center || await ImportSoundAsync(center, before.Item2) is not { } imported || _soundPicks[id] != pick || (of?.Invoke(), Kind(), Now()) != before) return;
                        picked = imported;
                    }
                    SetRow(row, picked); if (here()) Hear(id, picked, Loc.T($"正在试听“{Name(picked)}”", $"Playing {Name(picked)}"));
                });
                return new(list, () => show(Now()));
            }
        }.Words("声音", "铃声", "静音", "换提示音", "ringtone")
            .Help((level() == NoticeLevel.Persistent ? Loc.T("选择后试听一次。常驻的提示音循环播放，直到提示消失。", "Plays once when chosen. A Stay sound loops until the notice goes.") : Loc.T("选择后试听一次。闪动的提示音只播放一次。", "Plays once when chosen. A Flash sound plays once."))
                + Loc.T("列表末尾可以导入自己的提示音。", " A file of your own can be imported at the end of the list."))
            .Message(() => HeardAt(id))
            // The sounds of the kind the level has now: another kind's are not offered while it is chosen.
            .Options(() => SoundChoices(Kind(), "").Select(choice => choice.Label));
    }

    // None, the built-in sounds of the kind and the files imported for it (those of the other kind are not offered). A chosen file that
    // has left the folder stays listed, so that the row shows what is saved (the default plays meanwhile).
    private static List<(string Sound, string Label)> SoundChoices(NoticeSoundKind kind, string chosen)
    {
        var files = kind == NoticeSoundKind.Short ? s_noticeFacts?.Short : s_noticeFacts?.Loop;
        // The chosen file as it is saved, however the folder writes its name.
        string Same(string sound) => string.Equals(sound, chosen, StringComparison.OrdinalIgnoreCase) ? chosen : sound;
        List<(string, string)> choices = [(NoticeSounds.None, Loc.T("无", "None")), .. NoticeSounds.BuiltIn.Where(sound => sound.Kind == kind).Select(sound => (sound.Id, sound.Name)), .. (files ?? []).Select(file => (Same(NoticeSounds.ForFile(kind, file)), file))];
        if (NoticeSounds.Imported(chosen) is { } saved && files?.Contains(saved.Name, StringComparer.OrdinalIgnoreCase) != true) choices.Add((chosen, saved.Name + (files is null ? "" : Loc.T("（文件不存在）", " (missing)"))));
        return choices;
    }

    // Plays a sound once and says so under the row, for a moment.
    private (string Row, string Text)? _heard;
    private DispatcherTimer? _heardTimer, _volumeTimer;
    private void Hear(string row, string sound, string text)
    {
        if (Center is not { } center || sound.Length == 0) return;
        center.Sounds.Once(sound);
        _heard = (row, text); _heardTimer ??= After(1600, () => { _heard = null; RefreshRows(); });
        _heardTimer.Stop(); _heardTimer.Start(); RefreshRows();
    }
    private RowMessage? HeardAt(string row) => _heard is { } heard && heard.Row == row ? new(heard.Text, MessageKind.Good) : null;
    // The volume is heard once the slider rests: the sound of a notice that flashes, or the default while that kind has none.
    private void TryVolume()
    {
        _volumeTimer ??= After(350, () =>
        {
            if (S.NoticeSoundVolume == 0) return;
            string sound = NoticeSounds.Of(S.NoticeStyles.Flash.Sound, NoticeLevel.Glow) is { Length: > 0 } chosen ? chosen : NoticeSounds.DefaultShort;
            Hear("volume", sound, Loc.T($"正在按 {S.NoticeSoundVolume}% 的音量试听", $"Playing at {S.NoticeSoundVolume}%"));
        });
        _volumeTimer.Stop(); _volumeTimer.Start();
    }
    private static DispatcherTimer After(int milliseconds, Action act)
    {
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(milliseconds) };
        timer.Tick += (_, _) => { timer.Stop(); act(); };
        return timer;
    }
}
