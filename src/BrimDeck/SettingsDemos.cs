using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using BrimDeck.Core;

namespace BrimDeck;

// The demonstrations: a small desktop that plays what a setting does, for settings that words alone do not explain. Here is the
// dialog; what is played is described in SettingsDemos.*.cs and drawn by DemoStage.
public sealed partial class SettingsWindow
{
    private Dictionary<string, Func<string?, RowSpec, Demo>>? _demos;
    private Dictionary<string, Func<string?, RowSpec, Demo>> Demos => _demos ??= new()
    {
        ["lineOpens"] = (_, row) => LineOpensDemo(row), ["edge"] = (_, row) => EdgeDemo(row), ["anchor"] = (_, row) => AnchorDemo(row), ["capsuleTop"] = (_, _) => CapsuleTopDemo(),
        ["way"] = (_, row) => WayDemo(row), ["place"] = (_, row) => PlaceDemo(row), ["segment"] = (_, row) => SegmentDemo(row), ["wheel"] = (_, row) => WheelDemo(row),
        ["grip"] = (_, row) => GripDemo(row), ["handles"] = (_, row) => HandlesDemo(row), ["autoWidth"] = AutoWidthDemo, ["fit"] = (_, row) => FitDemo(row),
        ["avoid"] = AvoidDemo, ["behind"] = (_, row) => BehindDemo(row), ["topmost"] = (_, row) => TopmostDemo(row), ["force"] = (_, row) => ForceDemo(row), ["raise"] = (_, _) => RaiseDemo(), ["through"] = (_, row) => ThroughDemo(row),
        ["ring"] = (_, row) => RingDemo(row), ["left"] = (_, row) => RemainingDemo(row), ["level"] = (_, _) => LevelDemo(), ["eq"] = (_, row) => EqualizerDemo(row), ["karaoke"] = (_, row) => KaraokeDemo(row), ["track"] = (_, row) => TrackDemo(row), ["drag"] = (_, row) => DragOutDemo(row),
        ["levels"] = (_, _) => LevelsDemo(), ["motion"] = (_, row) => MotionDemo(row), ["hover"] = (_, row) => NoticeHoverDemo(row), ["opens"] = (_, row) => NoticeOpensDemo(row), ["popup"] = (_, row) => PopupDemo(row)
    };

