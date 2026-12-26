using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using BrimDeck.Core;
using BrimDeck.Core.Agents;
using BrimDeck.Core.Notices;

namespace BrimDeck;

// "提示方式" on the "Agent" page: how each moment of a session (AgentMoment) shows: not at all, as words alone, as the general flash or
// stay of the notices, or flashing or staying with a look of its own, whose rows open under it. With styles of the user's
// (DeckSettings.AgentStyles) a bar above the rows chooses the style they are of and the tools that use it (AgentStyleOf).
public sealed partial class SettingsWindow
{
    // The style whose rows show (AgentStyle.Id): the window's state, not a setting. None, or one that is gone, is the default.
    private string? _agentStyleShown;
    // The moments whose own look is open.
    private readonly HashSet<AgentMoment> _momentsOpen = [];
    private static readonly AgentMoment[] AgentMoments = [AgentMoment.Start, AgentMoment.Done, AgentMoment.Approval, AgentMoment.Question];

    private AgentStyle StyleIn(DeckSettings settings) => settings.AgentStyles?.FirstOrDefault(style => style.Id == _agentStyleShown) ?? settings.AgentStyles?.FirstOrDefault() ?? AgentStyle.Default();
    // The rows of the styles not shown, as pages below this one that do not open: restoring the page's defaults covers every style.
    private const string StyleSubs = "style_";
    private readonly Dictionary<string, SubSpec> _styleSubs = new(StringComparer.Ordinal);
    private IEnumerable<(string Id, string Title)> AgentStyleSubs() => (S.AgentStyles ?? []).Where(style => style.Id != StyleIn(S).Id).Select(style => (StyleSubs + style.Id, StyleName(style)));
    private SubSpec? AgentStyleSub(string id)
    {
        if (AgentStyleSubs().FirstOrDefault(style => style.Id == id) is not { Id: not null } found) return null;
        if (_styleSubs.TryGetValue(id, out var described) && described.Title == found.Title) return described;
        var rows = AgentMoments.SelectMany(moment => MomentRows(moment, id[StyleSubs.Length..])).ToList(); foreach (var row in rows) row.NotSearched();
        return _styleSubs[id] = new() { Id = id, Title = found.Title, Section = "moments", Sections = [new() { Rows = rows }] };
    }
    private static NoticeLevel LevelOf(AgentMomentLook look) => look.Show == AgentShow.Stay ? NoticeLevel.Persistent : NoticeLevel.Glow;

    private void ShowStyle(string? id)
    {
        if (id == _agentStyleShown) return;
        // What could still be taken back was of the style shown before.
        ForgetToast();
        _agentStyleShown = id; RefreshRows();
    }
    private void LeaveMoments() { _momentsOpen.Clear(); if (_agentStyleShown is not null) ShowStyle(null); }

    private SectionSpec AgentMomentsSection() => new()
    {
        Id = "moments", Title = Loc.T("提示方式", "Notice styles"), Words = ["提示样式", "新建样式", "样式", "闪动", "常驻", "提示音", "styles", "new style", "flash", "stay", "sound"],
        Help = () => Loc.T(
            "每个工具使用一个样式，新开启的工具使用“默认”。需要让某些工具使用不同的提示方式时，再新建样式。\n\n仅显示文字：显示几秒图标和文字，没有声音。\n闪动：播放一次效果和提示音，随后恢复原样。\n常驻：留在岛上定时闪动，直到处理或超过最长停留时间。\n通用样式：使用“通知 › 提示方式”中闪动与常驻的设置。",
            "Each tool uses one style; a tool just turned on uses “Default”. Make a new style when some tools should show differently.\n\nText only: the icon and words for a few seconds, no sound.\nFlash: the effect and sound play once, then it goes back.\nStay: it stays and flashes until handled or the longest stay is over.\nGeneral: the Flash and Stay set under Notices › Notice styles."),
        Action = () =>
        {
            var plus = Stroke("M 5.5,1 V 10 M 1,5.5 H 10", 11, 11, TextPrimary); var words = TextLine(Loc.T("新建样式", "New style"), 12.5);
            var add = ActionButton("", NewStyle); add.Style = (Style)FindResource("SettingsOutlineButton"); add.Content = new MarkedLine(plus, words, 6); add.MinHeight = 30; add.Padding = new Thickness(13, 0, 13, 0);
            AutomationProperties.SetName(add, words.Text);
            _live.Add(() => { add.IsEnabled = Features.IsOn(S, SettingsPage.Notices); add.Opacity = add.IsEnabled ? 1 : .42; });
            return add;
        },
        Top = AgentStyleBar,
        Rows = [.. AgentMoments.SelectMany(moment => MomentRows(moment))]
    };

