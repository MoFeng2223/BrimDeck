using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using BrimDeck.Core;

namespace BrimDeck;

// The global shortcuts, on the Controls page. Each is recorded by clicking its box and pressing the combination; leaving the box
// cancels, and only the cross beside the box clears it. An arrow shortcut's row (resize, move) reads "Alt + [box] + arrow keys": Alt
// and the arrows are fixed, so its box records only the other modifiers. While a box records, the app's registered shortcuts are
// suspended so pressing the current combination records it instead of acting on the panel.
public sealed partial class SettingsWindow
{
    // Stops the box that is recording, if any; only one records at a time.
    private Action? _stopHotkeyRecording;
    // What a box that is recording has to say about the keys pressed.
    private (HotkeyKind Kind, string Text)? _hotkeyNote;
    private const double HotkeyBoxWidth = 132;
    // The record button draws the box; what it holds is drawn over it.
    private static readonly ControlTemplate HotkeyBoxTemplate = (ControlTemplate)System.Windows.Markup.XamlReader.Parse(
        "<ControlTemplate TargetType='Button' xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'>" +
        "<Border Background='{TemplateBinding Background}' BorderBrush='{TemplateBinding BorderBrush}' BorderThickness='1' CornerRadius='6' Padding='{TemplateBinding Padding}'>" +
        "<ContentPresenter HorizontalAlignment='Center' VerticalAlignment='Stretch'/></Border></ControlTemplate>");

    private static string HotkeyTitle(HotkeyKind kind) => kind switch
    {
        HotkeyKind.Hide => Loc.T("隐藏或显示 BrimDeck", "Hide or show BrimDeck"),
        HotkeyKind.Expand => Loc.T("展开或收起面板", "Expand or collapse the panel"),
        HotkeyKind.PinExpand => Loc.T("展开并固定面板", "Expand and pin the panel"),
        HotkeyKind.CycleStyle => Loc.T("依次切换刘海、胶囊和指示条", "Next style: notch, capsule, indicator"),
        HotkeyKind.LineStyle => Loc.T("在指示条与原来的样式之间切换", "Switch between indicator and usual style"),
        HotkeyKind.Move => Loc.T("移动位置", "Move"),
        HotkeyKind.Resize => Loc.T("调整大小", "Resize"),
        HotkeyKind.NextPage => Loc.T("下一个页面", "Next page"),
        HotkeyKind.PreviousPage => Loc.T("上一个页面", "Previous page"),
        HotkeyKind.Notices => Loc.T("打开通知", "Open notices"),
        HotkeyKind.ClickThrough => Loc.T("开启或关闭鼠标穿透", "Turn mouse pass-through on or off"),
        HotkeyKind.HoldClickThrough => Loc.T("按住时临时鼠标穿透", "Pass-through while held"),
        HotkeyKind.OpenSettings => Loc.T("打开或关闭设置", "Open or close settings"),
        HotkeyKind.Refresh => Loc.T("立即同步 AI 用量", "Sync AI usage now"),
        HotkeyKind.NextProfile => Loc.T("切换到下一个配置", "Switch to the next profile"),
        HotkeyKind.ReleaseMemory => Loc.T("回收内存", "Free memory"),
        _ => Loc.T($"展开或收起第 {PagePlace(kind) + 1} 个页面", $"Expand or collapse page {PagePlace(kind) + 1}")
    };

    // The others need none: their names say it.
    private static string? HotkeyHelp(HotkeyKind kind) => kind switch
    {
        HotkeyKind.PinExpand => Loc.T("展开后一直保持打开，鼠标进入面板后再移开也不会收起，只能通过快捷键收起。", "Once expanded, the panel stays open even after the pointer has entered it and left; only a hotkey collapses it."),
        HotkeyKind.LineStyle => Loc.T("刘海或胶囊切换为指示条，再按一次切换回原来的样式。", "Turns the notch or capsule into the indicator; press again to turn it back."),
        HotkeyKind.Move => Loc.T("刘海和指示条沿屏幕边缘移动，胶囊可以上下左右移动。", "The notch and the indicator move along their screen edge, the capsule in any direction."),
        HotkeyKind.Resize => Loc.T("展开时调整当前页面的宽度和高度，收起时调整刘海、胶囊或指示条的长度。",
            "When expanded, changes the current page's width and height; when collapsed, the length of the notch, capsule or indicator."),
        HotkeyKind.NextPage or HotkeyKind.PreviousPage => Loc.T("面板展开时，按页面切换栏的顺序循环切换。",
            "While the panel is expanded, cycles through the pages in the order of the page switch."),
        HotkeyKind.Notices => Loc.T("有提示时打开它的详情，并可用键盘操作（Tab 切换、Enter 确认、Esc 关闭）；没有提示时打开通知页。",
            "With a notice on screen, opens its details for the keyboard (Tab to move, Enter to choose, Esc to close); otherwise opens the Notices page."),
        HotkeyKind.HoldClickThrough => Loc.T("按住时点击穿过面板，松开后恢复。可以只用一个键，例如 Esc 或 CapsLock，当前程序仍会收到这个键。",
            "Clicks go through the panel while held and stop when released. A single key such as Esc or CapsLock works, and the program in use still receives it."),
        HotkeyKind.NextProfile => Loc.T("按“配置方案”页中的顺序切换。", "In the order of the Profiles page."),
        HotkeyKind.ReleaseMemory => Loc.T("立即释放缓存，降低任务管理器中显示的内存。面板或设置窗口打开时，等它们关闭后再执行。之后再打开页面时，部分内容需要重新加载。\n也可以使用托盘菜单，或连续三次点击展开面板上的时间。",
            "Frees caches now, lowering the memory Task Manager shows. While a panel or the settings are open, it waits until they close. Pages opened afterwards load some content again.\nThe tray menu and three clicks on the open panel's clock do the same."),
        _ => null
    };

