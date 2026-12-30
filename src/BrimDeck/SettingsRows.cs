using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using BrimDeck.Core;

namespace BrimDeck;

// The rows of a page, made from their descriptions (RowSpec): a name with its explanation and demonstration, the restore button that
// shows once the value differs from the default, the control, and under them what the row has to say. The factories (SwitchRow,
// ChoiceRow, ListRow, ScaleRow and so on) describe the usual kinds; a control reads the settings again on every refresh, so nothing
// has to rebuild the page to show a changed value.
public sealed partial class SettingsWindow
{
    private static DeckSettings NewDefaults() { var settings = new DeckSettings(); settings.Normalize(); return settings; }
    private readonly DeckSettings _defaults = NewDefaults();
    // The rows on screen, by id.
    private readonly Dictionary<string, DrawnRow> _drawn = [];
    private sealed record DrawnRow(RowSpec Spec, Border Element, TextBlock? Reason, RowControl? Control, FrameworkElement? Label);

    private void DescribePages()
    {
        _pages = Describe().ToDictionary(page => page.Id);
        _rows.Clear(); ForgetFound();
        foreach (var page in _pages.Values)
        {
            foreach (var section in page.Sections) foreach (var row in section.Rows) Index(page, row, section.Id, null, null);
            foreach (var sub in page.Subs) Index(page, sub);
        }
    }
    // earlier: the pages listed before this one, for a page that is only described. A row that stands on one of them too is that one's.
    private void Index(PageSpec page, SubSpec sub, ICollection<string>? earlier = null)
    {
        foreach (var section in sub.Sections) foreach (var row in section.Rows)
        {
            if (earlier is not null && _rows.TryGetValue(row.Id, out var known) && known.Sub is { } at && at != sub.Id && earlier.Contains(at)) continue;
            Index(page, row, sub.Section, sub.Id, section.Title); row.SectionShown = section.Shown;
        }
    }
    private void Index(PageSpec page, RowSpec row, string section, string? sub, string? of)
    {
        row.Page = page.Id; row.Section = section; row.Sub = sub;
        if (row.Of is null && !string.IsNullOrEmpty(of)) row.Kind(of);
        System.Diagnostics.Debug.Assert(!_rows.TryGetValue(row.Id, out var other) || other.Sub is not null, "Two settings rows are called " + row.Id);
        _rows[row.Id] = row;
    }

    // ---- What a row's value is ----
    private object? ValueOf(RowSpec row) => row.Value!.Get(S);
    private object? DefaultOf(RowSpec row) => DefaultIn(row, S);
    internal object? DefaultIn(RowSpec row, DeckSettings settings) => row.Value!.Default is { } own ? own(settings) : row.Value.Get(_defaults);
    private bool IsChanged(RowSpec row) => row.Unsaved is { } unsaved ? unsaved() : row.Value is not null ? !RowValue.Same(ValueOf(row), DefaultOf(row)) : row.Covers.Any(id => _rows.TryGetValue(id, out var other) && IsChanged(other));
    private string WordsOf(RowSpec row, object? value) => row.Value?.Text is { } own ? own(value) : row.OptionText is { } option ? option(value)
        : value switch { null => Loc.T("未设置", "Not set"), true => Loc.T("开", "On"), false => Loc.T("关", "Off"), string { Length: 0 } => Loc.T("未设置", "Not set"), IFormattable number => number.ToString("0.##", CultureInfo.InvariantCulture), string text => text, _ => Loc.T("初始设置", "Initial setting") };
    private string NowWords(RowSpec row) => row.ValueNow is { } now ? now() : row.Value is null ? "" : WordsOf(row, ValueOf(row));
    private string DefaultWords(RowSpec row) => DefaultWords(row, S);
    private string DefaultWords(RowSpec row, DeckSettings settings) => row.DefaultWords ?? (row.Value is null ? Loc.T("初始设置", "Initial setting") : WordsOf(row, DefaultIn(row, settings)));
    // Writes a row's value as its control does.
    private void SetRow(RowSpec row, object? value)
    {
        if (row.Value is not { } of || RowValue.Same(of.Get(S), value)) { RefreshRows(); return; }
        Action write = () => { if (of.Outside) of.Set(S, value); else Change(s => of.Set(s, value), of.Refresh); };
        OnceRefreshed(() => { if (of.Around is { } around) around(write); else write(); row.Changed?.Invoke(); });
    }
    // Writes it as the row's own control does.
    private void Choose(RowSpec row, object? value) { if (row.Chosen is { } choose) choose(value); else SetRow(row, value); }
    // Writing a value and what follows from it each bring the page up to date; within one change that happens once, at its end.
    private bool _writing;
    private void OnceRefreshed(Action act)
    {
        if (_writing) { act(); return; }
        _writing = true;
        try { act(); } finally { _writing = false; }
        RefreshRows();
    }

    // ---- Whether it can be used ----
    // A button beside a section's title that has no use while the feature is off.
    private FrameworkElement WhileOn(SettingsPage feature, FrameworkElement button)
    {
        _live.Add(() => { button.IsEnabled = Features.IsOn(S, feature); button.Opacity = button.IsEnabled ? 1 : .42; });
        return button;
    }
    // The first thing a row still needs. A row whose own condition is another row that cannot be used either is held up by the same thing.
    private RowNeed? Blocked(RowSpec row, int depth = 0)
    {
        if (!row.IsFree && _pages[row.Page].Feature is { } feature && !Features.IsOn(S, feature)) return new(_ => false);
        foreach (var need in row.Needs)
        {
            if (!need.Met(S)) return First(need, depth);
            if (depth < 8 && need.Row is { } id && _rows.TryGetValue(id, out var other) && Blocked(other, depth + 1) is { } above) return above;
        }
        return null;
    }
    // What keeps a row itself from being changed: its page's feature is off, it is not on the page now, or it cannot be used.
    private RowNeed? HeldBy(string id, int depth = 0)
    {
        if (depth >= 8 || !_rows.TryGetValue(id, out var row)) return null;
        if (!row.IsFree && _pages[row.Page].Feature is { } feature && !Features.IsOn(S, feature)) return FeatureNeed(feature);
        var need = row.Reveal is null && row.ShownNeed is { } hidden && row.Shown?.Invoke(S) == false ? First(hidden, depth + 1) : Blocked(row, depth + 1);
        return need is { Row: null, Reason: null } ? null : need;
    }
    // The one to see to first, where the row a need names is held up by another.
    private RowNeed First(RowNeed need, int depth = 0) => need.Row is { } id && HeldBy(id, depth) is { } above ? above : need;
    private LinkedText ReasonOf(RowNeed need)
    {
        if (need.Reason is { } own) return own;
        if (need.Row is not { } id || !_rows.TryGetValue(id, out var row)) return new("");
        return LinkedText.With(!row.IsSwitch ? Loc.T("需要先更改“{0}”", "Change {0} first") : ValueOf(row) is true ? Loc.T("需要先关闭“{0}”", "Turn off {0} first") : Loc.T("需要先开启“{0}”", "Turn on {0} first"),
            row.TitleNow?.Invoke() ?? row.Title);
    }
    // Puts words into a line of text with the names in them as links. row: where a name leads that has no row of its own.
    private void Write(TextBlock line, LinkedText words, string? row = null)
    {
        line.Inlines.Clear(); int from = 0;
        foreach (var name in words.Names)
        {
            if ((name.Row ?? row) is not { } to || !_rows.ContainsKey(to)) continue;
            if (name.At > from) line.Inlines.Add(new System.Windows.Documents.Run(words.Text[from..name.At]));
            line.Inlines.Add(InlineLink(words.Text.Substring(name.At, name.Length), () => LeadTo(to))); from = name.At + name.Length;
        }
        if (from < words.Text.Length) line.Inlines.Add(new System.Windows.Documents.Run(words.Text[from..]));
        // A screen reader that has read the line before keeps the links it found then.
        UIElementAutomationPeer.FromElement(line)?.ResetChildrenCache();
    }
    // As a search leads to a row, and to the one to see to first where the row cannot be changed now.
    private void LeadTo(string id)
    {
        if (HeldBy(id)?.Row is { } first && _rows.ContainsKey(first)) id = first;
        RootVisual.Focus(); Go(new(_rows[id].Page, Row: id));
    }

