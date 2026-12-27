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
        dialog.Closed += (_, _) => view.Stop();
        dialog.ShowModal();
    }

    // The dialog's content, apart from its window so that the rendering of it for checking can draw it.
    private DemoDialog? ViewDemo(string name, string? argument, RowSpec row, Action close)
    {
        if (!Demos.TryGetValue(name, out var make)) return null;
        using (OwnFonts()) return new DemoDialog(this, make(argument, row), row, close);
    }

    // One choice at a time, chosen above the stage, or both beside each other (Demo.Beside), each on a stage of its own and played
    // together.
    private sealed class DemoDialog
    {
        private readonly SettingsWindow _window;
        private readonly Demo _demo;
        private readonly RowSpec _row;
        private readonly StackPanel _dots = new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Height = 20, Margin = new Thickness(12, 13, -6, 5) };
        private readonly List<DemoStage> _stages = [];
        private readonly List<TextBlock> _captions = [], _notes = [];
        private readonly List<(Button Button, int Option)> _uses = [];
        private readonly Button _play;
        // Why the setting cannot be changed now, in the place of the buttons that would.
        private readonly TextBlock _reason;
        private readonly Action<object?>? _pick;
        private int _option;
        public DemoStage Stage => _stages[0];
        public bool Beside => _demo.Beside;
        public FrameworkElement Frame { get; }

        public DemoDialog(SettingsWindow window, Demo demo, RowSpec row, Action close)
        {
            (_window, _demo, _row) = (window, demo, row);
            const double between = 20; double wide = Room(window, demo), each = demo.Beside ? Math.Floor((wide - between) / 2) : wide;
            var body = new StackPanel { Width = demo.Beside ? each * 2 + between : wide };
            _play = Action("", PlayOrPause, "SettingsOutlineButton"); _play.MinWidth = 104;
            var foot = new DockPanel { Margin = new Thickness(0, 16, 0, 0), LastChildFill = false };
            if (demo.Beside)
            {
                var both = new Grid();
                for (int i = 0; i < demo.Options.Count; i++)
                {
                    var one = new StackPanel { Width = each, HorizontalAlignment = i == 0 ? HorizontalAlignment.Left : HorizontalAlignment.Right };
                    var name = window.TextLine(demo.Options[i].Name, 13.5, window.TextPrimary, FontWeights.SemiBold); name.HorizontalAlignment = HorizontalAlignment.Center; name.Margin = new Thickness(0, 0, 0, 10); one.Children.Add(name);
                    one.Children.Add(AddStage(each)); one.Children.Add(AddCaption()); one.Children.Add(AddNote(i));
                    var use = AddUse(i); use.HorizontalAlignment = HorizontalAlignment.Left; use.Margin = new Thickness(0, 12, 0, 0); one.Children.Add(use); both.Children.Add(one);
                    _stages[i].Load(demo.Options[i].Steps);
                }
                body.Children.Add(both);
            }
            else
            {
                if (demo.Options.Count > 1)
                {
                    (int, string)[] options = [.. demo.Options.Select((option, i) => (i, option.Name))]; string title = Loc.T("演示哪一种", "Which to show");
                    var (picker, show) = window.Segments(title, options, index => { Choose(index); Play(); });
                    picker.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                    // Names too long to stand side by side go into a list.
                    if (picker.DesiredSize.Width > wide) (picker, show) = window.DropDown(title, () => options, index => { Choose(index); Play(); });
                    picker.HorizontalAlignment = HorizontalAlignment.Center; picker.Margin = new Thickness(0, 0, 0, 12); body.Children.Add(picker); _pick = show;
                }
                body.Children.Add(AddStage(wide));
                var line = new DockPanel(); DockPanel.SetDock(_dots, Dock.Right); line.Children.Add(_dots); line.Children.Add(AddCaption()); body.Children.Add(line);
                // Every note takes its room, so the dialog keeps its size whichever choice is shown.
                var notes = new Grid(); for (int i = 0; i < demo.Options.Count; i++) notes.Children.Add(AddNote(i)); body.Children.Add(notes);
                var use = AddUse(-1); DockPanel.SetDock(use, Dock.Right); foot.Children.Add(use);
            }
            foot.Children.Add(_play); body.Children.Add(foot);
            _reason = window.TextLine("", 12.5, window.TextSecondary); _reason.TextWrapping = TextWrapping.Wrap; _reason.TextAlignment = TextAlignment.Right; _reason.VerticalAlignment = VerticalAlignment.Center; _reason.Margin = new Thickness(20, 0, 0, 0);
            foot.LastChildFill = true; DockPanel.SetDock(_play, Dock.Left); foot.Children.Add(_reason);
            Stage.Changed += Refresh;
            Frame = window.SyncDialogFrame(demo.Title ?? row.Title, body, close);
            int now = demo.Options.ToList().FindIndex(IsNow); if (demo.Beside) Refresh(); else Choose(now >= 0 ? now : demo.Start);

            Button Action(string text, Action click, string style)
            {
                var button = window.ActionButton(text, click); button.Style = (Style)window.FindResource(style); button.MinWidth = 84; button.Padding = new Thickness(14, 6, 14, 6);
                return button;
            }
            DemoStage AddStage(double width) { var stage = new DemoStage(width, demo.Tall); _stages.Add(stage); return stage; }
            TextBlock AddCaption()
            {
                var caption = window.TextLine("", 14, window.TextPrimary, FontWeights.SemiBold); caption.VerticalAlignment = VerticalAlignment.Center; caption.TextTrimming = TextTrimming.CharacterEllipsis; caption.Height = 20; caption.Margin = new Thickness(0, 13, 0, 5);
                // Both sides say the same: it is read once.
                if (_captions.Count == 0) AutomationProperties.SetLiveSetting(caption, AutomationLiveSetting.Polite);
                _captions.Add(caption); return caption;
            }
            TextBlock AddNote(int option) { var note = window.TextLine(demo.Options[option].Note, 12.5, window.TextSecondary); note.TextWrapping = TextWrapping.Wrap; _notes.Add(note); return note; }
            // option: the one it sets, -1 for the one shown.
            Button AddUse(int option)
            {
                var button = Action("", () => { var value = _demo.Options[option < 0 ? _option : option].Value; _window.Choose(_row, value); Refresh(); }, "SettingsPrimaryButton");
                _uses.Add((button, option)); return button;
            }
        }

        // As wide as leaves room on the screen for the rest of the dialog.
        private static double Room(SettingsWindow window, Demo demo)
        {
            bool beside = demo.Beside;
            double around = beside ? 330 : 280, widest = beside ? 1020 : DemoStage.Widest;
            if (new WindowInteropHelper(window).Handle == IntPtr.Zero) return widest;
            var middle = window.PointToScreen(new Point(window.ActualWidth / 2, window.ActualHeight / 2)); var dpi = VisualTreeHelper.GetDpi(window); var room = Native.WindowsHost.WorkAreaAt(middle);
            double high = (room.Height / dpi.DpiScaleY - around) * DemoStage.W / DemoStage.H / demo.Tall * (beside ? 2 : 1);
            return Math.Round(Math.Clamp(Math.Min(room.Width / dpi.DpiScaleX - 80, high), 480, widest));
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
        public void Play() { foreach (var stage in _stages) stage.Play(0); }
        public void Stop() { foreach (var stage in _stages) stage.Stop(); }
        private void PlayOrPause()
        {
            bool playing = Stage.Playing, paused = Stage.Paused; int next = Stage.Index >= _demo.Options[_option].Steps.Count - 1 ? 0 : Stage.Index + 1;
            foreach (var stage in _stages) if (playing) stage.Pause(); else if (paused) stage.Resume(); else stage.Play(next);
        }
        // For the rendering of it for checking: a moment of a step, with what the dialog says about it.
        internal void Show(int step, double t) { foreach (var stage in _stages) stage.Show(step, t); Refresh(); }

        private void Refresh()
        {
            foreach (var (caption, i) in _captions.Select((caption, i) => (caption, i))) caption.Text = _demo.Options[_demo.Beside ? i : _option].Steps[Stage.Index].Caption;
            if (!_demo.Beside) for (int i = 0; i < _notes.Count; i++) _notes[i].Visibility = i == _option ? Visibility.Visible : Visibility.Hidden;
            for (int i = 0; i < _dots.Children.Count; i++) ((Ellipse)((Button)_dots.Children[i]).Content).SetResourceReference(Shape.FillProperty, i == Stage.Index ? "SettingsAccent" : "SettingsBorder");
            _play.Content = Stage.Playing ? Loc.T("暂停", "Pause") : !Stage.Paused && Stage.Index == _demo.Options[_option].Steps.Count - 1 ? Loc.T("重新播放", "Play again") : Loc.T("播放", "Play");
            var blocked = _demo.Applies ? _window.Blocked(_row) : null; _reason.Text = blocked is null ? "" : _window.ReasonOf(blocked).Text;
            foreach (var (button, option) in _uses)
            {
                var shown = _demo.Options[option < 0 ? _option : option]; bool now = IsNow(shown);
                button.Visibility = _demo.Applies && _row.Value is not null && shown.Value is not null ? Visibility.Visible : Visibility.Collapsed;
                button.Content = now ? Loc.T("当前使用", "In use") : Loc.T("改为此项", "Use this"); button.IsEnabled = !now && blocked is null;
                AutomationProperties.SetName(button, option < 0 ? "" : $"{button.Content}: {shown.Name}");
            }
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
