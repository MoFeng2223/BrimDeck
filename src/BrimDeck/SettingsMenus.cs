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

// The window's menus, drop-down lists with a search field, and the color picker.
public sealed partial class SettingsWindow
{
    // The list of a DropDownButton, with a search field over it: items as they stand while nothing is typed, and what find gives
    // for the words typed; more: rows that follow items, made a few at a time once the menu is open. current is brought into view as it
    // opens. A list wider than the button ends where the button does.
    private Action SearchMenu(DropDownButton select, string hint, double width, StackPanel items, Button? current, Func<string, IEnumerable<Button>> find, IEnumerable<UIElement>? more = null, Button? offered = null)
    {
        var layer = _sourceLayer;
        var scroll = _scroll;
        var field = SearchField(hint, out var input);
        field.Margin = new Thickness(2, 2, 2, 5);
        var original = items.Children.Cast<UIElement>().ToList();
        // The rows of a long list after the first ones are made while the menu is open, a few at a time.
        var rest = more?.GetEnumerator(); bool plain = Fonts.IsPlain;
        void MakeRows(Func<bool> enough)
        {
            while (rest is not null && !enough())
            {
                if (!rest.MoveNext()) { rest = null; return; }
                original.Add(rest.Current); if (string.IsNullOrWhiteSpace(input.Text)) items.Children.Add(rest.Current);
            }
        }
        void MakeRest()
        {
            if (select.CloseMenu is null) return;
            long began = System.Diagnostics.Stopwatch.GetTimestamp();
            using (plain ? Fonts.Plain() : OwnFonts()) MakeRows(() => System.Diagnostics.Stopwatch.GetElapsedTime(began).TotalMilliseconds >= 6);
            if (rest is not null) Dispatcher.BeginInvoke(DispatcherPriority.Background, MakeRest);
        }
        MakeRows(() => original.Count > MenuRows + 1);
        var empty = TextLine(Loc.T("没有匹配的结果", "No matches"), 12, TextSecondary);
        empty.Margin = new Thickness(10, 8, 10, 8);
        // Only the results scroll. Keep the search field in reach even when the selected source is far down the list.
        var list = new ScrollViewer
        {
            Style = (Style)FindResource("SettingsScrollViewer"), Content = items, Focusable = false,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
        };
        // Keep the field the same width when filtering removes the scroll bar.
        var panel = new DockPanel { Width = width };
        DockPanel.SetDock(field, Dock.Top);
        panel.Children.Add(field);
        panel.Children.Add(list);
        var surface = new Border
        {
            Child = panel, Background = UI.Brush(_palette.Popup), BorderBrush = UI.Brush(_palette.Border), BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8), Padding = new Thickness(5)
        };
        KeyboardNavigation.SetTabNavigation(surface, KeyboardNavigationMode.Cycle);
        input.TextChanged += (_, _) =>
        {
            // Headings and the original order come back when the field is cleared.
            items.Children.Clear();
            if (string.IsNullOrWhiteSpace(input.Text))
                foreach (var row in original) items.Children.Add(row);
            else
                foreach (var item in find(input.Text)) items.Children.Add(item);
            if (items.Children.Count == 0) items.Children.Add(empty);
            list.ScrollToTop();
        };
        panel.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                CloseMenu();
                e.Handled = true;
                return;
            }
            if (e.Key is not (Key.Down or Key.Up or Key.Enter) || Keyboard.Modifiers != ModifierKeys.None) return;
            var visible = items.Children.OfType<Button>().ToList();
            if (e.Key == Key.Enter)
            {
                if (!input.IsKeyboardFocused || visible.Count == 0) return;
                if (!string.IsNullOrWhiteSpace(input.Text)) visible[0].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                else if (offered is not null) offered.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                else visible[0].Focus();
            }
            else
            {
                int index = visible.FindIndex(b => b.IsKeyboardFocused);
                int next = e.Key == Key.Down ? index + 1 : index < 0 ? visible.Count - 1 : index - 1;
                if (next < 0 || next >= visible.Count) input.Focus();
                else visible[next].Focus();
            }
            e.Handled = true;
        };
        void Outside(object sender, MouseButtonEventArgs e)
        {
            if (!surface.IsMouseOver && !select.IsMouseOver) CloseMenu();
        }
        void Scrolled(object sender, ScrollChangedEventArgs e)
        {
            if (e.OriginalSource == scroll && e.VerticalChange != 0) CloseMenu();
        }
        void Dismiss(object? sender, EventArgs e) => CloseMenu();
        void CloseMenu()
        {
            if (select.CloseMenu is null) return;
            select.CloseMenu = null;
            PreviewMouseDown -= Outside;
            Deactivated -= Dismiss;
            SizeChanged -= Dismiss;
            select.Unloaded -= Dismiss;
            scroll.ScrollChanged -= Scrolled;
            _shownPopups.Remove(surface);
            if (surface.IsKeyboardFocusWithin && select.IsLoaded && IsActive) select.Focus();
            surface.IsHitTestVisible = false;
            if (Soft.At(surface) && layer.IsLoaded) Soft.Leave(surface, () => layer.Children.Remove(surface));
            else layer.Children.Remove(surface);
            AfterLeaving(QuotasChanged);
        }
        // At most MenuRows sources show at once, with the next one cut through the middle so the list reads as one that scrolls.
        // Headers and the divider above them count toward the height but not the rows. A shorter list shows whole.
        double MenuLimit()
        {
            var available = new Size(double.PositiveInfinity, double.PositiveInfinity);
            items.Measure(available);
            field.Measure(available);
            double height = field.DesiredSize.Height + surface.Padding.Top + surface.Padding.Bottom + surface.BorderThickness.Top + surface.BorderThickness.Bottom;
            int shown = 0;
            foreach (UIElement row in items.Children)
            {
                bool source = row is Button;
                if (source && shown == MenuRows) return height + row.DesiredSize.Height / 2;
                height += row.DesiredSize.Height;
                if (source) shown++;
            }
            return double.PositiveInfinity;
        }
        return () =>
        {
            input.Clear();
            if (surface.Parent is null) layer.Children.Add(surface);
            surface.IsHitTestVisible = true;
            surface.BeginAnimation(OpacityProperty, null);
            surface.RenderTransform = Transform.Identity;
            var at = select.TranslatePoint(new Point(), layer);
            double above = at.Y - 8, below = layer.ActualHeight - at.Y - select.ActualHeight - 8;
            surface.Height = double.NaN;
            surface.MaxHeight = MenuLimit();
            surface.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            bool down = surface.DesiredSize.Height <= below || below >= above;
            surface.MaxHeight = Math.Max(0, Math.Min(surface.MaxHeight, down ? below : above));
            // Keep the field still when an upward-opening list gets shorter.
            if (!down) surface.Height = Math.Min(surface.DesiredSize.Height, surface.MaxHeight);
            double left = surface.DesiredSize.Width > select.ActualWidth && at.X + surface.DesiredSize.Width > layer.ActualWidth - 24 ? at.X + select.ActualWidth - surface.DesiredSize.Width : at.X;
            Canvas.SetLeft(surface, Math.Clamp(left, 0, Math.Max(0, layer.ActualWidth - surface.DesiredSize.Width)));
            Canvas.SetTop(surface, down ? at.Y + select.ActualHeight : at.Y - surface.Height);
            select.CloseMenu = CloseMenu;
            _shownPopups.Add(surface);
            PreviewMouseDown += Outside;
            Deactivated += Dismiss;
            SizeChanged += Dismiss;
            select.Unloaded += Dismiss;
            scroll.ScrollChanged += Scrolled;
            Soft.Enter(surface);
            list.ScrollToTop();
            input.Focus();
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
            {
                if (select.CloseMenu is not null && input.Text.Length == 0) current?.BringIntoView();
            });
            if (rest is not null) Dispatcher.BeginInvoke(DispatcherPriority.Background, MakeRest);
        };
    }
    private const int MenuRows = 10;

    // Runs once a list that is closing can no longer be seen: work done meanwhile stops the fade, which is drawn on this thread as well.
    // The fade slows towards its end and is down to nothing (OpacityFade.Near) after a little under three quarters of its time.
    private static void AfterLeaving(Action act)
    {
        if (!Soft.Enabled) { PopupMotion.AfterClose(act); return; }
        var wait = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(Soft.Quick * .75) };
        wait.Tick += (_, _) => { wait.Stop(); act(); };
        wait.Start();
    }
    // A choice from a list that makes the page again, applied once the list has gone, or as another page is opened before that (Go).
    private Action? _choice;
    private void ApplyAfterLeaving(Action choice)
    {
        TakeChoice(); _choice = choice;
        AfterLeaving(() => { if (_choice == choice) TakeChoice(); });
    }
    private void TakeChoice() { var choice = _choice; _choice = null; choice?.Invoke(); }

    // Opens the menu on the side of the button that has room for it inside the monitor's work area, so it never covers
    // the taskbar, and limits its height to that room. The room depends on the screen resolution, the Windows scale and
    // where the button is, so it is measured again each time the menu opens. limit caps the height even where there is more room.
    private static void FitMenuToScreen(FrameworkElement anchor, Popup menu, FrameworkElement surface, double limit = double.PositiveInfinity)
    {
        const double Gap = 4, Edge = 8;
        if (PresentationSource.FromVisual(anchor)?.CompositionTarget is not { } target) return;
        var fromDevice = target.TransformFromDevice;
        var top = anchor.PointToScreen(new Point(0, 0));
        var bottom = anchor.PointToScreen(new Point(anchor.ActualWidth, anchor.ActualHeight));
        var work = Native.WindowsHost.WorkAreaAt(new Point((top.X + bottom.X) / 2, (top.Y + bottom.Y) / 2));
        double below = fromDevice.Transform(new Vector(0, work.Bottom - bottom.Y)).Y - Gap - Edge;
        double above = fromDevice.Transform(new Vector(0, top.Y - work.Top)).Y - Gap - Edge;
        surface.MaxHeight = double.PositiveInfinity;
        surface.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        bool down = Math.Min(surface.DesiredSize.Height, limit) <= below || below >= above;
        menu.Placement = down ? PlacementMode.Bottom : PlacementMode.Top;
        menu.VerticalOffset = down ? Gap : -Gap;
        surface.MaxHeight = Math.Max(0, Math.Min(limit, down ? below : above));
    }

    // A popup that closes when the mouse goes down outside it also closes when its own button is pressed.
    // While the popup is open the button ignores the mouse, so that press only closes the popup and does not open it again.
    // WPF then passes that press on to the window: the popup is already shut (IsOpen is false) but Closed comes only after the
    // press has been routed, so the popup stays in _shownPopups until then and the app rows let the press only close it.
    private void TogglePopup(ButtonBase button, Popup popup, Func<UIElement>? createChild = null)
    {
        popup.Opened += (_, _) => { button.IsHitTestVisible = false; _shownPopups.Add(popup); };
        PopupMotion.Attach(popup);
        popup.Closed += (_, _) =>
        {
            button.IsHitTestVisible = true; _shownPopups.Remove(popup);
            // A reading that came while the list was open left the rows as they were (QuotasChanged); they are brought up to date now.
            Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, QuotasChanged);
        };
        button.Click += (_, _) =>
        {
            if (popup.Child is null && createChild is not null)
                using (OwnFonts()) popup.Child = createChild();
            if (popup.IsOpen) popup.IsOpen = false; else PopupMotion.Open(popup);
        };
    }
    private readonly HashSet<FrameworkElement> _shownPopups = [];

    // One line of the application menu: the name at the left, an optional note at the right.
    private Button MenuEntry(string name, string note, bool enabled, bool current)
    {
        var content = new DockPanel();
        if (note.Length > 0)
        {
            var hint = TextLine(note, 10.5, TextTertiary); hint.VerticalAlignment = VerticalAlignment.Center; hint.Margin = new Thickness(12, 0, 0, 0);
            var beside = Inked(hint); DockPanel.SetDock(beside, Dock.Right); content.Children.Add(beside);
        }
        var label = TextLine(name, 12.5, enabled ? TextPrimary : TextSecondary, current ? FontWeights.SemiBold : FontWeights.Normal); label.VerticalAlignment = VerticalAlignment.Center;
        content.Children.Add(Inked(label));
        var item = Lined(ActionButton("", () => { }), content); item.IsEnabled = enabled;
        item.HorizontalContentAlignment = HorizontalAlignment.Stretch; item.Padding = new Thickness(9, 0, 9, 0); item.MinHeight = 31; item.Margin = new Thickness(0, 1, 0, 1); // Room at the top and bottom of its own was half a pixel apart at 125 %.
        if (current) item.Background = UI.Brush(Inset);
        return item;
    }

    private Button ColorSwatch(string app, string label, string color, bool isDefault, Action<string> apply, double? threshold = null, Guid? owner = null, Action? applied = null)
    {
        // The swatch shows the color as the panel draws it (see PanelTheme.Readable); the picker starts from the color as chosen.
        var button = new Button { Style = (Style)FindResource("SettingsColorButton"), Foreground = UI.Brush(PanelTheme.Readable(color)) };
        // The column heading explains each color; the swatch itself carries no hover note.
        AutomationProperties.SetName(button, Loc.T($"{app} {label}颜色", $"{app} {label} color")); AutomationProperties.SetHelpText(button, color + (isDefault ? Loc.T("（默认）", " (default)") : ""));
        var popup = new Popup { PlacementTarget = button, Placement = PlacementMode.Bottom, StaysOpen = false, AllowsTransparency = true, VerticalOffset = 4 };
        UIElement Picker() => ColorPicker(color, isDefault, value => { popup.IsOpen = false; PopupMotion.AfterClose(() => { apply(value); if (applied is not null) applied(); else RefreshRows(); }); });
        TogglePopup(button, popup, Picker);
        return button;
    }

    // A saturation/value square with a hue strip, preset swatches and a hexadecimal field. Dragging or typing changes one pending
    // color shown by every part without closing the popup; "确定" or Enter applies it. A swatch applies its color at once, "默认"
    // restores the preset value, and a click outside closes the popup without changes.
    // choose receives the new color, or "" for the default; the caller closes the popup.
    private Border ColorPicker(string current, bool isDefault, Action<string> choose, string? resetLabel = null)
    {
        const double width = 224;
        static Color Parse(string value) => (Color)ColorConverter.ConvertFromString(value);
        static string Hex(Color color) => ColorMath.ToHex(color.R, color.G, color.B);
        static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
        string pending = AppPresets.NormalizeColor(current) is { Length: > 0 } valid ? valid : "#FFFFFF";
        var panel = new StackPanel { Width = width };
        var area = new HsvColorPicker(width, 132, _palette.Border, (Style)FindResource("SettingsMarkFocus")) { Margin = new Thickness(0, 0, 0, 12) };
        AutomationProperties.SetName(area, Loc.T("颜色选择器", "Color picker"));
        panel.Children.Add(area);
        var palette = new UniformGrid { Columns = 6 };
        panel.Children.Add(palette);

        var entry = new DockPanel { Margin = new Thickness(0, 10, 0, 0) };
        var ok = ActionButton(Loc.T("确定", "OK"), () => { }, primary: true); ok.Margin = new Thickness(6, 0, 0, 0); DockPanel.SetDock(ok, Dock.Right);
        var reset = ActionButton(resetLabel ?? Loc.T("默认", "Default"), () => choose("")); reset.IsEnabled = !isDefault; reset.Margin = new Thickness(6, 0, 0, 0); DockPanel.SetDock(reset, Dock.Right);
        entry.Children.Add(ok); entry.Children.Add(reset);
        var dot = new Ellipse { Width = 20, Height = 20, Stroke = UI.Brush(_palette.Border), StrokeThickness = 1, Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(dot, Dock.Left); entry.Children.Add(dot);
        var field = new StackPanel { Orientation = Orientation.Horizontal };
        var hash = TextLine("#", 12, TextSecondary); hash.VerticalAlignment = VerticalAlignment.Center; hash.Margin = new Thickness(0, 0, 4, 0); field.Children.Add(Inked(hash));
        var input = new TextBox { Style = (Style)FindResource("SettingsNumber"), Width = 60, TextAlignment = TextAlignment.Left, VerticalAlignment = VerticalAlignment.Center, MaxLength = 6 };
        AutomationProperties.SetName(input, Loc.T("颜色值", "Color value")); field.Children.Add(input);
        var chip = new Border { Child = field, Height = 28, CornerRadius = new CornerRadius(6), Background = UI.Brush(Inset), BorderBrush = Brushes.Transparent, BorderThickness = new Thickness(1), Padding = new Thickness(9, 0, 9, 0) };
        FieldFocus(chip, input, () => Brushes.Transparent);
        entry.Children.Add(chip); panel.Children.Add(entry);

        var rings = new List<(Ellipse Ring, string Color)>();
        bool typing = false;
        void Select(string color, object? source)
        {
            pending = color;
            if (source != area) area.SetColor(Parse(color));
            if (source != input) { typing = true; input.Text = color.TrimStart('#'); typing = false; }
            dot.Fill = UI.Brush(color);
            foreach (var (ring, preset) in rings) { bool selected = Same(preset, color); ring.Stroke = UI.Brush(selected ? TextPrimary : _palette.Border); ring.StrokeThickness = selected ? 2 : 1; }
            ok.IsEnabled = !Same(pending, current);
        }
        void Commit() { if (!Same(pending, current)) choose(pending); }
        // The current panel theme's colors, so a pick from here suits the panel it is shown on.
        foreach (var color in PanelTheme.Current.Swatches.Select(swatch => swatch.ToString()))
        {
            var swatch = ActionButton("", () => choose(color)); swatch.Padding = new Thickness(0); swatch.Width = 31; swatch.Height = 31;
            var ring = new Ellipse { Width = 20, Height = 20, Fill = UI.Brush(color) }; swatch.Content = ring; rings.Add((ring, color));
            swatch.ToolTip = color; AutomationProperties.SetName(swatch, Loc.T("颜色 ", "Color ") + color); palette.Children.Add(swatch);
        }
        area.Changed += color => Select(Hex(color), area);
        // Half a color is not one to apply.
        input.TextChanged += (_, _) => { if (typing) return; if (input.Text.Length == 6 && AppPresets.NormalizeColor(input.Text) is { Length: > 0 } value) Select(value, input); else ok.IsEnabled = false; };
        input.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter) return;
            if (AppPresets.NormalizeColor(input.Text) is { Length: > 0 } value) { Select(value, input); Commit(); }
            e.Handled = true;
        };
        ok.Click += (_, _) => Commit();
        Select(pending, null);
        var surface = new Border
        {
            Child = panel, Background = UI.Brush(_palette.Popup), BorderBrush = UI.Brush(_palette.Border), BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(9), Padding = new Thickness(12)
        };
        return surface;
    }
}
