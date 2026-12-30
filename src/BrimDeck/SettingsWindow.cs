using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Shell;
using System.Windows.Threading;
using Microsoft.Win32;
using BrimDeck.Core;

namespace BrimDeck;

public sealed partial class SettingsWindow : Window, IKeepsAppFonts
{
    protected override System.Windows.Automation.Peers.AutomationPeer OnCreateAutomationPeer() => new TitledWindowPeer(this);
    private SettingsPalette _palette = new(false);
    private string Surface => _palette.Surface;
    private string Sidebar => _palette.Sidebar;
    private string Divider => _palette.Divider;
    private string Inset => _palette.Inset;
    private string TextPrimary => _palette.Primary;
    private string TextSecondary => _palette.Secondary;
    private string TextTertiary => _palette.Tertiary;
    private readonly App _app;
    private readonly StackPanel _navigation = new();
    private StackPanel _content = new();
    private readonly TextBlock _status = new BrowserLabel() { Visibility = Visibility.Collapsed, TextWrapping = TextWrapping.Wrap };
    private ScrollViewer _scroll = null!;
    private bool _preview;
    public FrameworkElement RootVisual { get; private set; } = null!;
    private DeckSettings S => _app.Settings;
    private event Action? PaletteChanged;


    public static string StyleName(CompactStyle style) => style switch { CompactStyle.Notch => Loc.T("刘海", "Notch"), CompactStyle.Capsule => Loc.T("胶囊", "Capsule"), _ => Loc.T("指示条", "Indicator") };
    public static string BehaviorName(WindowBehavior behavior) => behavior switch { WindowBehavior.Normal => Loc.T("保持原有样式", "Keep style"), WindowBehavior.PassThrough => Loc.T("开启鼠标穿透", "Pass-through"),
        WindowBehavior.Line => Loc.T("显示为指示条", "As indicator"), _ => Loc.T("隐藏", "Hide") };
    public static string BehaviorName(IdleBehavior behavior) => behavior switch { IdleBehavior.Normal => BehaviorName(WindowBehavior.Normal), IdleBehavior.Fade => Loc.T("变透明", "Fade"),
        IdleBehavior.Line => BehaviorName(WindowBehavior.Line), _ => BehaviorName(WindowBehavior.Hide) };