    // ---- The styles ----
    // With styles of the user's: one button for each, the shown one's name and "删除", and the tools that use it. A tool leaves the
    // default by being given another style, so its marks cannot be taken off there.
    private FrameworkElement AgentStyleBar()
    {
        var bar = new StackPanel(); string shown = "";
        void Show()
        {
            var styles = S.AgentStyles ?? []; var tools = ActiveAgents(); var now = StyleIn(S);
            string key = string.Join('|', [now.Id, .. styles.Select(style => style.Id + "=" + style.Name), .. tools.Select(tool => tool.Id + ">" + S.AgentStyleFor(tool.Id).Id)]);
            bar.IsEnabled = Features.IsOn(S, SettingsPage.Notices); bar.Opacity = bar.IsEnabled ? 1 : .45;
            if (key == shown) return;
            shown = key; RememberFocus(); bar.Children.Clear();
            if (styles.Count < 2) return;
            using (OwnFonts()) { bar.Children.Add(StyleButtons(styles, now, tools)); bar.Children.Add(StyleTools(now, tools)); }
            RestoreFocus();
        }
        _refreshAgentStyles = Show; _live.Add(Show);
        return bar;
    }

    private FrameworkElement StyleButtons(IReadOnlyList<AgentStyle> styles, AgentStyle now, List<IAgentTool> tools)
    {
        var line = new DockPanel { Margin = new Thickness(0, 2, 0, 4) };
        if (!now.IsDefault)
        {
            string id = now.Id, name = now.Name;
            var box = new TextBox { Style = (Style)FindResource("SettingsField"), Height = 30, Width = 130, FontSize = 12.5, Padding = new Thickness(8, 0, 8, 0), MaxLength = AgentStyle.MaxName, Text = name, VerticalAlignment = VerticalAlignment.Top };
            AutomationProperties.SetName(box, Loc.T("样式名称", "Style name"));
            void Keep()
            {
                string text = box.Text.Trim();
                if (text.Length == 0 || text == name) { box.Text = name; return; }
                name = text; EditStyle(id, style => style.Name = text);
            }
            box.LostKeyboardFocus += (_, _) => Keep();
            box.KeyDown += (_, e) =>
            {
                if (e.Key == Key.Enter) { Keep(); e.Handled = true; }
                else if (e.Key == Key.Escape && box.Text != name) { box.Text = name; e.Handled = true; }
            };
            var delete = ActionButton(Loc.T("删除", "Delete"), () => { if (S.AgentStyles?.FirstOrDefault(style => style.Id == id) is { } style) DeleteStyle(style, [.. tools.Where(tool => S.AgentStyleFor(tool.Id).Id == id)]); });
            delete.FontSize = 12.5; delete.MinHeight = 30; delete.Padding = new Thickness(11, 0, 11, 0); delete.Margin = new Thickness(6, 0, -11, 0); delete.VerticalAlignment = VerticalAlignment.Top;
            DockPanel.SetDock(delete, Dock.Right); DockPanel.SetDock(box, Dock.Right); line.Children.Add(delete); line.Children.Add(box);
        }
        var all = new WrapPanel { Margin = new Thickness(0, 0, 12, 0) };
        foreach (var style in styles)
        {
            bool on = style.Id == now.Id; string id = style.Id, name = StyleName(style);
            var words = TextLine(name, 12.5, on ? TextPrimary : TextSecondary); words.TextTrimming = TextTrimming.CharacterEllipsis; words.MaxWidth = 180;
            var button = ActionButton("", () => ShowStyle(id)); button.Style = (Style)FindResource(on ? "SettingsOutlineButton" : "SettingsButton"); button.Content = words;
            button.MinHeight = 30; button.Padding = new Thickness(13, 0, 13, 0); button.Margin = new Thickness(0, 0, 6, 4); button.ToolTip = name.Length > 16 ? name : null;
            AutomationProperties.SetName(button, name); AutomationProperties.SetItemStatus(button, on ? Loc.T("已选择", "Selected") : "");
            all.Children.Add(button);
        }
        line.Children.Add(all);
        return line;
    }