    private static int PagePlace(HotkeyKind kind) => kind - HotkeyKind.Page1;

    // How a clash message names another shortcut.
    private static string HotkeyName(HotkeyKind kind) => "“" + HotkeyTitle(kind) + "”";

    // The other shortcuts, with the names a clash message gives them. The arrow shortcuts yield to the single combinations
    // (HotkeyText.Priority), so only an arrow row speaks of a clash with those. The notices one counts only while notices are on,
    // as only then is it registered (App.ApplyHotkeys).
    private IEnumerable<(string Text, string Name)> OtherHotkeys(HotkeyKind kind) => Enum.GetValues<HotkeyKind>()
        .Where(other => other != kind && (HotkeyText.IsArrows(kind) || !HotkeyText.IsArrows(other)) && (other != HotkeyKind.Notices || S.NoticesEnabled))
        .Select(other => (S.Hotkey(other), HotkeyName(other)));

    private RowSpec HotkeyRow(HotkeyKind kind, params string[] words)
    {
        string title = HotkeyTitle(kind);
        var row = new RowSpec(HotkeyRowId(kind), title)
        {
            Value = Bind(s => s.Hotkey(kind), (s, text) => s.SetHotkey(kind, text)),
            OptionText = now => now is string { Length: > 0 } text ? HotkeyDisplay(text, HotkeyText.AllowsBareKey(kind)) : Loc.T("未设置", "Not set"),
            Control = row => HotkeyControl(row, kind, title)
        }.Words([Loc.T("快捷键", "shortcut"), "热键", "hotkey", .. words]).Message(() =>
            (_hotkeyNote is { } note && note.Kind == kind ? note.Text : HotkeyProblem(kind, S.Hotkey(kind), OtherHotkeys(kind))) is { Length: > 0 } text ? new(text, MessageKind.Bad) : null);
        return HotkeyHelp(kind) is { } help ? row.Help(help) : row;
    }
    private static string HotkeyRowId(HotkeyKind kind) => "hk." + kind;

