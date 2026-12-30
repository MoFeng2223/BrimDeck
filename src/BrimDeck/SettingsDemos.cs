using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Interop;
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
        ["lineOpens"] = (_, row) => LineOpensDemo(row), ["anchor"] = (_, row) => AnchorDemo(row), ["capsuleTop"] = (_, _) => CapsuleTopDemo(),
        ["way"] = (_, row) => WayDemo(row), ["place"] = (_, row) => PlaceDemo(row), ["segment"] = (_, row) => SegmentDemo(row), ["wheel"] = (_, row) => WheelDemo(row),
        ["grip"] = (_, row) => GripDemo(row), ["handles"] = (_, row) => HandlesDemo(row), ["autoWidth"] = AutoWidthDemo, ["fit"] = (_, row) => FitDemo(row),
        ["avoid"] = AvoidDemo, ["behind"] = (_, row) => BehindDemo(row), ["pointer"] = (_, row) => PointerDemo(row), ["idle"] = (_, row) => IdleDemo(row), ["topmost"] = (_, row) => TopmostDemo(row), ["force"] = (_, row) => ForceDemo(row), ["raise"] = (_, _) => RaiseDemo(), ["through"] = (_, row) => ThroughDemo(row),
        ["ring"] = (_, row) => RingDemo(row), ["left"] = (_, row) => RemainingDemo(row), ["level"] = (_, _) => LevelDemo(), ["eq"] = (_, row) => EqualizerDemo(row), ["karaoke"] = (_, row) => KaraokeDemo(row), ["track"] = (_, row) => TrackDemo(row), ["drag"] = (_, row) => DragOutDemo(row),
        ["levels"] = (_, _) => LevelsDemo(), ["motion"] = (_, row) => MotionDemo(row), ["hover"] = (_, row) => NoticeHoverDemo(row), ["opens"] = (_, row) => NoticeOpensDemo(row), ["popup"] = (_, row) => PopupDemo(row)
    };

    // Those shown from beside a section's title (SectionSpec.Demo), which are about no row.
    private Dictionary<string, Func<Demo>>? _sectionDemos;
    private Dictionary<string, Func<Demo>> SectionDemos => _sectionDemos ??= new()
    {
        ["layout"] = LayoutDemo
    };

    // row: the row it is about; null for a section's.
    private void OpenDemo(string name, string? argument, RowSpec? row)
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
        dialog.Closed += (_, _) => view.Stop();
        dialog.ShowModal();
    }

    // The dialog's content, apart from its window so that the rendering of it for checking can draw it. wide: the stage's width, for
    // that rendering; 0 for what the screen has room for.
    private DemoDialog? ViewDemo(string name, string? argument, RowSpec? row, Action close, double wide = 0)
    {
        Func<Demo>? make = row is null ? SectionDemos.GetValueOrDefault(name) : Demos.TryGetValue(name, out var ofRow) ? () => ofRow(argument, row) : null;
        if (make is null) return null;
        using (OwnFonts()) return new DemoDialog(this, make(), row, close, wide);
    }

    // One choice at a time, chosen above the stage.
    private sealed class DemoDialog
    {
        private readonly SettingsWindow _window;
        private readonly Demo _demo;
        // Null where the demonstration is a section's.
        private readonly RowSpec? _row;
        private readonly StackPanel _dots = new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Top, Height = 20, Margin = new Thickness(12, 13, -6, 5) };
        private readonly TextBlock _caption;
        private readonly List<TextBlock> _notes = [];
        private readonly Button _play, _use;
        // Why the setting cannot be changed now, in the place of the button that would; or what the panel needs before it does what is shown.
        private readonly TextBlock _reason;
        private readonly Action<object?>? _pick;
        private int _option;
        public DemoStage Stage { get; }
        public FrameworkElement Frame { get; }

        public DemoDialog(SettingsWindow window, Demo demo, RowSpec? row, Action close, double wide)
        {
            (_window, _demo, _row) = (window, demo, row);
            if (wide <= 0) wide = Room(window, demo);
            var body = new StackPanel { Width = wide };
            _play = Action("", PlayOrPause, "SettingsOutlineButton"); _play.MinWidth = 104;
            var foot = new DockPanel { Margin = new Thickness(0, 16, 0, 0), LastChildFill = false };
            if (demo.Options.Count > 1)
            {
                (int, string)[] options = [.. demo.Options.Select((option, i) => (i, option.Name))]; string title = Loc.T("演示哪一种", "Which to show");
                var (picker, show) = window.Segments(title, options, index => { Choose(index); Play(); });
                picker.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                // Names too long to stand side by side go into a list.
                if (picker.DesiredSize.Width > wide) (picker, show) = window.DropDown(title, () => options, index => { Choose(index); Play(); });
                picker.HorizontalAlignment = HorizontalAlignment.Center; picker.Margin = new Thickness(0, 0, 0, 12); body.Children.Add(picker); _pick = show;
            }
            Stage = new DemoStage(wide, demo.Tall); body.Children.Add(Stage);
            _caption = window.TextLine("", 14, window.TextPrimary, FontWeights.SemiBold); _caption.VerticalAlignment = VerticalAlignment.Top; _caption.TextWrapping = TextWrapping.Wrap; _caption.TextTrimming = TextTrimming.CharacterEllipsis; _caption.Margin = new Thickness(0, 13, 0, 5);
            // On a small screen the longest words take a second line, whose room is there throughout, so the dialog keeps its size.
            _caption.Height = Math.Max(20, demo.Options.Max(option => option.Steps.Max(step => Tall(step.Caption, wide - 6 - (option.Steps.Count > 1 ? 20 * option.Steps.Count : 0)))));
            AutomationProperties.SetLiveSetting(_caption, AutomationLiveSetting.Polite);
            var line = new DockPanel(); DockPanel.SetDock(_dots, Dock.Right); line.Children.Add(_dots); line.Children.Add(_caption); body.Children.Add(line);
            // Every note takes its room, so the dialog keeps its size whichever choice is shown.
            var notes = new Grid();
            foreach (var option in demo.Options) { var note = window.TextLine(option.Note, 12.5, window.TextSecondary); note.TextWrapping = TextWrapping.Wrap; _notes.Add(note); notes.Children.Add(note); }
            body.Children.Add(notes);
            // Sets the choice shown.
            _use = Action("", () => { if (_row is null) return; _window.Choose(_row, _demo.Options[_option].Value); Refresh(); }, "SettingsPrimaryButton"); DockPanel.SetDock(_use, Dock.Right); foot.Children.Add(_use);
            foot.Children.Add(_play); body.Children.Add(foot);
            _reason = window.TextLine("", 12.5, window.TextSecondary); _reason.TextWrapping = TextWrapping.Wrap; _reason.TextAlignment = TextAlignment.Right; _reason.VerticalAlignment = VerticalAlignment.Center; _reason.Margin = new Thickness(20, 0, 0, 0);
            foot.LastChildFill = true; DockPanel.SetDock(_play, Dock.Left); foot.Children.Add(_reason);
            Stage.Changed += Refresh;
            Frame = window.SyncDialogFrame(demo.Title ?? row?.Title ?? "", body, close);
            int now = demo.Options.ToList().FindIndex(IsNow); Choose(now >= 0 ? now : demo.Start);

            double Tall(string words, double room)
            {
                var line = window.TextLine(words, 14, window.TextPrimary, FontWeights.SemiBold); line.TextWrapping = TextWrapping.Wrap; line.Measure(new Size(room, double.PositiveInfinity)); return Math.Ceiling(line.DesiredSize.Height);
            }
            Button Action(string text, Action click, string style)
            {
                var button = window.ActionButton(text, click); button.Style = (Style)window.FindResource(style); button.MinWidth = 84; button.Padding = new Thickness(14, 6, 14, 6);
                return button;
            }
        }

        // As wide as leaves room on the screen for the rest of the dialog.
        private static double Room(SettingsWindow window, Demo demo)
        {
            const double around = 280;
            if (new WindowInteropHelper(window).Handle == IntPtr.Zero) return DemoStage.Widest;
            var middle = window.PointToScreen(new Point(window.ActualWidth / 2, window.ActualHeight / 2)); var dpi = VisualTreeHelper.GetDpi(window); var room = Native.WindowsHost.WorkAreaAt(middle);
            double high = (room.Height / dpi.DpiScaleY - around) * DemoStage.W / DemoStage.H / demo.Tall;
            return Math.Round(Math.Clamp(Math.Min(room.Width / dpi.DpiScaleX - 80, high), 480, DemoStage.Widest));
        }

        private bool IsNow(DemoOption option) => option.Now?.Invoke() ?? option.Value is not null && _row?.Value is not null && RowValue.Same(_window.ValueOf(_row), option.Value);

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
        public void Stop() => Stage.Stop();
        private void PlayOrPause()
        {
            if (Stage.Playing) Stage.Pause(); else if (Stage.Paused) Stage.Resume(); else Stage.Play(Stage.Index >= _demo.Options[_option].Steps.Count - 1 ? 0 : Stage.Index + 1);
        }
        // For the rendering of it for checking: a moment of a step, with what the dialog says about it.
        internal void Show(int step, double t) { Stage.Show(step, t); Refresh(); }

        private void Refresh()
        {
            var shown = _demo.Options[_option]; bool now = IsNow(shown);
            _caption.Text = shown.Steps[Stage.Index].Caption;
            for (int i = 0; i < _notes.Count; i++) _notes[i].Visibility = i == _option ? Visibility.Visible : Visibility.Hidden;
            for (int i = 0; i < _dots.Children.Count; i++) ((Ellipse)((Button)_dots.Children[i]).Content).SetResourceReference(Shape.FillProperty, i == Stage.Index ? "SettingsAccent" : "SettingsBorder");
            _play.Content = Stage.Playing ? Loc.T("暂停", "Pause") : !Stage.Paused && Stage.Index == shown.Steps.Count - 1 ? Loc.T("重新播放", "Play again") : Loc.T("播放", "Play");
            var blocked = shown.Need is { } need && !need.Met(_window.S) ? _window.First(need) : _demo.Applies && _row is not null ? _window.Blocked(_row) : null;
            _reason.Text = blocked is null ? "" : _window.ReasonOf(blocked).Text;
            _use.Visibility = _demo.Applies && _row?.Value is not null && shown.Value is not null ? Visibility.Visible : Visibility.Collapsed;
            _use.Content = now ? Loc.T("当前使用", "In use") : Loc.T("改为此项", "Use this"); _use.IsEnabled = !now && blocked is null;
            // The reason keeps clear of the button beside it.
            _reason.Margin = new Thickness(20, 0, _use.Visibility == Visibility.Visible ? 12 : 0, 0);
        }
    }

    // ---- What the demonstrations are put together from ----
    // The island at rest and the panel, as BrimDeck shows them when it is new.
    private static DemoFace Usual => DemoFace.Picture("notch");
    private static DemoFace UsualCapsule => DemoFace.Picture("capsule");
    private static DemoFace UsualPanel => DemoFace.Picture("usage");
    // Away from everything, near the middle of the desktop.
    private static readonly Point Aside = new(840, 400);

    // One choice for each value of the row, named as the row names it.
    private Demo Compare<T>(RowSpec row, IEnumerable<T> values, Func<T, string> note, Func<T, List<DemoStep>> steps)
        => new([.. values.Select(value => new DemoOption(value, WordsOf(row, value), note(value), steps(value)))]);
    private Demo OnOff(RowSpec row, string on, string off, Func<bool, List<DemoStep>> steps) => Compare(row, new[] { true, false }, value => value ? on : off, steps);
}
