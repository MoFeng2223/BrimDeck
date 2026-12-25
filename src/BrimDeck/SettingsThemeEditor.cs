using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Shapes;
using BrimDeck.Core;

namespace BrimDeck;

// "外观 › 自定义主题": editing the current theme. The background, foreground and accent come first, and choosing one of them makes the
// colors that follow from it (PanelThemes.Derive); below them every color, app color, effect and interaction style of the file, one
// group at a time. A change takes effect only once saved: until then it is kept in memory (PanelTheme.Edit), and neither the panel nor
// the theme cards show it. The bar at the bottom saves the changes, as a new theme or into the user's own theme in use, or gives them up.
public sealed partial class SettingsWindow
{
    // The group of the theme's values listed, by its place among TokenGroupNames.
    private int _themeGroup;
    private bool _themeReadabilityOpen;

    // Every token, in groups as the panel uses them.
    private static (string Chinese, string English, string[] Keys)[] TokenGroups =>
    [
        ("文字", "Text", ["textPrimary", "textSecondary", "textTertiary", "menuDetail"]),
        ("强调与状态", "Accent and states", ["accent", "onAccent", "danger", "success", "caution", "working", "reminder", "liked", "rangeFill"]),
        ("时间与律动条", "Clock and equalizer", ["clock", "equalizer"]),
        ("面板与收起形态", "Panel and collapsed view", ["surface", "rim", "shadow", "indicator", "indicatorProgress", "coverPlaceholder", "coverOutline"]),
        ("控件", "Controls", ["hairline", "track", "ringTrack", "fill", "fillSelected", "hover", "pressed", "outline", "input", "scrollThumb", "switchFill", "seekRail", "rowDivider", "rowHover"]),
        ("弹出层与提示", "Pop-ups and tooltips", ["popup", "popupBorder", "tooltip", "tooltipBorder", "bubble", "bubbleBorder"]),
    ];

    private static string AppColorName(string key) => key switch
    {
        "claude" => "Claude", "codex" => "Codex", "copilot" => "GitHub Copilot", "mimo" => "Xiaomi MiMo", "antigravity" => "Antigravity", "cursor" => "Grok Build", "zcode" => "ZCode", "dsh" => "DeepSeek Harness",
        "grokBot" => "Grok Bot", "kimi" => "Kimi Code", "opencode" => "OpenCode", "codeagent" => "CodeAgent", "commandcode" => "Command Code", "workbuddy" => "WorkBuddy", "codebuddy" => "CodeBuddy", "qoder" => "Qoder", "qwenwork" => Loc.T("千问办公与 QwenWork", "QwenWork CN and QwenWork"), "trae" => "TRAE", "doubao" => Loc.T("豆包与 Dola", "Doubao and Dola"), "muse" => "Muse", "volcengine" => Loc.T("火山方舟与 BytePlus", "Volcengine Ark and BytePlus"), "manual" => Loc.T("手动填写的来源", "Sources entered by hand"), "other" => Loc.T("其他应用", "Other apps"),
        "warning" => Loc.T("预警", "Warning"), "critical" => Loc.T("告警", "Critical"), _ => key
    };

    private static string[] TokenGroupNames() => [.. TokenGroups.Select(group => Loc.T(group.Chinese, group.English)), Loc.T("应用默认颜色", "Default app colors"), Loc.T("效果", "Effects"), Loc.T("交互动效", "Interaction effects")];

    private static string Unsaved(int count) => Loc.T($"{count} 项修改尚未保存", count == 1 ? "1 change is not saved yet" : $"{count} changes are not saved yet");