    private const double DefaultWidth = 1040, DefaultHeight = 780;
    // The minimum size is 840 x 640, reduced where the screen's work area (less a 24 margin) is smaller. Returns the
    // largest size that fits.
    private (double Width, double Height) FitMinimumSize(Rect work, double scale)
    {
        double fitWidth = work.Width / scale - 24, fitHeight = work.Height / scale - 24;
        MinWidth = Math.Min(840, fitWidth); MinHeight = Math.Min(640, fitHeight);
        return (fitWidth, fitHeight);
    }
    // Keeps the size to open with next time: the normal size, also when the window is maximized or minimized.
    internal void RememberSize()
    {
        var size = WindowState == WindowState.Normal ? new Size(ActualWidth, ActualHeight) : RestoreBounds.Size;
        if (size.IsEmpty || size.Width <= 0 || size.Height <= 0) return;
        bool maximized = WindowState == WindowState.Maximized;
        if (S.SettingsWindowWidth == size.Width && S.SettingsWindowHeight == size.Height && S.SettingsWindowMaximized == maximized) return;
        Change(s => { s.SettingsWindowWidth = size.Width; s.SettingsWindowHeight = size.Height; s.SettingsWindowMaximized = maximized; });
    }
    // Before BrimDeck exits: a window open over this one saves as it closes, a field as it loses the keyboard, and the page what goes to
    // the disk by itself.
    internal Task CommitTyped()
    {
        foreach (var open in OwnedWindows.OfType<Window>().ToList()) open.Close();
        if (IsKeyboardFocusWithin) Keyboard.ClearFocus();
        return _sub?.Commit?.Invoke() ?? Task.CompletedTask;
    }
    public SettingsWindow(App app)
    {
        _app = app;
        Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("/BrimDeck;component/SettingsResources.xaml", UriKind.Relative) });
        using (OwnFonts()) Fonts.Publish(Resources);
        Style =(Style)FindResource(typeof(Window));
        // Sizes are DIPs, so the window looks the same at any scale factor. The default fits the page layout (the content
        // column is at most 840 wide); the last closed size replaces it. Either is fitted to the work area of the screen
        // the window opens on, which CenterScreen takes as the one under the mouse pointer.
        var (_, work, scale) = Native.WindowsHost.CursorScreen();
        var (fitWidth, fitHeight) = FitMinimumSize(work, scale);
        Width = Math.Clamp(S.SettingsWindowWidth ?? DefaultWidth, MinWidth, fitWidth);
        Height = Math.Clamp(S.SettingsWindowHeight ?? DefaultHeight, MinHeight, fitHeight);
        // Dragged to a smaller screen, such as a portrait one, the window must still be able to shrink to fit it.
        IntPtr monitor = IntPtr.Zero;
        void ScreenMaybeChanged()
        {
            if (PresentationSource.FromVisual(this) is null) return;
            var screen = Native.WindowsHost.WindowScreen(this);
            if (screen.Monitor == monitor) return;
            monitor = screen.Monitor; FitMinimumSize(screen.Work, screen.Scale);
        }
        SourceInitialized += (_, _) => ScreenMaybeChanged();
        LocationChanged += (_, _) => ScreenMaybeChanged();
        // WPF also raises DpiChanged with equal old and new values after a move; only a real change needs the sizes again.
        DpiChanged += (_, e) => { if (e.OldDpi.DpiScaleX == e.NewDpi.DpiScaleX) return; monitor = IntPtr.Zero; ScreenMaybeChanged(); };
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        if (S.SettingsWindowMaximized) WindowState = WindowState.Maximized;
        Closing += (_, _) => { if (!_app.Exiting) RememberSize(); };
        // Text keeps WPF's default layout (Ideal), as the panel's does. Laid out on whole pixels (Display), the strokes of one
        // character came out uneven and the gaps between characters unequal at 150% and above (issue #249).
        UseLayoutRounding = true; SnapsToDevicePixels = true;
        Native.SettingsChrome.Apply(this);
        SourceInitialized += (_, _) => Native.SettingsChrome.SetTheme(this, _palette.Dark);
        SystemEvents.UserPreferenceChanged += SystemThemeChanged;
        Deactivated += (_, _) => { EndAppDrag(false); QueuePreviewDismissal(); };
        // Back from PawnIO's installer or uninstaller: the enhanced sensors page shows what changed.
        Activated += (_, _) => _refreshSensors?.Invoke();
        SensorOperationChanged += RefreshSensorSettings; AgentsChanged += AgentsKnown; _app.AgentSeen += AgentReported; LoginChanged += LoginReported; SettingsSorting.Ended += DragEnded;
        Closed += (_, _) => { CloseHits(); SensorOperationChanged -= RefreshSensorSettings; AgentsChanged -= AgentsKnown; _app.AgentSeen -= AgentReported; LoginChanged -= LoginReported; SettingsSorting.Ended -= DragEnded; };
        // The letters that stand for applications without an icon, on several pages.
        Loaded += (_, _) => Task.Run(NoticeLetter.Warm);
        PreviewMouseDown += (_, e) => DismissPreviewOutsideControl(e.OriginalSource);
        AttachCaptionPress();
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape && _appDrag is not null) { EndAppDrag(false); e.Handled = true; } };
        ReleaseFocusOnEmptyClick(this, () => RootVisual);
        AttachShellInput();
        // Moving focus scrolls the control just into view; a little more keeps its focus outline visible at the edges.
        bool widening = false;
        _host.AddHandler(RequestBringIntoViewEvent, new RequestBringIntoViewEventHandler((_, e) =>
        {
            if (widening || !e.TargetRect.IsEmpty || e.TargetObject is not FrameworkElement target || !_content.IsAncestorOf(target)) return;
            e.Handled = true; widening = true;
            try { target.BringIntoView(new Rect(-6, -6, target.ActualWidth + 12, target.ActualHeight + 12)); }
            finally { widening = false; }
        }));
        _app.Prices.Changed += PricesChanged;
        _app.Updates.Changed += UpdatesChanged;
        Native.SensorGuard.Changed += SensorStopsChanged;
        SizeChanged += (_, _) => FitPriceTable();
        Closed += (_, _) => { LeavePage(); ForgetToast(); WatchThemeFolder(false); EndAppDrag(false, false); _updateOpenGeneration++; _app.Updates.Changed -= UpdatesChanged; Native.SensorGuard.Changed -= SensorStopsChanged; SystemEvents.UserPreferenceChanged -= SystemThemeChanged; _app.Prices.Changed -= PricesChanged; if (!_app.Exiting) { _app.PreviewDeck.Preview(false); _app.FlushSettings(); } };
        StateChanged += (_, _) =>
        {
            UpdateCaption();
            if (WindowState == WindowState.Minimized) { _preview = false; _app.PreviewDeck.Preview(false); }
        };
        RebuildTheme();
    }

    private Button? _maximize;
    private void UpdateCaption()
    {
        // A maximized window has no outline, as in Windows' own windows; it would draw a line along the screen's edges.
        if (RootVisual is Border frame) frame.BorderThickness = new Thickness(WindowState == WindowState.Maximized ? 0 : 1);
        if (_maximize is null) return;
        _maximize.Content = CaptionIcon(WindowState == WindowState.Maximized ? "restore" : "maximize");
        _maximize.ToolTip = WindowState == WindowState.Maximized ? Loc.T("还原", "Restore") : Loc.T("最大化", "Maximize");
        AutomationProperties.SetName(_maximize, (string)_maximize.ToolTip);
    }
    private void SystemThemeChanged(object sender, UserPreferenceChangedEventArgs e)
    {
        if (!Dispatcher.HasShutdownStarted) Dispatcher.BeginInvoke(() =>
        { if (IsLoaded && S.Theme == SettingsTheme.System && SettingsPalette.IsDark(S.Theme) != _palette.Dark) RebuildTheme(); });
    }
    private void PricesChanged()
    { if (!Dispatcher.HasShutdownStarted) Dispatcher.BeginInvoke(() => { if (IsLoaded) RefreshPriceRows(); }); }
    // The window keeps the app's own fonts whatever interface font the user chose (Fonts.Plain), unless the user asked for it to follow
    // the chosen one (DeckSettings.SettingsFollowsFont). The font row keeps them either way (AppearanceSection), so a font that is
    // hard to read can be changed back. Fonts.Use leaves this window alone (IKeepsAppFonts); a change of font or of the switch rebuilds it.
    private IDisposable? OwnFonts() => S.SettingsFollowsFont ? null : Fonts.Plain();
    // The family for what this window builds or draws outside a rebuild (a dialog, a popup, a tick label).
    internal FontFamily SettingsFont(UiFontRole role) => S.SettingsFollowsFont && !Fonts.IsPlain ? Fonts.Of(role) : Fonts.PlainOf(role);

    // Clicking anything that is not a control takes focus off a text field, as elsewhere in Windows (EmptyClickFocus).
    private static void ReleaseFocusOnEmptyClick(Window window, Func<UIElement> holder) => EmptyClickFocus.Attach(window, holder);
    private StackPanel Brand(double size, Thickness margin)
    {
        var brand = new StackPanel { Margin = margin, VerticalAlignment = VerticalAlignment.Center };
        // The wordmark carries the application icon's status dot at its top right: 7 px at the 24 px size, centred on the cap line,
        // 4 px clear of the final letter. The brim line underneath stays.
        var name = Wordmark(size);
        double dot = Math.Round(size * .3), gap = Math.Round(size * .17);
        name.Margin = new Thickness(0, 0, dot + gap, 0);
        var mark = new Grid { HorizontalAlignment = HorizontalAlignment.Left };
        mark.Children.Add(name);
        mark.Children.Add(new Ellipse { Width = dot, Height = dot, Fill = UI.Brush("#E5A385"), HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, Math.Round(size * .12), 0, 0), IsHitTestVisible = false });
        brand.Children.Add(mark);
        brand.Children.Add(new Border { Width = 30, Height = 1, Margin = new Thickness(1,7,0,0), HorizontalAlignment = HorizontalAlignment.Left,
            Background = new LinearGradientBrush((Color)ColorConverter.ConvertFromString(TextTertiary), Colors.Transparent, 0) });
        return brand;
    }
    // The product name on one line: a heavier "Brim" followed by a light "Deck".
    private TextBlock Wordmark(double size)
    {
        var name = new BrowserLabel { FontFamily = SettingsFont(UiFontRole.Text), FontSize = size, Foreground = UI.Brush(TextPrimary) };
        name.Inlines.Add(new Run("Brim") { FontWeight = FontWeights.SemiBold });
        name.Inlines.Add(new Run("Deck") { FontWeight = FontWeights.Light, Foreground = UI.Brush(_palette.Dark ? "#C5C5CB" : "#565661") });
        AutomationProperties.SetName(name, "BrimDeck"); return name;
    }
    private TextBlock TextLine(string text, double size = 13, string? color = null, FontWeight? weight = null)
    {
        color ??= TextPrimary;
        var block = UI.Line(text, size, color, weight); block.FontFamily = SettingsFont(UiFontRole.Panel);
        string? resource = color == TextPrimary ? "SettingsTextPrimary" : color == TextSecondary ? "SettingsTextSecondary" :
            color is "#F0A6AA" or "#B12E3A" ? "SettingsError" : null;
        if (resource is not null) block.SetResourceReference(TextBlock.ForegroundProperty, resource);
        return block;
    }
    // The settings were written, or could not be. A save that succeeds takes back only what a failed one said.
    private bool _saysUnsaved;
    internal void SettingsSaved(string? problem)
    {
        if (problem is not null) { SaveStatus(problem, true); _saysUnsaved = true; } else if (_saysUnsaved) SaveStatus("");
    }
    public void SaveStatus(string message, bool error = false)
    { _saysUnsaved = false; _status.Text = error ? message : ""; _status.Foreground = UI.Brush(_palette.Dark ? "#F0A6AA" : "#B12E3A"); _status.Visibility = error ? Visibility.Visible : Visibility.Collapsed; }

    private Button ActionButton(string text, Action action, bool primary = false)
    {
        var button = new Button { Content = text, Style = (Style)FindResource(primary ? "SettingsPrimaryButton" : "SettingsButton") };
        button.Click += (_, _) => action(); return button;
    }

    private Button WindowButton(string glyph, string label, Action action, bool close = false)
    {
        var button = ActionButton("", action); button.Content = CaptionIcon(glyph); button.Width = 42; button.Height = 32;
        button.Padding = new Thickness(0); button.Margin = new Thickness(1, 0, 0, 0); button.ToolTip = label;
        if (close) button.Style = (Style)FindResource("SettingsCloseButton");
        WindowChrome.SetIsHitTestVisibleInChrome(button, true); AutomationProperties.SetName(button, label); return button;
    }
    private Path CaptionIcon(string kind)
    {
        var data = kind switch { "minimize" => "M 1,6 L 11,6", "maximize" => "M 1,1 L 11,1 L 11,11 L 1,11 Z",
            "restore" => "M 4,1 L 11,1 L 11,8 M 1,4 L 8,4 L 8,11 L 1,11 Z", _ => "M 1,1 L 11,11 M 11,1 L 1,11" };
        var path = Stroke(data,12,12,TextSecondary);
        path.SetBinding(Shape.StrokeProperty, new System.Windows.Data.Binding("Foreground") { RelativeSource = new System.Windows.Data.RelativeSource(System.Windows.Data.RelativeSourceMode.FindAncestor, typeof(Button), 1) });
        return path;
    }

    // Small vector icons drawn with strokes, independent of icon font availability.
    // scale: a mark drawn for another size than this one, its lines as much thinner or thicker.
    private static Path Stroke(string data, double width, double height, string color, double scale = 1) => new()
    {
        Data = Middled(Scaled(Geometry.Parse(data), scale), height), Width = width, Height = height, Stroke = UI.Brush(color), StrokeThickness = 1.4 * scale,
        StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round,
        Stretch = Stretch.None, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center,
        // On the middle of its place exactly: moved to a whole pixel it stood up to half a pixel beside it, on another side at each scale.
        UseLayoutRounding = false, SnapsToDevicePixels = false
    };

    // The mark in the middle of its place from top to bottom, however it was drawn there.
    internal static Geometry Middled(Geometry mark, double height)
    {
        var bounds = mark.Bounds; double off = height / 2 - (bounds.Top + bounds.Bottom) / 2;
        if (bounds.IsEmpty || Math.Abs(off) < .005) return mark;
        var placed = mark.Transform?.Value ?? Matrix.Identity; placed.Translate(0, off);
        mark = mark.Clone(); mark.Transform = new MatrixTransform(placed); mark.Freeze(); return mark;
    }
    internal static Geometry Scaled(Geometry mark, double scale)
    {
        if (scale == 1) return mark;
        mark = mark.Clone(); mark.Transform = new ScaleTransform(scale, scale); mark.Freeze(); return mark;
    }

    // Words in a line with marks, an icon or an arrow, centred in the line's height by their letters as drawn. The line fills its button
    // (Lined), so the marks, centred in the same height, stand on the letters' middle.
    private static readonly DependencyProperty InkedWordsProperty = DependencyProperty.RegisterAttached("InkedWords", typeof(string), typeof(SettingsWindow),
        new FrameworkPropertyMetadata("", FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsArrange));
    internal static InkCentredText Inked(TextBlock words)
    {
        var line = new InkCentredText(words) { Drawn = true };
        // Other words as wide as these are placed again too.
        // It takes the words' place in a grid or a dock.
        Grid.SetColumn(line, Grid.GetColumn(words)); Grid.SetColumnSpan(line, Grid.GetColumnSpan(words)); Grid.SetRow(line, Grid.GetRow(words)); DockPanel.SetDock(line, DockPanel.GetDock(words));
        line.SetBinding(InkedWordsProperty, new System.Windows.Data.Binding(nameof(TextBlock.Text)) { Source = words, Mode = System.Windows.Data.BindingMode.OneWay });
        return line;
    }
    // A line within a line as high as the outer one, its parts each centred in it: centred by itself, its place was rounded to a whole
    // pixel, and its parts' once more.
    private static void FillLine(FrameworkElement line)
    {
        if (line is StackPanel { Orientation: Orientation.Horizontal } or DockPanel)
        {
            foreach (var part in ((Panel)line).Children.OfType<FrameworkElement>()) if (part.VerticalAlignment == VerticalAlignment.Stretch) { if (part is not (InkCentredText or HelpHeading or MarkedLine)) part.VerticalAlignment = VerticalAlignment.Center; }
            line.VerticalAlignment = VerticalAlignment.Stretch;
        }
        else line.VerticalAlignment = line is InkCentredText or HelpHeading or MarkedLine ? VerticalAlignment.Stretch : VerticalAlignment.Center;
    }
    private static T Lined<T>(T button, object line) where T : Button { button.Content = line; button.VerticalContentAlignment = VerticalAlignment.Stretch; return button; }

    // The drag handle: two columns of three dots.
    internal static UniformGrid Grip(string color)
    {
        var grip = new UniformGrid { Columns = 2, Rows = 3, Width = 9, Height = 14, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, UseLayoutRounding = false, SnapsToDevicePixels = false }; // As Stroke.
        for (int i = 0; i < 6; i++) grip.Children.Add(new Ellipse { Width = 2.4, Height = 2.4, Fill = UI.Brush(color), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center });
        return grip;
    }

    private void Change(Action<DeckSettings> edit, DeckRefresh refresh = DeckRefresh.All)
    {
        var settings = S.Copy(); edit(settings); Write(settings, refresh);
    }
    // What takes the changed settings, replaced by the checks, which have no panels.
    internal Action<DeckSettings, DeckRefresh>? SettingsChange;
    private void Write(DeckSettings settings, DeckRefresh refresh)
    {
        _changing = true;
        try { (SettingsChange ?? _app.UpdateSettings)(settings, refresh); } finally { _changing = false; }
        RefreshRows();
    }

    // Many choices rebuild the page. The control that had keyboard focus is replaced by an identical one, so focus
    // moves to it by name (and position among controls of the same name) instead of being dropped.
    private (string Key, int Index)? _focusToRestore;
    private static string FocusKey(DependencyObject element) =>
        AutomationProperties.GetAutomationId(element) is { Length: > 0 } id ? "#" + id : AutomationProperties.GetName(element);
    private IEnumerable<IInputElement> FocusCandidates(string key) =>
        new DependencyObject[] { _navigation, _content }.SelectMany(Descendants).Where(e => FocusKey(e) == key).OfType<IInputElement>().Where(e => e.Focusable);
    // The element itself, or the text a link stands in.
    private static FrameworkElement? FocusPlace(IInputElement? element) => element as FrameworkElement ?? (element as System.Windows.Documents.Hyperlink)?.Parent as FrameworkElement;
    private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        yield return root;
        foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
            foreach (var item in Descendants(child)) yield return item;
    }
    private void RememberFocus(bool rebuildingNavigation = false)
    {
        if (_focusToRestore is not null || Keyboard.FocusedElement is not { } focused || FocusPlace(focused) is not { } place) return;
        if (!_content.IsAncestorOf(place) && !(rebuildingNavigation && _navigation.IsAncestorOf(place))) return;
        var key = FocusKey((DependencyObject)focused);
        if (key.Length == 0) return;
        int index = FocusCandidates(key).ToList().IndexOf(focused);
        if (index >= 0) _focusToRestore = (key, index);
    }
    private void RestoreFocus()
    {
        if (_focusToRestore is not { } target) return;
        _focusToRestore = null;
        Dispatcher.BeginInvoke(() =>
        {
            if (FocusPlace(Keyboard.FocusedElement) is { } current && IsAncestorOf(current)) return;
            FocusCandidates(target.Key).Where(e => e.IsEnabled && FocusPlace(e)?.IsVisible == true).ElementAtOrDefault(target.Index)?.Focus();
        }, System.Windows.Threading.DispatcherPriority.Loaded);
    }
}