    // ---- Cards and rows ----
    private const double RowSide = 16, UnderIndent = 18;
    // A card whose rows are added one by one; Settle, run after each and on every refresh, takes the line from under the last row shown and
    // hides a card with nothing in it.
    private (Border Card, Action<RowSpec> Add, Action Settle) StartCard()
    {
        var stack = new StackPanel(); var drawn = new List<DrawnRow?>(); var card = CardFrame(stack);
        void Add(RowSpec row)
        {
            if (row.Shown?.Invoke(S) != false)
            {
                var made = BuildRow(row); drawn.Add(made); stack.Children.Add(made.Element); return;
            }
            // One that is not shown is made when it first is.
            int at = drawn.Count; List<Action>? own = null; var place = new Border { Visibility = Visibility.Collapsed }; drawn.Add(null); stack.Children.Add(place);
            // A link to it finds its place before it is made (EnoughBuilt).
            _drawn[row.Id] = new(row, place, null, null, null);
            _live.Add(() =>
            {
                if (own is null)
                {
                    if (!row.Shown(S)) return;
                    var before = _live; _live = own = [];
                    try { var late = BuildRow(row); drawn[at] = late; stack.Children.RemoveAt(at); stack.Children.Insert(at, late.Element); } finally { _live = before; }
                }
                foreach (var update in own) update();
            });
        }
        return (card, Add, () =>
        {
            // The first and the last carry the card's corners, for the tint of a row just gone to.
            var shown = drawn.OfType<DrawnRow>().Where(row => row.Element.Visibility == Visibility.Visible).ToList(); var top = shown.FirstOrDefault(); var last = shown.LastOrDefault();
            foreach (var row in shown)
            {
                row.Element.BorderThickness = new Thickness(0, 0, 0, row == last ? 0 : 1);
                row.Element.CornerRadius = new CornerRadius(row == top ? 7 : 0, row == top ? 7 : 0, row == last ? 7 : 0, row == last ? 7 : 0);
            }
            card.Visibility = last is null ? Visibility.Collapsed : Visibility.Visible;
        });
    }
    private Border CardFrame(UIElement child) => new() { Child = child, Background = UI.Brush(_palette.Card), BorderBrush = UI.Brush(_palette.CardLine), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8) };

    // What a part of the page threw goes to the app's log, as what an event throws does. Without a window on screen (checks) it stops there.
    private void Failed(Exception error)
    {
        if (!IsVisible) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(error);
        Dispatcher.BeginInvoke(DispatcherPriority.Background, () => System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(error));
    }
    private DrawnRow FailedRow(RowSpec row)
    {
        string title = row.FailedName ?? (row.TitleNow is null ? row.Title : "");
        var words = TextLine(title.Length > 0 ? Loc.T($"“{title}”无法显示", $"{title} could not be shown") : Loc.T("这一项无法显示", "This setting could not be shown"), 13, TextSecondary); words.TextWrapping = TextWrapping.Wrap; words.VerticalAlignment = VerticalAlignment.Center;
        var again = TextLink(Loc.T("重试", "Try again"), Rebuild); again.Margin = new Thickness(12, 0, 0, 0); DockPanel.SetDock(again, Dock.Right);
        var line = new DockPanel { MinHeight = 32 }; line.Children.Add(again); line.Children.Add(Inked(words));
        var frame = new RowFrame { Child = line, Padding = new Thickness(RowSide, 8, RowSide, 8), BorderBrush = UI.Brush(_palette.RowDivider), Background = Brushes.Transparent, BorderThickness = new Thickness(0, 0, 0, 1) };
        return _drawn[row.Id] = new(row, frame, null, null, null);
    }

    private DrawnRow BuildRow(RowSpec row)
    {
        using var plain = row.IsPlain ? Fonts.Plain() : null;
        var outer = _live; var own = new List<Action>(); _live = own;
        // One that fails says so in its place, and the rows after it are made all the same. Its updates have not reached outer by then.
        try { return BuildRow(row, own, outer); }
        catch (Exception ex) { Failed(ex); return FailedRow(row); }
        finally { _live = outer; }
    }
    // own: what the row's parts add while they are made. outer: where the row's own update goes.
    private DrawnRow BuildRow(RowSpec row, List<Action> own, List<Action> outer)
    {
        var stack = new StackPanel();
        FrameworkElement? label = null; RowControl? control = null; TextBlock? name = null; Button? reset = null;
        if (!row.IsBare && (row.Title.Length > 0 || row.Control is not null))
        {
            name = TextLine(row.TitleNow?.Invoke() ?? row.Title, 14); name.VerticalAlignment = VerticalAlignment.Center; TextSurface.SetFadesOnGround(name, true); // Paler while it cannot be used.
            label = RowLabel(row, name);
            control = row.IsLate ? LateControl(row) : row.Control?.Invoke(row);
            var line = new Grid { MinHeight = 32 };
            line.ColumnDefinitions.Add(new ColumnDefinition()); line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            line.Children.Add(label);
            if (row.Value is not null || row.OwnReset is not null || row.Covers.Length > 0) { reset = RestoreButton(row); if (row.IsStacked) reset.Margin = new Thickness(10, 0, -5, 0); Grid.SetColumn(reset, 1); line.Children.Add(reset); }
            if (control is { } made)
            {
                if (row.IsStacked) made.Element.VerticalAlignment = VerticalAlignment.Center; else FillLine(made.Element);
                if (row.IsStacked) { made.Element.HorizontalAlignment = HorizontalAlignment.Left; made.Element.Margin = new Thickness(0, 4, 0, 4); stack.Children.Add(line); stack.Children.Add(made.Element); }
                else { made.Element.HorizontalAlignment = HorizontalAlignment.Right; Grid.SetColumn(made.Element, 2); line.Children.Add(made.Element); }
            }
            if (!row.IsStacked) stack.Children.Add(line);
        }
        TextBlock Under(string text, double top = 0) { var words = TextLine(text, 12, TextSecondary); words.TextWrapping = TextWrapping.Wrap; words.LineHeight = 18; words.Margin = new Thickness(0, top, 0, 3); return words; }
        if (row.NoteText is { } note) stack.Children.Add(Under(note, 1));
        var message = Under(""); message.Visibility = Visibility.Collapsed; AutomationProperties.SetLiveSetting(message, AutomationLiveSetting.Polite); if (row.MessageNow is not null) stack.Children.Add(message);
        var reason = Under(""); reason.Visibility = Visibility.Collapsed; stack.Children.Add(reason);
        Border? body = row.BodyBuilder is null ? null : new Border(); if (body is not null) stack.Children.Add(body);
        var frame = new RowFrame { Child = stack, Padding = new Thickness(row.IsUnder ? RowSide + UnderIndent : RowSide, 8, RowSide, 8), BorderBrush = UI.Brush(_palette.RowDivider), Background = Brushes.Transparent, BorderThickness = new Thickness(0, 0, 0, 1) };
        AutomationProperties.SetAutomationId(frame, "row-" + row.Id); AutomationProperties.SetName(frame, row.TitleNow?.Invoke() ?? row.Title);

        List<Action> bodyLive = []; object? bodyKey = null; bool bodyBuilt = false, updated = false; string messageShown = ""; (string, string?) reasonShown = ("", null);
        void Update()
        {
            bool shown = row.Shown?.Invoke(S) != false;
            frame.Visibility = shown ? Visibility.Visible : Visibility.Collapsed;
            if (!shown) return;
            bool told = updated; updated = true;
            var blocked = Blocked(row); bool usable = blocked is null;
            if (control is not null) { control.Element.IsEnabled = usable; control.Element.Opacity = usable ? 1 : .42; }
            if (name is not null) { name.Opacity = usable ? 1 : .42; if (row.TitleNow is { } title) name.Text = title(); }
            if (body is not null) { body.IsEnabled = usable; body.Opacity = usable ? 1 : .45; }
            var why = blocked is null ? new("") : ReasonOf(blocked);
            // The same words can lead to another row (RowNow).
            if ((why.Text, blocked?.Row) != reasonShown) { reasonShown = (why.Text, blocked?.Row); Write(reason, why, blocked?.Row); }
            reason.Visibility = why.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            if (row.MessageNow is { } say)
            {
                var now = usable ? say() : null; string key = now is null ? "" : now.Kind + now.Text + string.Join('|', now.Actions.Select(action => action.Label + '>' + action.Url));
                if (key != messageShown)
                {
                    // One that was there when the row was made is read with the row.
                    messageShown = key; message.Inlines.Clear(); message.Visibility = now is null ? Visibility.Collapsed : Visibility.Visible;
                    if (now is not null)
                    {
                        Write(message, new(now.Text, now.Names)); message.Foreground = UI.Brush(now.Kind switch { MessageKind.Good => _palette.Positive, MessageKind.Caution => _palette.CautionText, MessageKind.Bad => _palette.Negative, _ => TextSecondary });
                        // In the text itself, so that the links stand on its baseline.
                        // Words that end in a colon lead into the first one.
                        string gap = now.Text.EndsWith('：') ? "" : now.Text.EndsWith(':') ? " " : "  ";
                        foreach (var action in now.Actions) { message.Inlines.Add(new System.Windows.Documents.Run(gap)); message.Inlines.Add(action.Url is { } url ? InlineLink(action.Label, url) : InlineLink(action.Label, action.Do)); gap = "  "; }
                        if (told) Announce(message);
                    }
                    // A screen reader that has read the row before keeps the links it found then.
                    UIElementAutomationPeer.FromElement(message)?.ResetChildrenCache();
                }
            }
            if (reset is not null) reset.Visibility = usable && IsChanged(row) ? Visibility.Visible : Visibility.Hidden;
            control?.Update();
            foreach (var update in own) update();
            if (body is null) return;
            object? wanted = (row.Value is null || row.BodyFollows ? null : System.Text.Json.JsonSerializer.Serialize(ValueOf(row)), row.BodyKey?.Invoke());
            if (!bodyBuilt || !Equals(bodyKey?.ToString(), wanted.ToString()))
            {
                bodyBuilt = true; bodyKey = wanted; RememberFocus();
                var before = _live; _live = []; var target = _target; _target = null;
                try { body.Child = row.BodyBuilder!(); } finally { bodyLive = _live; _live = before; _target = target; }
                RestoreFocus();
            }
            foreach (var update in bodyLive) update();
        }
        outer.Add(Update);
        var drawn = new DrawnRow(row, frame, reason, control, label);
        _drawn[row.Id] = drawn;
        return drawn;
    }

    // The control of a row that seldom shows, made when it first does.
    private static RowControl LateControl(RowSpec row)
    {
        var place = new Border(); RowControl? made = null;
        return new(place, () =>
        {
            if (made is null) { made = row.Control!(row); if (row.IsLateWide) made.Element.Width = double.NaN; place.Child = made.Element; }
            made.Update();
        }, Wide: row.IsLateWide);
    }

    private FrameworkElement RowLabel(RowSpec row, TextBlock name)
    {
        FrameworkElement label = row.HelpText is { } help ? new HelpHeading(name, HelpIcon(row.Title, help, 15, row.HelpLinks)) : Inked(name);
        // As high as the line: centred in it by itself, a lower one was rounded to a whole pixel, and the words in it once more.
        label.HorizontalAlignment = HorizontalAlignment.Left;
        if (row.DemoShown is not { } demo) return label;
        var line = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Left }; line.Children.Add(label);
        line.Children.Add(DemoButton(row.Title, () => OpenDemo(demo.Name, demo.Argument, row), row.HelpText is null ? 8 : 4));
        return line;
    }

    // Opens a demonstration, after the name of the row or the section it is about. left: its distance from that name.
    private Button DemoButton(string about, Action open, double left)
    {
        var play = Stroke("M 1,0.8 L 8,5 L 1,9.2 Z", 9, 10, TextSecondary); var words = TextLine(Loc.T("演示", "Demo"), 12, TextSecondary);
        var show = new Button { Style = (Style)FindResource("SettingsDemoButton"), Content = new MarkedLine(play, words, 5), Margin = new Thickness(left, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        show.Click += (_, _) => open(); AutomationProperties.SetName(show, Loc.T("演示：" + about, "Demo: " + about));
        return show;
    }

    private Button RestoreButton(RowSpec row)
    {
        var button = GlyphButton("M 2,1.8 V 5.8 H 6 M 2.4,5.6 A 5.6,5.6 0 1 1 2,8.6", 15, 15, "", () => ResetRow(row));
        button.Style = (Style)FindResource("SettingsRestoreButton"); button.Width = 26; button.Height = 26; button.Margin = new Thickness(10, 0, 8, 0); button.VerticalAlignment = VerticalAlignment.Center; button.Visibility = Visibility.Hidden;
        button.ToolTipOpening += (_, _) => button.ToolTip = Tip(); button.ToolTip = Tip();
        AutomationProperties.SetName(button, row.Unsaved is null ? Loc.T("恢复默认：" + row.Title, "Restore default: " + row.Title) : Loc.T("撤销修改：" + row.Title, "Undo change: " + row.Title));
        return button;
        string Tip() => row.Unsaved is not null ? Loc.T("撤销修改", "Undo change") : Loc.T("恢复默认：" + DefaultWords(row), "Restore default: " + DefaultWords(row));
    }

    // Rows one under another that cannot be used for the same reason say it once.
    private void TidyReasons()
    {
        foreach (var section in _sections)
        {
            string before = "";
            foreach (var row in section.Spec.Rows)
            {
                if (!_drawn.TryGetValue(row.Id, out var drawn) || drawn.Element.Visibility != Visibility.Visible || drawn.Reason is not { } reason) continue;
                string text = Blocked(row) is { } need ? ReasonOf(need).Text : "";
                reason.Visibility = text.Length > 0 && text != before ? Visibility.Visible : Visibility.Collapsed;
                before = text;
            }
        }
    }

    // Where one row of a card has no room for its segments, every row of that card with the same choices shows a list instead, so the
    // rows of a group look alike.
    private void FitRows()
    {
        if (_scroll is null) return;
        bool wide = Math.Max(ActualWidth, RootVisual.ActualWidth) is 0 or >= 900;
        foreach (var section in _sections)
        {
            var fits = section.Spec.Rows.Select(row => _drawn.GetValueOrDefault(row.Id)).OfType<DrawnRow>().Where(row => row.Element.Visibility == Visibility.Visible).ToList();
            foreach (var row in fits) if (row.Control is { Wide: true } sliding) sliding.Element.Width = wide ? 380 : 320;
            foreach (var group in fits.Where(row => row.Control?.Fit is not null && !row.Spec.IsStacked).GroupBy(row => row.Control!.Fit!.Key))
            {
                bool tight = false;
                foreach (var row in group)
                {
                    if (row.Element.ActualWidth <= 0) continue;
                    var fit = row.Control!.Fit!; var any = new Size(double.PositiveInfinity, double.PositiveInfinity);
                    var was = fit.Segments.Visibility; fit.Segments.Visibility = Visibility.Visible; fit.Segments.Measure(any); row.Label!.Measure(any);
                    if (row.Label.DesiredSize.Width + fit.Segments.DesiredSize.Width + 48 > row.Element.ActualWidth - row.Element.Padding.Left - row.Element.Padding.Right) tight = true;
                    fit.Segments.Visibility = was;
                }
                foreach (var row in group) { if (tight) row.Control!.Fit!.Make?.Invoke(); row.Control!.Fit!.Segments.Visibility = tight ? Visibility.Collapsed : Visibility.Visible; row.Control.Fit.List.Visibility = tight ? Visibility.Visible : Visibility.Collapsed; }
            }
        }
    }

    // Brings a row into view and marks it for a moment. One that is not shown now leads to what has to be changed first.
    // Not on the page now, with nothing to say why and no way to bring it there: another row has its place (the size of each weather style).
    private bool OutOfReach(RowSpec row) => row.Shown?.Invoke(S) == false && row.ShownNeed is null && row.Reveal is null;
    private void RevealRow(string id)
    {
        if (!_rows.TryGetValue(id, out var row)) return;
        row.Reveal?.Invoke();
        if (row.Shown?.Invoke(S) == false)
        {
            if (row.ShownNeed is not { } hidden) return;
            var need = First(hidden); string why = ReasonOf(need).Text;
            if (need.Row is { } first && first != id && _rows.TryGetValue(first, out var target)) Go(new(target.Page, Row: first));
            Toast(Loc.T($"“{row.Title}”目前没有显示：{why}", $"{row.Title} is not shown now: {why}"));
            return;
        }
        if (!_drawn.TryGetValue(id, out var drawn)) return;
        RefreshRows(); _scroll.UpdateLayout();
        StopScroll(); _pinned = row.Section; _at = _at with { Section = row.Section }; MarkTab();
        _pinnedAt = Math.Clamp(drawn.Element.TranslatePoint(new Point(), _content).Y + _content.Margin.Top - _scroll.ViewportHeight / 3, 0, _scroll.ScrollableHeight);
        _scroll.ScrollToVerticalOffset(_pinnedAt);
        FlashRow(drawn.Element); Land(drawn.Element);
    }
    // Leaves the keyboard at what a link or a search led to: Tab goes on to its first control, and a screen reader reads its name. No
    // control takes the focus itself, as some act on the keys that follow.
    private void Land(FrameworkElement element)
    {
        if (!IsActive || !element.IsVisible) return;
        element.Focusable = true; element.FocusVisualStyle = null; KeyboardNavigation.SetIsTabStop(element, false);
        // It is in view already, a third of the way down.
        void Stay(object sender, RequestBringIntoViewEventArgs e) => e.Handled = true;
        element.RequestBringIntoView += Stay; element.Focus(); element.RequestBringIntoView -= Stay;
    }
    internal void FlashRow(Border element)
    {
        var tint = ((SolidColorBrush)Resources["SettingsAccentTint"]).Color; var brush = new SolidColorBrush(tint); element.Background = brush;
        var fade = new System.Windows.Media.Animation.ColorAnimationUsingKeyFrames { Duration = TimeSpan.FromMilliseconds(1800) };
        fade.KeyFrames.Add(new System.Windows.Media.Animation.DiscreteColorKeyFrame(tint, System.Windows.Media.Animation.KeyTime.FromPercent(.55)));
        fade.KeyFrames.Add(new System.Windows.Media.Animation.LinearColorKeyFrame(Color.FromArgb(0, tint.R, tint.G, tint.B), System.Windows.Media.Animation.KeyTime.FromPercent(1)));
        fade.Completed += (_, _) => { if (ReferenceEquals(element.Background, brush)) element.Background = Brushes.Transparent; };
        brush.BeginAnimation(SolidColorBrush.ColorProperty, fade);
    }

    // ---- Kinds of rows ----
    private static RowValue Bind<T>(Func<DeckSettings, T> get, Action<DeckSettings, T> set) => new() { Get = s => get(s), Set = (s, value) => set(s, (T)value!) };
    // A value kept outside the settings: read and written directly, with its default.
    private static RowValue Outside<T>(Func<T> get, Action<T> set, T standard) => new() { Get = _ => get(), Set = (_, value) => set((T)value!), Default = _ => standard, Outside = true };

    private RowSpec SwitchRow(string id, string title, Func<DeckSettings, bool> get, Action<DeckSettings, bool> set) => SwitchRow(id, title, Bind(get, set));
    private RowSpec SwitchRow(string id, string title, RowValue value, Func<bool>? ask = null) => new(id, title)
    {
        Value = value, IsSwitch = true, Ask = ask,
        Control = row =>
        {
            var toggle = new CheckBox { Style = (Style)FindResource("SettingsToggle"), Padding = new Thickness(0) }; AutomationProperties.SetName(toggle, title); AutomationProperties.SetAutomationId(toggle, id);
            bool filling = false;
            void Changed(object sender, RoutedEventArgs e)
            {
                if (filling) return;
                bool on = toggle.IsChecked == true;
                if (on && ask is not null && !ask()) { RefreshRows(); return; }
                SetRow(row, on);
            }
            toggle.Checked += Changed; toggle.Unchecked += Changed;
            return new(toggle, () => { filling = true; toggle.IsChecked = ValueOf(row) is true; filling = false; });
        }
    };

    // A few choices side by side; a list where the row is too narrow for them.
    private RowSpec ChoiceRow<T>(string id, string title, (T Value, string Name)[] options, Func<DeckSettings, T> get, Action<DeckSettings, T> set) => ChoiceRow(id, title, options, Bind(get, set));
    // ask: a question before a choice is made; answered with false, the row stays as it is.
    private RowSpec ChoiceRow<T>(string id, string title, (T Value, string Name)[] options, RowValue value, Func<T, bool>? ask = null) => ChoiceRow(id, title, Boxed(options), value, ask is null ? null : now => ask((T)now!));
    // The rows' own code knows the values as objects: compiled for each type of value, it took some 10 ms the first time each was shown.
    private static (object? Value, string Name)[] Boxed<T>((T Value, string Name)[] options)
    {
        var boxed = new (object?, string)[options.Length];
        for (int i = 0; i < options.Length; i++) boxed[i] = (options[i].Value, options[i].Name);
        return boxed;
    }
    private RowSpec ChoiceRow(string id, string title, (object? Value, string Name)[] options, RowValue value, Func<object?, bool>? ask) => new(id, title)
    {
        Value = value, OptionText = now => options.FirstOrDefault(option => Equals(option.Value, now)).Name ?? Loc.T("自定义", "Custom"), OptionWords = [.. options.Select(option => option.Name)],
        Control = row =>
        {
            void Choose(object? now) { if (ask?.Invoke(now) == false) RefreshRows(); else SetRow(row, now); }
            var (segments, showSegments) = Segments(title, options, Choose); Action<object?>? showList = null;
            var list = new Border { Visibility = Visibility.Collapsed, HorizontalAlignment = HorizontalAlignment.Right };
            void MakeList()
            {
                if (showList is not null) return;
                using (OwnFonts()) { (list.Child, showList) = DropDown(title, () => options, Choose); showList(ValueOf(row)); }
            }
            var both = new Grid(); both.Children.Add(segments); both.Children.Add(list);
            return new(both, () => { var now = ValueOf(row); showSegments(now); showList?.Invoke(now); }, Fit: new(string.Join('|', options.Select(option => option.Name)), segments, list, MakeList));
        }
    };
    // The choices as a segmented control, and what shows the chosen one (none where nothing matches).
    private (FrameworkElement Element, Action<object?> Show) Segments<T>(string title, (T Value, string Name)[] options, Action<T> chosen)
    {
        var panel = new StackPanel { Orientation = Orientation.Horizontal }; string group = "g" + Guid.NewGuid().ToString("N"); bool filling = false;
        var buttons = new List<(T Value, RadioButton Button)>();
        foreach (var (value, name) in options)
        {
            // Room for the words in bold, so the control keeps its width whichever is chosen.
            var label = new BrowserLabel { Text = name, TextWrapping = TextWrapping.NoWrap, HorizontalAlignment = HorizontalAlignment.Center }; var bold = new BrowserLabel { Text = name, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.NoWrap, Height = 0, VerticalAlignment = VerticalAlignment.Top, Opacity = 0, Silent = true };
            var words = new Grid(); words.Children.Add(Inked(label)); words.Children.Add(bold);
            var button = new RadioButton { Style = (Style)FindResource("SettingsSegment"), Content = words, VerticalContentAlignment = VerticalAlignment.Stretch, GroupName = group, Padding = new Thickness(12, 4, 12, 4) };
            AutomationProperties.SetName(button, title + " · " + name);
            button.Checked += (_, _) => { if (!filling) chosen(value); };
            buttons.Add((value, button)); panel.Children.Add(button);
        }
        var border = SegmentBorder(panel); border.Margin = new Thickness(0);
        return (border, now =>
        {
            // The new choice before the others are taken off, so that there is none only where nothing matches.
            filling = true; foreach (var (value, button) in buttons) if (Equals(value, now)) button.IsChecked = true;
            foreach (var (value, button) in buttons) if (!Equals(value, now)) button.IsChecked = false;
            filling = false;
        });
    }

    // A drop-down list. options is asked again each time the list opens and on each refresh, for choices that depend on other settings;
    // hint: a search field over a long list. blocked: why an option cannot be chosen now (null for one that can).
    private RowSpec ListRow<T>(string id, string title, (T Value, string Name)[] options, Func<DeckSettings, T> get, Action<DeckSettings, T> set, string? hint = null) => ListRow(id, title, () => options, Bind(get, set), hint);
    private RowSpec ListRow<T>(string id, string title, Func<(T Value, string Name)[]> options, RowValue value, string? hint = null, Func<T, string?>? blocked = null)
        => ListRow(id, title, () => Boxed(options()), value, hint, blocked is null ? null : now => blocked((T)now!));
    private RowSpec ListRow(string id, string title, Func<(object? Value, string Name)[]> options, RowValue value, string? hint, Func<object?, string?>? blocked) => new RowSpec(id, title)
    {
        Value = value, OptionText = now => options().FirstOrDefault(option => Equals(option.Value, now)).Name ?? now?.ToString() ?? "", OptionWords = hint is null ? [.. options().Select(option => option.Name)] : [],
        Control = row => { var (list, show) = hint is null ? DropDown(title, options, now => SetRow(row, now), blocked) : SearchedList(title, hint, options, now => SetRow(row, now)); return new(list, () => show(ValueOf(row))); }
    // The search asks for the choices as they are now; a long list with its own search field is found by what is chosen in it.
    }.Options(hint is null ? () => options().Select(option => option.Name) : null);
    private (FrameworkElement Element, Action<object?> Show) DropDown<T>(string title, Func<(T Value, string Name)[]> options, Action<T> chosen, Func<T, string?>? blocked = null)
    {
        var combo = new ComboBox { Style = (Style)FindResource("SettingsCombo"), Height = 30, MinWidth = 150, MaxWidth = 280, FontSize = 12.5 };
        AutomationProperties.SetName(combo, title); PopupMotion.Attach(combo);
        bool filling = false; (T Value, string Name)[] shown = []; string?[] reasons = [];
        void Show(object? now)
        {
            if (combo.IsDropDownOpen) return;
            filling = true;
            var next = options(); string?[] nextReasons = blocked is null ? [] : [.. next.Select(option => blocked(option.Value))];
            if (!shown.Select(option => option.Name).SequenceEqual(next.Select(option => option.Name)) || !reasons.SequenceEqual(nextReasons))
            {
                reasons = nextReasons;
                // An item of its own can be disabled, which the arrow keys pass over as well.
                combo.ItemsSource = blocked is null ? next.Select(option => option.Name).ToList() : next.Select((option, i) =>
                {
                    var item = new ComboBoxItem { Content = option.Name, IsEnabled = reasons[i] is null, Opacity = reasons[i] is null ? 1 : .42, ToolTip = reasons[i] };
                    ToolTipService.SetShowOnDisabled(item, true); return item;
                }).ToList();
                // As wide as its longest choice, so it does not change width with the choice.
                // Measuring is slow over many choices; the widest is among the few with the most characters, wide ones counted twice.
                double widest = next.Length == 0 ? 0 : next.OrderByDescending(option => option.Name.Sum(c => c > 0x2E7F ? 2 : 1)).Take(3).Max(option => { var words = TextLine(option.Name, 12.5); words.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity)); return words.DesiredSize.Width; });
                combo.Width = Math.Clamp(Math.Ceiling(widest) + 44, 150, 280);
            }
            shown = next; combo.SelectedIndex = Array.FindIndex(shown, option => Equals(option.Value, now));
            filling = false;
        }
        combo.SelectionChanged += (_, _) => { if (!filling && combo.SelectedIndex >= 0 && combo.SelectedIndex < shown.Length) chosen(shown[combo.SelectedIndex].Value); };
        return (combo, Show);
    }
    // nameOf: the name of the present choice, where listing the options takes a while and waits for the list to open.
    private (FrameworkElement Element, Action<object?> Show) SearchedList<T>(string title, string hint, Func<(T Value, string Name)[]> options, Action<T> chosen, Func<object?, string>? nameOf = null, Func<Task>? prepare = null)
    {
        object? now = null; bool plain = Fonts.IsPlain;
        var label = TextLine("", 12.5); label.TextTrimming = TextTrimming.CharacterEllipsis; label.VerticalAlignment = VerticalAlignment.Center;
        var select = PickButton(title, label);
        bool preparing = false;
        select.Click += async (_, _) =>
        {
            if (select.CloseMenu is { } close) { close(); return; }
            if (preparing) return;
            if (prepare is not null) { var page = _live; preparing = true; try { await prepare(); } finally { preparing = false; } if (page != _live) return; }
            using (plain ? Fonts.Plain() : OwnFonts())
            {
                var items = new StackPanel(); var shown = now;
                var all = options().Select(option => (option.Name, On: Equals(option.Value, shown), Item: new Lazy<Button>(() =>
                {
                    var item = MenuEntry(option.Name, "", true, Equals(option.Value, shown));
                    item.Click += (_, _) => { select.CloseMenu?.Invoke(); PopupMotion.AfterClose(() => chosen(option.Value)); };
                    return item;
                }))).ToList();
                // What shows as it opens, down to the present choice; the rest follows.
                int first = Math.Max(24, all.FindIndex(one => one.On) + 12);
                foreach (var one in all.Take(first)) items.Children.Add(one.Item.Value);
                var current = all.FirstOrDefault(one => one.On).Item?.Value;
                SearchMenu(select, hint, Math.Max(240, select.ActualWidth), items, current, text => all.Where(one => one.Name.Contains(text.Trim(), StringComparison.CurrentCultureIgnoreCase)).OrderBy(one => one.Name.StartsWith(text.Trim(), StringComparison.CurrentCultureIgnoreCase) ? 0 : 1).Select(one => one.Item.Value), all.Skip(first).Select(one => one.Item.Value))();
            }
        };
        return (select, value => { now = value; label.Text = nameOf is not null ? nameOf(value) : options().FirstOrDefault(option => Equals(option.Value, value)).Name ?? value?.ToString() ?? ""; });
    }
    // A button that looks and reads as a drop-down list, for menus of its own (SearchMenu).
    private DropDownButton PickButton(string title, TextBlock label, double width = 200)
    {
        var select = new DropDownButton { Style = (Style)FindResource("SettingsButton"), Value = () => label.Text, Width = width, Height = 30, Padding = new Thickness(9, 0, 9, 0), HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Background = UI.Brush(_palette.Input), BorderBrush = UI.Brush(_palette.InputBorder) };
        var arrow = Stroke("M 0.5,0.5 L 4.5,4.5 L 8.5,0.5", 9, 5, TextSecondary); arrow.StrokeThickness = 1.25; arrow.Margin = new Thickness(7, 0, 2, 0); DockPanel.SetDock(arrow, Dock.Right); // The words and the arrow where a combo box has them.
        var content = new DockPanel(); content.Children.Add(arrow); content.Children.Add(Inked(label)); Lined(select, content);
        AutomationProperties.SetName(select, title);
        return select;
    }

    // A slider and its number. limits: where the least and the greatest value depend on other settings. zero: the filled part of the
    // track starts at 0 rather than at its left end.
    private RowSpec ScaleRow(string id, string title, Func<DeckSettings, double> get, Action<DeckSettings, double> set, double min, double max, double step, string unit, Func<(double Min, double Max)>? limits = null)
        => ScaleRow(id, title, Bind(get, set), min, max, step, unit, limits);
    private RowSpec ScaleRow(string id, string title, RowValue value, double min, double max, double step, string unit, Func<(double Min, double Max)>? limits = null, bool preview = false) => new(id, title)
    {
        Value = value, OptionText = now => Convert.ToDouble(now, CultureInfo.InvariantCulture).ToString("0.##", CultureInfo.InvariantCulture) + (unit == "%" ? "%" : " " + unit),
        Control = row => { var made = ScaleControl(title, min, max, step, unit, () => Convert.ToDouble(ValueOf(row), CultureInfo.InvariantCulture), now => SetRow(row, now), limits); if (preview) KeepPreview(made.Element); return made; }
    };
    // A slider over the times a panel may go unused (IdleTimes): its stops are evenly apart on the track, not in time. The number shows
    // the time in seconds or in minutes, and takes either.
    private RowSpec IdleTimeRow(string id, string title, Func<DeckSettings, int> get, Action<DeckSettings, int> set) => new(id, title)
    {
        Value = Bind(get, set), OptionText = now => IdleTimeText(Convert.ToInt32(now, CultureInfo.InvariantCulture)),
        Control = row =>
        {
            int Now() => Convert.ToInt32(ValueOf(row), CultureInfo.InvariantCulture);
            return ScaleControl(title, 0, IdleTimes.Steps.Count - 1, 1, "", () => IdleTimes.IndexOf(Now()), at => SetRow(row, IdleTimes.Steps[(int)Math.Round(at)]), words: () => IdleTimeText(Now()), typed: text =>
            {
                if (IdleTimes.Parse(text, IdleTimes.InMinutes(Now())) is not { } seconds) return null;
                int next = IdleTimes.Nearest(seconds);
                if (next != seconds) Toast(Loc.T($"“{title}”已设为最接近的 {IdleTimeText(next)}", $"{title} is set to the nearest, {IdleTimeText(next)}"));
                return IdleTimes.IndexOf(next);
            });
        }
    };
    private static string IdleTimeText(int seconds) => IdleTimes.InMinutes(seconds) ? Loc.T($"{IdleTimes.Amount(seconds)} 分钟", $"{IdleTimes.Amount(seconds)} min") : Loc.T($"{IdleTimes.Amount(seconds)} 秒", $"{IdleTimes.Amount(seconds)} s");
    // words: shown in the number's place when they are not empty ("自定义" where the values it sets differ). typed: what a typed text
    // stands for, null when it is nothing, where it is not a number in the unit.
    private RowControl ScaleControl(string title, double min, double max, double step, string unit, Func<double> get, Action<double> put, Func<(double Min, double Max)>? limits = null, Func<string?>? words = null, Func<string, double?>? typed = null)
    {
        var slider = new Slider { Style = (Style)FindResource(min < 0 ? "SettingsCenteredSlider" : "SettingsSlider"), Minimum = min, Maximum = max, SmallChange = step, LargeChange = step * 5, TickFrequency = step, IsSnapToTickEnabled = true, IsMoveToPointEnabled = true, VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(slider, title);
        var (number, show) = NumberControl(title, () => (slider.Minimum, slider.Maximum), step, unit, get, put, words, 126, typed);
        bool filling = false;
        slider.ValueChanged += (_, _) => { if (filling) return; double now = Math.Round(slider.Value, 2); if (Math.Abs(now - get()) > step / 100) put(now); };
        // From 0, wherever it stands between the least and the greatest value, to the knob.
        void Centre()
        {
            if (slider.Template?.FindName("CenterFill", slider) is not FrameworkElement fill || slider.Template.FindName("CenterTick", slider) is not FrameworkElement tick) return;
            double track = slider.ActualWidth - 16, span = slider.Maximum - slider.Minimum;
            if (track <= 0 || span <= 0) { fill.Width = 0; tick.Visibility = Visibility.Hidden; return; }
            double X(double at) => 8 + track * (Math.Clamp(at, slider.Minimum, slider.Maximum) - slider.Minimum) / span;
            double zero = X(0), knob = X(slider.Value);
            fill.Margin = new Thickness(Math.Min(zero, knob), 0, 0, 0); fill.Width = Math.Abs(knob - zero);
            tick.HorizontalAlignment = HorizontalAlignment.Left; tick.Margin = new Thickness(zero - .5, 0, 0, 0); tick.Visibility = Visibility.Visible;
        }
        if (min < 0) { slider.Loaded += (_, _) => Centre(); slider.SizeChanged += (_, _) => Centre(); slider.ValueChanged += (_, _) => Centre(); }
        var line = new DockPanel { Width = 380 }; DockPanel.SetDock(number, Dock.Right); slider.Margin = new Thickness(0, 0, 14, 0); line.Children.Add(number); line.Children.Add(slider);
        return new(line, () =>
        {
            filling = true;
            if (limits?.Invoke() is { } range) { slider.Minimum = range.Min; slider.Maximum = Math.Max(range.Min, range.Max); slider.IsEnabled = range.Max > range.Min; }
            // A value between two steps, set on the panel or typed, stands where it is.
            double now = get(); slider.IsSnapToTickEnabled = Math.Abs(Math.Round((now - slider.Minimum) / step) * step + slider.Minimum - now) < .001; slider.Value = now;
            filling = false; if (min < 0) Centre(); show();
        }, Wide: true);
    }
    // A framed number with its unit and steppers.
    private (Border Element, Action Show) NumberControl(string title, Func<(double Min, double Max)> limits, double step, string unit, Func<double> get, Action<double> put, Func<string?>? words = null, double width = double.NaN, Func<string, double?>? typedAs = null)
    {
        static string Write(double value) => value.ToString("0.##", CultureInfo.InvariantCulture);
        var box = new TextBox { Style = (Style)FindResource("SettingsNumber"), Width = double.IsNaN(width) ? 40 : double.NaN, VerticalAlignment = VerticalAlignment.Center }; AutomationProperties.SetName(box, Loc.T(title + "数值", title + " value"));
        var units = TextLine(unit, 11, TextTertiary); units.Margin = new Thickness(4, 0, 6, 0); units.VerticalAlignment = VerticalAlignment.Center;
        RepeatButton Stepper(string sign, string name, int way)
        {
            var button = new RepeatButton { Style = (Style)FindResource("SettingsStepper"), Content = sign }; AutomationProperties.SetName(button, name);
            button.Click += (_, _) => { var (low, high) = limits(); double next = Math.Clamp(Math.Round(get() + way * step, 2), low, high); if (next != get()) put(next); Show(); };
            return button;
        }
        var chip = NumberBox.Create(box, Inked(units), Stepper("−", Loc.T("减少" + title, "Decrease " + title), -1), Stepper("+", Loc.T("增加" + title, "Increase " + title), 1), UI.Brush(Divider), UI.Brush(_palette.Input), UI.Brush(_palette.InputBorder));
        chip.Width = width; FieldFocus(chip, box, () => UI.Brush(_palette.InputBorder));
        void Show() { if (box.IsKeyboardFocusWithin && box.IsModified()) return; var special = words?.Invoke(); box.Text = string.IsNullOrEmpty(special) ? Write(get()) : special; units.Visibility = string.IsNullOrEmpty(special) ? Visibility.Visible : Visibility.Collapsed; box.Margin = new Thickness(0, 0, string.IsNullOrEmpty(special) ? 0 : 6, 0); box.MarkClean(); }
        void Commit()
        {
            if (!box.IsModified()) return;
            box.MarkClean();
            if ((typedAs is null ? TypedNumber.Parse(box.Text, unit) : typedAs(box.Text)) is { } typed)
            {
                var (low, high) = limits(); double next = Math.Clamp(typed, low, high); string its = unit == "%" ? "%" : unit.Length > 0 ? " " + unit : "";
                if (next != typed) Toast(Loc.T($"“{title}”的范围是 {Write(low)}–{Write(high)}{its}，已设为 {Write(next)}{its}", $"{title} can be {Write(low)}–{Write(high)}{its}. Set to {Write(next)}{its}."));
                if (next != get() || !string.IsNullOrEmpty(words?.Invoke())) put(next);
            }
            else Toast(Loc.T($"“{title}”需要输入数字，没有更改", $"{title} needs a number. Nothing was changed."));
            Show();
        }
        box.LostKeyboardFocus += (_, _) => Commit();
        box.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter) { Commit(); e.Handled = true; }
            else if (e.Key == Key.Escape && box.IsModified()) { box.MarkClean(); Show(); e.Handled = true; }
            else if (e.Key is Key.Up or Key.Down) { Commit(); var (low, high) = limits(); double next = Math.Clamp(Math.Round(get() + (e.Key == Key.Up ? step : -step), 2), low, high); if (next != get()) put(next); Show(); e.Handled = true; }
        };
        return (chip, Show);
    }

    // Buttons at the right. enabled and name are asked on each refresh.
    private sealed record RowButton(string Name, Action Do, bool Plain = false, Func<bool>? Enabled = null, Func<string>? NameNow = null)
    {
        // The page on the web it leads to: it is then drawn as a link (WebLink), as every way out of the window is.
        public string? Url { get; init; }
        public static RowButton Web(string name, string url) => new(name, () => { }) { Url = url };
    }
    private RowSpec ButtonRow(string id, string title, params RowButton[] buttons) => new RowSpec(id, title)
    {
        Control = _ =>
        {
            var line = new StackPanel { Orientation = Orientation.Horizontal }; var updates = new List<Action>();
            foreach (var one in buttons)
            {
                if (one.Url is { } url)
                {
                    var link = WebLink(one.Name, url, title + " · " + one.Name); link.Margin = new Thickness(line.Children.Count == 0 ? 0 : 8, 0, 0, 0); line.Children.Add(link);
                    continue;
                }
                var button = ActionButton(one.NameNow?.Invoke() ?? one.Name, one.Do); button.Style = (Style)FindResource(one.Plain ? "SettingsButton" : "SettingsOutlineButton"); button.FontSize = 12.5; button.MinHeight = 30; button.Padding = new Thickness(one.Plain ? 10 : 13, 0, one.Plain ? 10 : 13, 0);
                button.Margin = new Thickness(line.Children.Count == 0 ? 0 : 8, 0, one.Plain && one == buttons[^1] ? -11 : 0, 0); line.Children.Add(button);
                AutomationProperties.SetName(button, title + " · " + one.Name);
                updates.Add(() => { button.IsEnabled = one.Enabled?.Invoke() ?? true; if (one.NameNow is { } now) { button.Content = now(); AutomationProperties.SetName(button, title + " · " + now()); } });
            }
            return new(line, () => { foreach (var update in updates) update(); });
        }
    }.Buttons([.. buttons.Select(one => one.Name)]);
    // Words at the right: a fact, or the present choice of a row whose body holds the choices.
    private RowSpec StatusRow(string id, string title, Func<string> text, RowValue? value = null) => new(id, title)
    { Value = value, Control = _ => { var words = TextLine("", 12.5, TextSecondary); return new(Inked(words), () => words.Text = text()); } };
    // Leads to a page below or to another row. The whole row takes the click.
    private RowSpec OpenRow(string id, string title, Func<SettingsPlace> place, Func<string>? text = null) => new(id, title)
    {
        Opens = place,
        Control = _ =>
        {
            var words = TextLine("", 12.5, TextSecondary); words.VerticalAlignment = VerticalAlignment.Center; words.TextTrimming = TextTrimming.CharacterEllipsis; words.MaxWidth = 320;
            var arrow = Stroke("M 1,1 L 5,5 L 1,9", 6, 10, TextSecondary); arrow.Margin = new Thickness(8, 0, 0, 0);
            var line = new StackPanel { Orientation = Orientation.Horizontal }; line.Children.Add(Inked(words)); line.Children.Add(arrow);
            // The fill under the pointer reaches as far past the arrow as before the words; at rest the arrow ends where the controls above and below do.
            var button = Lined(ActionButton("", () => Go(place())), line); button.Height = 30; button.Padding = new Thickness(10, 0, 10, 0); button.Margin = new Thickness(0, 0, -10, 0); AutomationProperties.SetName(button, title);
            button.Loaded += (_, _) =>
            {
                if (!_drawn.TryGetValue(id, out var drawn) || drawn.Element.Tag is not null) return;
                drawn.Element.Tag = "open"; drawn.Element.Cursor = Cursors.Hand;
                drawn.Element.MouseLeftButtonUp += (_, e) => { if (e.Handled || !button.IsEnabled || e.OriginalSource is DependencyObject from && Within<ButtonBase>(from, drawn.Element)) return; Go(place()); };
            };
            return new(button, () => words.Text = text?.Invoke() ?? "");
        }
    };
    private static bool Within<T>(DependencyObject from, DependencyObject until) where T : DependencyObject
    { for (DependencyObject? at = from; at is not null && at != until; at = at is Visual ? VisualTreeHelper.GetParent(at) : LogicalTreeHelper.GetParent(at)) if (at is T) return true; return false; }
    // A control made elsewhere; update runs on each refresh.
    private static RowSpec CustomRow(string id, string title, Func<(FrameworkElement Element, Action? Update)> make, RowValue? value = null) => new(id, title)
    { Value = value, Control = _ => { var (element, update) = make(); return new(element, update ?? (() => { })); } };
    // Several values under one control: the transparency of the whole surface over that of its parts, a page's preset sizes.
    private void SetRows(IEnumerable<(RowSpec Row, object? Value)> values)
    {
        var list = values.Where(one => one.Row.Value is not null).ToList(); var next = S.Copy();
        foreach (var (row, value) in list) if (!row.Value!.Outside) row.Value.Set(next, value);
        WriteRows([.. list.Select(one => one.Row)], next, [.. list.Where(one => one.Row.Value!.Outside)]);
    }
    // next: the settings with the rows' values in them. outside: the values of those kept elsewhere.
    private void WriteRows(IReadOnlyList<RowSpec> rows, DeckSettings next, IReadOnlyList<(RowSpec Row, object? Value)> outside) => OnceRefreshed(() =>
    {
        foreach (var (row, value) in outside) row.Value!.Set(S, value);
        var inside = rows.Where(row => !row.Value!.Outside).Select(row => row.Value!).ToList();
        if (inside.Count > 0 || !RowValue.Same(S, next))
        {
            bool alike = inside.Count > 0 && inside.All(value => value.Refresh == inside[0].Refresh) && next.CurrentProfile == S.CurrentProfile;
            Action write = () => Write(next, alike ? inside[0].Refresh : DeckRefresh.All);
            foreach (var around in inside.Select(value => value.Around).OfType<Action<Action>>().Distinct()) { var within = write; write = () => around(within); }
            write();
        }
        // What several rows ask for, such as building the window again, is done once.
        foreach (var changed in rows.Select(row => row.Changed).OfType<Action>().Distinct()) changed();
    });

    // A colored text button inside or beside running text.
    private Button TextLink(string text, Action act, double size = 13)
    {
        var link = ActionButton(text, act); link.Style = (Style)FindResource("SettingsInlineLink"); link.FontSize = size; link.VerticalAlignment = VerticalAlignment.Center; AutomationProperties.SetName(link, text); return link;
    }
    // Leads to a page on the web: the words and the mark of leaving the window. about: what it is to a screen reader, where the words
    // alone do not say. size: that of the words, 12 among the small words under a row.
    private Button WebLink(string text, string url, string? about = null, double size = 13)
    {
        var words = TextLine(text, size, _palette.Link); words.VerticalAlignment = VerticalAlignment.Center;
        var mark = Stroke(WebMark, size, size, _palette.Link, size / 13);
        var link = TextLink("", () => OpenWeb(url), size); Lined(link, new StackPanel { Orientation = Orientation.Horizontal, Children = { Inked(words), mark } }); mark.Margin = new Thickness(WebMarkGap, 0, 0, 0); link.ToolTip = Uri.UnescapeDataString(url);
        AutomationProperties.SetName(link, about ?? text); StandEven(link); return link;
    }
    // The mark of leaving the window, a square with an arrow out of its corner, drawn 13 high; and how far it stands after the words.
    private const string WebMark = "M 5,2.5 H 2 V 11.5 H 11 V 8.5 M 7.5,2 H 11.5 V 6 M 11.5,2 L 6,7.5";
    private const double WebMarkGap = 5;
    private void OpenWeb(string url) => OpenOutside(() => UI.OpenUrl(url));
    // One device pixel taller where the room above and below it in its line would be an odd number of pixels: a link has no frame to be seen,
    // so its words are to be in the middle of the line, and the half pixel lost in placing the link came on top of the one lost in its words.
    private static void StandEven(Button link)
    {
        void Fit(object? sender, EventArgs e)
        {
            if (!link.IsVisible || VisualTreeHelper.GetParent(link) is not FrameworkElement { ActualHeight: > 0 } line || VisualTreeHelper.GetChildrenCount(link) == 0) return;
            double pixels = UI.PixelsPerDip(link);
            int own = (int)Math.Round(((UIElement)VisualTreeHelper.GetChild(link, 0)).DesiredSize.Height * pixels), room = (int)Math.Round(line.ActualHeight * pixels) - own;
            double least = room > 0 && room % 2 == 1 ? (own + 1) / pixels : 0;
            if (Math.Abs(link.MinHeight - least) > 1e-6) link.MinHeight = least;
        }
        link.Loaded += (_, _) => { link.LayoutUpdated -= Fit; link.LayoutUpdated += Fit; };
        link.Unloaded += (_, _) => link.LayoutUpdated -= Fit;
    }
    // The "how it works" of a section, a file of the documentation.
    private Button GuideLink(string file, string about) => WebLink(Loc.T("使用说明", "How it works"), Updates.GitHubUpdates.RepositoryUrl + Loc.T("/blob/main/docs/zh-CN/", "/blob/main/docs/en-US/") + file, about);
    // A link inside a line of text: the accent color, underlined under the pointer or with keyboard focus.
    private System.Windows.Documents.Hyperlink InlineLink(string text, Action act) => InlineLink(text, act, null);
    // One that leads to a page on the web: the mark of leaving the window follows its words in the line, as in WebLink.
    private System.Windows.Documents.Hyperlink InlineLink(string text, string url)
    {
        string shown = Uri.UnescapeDataString(url); var mark = new InlineMark(WebMark, UI.Brush(_palette.Link), CompactText.Kind(text)) { ToolTip = shown };
        var link = InlineLink(text, () => OpenWeb(url), mark); link.ToolTip = shown; return link;
    }
    // mark: what follows the words as a part of the link. A space that does not break keeps the two on one line, and the line under
    // the link runs on under both.
    private System.Windows.Documents.Hyperlink InlineLink(string text, Action act, InlineMark? mark)
    {
        var link = new System.Windows.Documents.Hyperlink(new System.Windows.Documents.Run(text)) { Foreground = UI.Brush(_palette.Link), TextDecorations = null, Cursor = Cursors.Hand, FocusVisualStyle = (Style)FindResource("SettingsSoftFocus") };
        void Underline() => link.TextDecorations = link.IsMouseOver || link.IsKeyboardFocused || mark is { IsMouseOver: true } ? TextDecorations.Underline : null;
        link.MouseEnter += (_, _) => Underline(); link.MouseLeave += (_, _) => Underline();
        link.GotKeyboardFocus += (_, _) => Underline(); link.LostKeyboardFocus += (_, _) => Underline();
        link.Click += (_, _) => act();
        AutomationProperties.SetName(link, text);
        if (mark is null) return link;
        link.Inlines.Add(new System.Windows.Documents.Run(InlineMark.Glue)); link.Inlines.Add(new System.Windows.Documents.InlineUIContainer(mark) { BaselineAlignment = BaselineAlignment.Baseline });
        // An element of its own in the text: the pointer over it is not over the link, so it answers the pointer as the link's words do.
        bool pressed = false; mark.Cursor = Cursors.Hand;
        mark.MouseEnter += (_, _) => Underline(); mark.MouseLeave += (_, _) => { pressed = false; Underline(); };
        mark.MouseLeftButtonDown += (_, e) => { pressed = true; link.Focus(); e.Handled = true; };
        mark.MouseLeftButtonUp += (_, e) => { if (pressed) { pressed = false; act(); } e.Handled = true; };
        return link;
    }
}

// Whether the words in a number box were typed since they were last shown, so a refresh does not take them away.
internal static class TypedText
{
    private static readonly DependencyProperty CleanProperty = DependencyProperty.RegisterAttached("Clean", typeof(string), typeof(TypedText), new PropertyMetadata(""));
    public static void MarkClean(this TextBox box) => box.SetValue(CleanProperty, box.Text);
    public static bool IsModified(this TextBox box) => (string)box.GetValue(CleanProperty) != box.Text;
}

// The frame of one row, which a screen reader reads as a group under the row's name.
internal sealed class RowFrame : Border
{
    protected override System.Windows.Automation.Peers.AutomationPeer OnCreateAutomationPeer() => new Peer(this);
    private sealed class Peer(RowFrame owner) : System.Windows.Automation.Peers.FrameworkElementAutomationPeer(owner)
    {
        protected override System.Windows.Automation.Peers.AutomationControlType GetAutomationControlTypeCore() => System.Windows.Automation.Peers.AutomationControlType.Group;
    }
}