    private void OpenDemo(string name, string? argument, RowSpec row)
    {
        var dialog = new Window { Title = Loc.T("演示", "Demo"), Owner = this, SizeToContent = SizeToContent.WidthAndHeight,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false, FontFamily = SettingsFont(UiFontRole.Panel),
            Background = UI.Brush(Surface), Foreground = UI.Brush(TextPrimary), ResizeMode = ResizeMode.NoResize };
        dialog.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("/BrimDeck;component/SettingsResources.xaml", UriKind.Relative) });
        _palette.Apply(dialog.Resources); Native.SettingsChrome.Apply(dialog);
        dialog.SourceInitialized += (_, _) => Native.SettingsChrome.SetTheme(dialog, _palette.Dark);
        TextOptions.SetTextFormattingMode(dialog, TextFormattingMode.Display);
        if (ViewDemo(name, argument, row, dialog.Close) is not { } view) return;
        dialog.Content = view.Frame;
        dialog.Loaded += (_, _) => view.Play();
        dialog.Closed += (_, _) => view.Stage.Stop();
        dialog.ShowModal();
    }

    // The dialog's content, apart from its window so that the rendering of it for checking can draw it.
    private DemoView? ViewDemo(string name, string? argument, RowSpec row, Action close)
    {
        if (!Demos.TryGetValue(name, out var make)) return null;
        _ = DemoFaces.Icons;
        using (OwnFonts()) return new DemoView(this, make(argument, row), row, close);
    }

    private sealed class DemoView
    {
        private readonly SettingsWindow _window;
        private readonly Demo _demo;
        private readonly RowSpec _row;
        private readonly TextBlock _caption;
        private readonly StackPanel _dots = new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, -6, 0) };
        private readonly List<TextBlock> _notes = [];
        private readonly Button _play, _use;
        private readonly Action<object?>? _pick;
        private int _option;
        public DemoStage Stage { get; }
        public Border Frame { get; }

        public DemoView(SettingsWindow window, Demo demo, RowSpec row, Action close)
        {
            (_window, _demo, _row) = (window, demo, row);
            Stage = new DemoStage(window._palette.Dark, window._palette.Accent, window.SettingsFont(UiFontRole.Panel));
            Stage.Changed += Refresh;
            var panel = new StackPanel { Margin = new Thickness(24, 18, 24, 18), Width = DemoStage.W };
            var heading = window.TextLine(demo.Title ?? row.Title, 16, window.TextPrimary, FontWeights.SemiBold); heading.Margin = new Thickness(0, 0, 0, 12); panel.Children.Add(heading);
            if (demo.Options.Count > 1)
            {
                (int, string)[] options = [.. demo.Options.Select((option, i) => (i, option.Name))]; string title = Loc.T("演示哪一种", "Which to show");
                var (picker, show) = window.Segments(title, options, index => { Choose(index); Play(); });
                picker.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                // Names too long to stand side by side go into a list.
                if (picker.DesiredSize.Width > DemoStage.W) (picker, show) = window.DropDown(title, () => options, index => { Choose(index); Play(); });
                picker.HorizontalAlignment = HorizontalAlignment.Center; picker.Margin = new Thickness(0, 0, 0, 12); panel.Children.Add(picker); _pick = show;
            }
            panel.Children.Add(Stage);

            _caption = window.TextLine("", 14, window.TextPrimary, FontWeights.SemiBold); _caption.VerticalAlignment = VerticalAlignment.Center; _caption.TextTrimming = TextTrimming.CharacterEllipsis;
            AutomationProperties.SetLiveSetting(_caption, AutomationLiveSetting.Polite);
            var line = new DockPanel { Height = 24, Margin = new Thickness(0, 12, 0, 0) }; DockPanel.SetDock(_dots, Dock.Right); line.Children.Add(_dots); line.Children.Add(_caption); panel.Children.Add(line);
            // Every note takes its room, so the dialog keeps its size whichever choice is shown.
            var notes = new Grid { Margin = new Thickness(0, 4, 0, 0) };
            foreach (var option in demo.Options) { var note = window.TextLine(option.Note, 12.5, window.TextSecondary); note.TextWrapping = TextWrapping.Wrap; _notes.Add(note); notes.Children.Add(note); }
            panel.Children.Add(notes);

            Button Action(string text, Action click, string style)
            {
                var button = window.ActionButton(text, click); button.Style = (Style)window.FindResource(style); button.MinWidth = 84; button.Padding = new Thickness(14, 6, 14, 6);
                return button;
            }
            _play = Action("", PlayOrPause, "SettingsOutlineButton"); _play.MinWidth = 104;
            var shut = Action(Loc.T("关闭", "Close"), close, "SettingsOutlineButton"); shut.IsCancel = true;
            _use = Action(Loc.T("改为此项", "Use this"), () => { var value = _demo.Options[_option].Value; if (_row.Chosen is { } choose) choose(value); else _window.SetRow(_row, value); Refresh(); }, "SettingsPrimaryButton"); _use.Margin = new Thickness(8, 0, 0, 0);
            var right = new StackPanel { Orientation = Orientation.Horizontal }; right.Children.Add(shut); right.Children.Add(_use);
            var buttons = new DockPanel { Margin = new Thickness(0, 16, 0, 0), LastChildFill = false }; DockPanel.SetDock(right, Dock.Right); buttons.Children.Add(right); buttons.Children.Add(_play); panel.Children.Add(buttons);

            Frame = new Border { BorderThickness = new Thickness(1), Child = panel };
            Frame.SetResourceReference(Border.BorderBrushProperty, "SettingsBorder"); Frame.SetResourceReference(Border.BackgroundProperty, "SettingsSurface");
            int now = demo.Options.ToList().FindIndex(IsNow); Choose(now >= 0 ? now : demo.Start);
        }

        private bool IsNow(DemoOption option) => option.Now?.Invoke() ?? option.Value is not null && _row.Value is not null && RowValue.Same(_window.ValueOf(_row), option.Value);

        public void Choose(int option)
        {
            _option = option; _pick?.Invoke(option);
            var steps = _demo.Options[option].Steps; Stage.Load(steps); _dots.Children.Clear();
            for (int i = 0; steps.Count > 1 && i < steps.Count; i++)
            {
                int index = i;
                var dot = new Button { Style = (Style)_window.FindResource("SettingsGlyphButton"), Width = 20, Height = 20, Content = new Ellipse { Width = 7, Height = 7 }, ToolTip = steps[i].Caption };
                AutomationProperties.SetName(dot, Loc.T($"第 {i + 1} 步：{steps[i].Caption}", $"Step {i + 1}: {steps[i].Caption}"));
                dot.Click += (_, _) => Stage.Go(index); _dots.Children.Add(dot);
            }
            Refresh();
        }
        public void Play() => Stage.Play(0);
        private void PlayOrPause()
        {
            if (Stage.Playing) Stage.Pause();
            else Stage.Play(Stage.Index >= _demo.Options[_option].Steps.Count - 1 ? 0 : Stage.Index + 1);
        }

        private void Refresh()
        {
            var option = _demo.Options[_option]; _caption.Text = option.Steps[Stage.Index].Caption;
            for (int i = 0; i < _notes.Count; i++) _notes[i].Visibility = i == _option ? Visibility.Visible : Visibility.Hidden;
            for (int i = 0; i < _dots.Children.Count; i++) ((Ellipse)((Button)_dots.Children[i]).Content).SetResourceReference(Shape.FillProperty, i == Stage.Index ? "SettingsAccent" : "SettingsBorder");
            _play.Content = Stage.Playing ? Loc.T("暂停", "Pause") : Stage.Index == option.Steps.Count - 1 ? Loc.T("重新播放", "Play again") : Loc.T("播放", "Play");
            bool now = IsNow(option);
            _use.Visibility = _demo.Applies && _row.Value is not null && option.Value is not null ? Visibility.Visible : Visibility.Collapsed;
            _use.Content = now ? Loc.T("当前使用", "In use") : Loc.T("改为此项", "Use this"); _use.IsEnabled = !now && _window.Blocked(_row) is null;
        }
    }

    // ---- What the demonstrations are put together from ----
    private DemoFaces Faces => new(S, page => _pages[page].Icon);
    // Away from everything, near the middle of the desktop.
    private static readonly Point Aside = new(548, 226);

    // One choice for each value of the row, named as the row names it.
    private Demo Compare<T>(RowSpec row, IEnumerable<T> values, Func<T, string> note, Func<T, List<DemoStep>> steps)
        => new([.. values.Select(value => new DemoOption(value, WordsOf(row, value), note(value), steps(value)))]);
    private Demo OnOff(RowSpec row, string on, string off, Func<bool, List<DemoStep>> steps) => Compare(row, new[] { true, false }, value => value ? on : off, steps);

    // With "expand on: click", a click comes before whatever the pointer opens.
    private List<DemoStep> Opening(params DemoStep[] steps)
    {
        var all = new List<DemoStep>();
        foreach (var step in steps)
        {
            if (S.ClickToExpand && step.Island.Open && step.Keys is null && step.Pointer is { } at && all.LastOrDefault() is { Island.Open: false, Act: DemoAct.None } before)
                all.Add(before with { Caption = Loc.T("单击", "Click"), Pointer = at, Act = DemoAct.Click, Seconds = 0, Island = before.Island with { Light = null, Liquid = false, Pulse = false } });
            all.Add(step);
        }
        return all;
    }
    private string OpenKeys => Loc.T("展开快捷键", "Expand shortcut") + (new[] { S.ExpandHotkey, S.PinExpandHotkey }.FirstOrDefault(keys => keys.Length > 0) is { } saved ? "  " + HotkeyDisplay(saved, true) : "");
    private static string StyleWord(CompactStyle style) => style switch { CompactStyle.Capsule => Loc.T("胶囊", "capsule"), CompactStyle.Line => Loc.T("指示条", "indicator"), _ => Loc.T("刘海", "notch") };
    private static DemoWindow Document => new(DemoWindowKind.Document, Loc.T("文档", "Document"), DemoWindow.Usual);
}