    private SubSpec ThemeSub()
    {
        string[] names = TokenGroupNames();
        bool Editable(DeckSettings s) => ShownTheme().CanEdit;
        void Show(int group) { _themeGroup = group; RefreshRows(); }
        RowSpec In(int group, RowSpec row) => row.Kind(names[group]).ShowIf(_ => _themeGroup == group).RevealBy(() => Show(group));
        var values = new List<RowSpec>();
        for (int i = 0; i < TokenGroups.Length; i++)
            foreach (var token in TokenGroups[i].Keys.Select(key => PanelThemes.Tokens.First(token => token.Key == key)))
            {
                var row = In(i, ThemeColorRow("theme.color." + token.Key, Loc.T(token.Chinese, token.English), token.Key));
                values.Add(token.Minimum > 0 ? row.Note(Loc.T($"对比度至少 {token.Minimum:0.#}:1", $"Contrast of at least {token.Minimum:0.#}:1")) : row);
            }
        int apps = TokenGroups.Length, effects = apps + 1, motion = apps + 2;
        // Not in the search, where an application's name would bring its color before its own settings.
        foreach (var key in PanelThemes.AppKeys) values.Add(In(apps, ThemeColorRow("theme.app." + key, AppColorName(key), key, app: true)).NotSearched());
        values.AddRange(new[]
        {
            EffectRow("rimWidth", Loc.T("边缘描线宽度", "Rim width"), .25, "DIP"), EffectRow("shadowBlur", Loc.T("阴影模糊", "Shadow blur"), 1, "DIP"), EffectRow("shadowDepth", Loc.T("阴影偏移", "Shadow depth"), 1, "DIP"),
            EffectRow("shadowOpacity", Loc.T("阴影不透明度", "Shadow opacity"), 1, "%"), EffectRow("scanlines", Loc.T("扫描线", "Scan lines"), 1, "%")
        }.Select(row => In(effects, row)));
        values.AddRange(new[] { MotionStyleRow("hover", Loc.T("悬停", "Hover")), MotionStyleRow("press", Loc.T("按压", "Press")), MotionStyleRow("focus", Loc.T("键盘焦点", "Keyboard focus")) }.Select(row => In(motion, row)));
        return new()
        {
            Id = "theme", Title = Loc.T("自定义主题", "Custom theme"), Section = "theme", Footer = ThemeSaveBar,
            Sections =
            [
                new()
                {
                    Rows =
                    [
                        ButtonRow("themeBase", Loc.T("正在编辑的主题", "Theme being edited"), new RowButton(Loc.T("打开主题文件夹", "Open themes folder"), OpenThemeFolder, Plain: true),
                                new RowButton(Loc.T("主题制作指南 ↗", "Theme guide ↗"), () => OpenOutside(() => UI.OpenUrl(Updates.GitHubUpdates.RepositoryUrl + Loc.T("/blob/main/docs/zh-CN/themes.md", "/blob/main/docs/en-US/themes.md"))), Plain: true))
                            .Named(() => Loc.T($"以“{ShownTheme().Theme.DisplayName}”为基础", $"Based on {ShownTheme().Theme.DisplayName}")).NotSearched()
                            .Message(() => ShownTheme() is { CanEdit: false } now ? new(now.Missing && now.Broken is null ? Loc.T("找不到所选的主题文件，放回并重新加载后才能编辑。", "The chosen theme file was not found. Put it back and reload to edit it.")
                                : Loc.T("所选的主题文件有错误，修正并保存后才能编辑。", "The chosen theme file has an error. Fix and save it to edit it here."), MessageKind.Bad,
                                now.Broken?.Path is { } path ? (Loc.T("打开主题文件", "Open the theme file"), () => OpenThemeFile(path)) : (Loc.T("重新加载", "Reload"), () => _ = ReadThemes(always: true))) : null)
                            .Body(ReadabilityList, () => (_themeReadabilityOpen, System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(PanelTheme.PaletteOf(ShownTheme().Theme))))
                    ]
                },
                new()
                {
                    Id = "seeds", Title = Loc.T("主要颜色", "Main colors"), Shown = Editable,
                    Help = () => Loc.T("修改背景、前景或强调色时，与它相关的颜色会重新生成，可以在下方逐项调整。修改只在保存后生效。",
                        "Changing the background, foreground or accent makes the colors that follow from it again; adjust them one by one below. Changes take effect only once saved."),
                    Rows =
                    [
                        ThemeColorRow("theme.seed.surface", Loc.T("背景", "Background"), PanelThemes.BackgroundKey, seed: true).Note(Loc.T("刘海、胶囊与展开面板的底色", "The surface of the notch, capsule and panel")),
                        ThemeColorRow("theme.seed.textPrimary", Loc.T("前景", "Foreground"), PanelThemes.ForegroundKey, seed: true).Note(Loc.T("主要文字；次要文字、分隔线与控件底色由它生成", "Primary text; secondary text, dividers and fills follow from it")),
                        ThemeColorRow("theme.seed.accent", Loc.T("强调色", "Accent"), PanelThemes.AccentKey, seed: true).Note(Loc.T("键盘焦点与选中的日期", "Keyboard focus and chosen dates"))
                    ]
                },
                new()
                {
                    Id = "values", Title = Loc.T("逐项调整", "One by one"), Shown = Editable, Rows = values,
                    Help = () => _themeGroup == apps ? Loc.T("在“AI 用量”中没有单独选择颜色的应用使用这些颜色。", "Applications without a color chosen under AI usage use these colors.")
                        : _themeGroup == motion ? Loc.T("修改白天外观的动效。保存后可以在面板上体验；关闭动画或 Windows 使用高对比度时没有动效。", "Edits the day look's effects. Try them on the panel after saving; there are none with animations off or in Windows' high contrast.")
                        : Loc.T("主题的每一个颜色和效果。表面渐变、边缘渐变、时间的预设颜色与渐变，以及颜色选择器的预设色，仍需在主题文件中修改。",
                            "Every color and effect of the theme. The surface and rim gradients, the clock's preset colors and gradients, and the color picker's presets are still set in the theme file."),
                    Action = () =>
                    {
                        var (list, show) = DropDown<int>(Loc.T("正在调整的部分", "Part being adjusted"), () => [.. names.Select((name, i) => (i, name))], Show);
                        _live.Add(() => show(_themeGroup)); return list;
                    }
                }
            ]
        };
    }