    private FrameworkElement StyleTools(AgentStyle now, List<IAgentTool> tools)
    {
        var line = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
        var title = TextLine(Loc.T("使用此样式的工具", "Tools using this style"), 12.5, TextSecondary); title.Margin = new Thickness(0, 4, 16, 4); title.VerticalAlignment = VerticalAlignment.Center; line.Children.Add(title);
        if (tools.Count == 0) { var none = TextLine(Loc.T("尚未开启任何工具。", "No tool is turned on yet."), 12.5, TextSecondary); none.Margin = new Thickness(0, 4, 0, 4); line.Children.Add(none); }
        foreach (var tool in tools)
        {
            string id = tool.Id, style = now.Id; var used = S.AgentStyleFor(id); bool uses = used.Id == style;
            var check = CheckMark(tool.Name, () => S.AgentStyleFor(id).Id == style, on => Change(s => { if (on && style != AgentStyle.DefaultId) s.AgentStyleOf[id] = style; else s.AgentStyleOf.Remove(id); }), out var show);
            show(); check.IsEnabled = !(uses && now.IsDefault); check.Margin = new Thickness(0, 4, 16, 4);
            ToolTipService.SetShowOnDisabled(check, true);
            check.ToolTip = uses ? now.IsDefault ? Loc.T("要改用其他样式，请在该样式中勾选", "To use another style, tick the tool there") : null : Loc.T($"现在使用“{StyleName(used)}”", $"Uses “{StyleName(used)}” now");
            line.Children.Add(check);
        }
        return line;
    }

    // Changes the style with this id, found again in the copy of the settings that Change edits.
    private void EditStyle(string id, Action<AgentStyle> edit) => Change(s =>
    {
        if (s.AgentStyles?.FirstOrDefault(style => style.Id == id) is { } style) edit(style);
    });

    // A style whose moments are the default's, named "样式 N" with the first N not taken, shown at once.
    private void NewStyle()
    {
        var styles = S.AgentStyles ?? [];
        int n = Math.Max(1, styles.Count);
        while (styles.Any(style => style.Name == Loc.T($"样式 {n}", $"Style {n}"))) n++;
        var made = AgentStyle.Default();
        made.Id = Guid.NewGuid().ToString("N"); made.Name = Loc.T($"样式 {n}", $"Style {n}");
        Change(s => s.AgentStyles.Add(made.Copy()));
        ShowStyle(made.Id);
    }

    // Removes a style of the user's after asking, as the window asks before it deletes a profile or a theme; the tools that used
    // it use the default again.
    private void DeleteStyle(AgentStyle style, IReadOnlyList<IAgentTool> users)
    {
        string text = Loc.T($"确定删除“{style.Name}”吗？", $"Delete “{style.Name}”?");
        if (users.Count > 0)
            text += Environment.NewLine + Loc.T($"使用它的工具（{string.Join("、", users.Select(user => user.Name))}）将改用“默认”。",
                $"The tools that use it ({string.Join(", ", users.Select(user => user.Name))}) will use “Default”.");
        if (!Confirm(Loc.T("删除样式", "Delete style"), text, Loc.T("删除", "Delete"))) return;
        string id = style.Id;
        Change(s =>
        {
            s.AgentStyles.RemoveAll(known => known.Id == id);
            foreach (var tool in s.AgentStyleOf.Where(pair => pair.Value == id).Select(pair => pair.Key).ToList()) s.AgentStyleOf.Remove(tool);
        });
        ShowStyle(null);
    }