    // The box that records a shortcut, with the cross that clears it.
    private RowControl HotkeyControl(RowSpec row, HotkeyKind kind, string title)
    {
        // An arrow box records only the modifiers that go with Alt; Alt and the arrow keys are written beside it.
        bool arrows = HotkeyText.IsArrows(kind);
        bool bareOk = HotkeyText.AllowsBareKey(kind);
        string waiting = arrows ? Loc.T("请按 Ctrl、Shift 或 Win…", "Press Ctrl, Shift or Win…")
            : bareOk ? Loc.T("请按键或组合键…", "Press a key or combination…")
            : Loc.T("请按下组合键…", "Press a combination…");
        string empty = bareOk ? Loc.T("未设置（单键亦可）", "Not set (single key OK)") : Loc.T("未设置", "Not set");
        string Saved() => S.Hotkey(kind);

        bool recording = false, swallowKeyUp = false;
        // An arrow box: every modifier other than Alt held since recording started, saved when the last of them is let go.
        var held = HotkeyModifiers.None;
        // What is held down so far, in place of the prompt.
        string partly = "", drawn = "?";

        var box = new Button
        {
            Template = HotkeyBoxTemplate, MinWidth = HotkeyBoxWidth, Height = 30, Padding = new Thickness(9, 0, 9, 0), Cursor = Cursors.Hand, Background = UI.Brush(_palette.Input),
            FocusVisualStyle = (Style)FindResource("SettingsFocus"), VerticalAlignment = VerticalAlignment.Center
        };
        AutomationProperties.SetName(box, arrows ? Loc.T(title + "的其他修饰键", "Other modifiers of " + title) : title);
        var clear = GlyphButton("M 1,1 L 9,9 M 9,1 L 1,9", 10, 10, Loc.T("清除" + title, "Clear " + title), () => { StopRecording(); SetRow(row, ""); });
        clear.Width = 26; clear.Height = 26; clear.Margin = new Thickness(0, 0, 4, 0); clear.VerticalAlignment = VerticalAlignment.Center; clear.ToolTip = Loc.T("清除", "Clear");
        void Note(string message) { _hotkeyNote = message.Length > 0 ? (kind, message) : _hotkeyNote is { } other && other.Kind != kind ? other : null; }
        void Show()
        {
            string saved = Saved(), text = recording ? partly.Length > 0 ? partly : waiting : saved.Length == 0 ? empty
                : arrows && HotkeyText.ArrowExtras(saved) is { Length: > 0 } extras ? extras : HotkeyDisplay(saved, bareOk);
            bool keys = !recording && saved.Length > 0;
            if (drawn != (keys ? "+" : "-") + text) { drawn = (keys ? "+" : "-") + text; box.Content = keys ? KeyCaps(text) : Inked(TextLine(text, 12, TextSecondary)); }
            box.BorderBrush = UI.Brush(recording ? _palette.Accent : _palette.InputBorder);
            clear.Visibility = keys ? Visibility.Visible : Visibility.Hidden;
            AutomationProperties.SetHelpText(box, (saved.Length == 0 ? Loc.T("未设置。", "Not set. ") : HotkeyDisplay(saved, bareOk) + Loc.T("。", ". ")) + HotkeyHelp(kind));
        }
        void Start()
        {
            if (recording) return;
            _stopHotkeyRecording?.Invoke();
            recording = true; _stopHotkeyRecording = StopRecording; held = HotkeyModifiers.None; partly = "";
            SuspendAppHotkeys();
            box.Focus(); Note(""); RefreshRows();
        }
        void StopRecording()
        {
            if (!recording) return;
            recording = false; partly = ""; Note("");
            if (_stopHotkeyRecording == StopRecording) _stopHotkeyRecording = null;
            // Resuming registers the shortcuts again from the settings, including one just recorded.
            ResumeAppHotkeys();
            RefreshRows();
        }
        box.Click += (_, _) => Start();
        void Refuse(string why) { Note(why); held = HotkeyModifiers.None; partly = ""; RefreshRows(); }
        // Saves a recorded combination unless another shortcut has it.
        void Save(string gesture)
        {
            if (OtherHotkeys(kind).FirstOrDefault(other => SameHotkey(gesture, other.Text)) is { Name: { } clash }) { Refuse(HotkeyClash(clash)); return; }
            swallowKeyUp = true; SetRow(row, gesture); StopRecording();
        }
        // An arrow box while recording: the modifiers other than Alt that are down now.
        void ShowHeld()
        {
            var extras = HotkeyGesture.FromWpf(CurrentModifiers()) & ~HotkeyModifiers.Alt;
            partly = extras == HotkeyModifiers.None ? "" : HotkeyText.FormatModifiers(extras) + "…"; Show();
        }
        box.PreviewKeyDown += (_, e) =>
        {
            if (!recording) return;
            var key = HotkeyGesture.KeyOf(e);
            if (key is Key.None or Key.ImeProcessed or Key.DeadCharProcessed) return;
            // Every key goes to the recorder, so Alt opens no menu and Enter or Space does not press the box again.
            e.Handled = true;
            var modifiers = CurrentModifiers();
            if (arrows)
            {
                held |= HotkeyGesture.FromWpf(modifiers) & ~HotkeyModifiers.Alt;
                if (IsModifierKey(key)) { if (held != HotkeyModifiers.None && _hotkeyNote is not null) { Note(""); RefreshRows(); } ShowHeld(); }
                // Another key with the modifiers held (an arrow, out of habit) saves them at once; without them it is a mistake.
                else if (held == HotkeyModifiers.None)
                    Refuse(Loc.T("请按 Ctrl、Shift 或 Win，可以多选。Alt 和方向键已固定，不用录入。", "Press Ctrl, Shift or Win (one or more); Alt and the arrow keys are fixed."));
                else Save(HotkeyText.FromArrowExtras(held));
                return;
            }
            if (IsModifierKey(key)) { partly = ModifierDisplay(modifiers) + "+…"; Show(); return; }
            if (IsCharacterKey(key) && (modifiers & (ModifierKeys.Control | ModifierKeys.Alt | ModifierKeys.Windows)) == 0)
            { Refuse(Loc.T("字母、数字等按键需要搭配 Ctrl、Alt 或 Win。", "Letter, digit and other character keys need Ctrl, Alt or Win.")); return; }
            string gesture = FormatHotkey(modifiers, key, bareOk);
            if (gesture.Length == 0)
                Refuse(bareOk
                    ? Loc.T("可用单键（如 CapsLock），或搭配 Ctrl、Alt、Shift、Win；字母和数字仍需修饰键。",
                        "Use a single key (such as CapsLock), or add Ctrl, Alt, Shift or Win; letters and digits still need a modifier.")
                    : Loc.T("请同时按住 Ctrl、Alt、Shift 或 Win；F1–F24 可以单独使用。", "Hold Ctrl, Alt, Shift or Win as well; F1–F24 can be used alone."));
            else Save(gesture);
        };
        box.PreviewKeyUp += (_, e) =>
        {
            if (!recording && !swallowKeyUp) return;
            e.Handled = true;
            var key = HotkeyGesture.KeyOf(e);
            if (!recording) { if (!IsModifierKey(key)) swallowKeyUp = false; return; }
            if (!IsModifierKey(key)) return;
            var modifiers = CurrentModifiers();
            // Letting go of the last of them saves the modifiers recorded; Alt alone records nothing.
            if (arrows && held != HotkeyModifiers.None && (HotkeyGesture.FromWpf(modifiers) & ~HotkeyModifiers.Alt) == HotkeyModifiers.None) Save(HotkeyText.FromArrowExtras(held));
            else if (arrows) ShowHeld();
            else { partly = modifiers == ModifierKeys.None ? "" : ModifierDisplay(modifiers) + "+…"; Show(); }
        };
        // Leaving the box, the page or the window ends recording, so suspensions and resumptions stay paired.
        box.LostKeyboardFocus += (_, _) => { swallowKeyUp = false; StopRecording(); };
        box.Unloaded += (_, _) => StopRecording();

        var parts = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        InkCentredText Fixed(string text, Thickness margin) { var words = TextLine(text, 12, TextSecondary); words.Margin = margin; return Inked(words); }
        parts.Children.Add(clear);
        if (arrows) parts.Children.Add(Fixed("Alt +", new Thickness(4, 0, 8, 0)));
        parts.Children.Add(box);
        if (arrows) parts.Children.Add(Fixed(Loc.T("+ 方向键", "+ arrow keys"), new Thickness(8, 0, 0, 0)));
        return new(parts, Show);
    }