    // Changes the shown theme's draft. The theme is looked up afresh: its file may have been read again since the page was built.
    private void EditTheme(Action<PanelThemeDraft, PanelThemeFile> edit)
    {
        if (ShownTheme() is { CanEdit: true, Theme: var theme }) PanelTheme.Edit(theme, draft => edit(draft, theme.File));
        RefreshRows();
    }
    private PanelThemeDraft? ThemeDraft => PanelTheme.DraftOf(ShownTheme().Theme.Id);

    // One color of the theme. Its button shows the color as written and opens the color picker; one that would be shown otherwise, to
    // stay readable, says so. seed: a color that others follow from, which are changed and taken back with it.
    private RowSpec ThemeColorRow(string id, string title, string key, bool seed = false, bool app = false)
    {
        PanelPalette Palette() => PanelTheme.PaletteOf(ShownTheme().Theme);
        ThemeColor Written() => app ? Palette().WrittenApps[key] : Palette().WrittenColors[key];
        bool Changed() => ThemeDraft is { } draft && (app ? draft.Apps.ContainsKey(key) : draft.Colors.ContainsKey(key));
        void Undo() => EditTheme((draft, file) =>
        {
            if (seed) foreach (var token in PanelThemes.Derive(Palette(), key, Written()).Keys) draft.SetColor(file, token, null);
            else if (app) draft.SetApp(file, key, null); else draft.SetColor(file, key, null);
        });
        void Choose(ThemeColor picked) => EditTheme((draft, file) =>
        {
            if (seed) foreach (var (token, color) in PanelThemes.Derive(Palette(), key, picked)) draft.SetColor(file, token, color);
            // A translucent color keeps its opacity: the picker chooses the hue, the file keeps the rest.
            else if (app) draft.SetApp(file, key, picked.WithAlpha(255)); else draft.SetColor(file, key, picked.WithAlpha(Written().A));
        });
        return new RowSpec(id, title)
        {
            Control = _ =>
            {
                var button = new Button { Style = (Style)FindResource("SettingsColorButton") };
                AttachPicker(button, close => ColorPicker(Written().WithAlpha(255).ToString(), !Changed(), value => close(() => { if (value.Length == 0) Undo(); else Choose(ThemeColor.Parse(value)); }), Loc.T("撤销", "Undo")));
                string shown = "";
                return new(button, () =>
                {
                    // The color as written over the theme's surface, with its key in the file and its value.
                    string now = Written().Over(Palette().Surface) + "|" + Written();
                    if (now == shown) return;
                    shown = now; button.Foreground = UI.Brush(Written().Over(Palette().Surface).ToString());
                    button.ToolTip = (app ? "apps." : "colors.") + key + " · " + Written(); AutomationProperties.SetName(button, title + " " + Written());
                });
            }
        }.UndoBy(Changed, Undo).Message(() => !app && Palette().Adjustments.FirstOrDefault(adjustment => adjustment.Key == key) is { } adjusted ? new(Loc.T($"为保证可读，将显示为 {adjusted.After}", $"Shown as {adjusted.After} to stay readable")) : null);
    }
    // The color picker under a button, made afresh each time it opens. picker is given what closes it and then does something.
    private void AttachPicker(Button button, Func<Action<Action>, UIElement> picker)
    {
        var popup = new Popup { PlacementTarget = button, Placement = PlacementMode.Bottom, StaysOpen = false, AllowsTransparency = true, VerticalOffset = 4 };
        popup.Opened += (_, _) => { button.IsHitTestVisible = false; _shownPopups.Add(popup); };
        PopupMotion.Attach(popup);
        popup.Closed += (_, _) => { button.IsHitTestVisible = true; _shownPopups.Remove(popup); };
        button.Click += (_, _) =>
        {
            using (OwnFonts()) popup.Child = picker(then => { popup.IsOpen = false; PopupMotion.AfterClose(then); });
            popup.IsOpen = true;
        };
    }