    // One of several choices ticked together; show brings its mark up to date.
    private CheckBox CheckMark(string name, Func<bool> now, Action<bool> changed, out Action show)
    {
        bool filling = false;
        var check = new CheckBox { Style = (Style)FindResource("SettingsCheck"), Content = name }; AutomationProperties.SetName(check, name);
        check.Checked += (_, _) => { if (!filling) changed(true); }; check.Unchecked += (_, _) => { if (!filling) changed(false); };
        show = () => { filling = true; check.IsChecked = now(); filling = false; };
        return check;
    }

    // ---- One moment ----
    // How a moment shows. Look: the whole look, to put back with it. Two are the same when they show in the same way: the look's own
    // values are rows of their own.
    internal sealed record MomentChoice(int Mode, AgentMomentLook? Look)
    {
        public bool Equals(MomentChoice? other) => other is not null && other.Mode == Mode;
        public override int GetHashCode() => Mode;
    }

    private static string MomentName(AgentMoment moment) => moment switch
    {
        AgentMoment.Start => Loc.T("开始处理指令", "New prompt"),
        AgentMoment.Done => Loc.T("本轮完成", "Turn finished"),
        AgentMoment.Approval => Loc.T("等待审批", "Needs approval"),
        _ => Loc.T("等待回答", "Asks a question")
    };

    private static string MomentText(AgentMoment moment) => moment switch
    {
        AgentMoment.Start => Loc.T("工具开始处理一条新指令时，显示这条指令。", "When the tool starts on a new prompt, with the prompt."),
        AgentMoment.Done => Loc.T("工具完成一轮对话或因出错停止时。", "When the tool finishes a turn or stops with an error."),
        AgentMoment.Approval => Loc.T("工具运行命令或修改文件前请求许可时。", "When the tool asks for permission before it runs a command or changes a file."),
        _ => Loc.T("工具向你提问时。", "When the tool asks you a question.")
    };

    // The choices of a moment's list, in this order: not shown, words alone, the general level 2, the general level 3, and a look
    // of its own flashing or staying.
    private static string[] MomentModes =>
    [
        Loc.T("不提示", "None"), Loc.T("仅显示文字", "Text only"), Loc.T("通用样式 · 闪动", "General · Flash"), Loc.T("通用样式 · 常驻", "General · Stay"),
        Loc.T("单独设置 · 闪动", "Its own · Flash"), Loc.T("单独设置 · 常驻", "Its own · Stay")
    ];

    private static int MomentMode(AgentMomentLook look) => look.Show switch
    {
        AgentShow.None => 0, AgentShow.Text => 1,
        AgentShow.Flash => look.Own ? 4 : 2,
        _ => look.Own ? 5 : 3
    };

    private static string StyleName(AgentStyle style) => style.IsDefault ? Loc.T("默认", "Default") : style.Name;

    // How long a look of its own stays at most, as its slider shows it.
    private static string StayText(double seconds) => seconds < 60
        ? Loc.T($"{seconds:0} 秒", $"{seconds:0} s")
        : Loc.T($"{seconds / 60:0} 分钟", $"{seconds / 60:0} min");