    // A combination as key caps.
    private StackPanel KeyCaps(string combination)
    {
        var line = new StackPanel { Orientation = Orientation.Horizontal };
        // "Num +" and "+" itself hold the separator.
        foreach (var key in System.Text.RegularExpressions.Regex.Split(combination, @"(?<=[^+ ])\+(?=.)"))
            line.Children.Add(new Border { Child = Inked(TextLine(key, 12)), Background = UI.Brush(Inset), CornerRadius = new CornerRadius(4), Padding = new Thickness(6, 0, 6, 0), Margin = new Thickness(line.Children.Count == 0 ? 0 : 4, 4, 0, 4) }); // As far from the top of the box as from its bottom at every scale.
        return line;
    }

    private static string HotkeyClash(string name) => Loc.T("与" + name + "重复，请换一个组合键。", "This is already " + name + ". Choose another combination.");

    // The app raises HotkeysChanged on the UI thread after registering again.
    private void AppHotkeysChanged() => RefreshRows();

    // What is wrong with a saved shortcut, or "" when nothing is: a combination another shortcut has, or a registration the app
    // could not complete.
    private string HotkeyProblem(HotkeyKind kind, string saved, IEnumerable<(string Text, string Name)> others)
    {
        if (saved.Length == 0) return "";
        if (others.FirstOrDefault(other => SameHotkey(saved, other.Text)) is { Name: { } clash })
            return HotkeyClash(clash);
        return AppHotkeyState(kind) switch
        {
            HotkeyStatus.InUse => Loc.T("这个组合键已被其他程序占用，未能生效。", "Another program already uses this combination, so it is not active."),
            HotkeyStatus.Invalid => Loc.T("无法识别这个组合键，请重新录制。", "This combination is not recognized. Record it again."),
            HotkeyStatus.Duplicate => Loc.T("与其他快捷键重复，请换一个组合键。", "This is already another shortcut. Choose another combination."),
            _ => ""
        };
    }