    // A number of the theme, shown in its unit: an opacity as a percentage.
    private RowSpec EffectRow(string key, string title, double step, string unit)
    {
        var (min, max, _) = PanelThemes.EffectRange(key); double scale = unit == "%" ? 100 : 1;
        return new RowSpec("theme.effect." + key, title)
        {
            Control = _ => ScaleControl(title, min * scale, max * scale, step, unit, () => Math.Round(PanelThemes.Effect(PanelTheme.PaletteOf(ShownTheme().Theme).Effects, key) * scale, 2),
                now => EditTheme((draft, file) => draft.SetEffect(file, key, Math.Round(now / scale, 4))))
        }.UndoBy(() => ThemeDraft?.Effects.ContainsKey(key) == true, () => EditTheme((draft, file) => draft.SetEffect(file, key, null)));
    }

    private RowSpec MotionStyleRow(string key, string title)
    {
        (string, string)[] styles = [.. MotionStyles.Names(key)!.Select(style => (style, MotionStyleLabel(style)))];
        string Now() { var motion = PanelTheme.PaletteOf(ShownTheme().Theme).Motion; return (key switch { "hover" => motion.Hover.ToString(), "press" => motion.Press.ToString(), _ => motion.Focus.ToString() }).ToLowerInvariant(); }
        return new RowSpec("theme.motion." + key, title)
        {
            Control = _ => { var (list, show) = DropDown(title, () => styles, style => EditTheme((draft, file) => draft.SetMotionStyle(file, key, style))); return new(list, () => show(Now())); }
        }.UndoBy(() => ThemeDraft?.MotionEdits.ContainsKey(key) == true, () => EditTheme((draft, file) => draft.SetMotionStyle(file, key, null)));
    }

    private static string MotionStyleLabel(string style)
    {
        string chinese = style switch
        {
            "none" => "无", "reveal" => "边缘高光", "lift" => "抬起", "underline" => "下划线",
            "shade" => "着色", "sink" => "下沉", "indicator" => "指示线", "select" => "选中",
            "lock" => "锁定", "sparkle" => "闪光", "ember" => "余烬", "bevel" => "倒角",
            "jelly" => "果冻", "splash" => "溅射", "ring" => "圆环", "glow" => "发光",
            "brackets" => "括号", "caret" => "尖角标记", _ => style
        };
        return Loc.T(chinese, char.ToUpperInvariant(style[0]) + style[1..]);
    }