    // A choice of the moment's list. A look of its own keeps what was set for it while it flashes or stays as before; switching
    // between flashing and staying (or coming from a moment that did not flash or stay) starts the effect and the sound from that
    // kind's default, and one chosen for the first time starts as the level's default look.
    private static void SetMode(AgentMomentLook look, AgentMoment moment, int mode)
    {
        switch (mode)
        {
            case 0: look.Show = AgentShow.None; break;
            case 1: look.Show = AgentShow.Text; look.Own = false; break;
            case 2: look.Show = AgentShow.Flash; look.Own = false; break;
            case 3: look.Show = AgentShow.Stay; look.Own = false; break;
            default:
                var show = mode == 4 ? AgentShow.Flash : AgentShow.Stay;
                if (look.Show != show) { look.Show = show; KindOf(look, moment); }
                if (Untouched(look.Look)) look.Look = AgentMomentLook.Fresh(moment, look.Show);
                look.Own = true;
                break;
        }
    }

    // A look that was never changed: as made, before the moment had one of its own.
    private static bool Untouched(NoticeStyle look)
    {
        var made = new NoticeStyle();
        return look.Seconds == made.Seconds && look.EffectiveMotion == made.EffectiveMotion && look.Light == made.Light && look.Color == made.Color && look.Sound == made.Sound;
    }

    // Flashing and staying looks differ in their effect and the kind of their sound: switching between them starts both from the
    // moment's default for that kind (AgentMomentLook.Fresh). The color and the times stay.
    private static void KindOf(AgentMomentLook look, AgentMoment moment)
    {
        var fresh = AgentMomentLook.Fresh(moment, look.Show);
        look.Look.Motion = fresh.EffectiveMotion; look.Look.Liquid = fresh.EffectiveMotion == NoticeShapeMotion.Liquid; look.Look.Light = fresh.Light; look.Look.Sound = fresh.Sound;
    }