    private static ModifierKeys CurrentModifiers()
    {
        var modifiers = Keyboard.Modifiers;
        if (Keyboard.IsKeyDown(Key.LWin) || Keyboard.IsKeyDown(Key.RWin)) modifiers |= ModifierKeys.Windows;
        return modifiers;
    }

    private static bool IsModifierKey(Key key) => key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin;

    private static string ModifierDisplay(ModifierKeys modifiers)
    {
        var parts = new List<string>();
        if (modifiers.HasFlag(ModifierKeys.Control)) parts.Add("Ctrl");
        if (modifiers.HasFlag(ModifierKeys.Alt)) parts.Add("Alt");
        if (modifiers.HasFlag(ModifierKeys.Shift)) parts.Add("Shift");
        if (modifiers.HasFlag(ModifierKeys.Windows)) parts.Add("Win");
        return string.Join("+", parts);
    }

    // A saved shortcut as the user reads it: digits as "1" rather than "D1", punctuation as its character, an arrow shortcut's
    // arrows as one name.
    private static string HotkeyDisplay(string saved, bool bareKeyOk = false)
    {
        if (HotkeyText.TryParseArrows(saved, out var arrowModifiers))
            return HotkeyText.Format(arrowModifiers, Loc.T("方向键", "Arrow keys"));
        if (!ParseHotkey(saved, out var modifiers, out var key, bareKeyOk)) return saved;
        string name = key switch
        {
            >= Key.D0 and <= Key.D9 => ((char)('0' + (key - Key.D0))).ToString(),
            >= Key.NumPad0 and <= Key.NumPad9 => "Num " + (char)('0' + (key - Key.NumPad0)),
            Key.Add => "Num +", Key.Subtract => "Num -", Key.Multiply => "Num *", Key.Divide => "Num /", Key.Decimal => "Num .",
            Key.OemPlus => "=", Key.OemMinus => "-", Key.OemComma => ",", Key.OemPeriod => ".", Key.OemQuestion => "/", Key.OemSemicolon => ";",
            Key.OemQuotes => "'", Key.OemOpenBrackets => "[", Key.OemCloseBrackets => "]", Key.OemPipe => "\\", Key.OemTilde => "`",
            Key.Space => Loc.T("空格", "Space"), Key.Return => "Enter", Key.Back => "Backspace", Key.Escape => "Esc",
            Key.CapsLock => "CapsLock", Key.PrintScreen => "PrintScreen",
            Key.PageUp => "PageUp", Key.PageDown => "PageDown", Key.Delete => "Delete", Key.Insert => "Insert",
            Key.Left => "←", Key.Right => "→", Key.Up => "↑", Key.Down => "↓",
            _ => key.ToString()
        };
        return modifiers == ModifierKeys.None ? name : ModifierDisplay(modifiers) + "+" + name;
    }

    private static bool ParseHotkey(string text, out ModifierKeys modifiers, out Key key, bool bareKeyOk = false)
        => HotkeyGesture.TryParse(text, out modifiers, out key, bareKeyOk);
    private static string FormatHotkey(ModifierKeys modifiers, Key key, bool bareKeyOk = false)
        => HotkeyGesture.Format(modifiers, key, bareKeyOk);
    private HotkeyStatus AppHotkeyState(HotkeyKind kind) => _app.StatusOf(kind);
    private void SuspendAppHotkeys() => _app.SuspendHotkeys();
    private void ResumeAppHotkeys() => _app.ResumeHotkeys();
    private EventHandler? _hotkeysChanged;
    // Subscribed while the page with the shortcuts is open.
    private void WatchAppHotkeys(bool watch)
    {
        if (watch && _hotkeysChanged is null) { _hotkeysChanged = (_, _) => AppHotkeysChanged(); _app.HotkeysChanged += _hotkeysChanged; }
        else if (!watch && _hotkeysChanged is not null) { _app.HotkeysChanged -= _hotkeysChanged; _hotkeysChanged = null; }
    }

    // Two saved shortcuts are the same when they share a combination, whatever the spelling; an arrow shortcut stands for its
    // four arrow keys (HotkeyText.Combinations).
    private static bool SameHotkey(string first, string second) => HotkeyText.Overlap(first, second);

    // Keys that type a character: with only Shift (or nothing) they would take over ordinary typing.
    private static bool IsCharacterKey(Key key)
        => key is >= Key.A and <= Key.Z or >= Key.D0 and <= Key.D9 or >= Key.NumPad0 and <= Key.NumPad9
               or Key.Space or Key.Add or Key.Subtract or Key.Multiply or Key.Divide or Key.Decimal
           || key.ToString().StartsWith("Oem", StringComparison.Ordinal);
}