    // The colors moved to stay readable, counted in one line and listed once opened; with unsaved changes, those of the theme as it
    // would be saved.
    private FrameworkElement? ReadabilityList()
    {
        var adjustments = PanelTheme.PaletteOf(ShownTheme().Theme).Adjustments; int count = adjustments.Count;
        if (count == 0) return null;
        var panel = new StackPanel();
        panel.Children.Add(ThemeLine(MessageKind.Plain, Loc.T($"为保证文字与信息清晰可读，已沿原色相调亮或调暗 {count} 项颜色，不影响主题文件本身。", $"{count} color{(count == 1 ? " is" : "s are")} lightened or darkened along {(count == 1 ? "its" : "their")} own hue to keep text and figures readable. The theme file is not changed."),
            (_themeReadabilityOpen ? Loc.T("收起", "Hide") : Loc.T("查看", "Show"), () => { _themeReadabilityOpen = !_themeReadabilityOpen; RefreshRows(); })));
        if (_themeReadabilityOpen) foreach (var adjustment in adjustments) panel.Children.Add(AdjustmentRow(adjustment));
        return panel;
    }

    // One adjustment: the color's name at the left; its contrast, and the color as written and as shown, at the right.
    private Grid AdjustmentRow(PanelThemeAdjustment adjustment)
    {
        var token = PanelThemes.Tokens.FirstOrDefault(token => token.Key == adjustment.Key);
        string name = token is not null ? Loc.T(token.Chinese, token.English) : Loc.T("应用颜色 · ", "App color · ") + AppColorName(adjustment.Key);
        var row = new Grid { MinHeight = 34, ToolTip = adjustment.Describe() };
        row.ColumnDefinitions.Add(new ColumnDefinition()); row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var label = TextLine(name, 12, TextSecondary); label.VerticalAlignment = VerticalAlignment.Center; row.Children.Add(label);
        var values = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        string ratio = adjustment.Ratio.ToString("0.0", CultureInfo.InvariantCulture), minimum = adjustment.Minimum.ToString("0.#", CultureInfo.InvariantCulture);
        var contrast = TextLine(Loc.T($"对比度 {ratio}:1，需要 {minimum}:1", $"Contrast {ratio}:1, needs {minimum}:1"), 11.5, TextTertiary);
        contrast.VerticalAlignment = VerticalAlignment.Center; contrast.Margin = new Thickness(0, 0, 16, 0);
        values.Children.Add(contrast);
        void Color(string hex)
        {
            var swatch = new Ellipse { Width = 10, Height = 10, Fill = UI.Brush(hex), Stroke = UI.Brush(_palette.Border), StrokeThickness = 1 };
            values.Children.Add(new MarkedLine(swatch, TextLine(hex, 11.5, TextSecondary), 5));
        }
        Color(adjustment.Before);
        var arrow = TextLine("→", 11.5, TextTertiary); arrow.VerticalAlignment = VerticalAlignment.Center; arrow.Margin = new Thickness(8, 0, 8, 0); values.Children.Add(arrow);
        Color(adjustment.After);
        if (!adjustment.Reached)
        {
            var note = TextLine(Loc.T("无法完全达标", "Not fully reached"), 11.5, _palette.Negative); note.VerticalAlignment = VerticalAlignment.Center; note.Margin = new Thickness(10, 0, 0, 0);
            values.Children.Add(note);
        }
        Grid.SetColumn(values, 1); row.Children.Add(values);
        return row;
    }