    // of: the style the rows are of; none for the one shown.
    private IEnumerable<RowSpec> MomentRows(AgentMoment moment, string? of = null)
    {
        string id = "mo." + (of is null ? "" : of + ".") + moment.ToString().ToLowerInvariant(), name = MomentName(moment);
        AgentStyle Style(DeckSettings s) => of is null ? StyleIn(s) : s.AgentStyles?.FirstOrDefault(style => style.Id == of) ?? AgentStyle.Default();
        AgentMomentLook Look(DeckSettings s) => Style(s).Of(moment);
        // Not shown on the island, or as words alone: there is no effect to set.
        bool Own(DeckSettings s) => Look(s) is { Own: true, Show: AgentShow.Flash or AgentShow.Stay };
        bool Open(DeckSettings s) => Own(s) && _momentsOpen.Contains(moment);
        void Edit(DeckSettings s, Action<AgentMomentLook> edit) { if (s.AgentStyles?.FirstOrDefault(style => style.Id == Style(s).Id) is { } style) edit(style.Of(moment)); }
        // With several styles, a list of changes says which one the shown rows are of; the others are named by their page.
        string? Named() => of is null && S.AgentStyles is { Count: > 1 } ? StyleName(StyleIn(S)) : null;

        // The row itself.
        var modes = MomentModes.Select((mode, i) => (i, mode)).ToArray();
        yield return new RowSpec(id, name)
        {
            Value = Bind<MomentChoice>(s => new(MomentMode(Look(s)), Look(s).Copy()), (s, choice) => Edit(s, look =>
            {
                if (choice.Look is { } whole) { look.Show = whole.Show; look.Own = whole.Own; look.Look = whole.Look.Copy(); look.StaySeconds = whole.StaySeconds; }
                else SetMode(look, moment, choice.Mode);
            })),
            OptionText = now => MomentModes[((MomentChoice)now!).Mode], OptionWords = MomentModes,
            Control = row =>
            {
                var send = ActionButton(Loc.T("发送示例", "Send a sample"), () => { var style = StyleIn(S); _app.Notices.SendAgentSample(style, moment, ActiveAgents().FirstOrDefault(tool => S.AgentStyleFor(tool.Id).Id == style.Id)); });
                send.FontSize = 12.5; send.MinHeight = 30; send.Padding = new Thickness(11, 0, 11, 0); send.Margin = new Thickness(0, 0, 6, 0); AutomationProperties.SetName(send, Loc.T("发送示例：", "Send a sample: ") + name);
                var (list, show) = DropDown(name, () => modes, mode =>
                {
                    if (mode >= 4) _momentsOpen.Add(moment);
                    SetRow(row, new MomentChoice(mode, null));
                });
                var line = new StackPanel { Orientation = Orientation.Horizontal }; line.Children.Add(send); line.Children.Add(list);
                return new(line, () => { show(MomentMode(Look(S))); send.IsEnabled = Look(S).Show != AgentShow.None; });
            }
        }.Note(MomentText(moment)).Words("完成提醒", "提示音", "提示样式", "Agent", "done sound").Kind(Named);

        // What its own look is, in a few words, and the rows that set it.
        RowSpec Sub(RowSpec row, bool wide = false) => row.Late(wide).Under().NotSearched().Within(id).Kind(() => Named() is { } style ? style + " › " + name : name);
        yield return Sub(new RowSpec(id + ".more", Loc.T("效果", "Effect")) { Control = _ => MomentToggle(id + ".more", moment, name) }).ShowIf(Own);

        // While the moment has no look of its own there is nothing to restore in it.
        RowValue Of<T>(Func<AgentMomentLook, T> get, Action<AgentMomentLook, T> set, Func<DeckSettings, T> standard) => new()
        {
            Get = s => Look(s) is { Own: true } look ? get(look) : standard(s), Set = (s, value) => Edit(s, look => { if (look.Own) set(look, (T)value!); }), Default = s => standard(s)
        };
        NoticeStyle Fresh(DeckSettings s) => AgentMomentLook.Fresh(moment, Look(s).Show); var made = AgentStyle.Default().Of(moment).Look;
        // A notice that stays needs something that plays again: with neither a motion nor the glow the other one comes on, which is said.
        void Kept(Action write)
        {
            var before = Look(S).Copy(); write(); var now = Look(S);
            if (now.Show != AgentShow.Stay || before.Show != AgentShow.Stay) return;
            if (!before.Look.Light && now.Look.Light && now.Look.EffectiveMotion == NoticeShapeMotion.None) Toast(Loc.T("常驻提示至少需要一种效果，已保留“辉光”", "A notice that stays needs an effect, so the glow is kept on"));
            else if (before.Look.Light && !now.Look.Light && before.Look.EffectiveMotion == NoticeShapeMotion.None && now.Look.EffectiveMotion == NoticeShapeMotion.Liquid)
                Toast(Loc.T("常驻提示至少需要一种效果，形态已改为“液态”", "A notice that stays needs an effect, so the motion is now Liquid"));
        }
        Action<Action> kept = Kept;
        yield return Sub(ChoiceRow(id + ".motion", Loc.T("形态", "Motion"), MotionNames, Of(look => look.Look.EffectiveMotion, SetMotion, s => Fresh(s).EffectiveMotion)).Around(kept)).ShowIf(Open);
        yield return Sub(SwitchRow(id + ".light", Loc.T("辉光", "Glow"), Of(look => look.Look.Light, SetGlow, s => Fresh(s).Light)).Around(kept)).ShowIf(Open);
        yield return Sub(MomentColorRow(id + ".color", Of(look => look.Look.Color, (look, color) => { look.Look.Color = color; if (look.Look.IsCustom) look.Look.CustomColor = color; }, _ => made.Color), () => Look(S).Look))
            .Need(s => Look(s).Look.Light, id + ".light").ShowIf(Open);
        yield return Sub(ScaleRow(id + ".sec", Loc.T("停留时间", "Shown for"), Of(look => look.Look.Seconds, (look, seconds) => look.Look.Seconds = NoticeStyle.Move(look.Look.Seconds, seconds), _ => made.Seconds),
            NoticeStyle.SecondsSteps[0], NoticeStyle.SecondsSteps[^1], .5, Loc.T("秒", "s")), wide: true).ShowIf(s => Open(s) && Look(s).Show == AgentShow.Flash);
        yield return Sub(MomentSoundRow(id + ".sound", Of(look => NoticeSounds.Of(look.Look.Sound, LevelOf(look)), (look, sound) => look.Look.Sound = sound, s => NoticeSounds.Of(Fresh(s).Sound, LevelOf(Look(s)))), () => Look(S))).ShowIf(Open);
        yield return Sub(ListRow<int>(id + ".stay", Loc.T("最长停留时间", "Stays at most"), () => [.. AgentMomentLook.StaySteps.Select(seconds => (seconds, StayText(seconds)))],
            Of(look => look.StaySeconds, (look, seconds) => look.StaySeconds = seconds, _ => AgentMomentLook.DefaultStaySeconds)))
            .Help(Loc.T("超过此时间仍未处理时，提示从岛上移除，并保留在通知页。", "Not handled by then, the notice leaves the island and stays on the notices page.")).ShowIf(s => Open(s) && Look(s).Show == AgentShow.Stay);
    }

    private static (NoticeShapeMotion, string)[] MotionNames => [(NoticeShapeMotion.None, Loc.T("无", "None")), (NoticeShapeMotion.Liquid, Loc.T("液态", "Liquid")), (NoticeShapeMotion.Rebound, Loc.T("回弹", "Rebound"))];
    private static void SetMotion(AgentMomentLook look, NoticeShapeMotion motion)
    {
        look.Look.Motion = motion; look.Look.Liquid = motion == NoticeShapeMotion.Liquid;
        if (look.Show == AgentShow.Stay && motion == NoticeShapeMotion.None) look.Look.Light = true;
    }
    private static void SetGlow(AgentMomentLook look, bool on)
    {
        look.Look.Light = on;
        if (look.Show == AgentShow.Stay && !on && look.Look.EffectiveMotion == NoticeShapeMotion.None) SetMotion(look, NoticeShapeMotion.Liquid);
    }

    private const double EffectWidth = 300;
    // Opens and closes the rows of a moment's own look; the whole row takes the click.
    private RowControl MomentToggle(string id, AgentMoment moment, string name)
    {
        var words = TextLine("", 12.5, TextSecondary); words.VerticalAlignment = VerticalAlignment.Center;
        // An imported sound may have a long name: the row's own name and the arrow keep their room.
        words.TextTrimming = TextTrimming.CharacterEllipsis;
        var arrow = Stroke("M 1,1 L 5,5 L 9,1", 10, 6, TextSecondary); arrow.Margin = new Thickness(8, 1, 0, 0); arrow.RenderTransformOrigin = new Point(.5, .5);
        var line = new StackPanel { Orientation = Orientation.Horizontal }; line.Children.Add(words); line.Children.Add(arrow);
        void Toggle() { if (!_momentsOpen.Remove(moment)) _momentsOpen.Add(moment); RefreshRows(); }
        var button = ActionButton("", Toggle); button.Content = line; button.Height = 30; button.Padding = new Thickness(10, 0, 10, 0); button.Margin = new Thickness(0, 0, -10, 0);
        button.Loaded += (_, _) =>
        {
            if (!_drawn.TryGetValue(id, out var drawn) || drawn.Element.Tag is not null) return;
            drawn.Element.Tag = "open"; drawn.Element.Cursor = Cursors.Hand;
            drawn.Element.MouseLeftButtonUp += (_, e) => { if (!e.Handled && button.IsEnabled && !(e.OriginalSource is DependencyObject from && Within<ButtonBase>(from, drawn.Element))) Toggle(); };
        };
        return new(button, () =>
        {
            var look = StyleIn(S).Of(moment); bool open = _momentsOpen.Contains(moment); string sound = SoundName(NoticeSounds.Of(look.Look.Sound, LevelOf(look)));
            string now = string.Join(" · ", look.Look.EffectiveMotion switch { NoticeShapeMotion.Liquid => Loc.T("液态", "Liquid"), NoticeShapeMotion.Rebound => Loc.T("回弹", "Rebound"), _ => Loc.T("无形态", "No motion") },
                look.Look.Light ? Loc.T("有辉光", "Glow") : Loc.T("无辉光", "No glow"), sound.Length > 0 ? sound : Loc.T("无提示音", "No sound"));
            words.Text = open ? Loc.T("收起", "Close") : now; arrow.RenderTransform = open ? new ScaleTransform(1, -1) : Transform.Identity;
            // The whole is told where it does not fit.
            words.MaxWidth = double.PositiveInfinity; words.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity)); button.ToolTip = words.DesiredSize.Width > EffectWidth ? now : null; words.MaxWidth = EffectWidth;
            AutomationProperties.SetName(button, name + " · " + Loc.T("效果", "Effect") + " · " + now); AutomationProperties.SetItemStatus(button, open ? Loc.T("已展开", "Expanded") : Loc.T("已收起", "Collapsed"));
        });
    }

    // White (the island's own light), five colors, the tool's, and one of the user's, kept while another is chosen.
    private RowSpec MomentColorRow(string id, RowValue value, Func<NoticeStyle> look)
    {
        const string own = "own"; string title = Loc.T("辉光颜色", "Glow color");
        (string Value, string Name)[] colors = [("", Loc.T("白色", "White")), .. NoticeStyle.Swatches.Select(color => (color, ColorWord(color))), (NoticeStyle.AppColor, Loc.T("跟随工具", "The tool’s color"))];
        Brush Fill(string color) => color switch { "" => UI.Brush(IslandNotice.DefaultLight), NoticeStyle.AppColor => AppColorBrush(), _ => UI.Brush(color) };
        return new(id, title)
        {
            Value = value, OptionText = now => colors.FirstOrDefault(color => color.Value == (string)now!).Name ?? (string)now!,
            Control = row => Swatches(title, [.. colors.Select(color => new Swatch(color.Value, color.Name, () => Fill(color.Value))), new Swatch(own, Loc.T("自定义颜色", "Custom color"), () => UI.Brush(look().Custom), () => Pencil(ClockFace.Parse(look().Custom)))],
                () => ValueOf(row) is string now && colors.Any(color => color.Value == now) ? now : own, picked => SetRow(row, Equals(picked, own) ? look().Custom : picked), own, () => look().Custom, NoticeStyle.DefaultCustom, picked => SetRow(row, picked))
        };
    }

    // The sounds are those of the kind the moment shows as: the list is made again when that, or the sound, changed elsewhere.
    private RowSpec MomentSoundRow(string id, RowValue value, Func<AgentMomentLook> look)
    {
        string title = Loc.T("提示音", "Sound");
        return new RowSpec(id, title)
        {
            Value = value, OptionText = now => SoundName((string)now!) is { Length: > 0 } sound ? sound : Loc.T("无", "None"),
            Control = row =>
            {
                var holder = new Border(); (NoticeLevel, string)? shown = null;
                return new(holder, () =>
                {
                    var level = LevelOf(look()); var now = (level, (string)ValueOf(row)!);
                    if (shown == now) return;
                    shown = now;
                    var list = SoundCombo(level, look().Look, edit =>
                    {
                        var chosen = look().Look.Copy(); edit(chosen); string sound = NoticeSounds.Of(chosen.Sound, level);
                        shown = (level, sound); SetRow(row, sound);
                    }, title);
                    list.Height = 30; list.FontSize = 12.5; list.Width = 150; holder.Child = list;
                });
            }
        }.Help(Loc.T("选择后试听一次。闪动的提示音只播放一次，常驻的提示音循环播放，直到提示消失。列表末尾可以导入自己的提示音。", "Plays once when chosen. A Flash sound plays once; a Stay sound loops until the notice goes. A file of your own can be imported at the end of the list."));
    }
    // Empty for no sound.
    private static string SoundName(string sound) => NoticeSounds.BuiltIn.FirstOrDefault(one => one.Id == sound)?.Name ?? NoticeSounds.Imported(sound)?.Name ?? sound;
}