    // At the bottom of the page while there are changes to save.
    private FrameworkElement ThemeSaveBar()
    {
        var bar = new DockPanel(); var buttons = new StackPanel { Orientation = Orientation.Horizontal }; DockPanel.SetDock(buttons, Dock.Right); bar.Children.Add(buttons);
        var words = TextLine("", 13); words.VerticalAlignment = VerticalAlignment.Center; words.TextTrimming = TextTrimming.CharacterEllipsis; AutomationProperties.SetLiveSetting(words, AutomationLiveSetting.Polite); bar.Children.Add(words);
        Button Add(string text, string style, Action act)
        {
            var button = ActionButton(text, act); button.Style = (Style)FindResource(style); button.FontSize = 12.5; button.MinHeight = 32; button.Padding = new Thickness(14, 0, 14, 0); button.Margin = new Thickness(8, 0, 0, 0);
            buttons.Children.Add(button); return button;
        }
        Add(Loc.T("全部撤销", "Undo all"), "SettingsOutlineButton", () => { PanelTheme.Discard(ShownTheme().Theme.Id); RefreshRows(); });
        var overwrite = Add(Loc.T("覆盖当前主题", "Overwrite this theme"), "SettingsOutlineButton", () => _ = OverwriteThemeDraft());
        Add(Loc.T("保存为新主题", "Save as new theme"), "SettingsPrimaryButton", () => _ = SaveThemeDraftAsNew()).ToolTip = Loc.T("把当前主题连同尚未保存的修改保存为一个新的自定义主题，并切换到它。", "Saves the current theme with its unsaved changes as a new custom theme and switches to it.");
        var frame = new Border { Child = bar, BorderBrush = UI.Brush(Divider), BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(HeadLeft, 12, 32, 12) };
        _live.Add(() =>
        {
            var now = ShownTheme(); int count = now.CanEdit ? ThemeDraft?.Count ?? 0 : 0;
            frame.Visibility = count > 0 ? Visibility.Visible : Visibility.Collapsed; if (count == 0) return;
            words.Text = Unsaved(count); overwrite.Visibility = now.Theme.Path is null ? Visibility.Collapsed : Visibility.Visible;
            overwrite.ToolTip = Loc.T($"把未保存的修改写入“{now.Theme.DisplayName}”的主题文件。", $"Writes the unsaved changes into the theme file of {now.Theme.DisplayName}.");
        });
        return frame;
    }

    // Writes the changed values into the current theme's file, which takes effect at once as the theme is in use.
    private async Task OverwriteThemeDraft()
    {
        if (ShownTheme() is not { CanEdit: true, Theme: { Path: { } path } theme } || PanelTheme.DraftOf(theme.Id) is not { } draft) return;
        var changes = draft.Copy();
        if (!await SaveTheme(() => File.WriteAllText(path, PanelThemes.WriteDraft(File.ReadAllText(path), changes)))) return;
        PanelTheme.Discard(theme.Id); RefreshRows(); ThemeSaved(Loc.T($"已保存到“{theme.DisplayName}”", $"Saved to {theme.DisplayName}"));
    }

    // Saves the current theme with its changes as a new theme of the user's and switches to it.
    private async Task SaveThemeDraftAsNew()
    {
        if (ShownTheme() is not { CanEdit: true, Theme: var theme } || PanelTheme.DraftOf(theme.Id) is not { } draft) return;
        var changes = draft.Copy(); string created = "";
        if (!await SaveTheme(() => created = PanelThemes.SaveDraftAsNew(PanelTheme.Folder, theme, changes))) return;
        PanelTheme.Discard(theme.Id); ChooseOwnTheme(created); RefreshRows(); ThemeSaved(Loc.T($"已保存并切换到“{PanelTheme.ShownTheme.DisplayName}”", $"Saved, and switched to {PanelTheme.ShownTheme.DisplayName}"));
    }
    private bool _savingTheme;
    private async Task<bool> SaveTheme(Action write)
    {
        if (_savingTheme) return false;
        _savingTheme = true;
        try { return await ChangeThemes(write, Loc.T("无法保存主题：", "Could not save the theme: ")); } finally { _savingTheme = false; }
    }
    // A saved theme is the one in use, so the panel opens to show it, as choosing a card does.
    private void ThemeSaved(string said) { Toast(said); if (_at.Page == SettingsPage.Look) ShowPreview(true); }

    // Amber, for what asks for care: a reading that was stopped, a mailbox to sign in to again.
    private string CautionColor => _palette.Caution;
}
