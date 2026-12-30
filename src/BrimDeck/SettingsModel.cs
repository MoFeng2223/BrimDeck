using System.Text.Json;
using System.Windows;
using BrimDeck.Core;

namespace BrimDeck;

// What the settings window shows, described apart from how it is drawn: pages, their sections, and the rows in them. Each page is
// described in a file of its own (SettingsPage.<Name>.cs); SettingsShell draws the window and SettingsRows the rows. Search,
// "restore defaults", links from one row to another and the reasons a row is unavailable all read these descriptions, so a new
// setting needs only its row.

// The pages, in the order of the list at the window's left.
public enum SettingsPage { Features, General, Look, Window, Controls, Profiles, Usage, Music, Monitor, Shelf, Devices, Weather, Notices, Agents, Planner, Clock, About }

// A place in the settings: a page, a section of it, a page below it (Sub) and one row. Only the page is needed.
public readonly record struct SettingsPlace(SettingsPage Page, string? Section = null, string? Sub = null, string? Row = null);

internal sealed class PageSpec
{
    public required SettingsPage Id { get; init; }
    public required string Title { get; init; }
    // The heading the page stands under in the list; empty for the feature switches, which stand alone above it.
    public string Group { get; init; } = "";
    // The icon's strokes in a 16 DIP box.
    public string Icon { get; init; } = "";
    public string[] Words { get; init; } = [];
    public required List<SectionSpec> Sections { get; init; }
    // Pages below this one: those known in advance, and those of things the user adds (an application, a player), made as they are opened.
    public List<SubSpec> Subs { get; init; } = [];
    public Func<string, SubSpec?>? MakeSub { get; init; }
    // The pages MakeSub can make now, for search.
    public Func<IEnumerable<(string Id, string Title)>>? MadeSubs { get; init; }
    // Whether they are pages to open. Otherwise they only describe what the page shows one at a time, for restoring all of it.
    public bool SubsOpen { get; init; } = true;
    // The page itself says what of these the search finds, with those not made yet (SettingsWindow._alsoFound).
    public bool SubsListed { get; init; }
    // The icon of one of the pages below, for the search; null for the page's own.
    public Func<string, FrameworkElement?>? SubIcon { get; init; }
    // The feature this page sets up; while it is off its rows are unavailable, which one line at the top of the page says.
    public SettingsPage? Feature { get; init; }
    // What restoring the page's defaults leaves as it is, said in the question before it.
    public string? Keeps { get; init; }
    // Something to look at above the sections, such as an error; null when there is nothing. Asked again on every refresh with BannerKey changed.
    public Func<FrameworkElement?>? Banner { get; init; }
    public Func<object?>? BannerKey { get; init; }
    // Runs as the page is opened and as it is left, for what is watched only while the page is on screen.
    public Action? Entered { get; init; }
    public Action? Left { get; init; }
}

internal sealed class SubSpec
{
    public required string Id { get; init; }
    public required string Title { get; init; }
    // The title where it can change while the page is open (a name edited on it).
    public Func<string>? TitleNow { get; init; }
    // Whether what the page was made for has given way to something else: it is then made again, and never brought up to date.
    public Func<bool>? Outdated { get; init; }
    // A short page: it comes up complete, so that what is made below the window afterwards does not change the scroll bar again.
    public bool Whole { get; init; }
    // The section of the page this one opens from, and the page below the same page it opens from, if any.
    public required string Section { get; init; }
    public string? Parent { get; init; }
    public required List<SectionSpec> Sections { get; init; }
    // Under the page, in view however far it is scrolled: what is still to be saved.
    public Func<FrameworkElement>? Footer { get; init; }
    // Saves what is typed and not saved yet, and ends once it is.
    public Func<Task>? Commit { get; init; }
}

internal sealed class SectionSpec
{
    public string Id { get; init; } = "";
    public string Title { get; init; } = "";
    // The words of the section's tab, where the title is too long for it.
    public string? Tab { get; init; }
    public Func<string>? Help { get => field ?? (LinkedHelp is { } linked ? () => linked().Text : null); init; }
    // The same with names of settings in it that lead to them, in place of Help.
    public Func<LinkedText>? LinkedHelp { get; init; }
    // The demonstration shown from beside the title (SettingsDemos.cs), for what the section's rows have in common.
    public string? Demo { get; init; }
    public string[] Words { get; init; } = [];
    // Right after the title: a button for the whole section.
    public Func<FrameworkElement>? Beside { get; init; }
    // At the right of the title.
    public Func<FrameworkElement>? Action { get; init; }
    // Between the title and the rows: a preview.
    public Func<FrameworkElement>? Top { get; init; }
    public List<RowSpec> Rows { get; init; } = [];
    // Draws the rows itself, in place of a line for each: a table with several of them on one line. It enters each in _drawn.
    public Func<FrameworkElement>? Table { get; init; }
    public Func<DeckSettings, bool>? Shown { get; init; }
}

// A value a row sets. Most are members of DeckSettings; Outside ones are kept elsewhere (the updates' own file, Windows) and their
// Get and Set leave the settings given to them alone.
internal sealed class RowValue
{
    public required Func<DeckSettings, object?> Get { get; init; }
    public required Action<DeckSettings, object?> Set { get; init; }
    public Func<DeckSettings, object?>? Default { get; set; }
    public Func<object?, string>? Text { get; set; }
    public DeckRefresh Refresh { get; set; } = DeckRefresh.All;
    public bool Outside { get; init; }
    // Wraps the writing of the value, for what has to look before and after it (the window rules).
    public Action<Action>? Around { get; set; }

    // Lists and what holds them are compared by what is in them. A value type says itself whether it is equal: a tuple's fields are
    // not written to JSON, so two different ones would look the same there.
    public static bool Same(object? a, object? b) => Equals(a, b) || a is not null && b is not null && a.GetType() == b.GetType()
        && !a.GetType().IsValueType && a is not string && JsonSerializer.Serialize(a) == JsonSerializer.Serialize(b);
}

// Something a row needs before it can be used. Row: the row to change first, which a name in the reason links to.
// RowNow: that row where it depends on the settings as they are.
internal sealed record RowNeed(Func<DeckSettings, bool> Met, string? Row = null, LinkedText? Reason = null)
{
    public string? Row { get => RowNow?.Invoke() ?? field; init; } = Row;
    public Func<string>? RowNow { get; init; }
}

// Words with the names of settings in them, each a link to its row. They are written with those names in brackets: "[name]" leads to the
// row the words are said about (RowNeed.Row), "[name|row]" to a row of its own.
internal sealed partial record LinkedText(string Text, params LinkedText.Name[] Names)
{
    internal readonly record struct Name(int At, int Length, string? Row);
    [return: System.Diagnostics.CodeAnalysis.NotNullIfNotNull(nameof(written))]
    public static implicit operator LinkedText?(string? written)
    {
        if (written is null) return null;
        var names = new List<Name>(); var words = new System.Text.StringBuilder(); int from = 0;
        foreach (System.Text.RegularExpressions.Match name in Bracketed().Matches(written))
        {
            words.Append(written, from, name.Index - from); from = name.Index + name.Length;
            names.Add(new(words.Length, name.Groups[1].Length, name.Groups[2].Success ? name.Groups[2].Value : null)); words.Append(name.Groups[1].Value);
        }
        return new(words.Append(written, from, written.Length - from).ToString(), [.. names]);
    }
    // The name of a row, which may have any characters, in place of {0}.
    public static LinkedText With(string words, string name) => new(words.Replace("{0}", name), new Name(words.IndexOf("{0}", StringComparison.Ordinal), name.Length, null));
    public LinkedText After(string words) => new(words + Text, [.. Names.Select(name => name with { At = name.At + words.Length })]);
    [System.Text.RegularExpressions.GeneratedRegex(@"\[([^\[\]|]+)(?:\|([^\[\]|]+))?\]")] private static partial System.Text.RegularExpressions.Regex Bracketed();
}

internal enum MessageKind { Plain, Good, Caution, Bad }
// What can be done about a state, as a link after the words that tell of it. A pair of words and what they do is one.
internal sealed record RowAction(string Label, Action Do)
{
    // The page on the web it opens: the link then carries the mark of leaving the window (SettingsWindow.InlineLink, WebLink).
    public string? Url { get; init; }
    public string? Tip { get; init; }
    public static RowAction Web(string label, string url) => new(label, () => { }) { Url = url };
    public static implicit operator RowAction((string Label, Action Do) action) => new(action.Label, action.Do);
}
// A line under a row about its present state, with links to what can be done about it.
internal sealed record RowMessage(string Text, MessageKind Kind = MessageKind.Plain, params RowAction[] Actions)
{
    // The names of settings in the text that lead to them.
    public LinkedText.Name[] Names { get; init; } = [];
    public static RowMessage Linked(LinkedText text, MessageKind kind = MessageKind.Plain) => new(text.Text, kind) { Names = text.Names };
}

// A row's control: the element, and what brings it up to date with the settings. Wide: it takes the sliders' column. Fit: a
// segmented control that a drop-down can stand in for where the row is too narrow (SettingsRows.FitRows).
internal sealed record RowControl(FrameworkElement Element, Action Update, bool Wide = false, SegmentFit? Fit = null);
// Make: makes the list, the first time it is needed.
internal sealed record SegmentFit(string Key, FrameworkElement Segments, FrameworkElement List, Action? Make = null);

// Something a row lists that the user added, for the search, which leads to the row. Id: what tells two of one name apart.
// Words: what else it is known by (a file's name beside the application's).
internal sealed record Held(string Name, string? Id = null)
{
    public IReadOnlyList<string> Words { get; init; } = [];
    // Leads to it, where that is not to the row as a whole.
    public Action? Go { get; init; }
}

internal sealed class RowSpec(string id, string title)
{
    public string Id { get; } = id;
    public string Title { get; } = title;
    public Func<string>? TitleNow { get; private set; }
    // What a row without a title of its own is called where it could not be shown (KnownAs). It is drawn nowhere else.
    public string? FailedName { get; private set; }
    public Func<string>? HelpText { get; private set; }
    // The description with the names of settings in it that lead to them (LinkedHelp); HelpText is the same words without the marks.
    public Func<LinkedText>? HelpLinks { get; private set; }
    public string? NoteText { get; private set; }
    public string[] WordList { get; private set; } = [];
    public string? SearchTitle { get; private set; }
    public bool Searched { get; private set; } = true;
    // Found after what has a fitting name, whatever it is found by: its own name is that of something else (an application's color).
    public bool IsFoundLast { get; private set; }
    // A search finds it without its switch beside the result: it is turned on its page, which reads first what that needs.
    public bool IsSwitchedThere { get; private set; }
    // The names of its present value for the search, where the control keeps the value itself. Without it a value with a name is
    // searched as the row words it (SettingsWindow.NowOf); a switch, an amount or a number is not.
    public Func<IEnumerable<string>>? FoundNow { get; private set; }
    // What the row lists that the user added (cities, profiles, devices), each found by its name.
    public Func<IEnumerable<Held>>? HeldNow { get; private set; }
    // The words on its buttons, which are searched.
    public string[] ButtonWords { get; private set; } = [];
    // Set in under the row above, which it belongs to.
    public bool IsUnder { get; private set; }
    // Usable while the page's feature is off.
    public bool IsFree { get; private set; }
    // Only the body is drawn: it says itself what the row is. The title names the row in a search.
    public bool IsBare { get; private set; }
    // The control on a line of its own under the title, for one too wide to stand beside it.
    public bool IsStacked { get; private set; }
    public (string Name, string? Argument)? DemoShown { get; private set; }
    public Func<RowSpec, RowControl>? Control { get; set; }
    // The control is made when the row first shows, for rows that seldom do. Wide: it takes the sliders' column (RowControl.Wide).
    public bool IsLate { get; private set; }
    public bool IsLateWide { get; private set; }
    public Func<FrameworkElement?>? BodyBuilder { get; private set; }
    public Func<object?>? BodyKey { get; private set; }
    public bool BodyFollows { get; private set; }
    // A row of the same page whose restore includes this one: while both differ from their defaults, only that one is listed.
    public string? PartOf { get; private set; }
    public List<RowNeed> Needs { get; } = [];
    public Func<DeckSettings, bool>? Shown { get; private set; }
    // Why the row is not on the page while Shown says no, for a search that finds it.
    public RowNeed? ShownNeed { get; private set; }
    // What makes the row visible before a link or a search goes to it (another tab, an opened group).
    public Action? Reveal { get; private set; }
    public Func<RowMessage?>? MessageNow { get; private set; }
    public RowValue? Value { get; set; }
    public Func<string>? ValueNow { get; private set; }
    public string? DefaultWords { get; private set; }
    // Values of other rows this one also sets (a size's presets), restored together with it. The page's restore does not list it again.
    public string[] Covers { get; private set; } = [];
    // Said instead of restoring the row with its page: where the data is kept, a paused sync.
    public string? KeepReason => _keepWhen?.Invoke() == false ? null : _keepReason;
    private string? _keepReason;
    private Func<bool>? _keepWhen;
    // Restores the row by a way of its own, with its own questions.
    public Action? OwnReset { get; private set; }
    // The restore button takes back a change that is not saved yet, while this says there is one. The page's restore leaves it alone.
    public Func<bool>? Unsaved { get; private set; }
    // Drawn in the app's own fonts even where the window follows the chosen one, so a font that is hard to read can be changed back.
    public bool IsPlain { get; private set; }
    public Action? Changed { get; private set; }
    // What choosing a value in the demonstration or in the search does, where the row's control does more than write it.
    public Action<object?>? Chosen { get; private set; }
    // Whether the control names the row a switch or a choice, for the words of a reason.
    public bool IsSwitch { get; init; }
    // Asked before the switch goes on; it stays off unless answered with true.
    public Func<bool>? Ask { get; init; }
    public Func<object?, string>? OptionText { get; init; }
    public string[] OptionWords { get; init; } = [];
    // The names of the choices for the search, where they are known only now or change (a list that depends on other settings).
    public Func<IEnumerable<string>>? OptionsNow { get; private set; }

    public SettingsPage Page { get; set; }
    public string Section { get; set; } = "";
    public string? Sub { get; set; }
    // On a page below: whether the section it stands in is shown (SectionSpec.Shown). While it is not, the row is not on the page.
    public Func<DeckSettings, bool>? SectionShown { get; set; }
    // Where a row leads that does nothing but open another place (OpenRow). Where that is a page below, the search finds the two
    // as one: the page, by the row's words as well.
    public Func<SettingsPlace>? Opens { get; init; }
    // The section's title inside a page below, and what tells rows of the same name apart in search and in lists of changes.
    public string? Of { get => _ofNow?.Invoke() ?? _of; set => _of = value; }
    private string? _of;
    private Func<string?>? _ofNow;

    public RowSpec Help(string text) { HelpText = () => text; return this; }
    public RowSpec Help(Func<string> text) { HelpText = text; return this; }
    // A description that names other settings: written as a reason is, "[name|row]" for each name that leads to its row.
    public RowSpec LinkedHelp(LinkedText text) { HelpText = () => text.Text; HelpLinks = () => text; return this; }
    // The same for words that change with what is set: asked each time they show.
    public RowSpec LinkedHelp(Func<LinkedText> text) { HelpText = () => text().Text; HelpLinks = text; return this; }
    public RowSpec Note(string text) { NoteText = text; return this; }
    public RowSpec Words(params string[] words) { WordList = [.. WordList, .. words]; return this; }
    public RowSpec Named(Func<string> title) { TitleNow = title; return this; }
    public RowSpec KnownAs(string name) { FailedName = name; return this; }
    public RowSpec FoundAs(string title) { SearchTitle = title; return this; }
    public RowSpec NotSearched() { Searched = false; return this; }
    public RowSpec FoundLast() { IsFoundLast = true; return this; }
    public RowSpec SwitchedThere() { IsSwitchedThere = true; return this; }
    public RowSpec FoundBy(Func<IEnumerable<string>> now) { FoundNow = now; return this; }
    public RowSpec Options(Func<IEnumerable<string>>? names) { OptionsNow = names; return this; }
    public RowSpec Holds(Func<IEnumerable<Held>> held) { HeldNow = held; return this; }
    public RowSpec Buttons(params string[] words) { ButtonWords = [.. ButtonWords, .. words]; return this; }
    // On a card of its own below the rows before it, in the same section: what those say of one another does not include it.
    public bool StartsCard { get; private set; }
    public RowSpec OnNewCard() { StartsCard = true; return this; }
    public RowSpec Under() { IsUnder = true; return this; }
    public RowSpec Free() { IsFree = true; return this; }
    public RowSpec Bare() { IsBare = true; return this; }
    public RowSpec Late(bool wide = false) { IsLate = true; IsLateWide = wide; return this; }
    public RowSpec Stacked() { IsStacked = true; return this; }
    public RowSpec Demo(string name, string? argument = null) { DemoShown = (name, argument); return this; }
    // key: the body is built again when it changes. The row's own value counts too, unless the body follows it by itself (follows).
    public RowSpec Body(Func<FrameworkElement?> build, Func<object?>? key = null, bool follows = false) { BodyBuilder = build; BodyKey = key; BodyFollows = follows; return this; }
    public RowSpec Within(string row) { PartOf = row; return this; }
    public RowSpec Need(Func<DeckSettings, bool> met, string? row = null, LinkedText? reason = null) { Needs.Add(new(met, row, reason)); return this; }
    public RowSpec NeedFrom(Func<string> row, Func<DeckSettings, bool> met, LinkedText reason) { Needs.Add(new(met, null, reason) { RowNow = row }); return this; }
    public RowSpec ShowIf(Func<DeckSettings, bool> shown, string? row = null, LinkedText? reason = null)
    { Shown = shown; if (row is not null || reason is not null) ShownNeed = new(shown, row, reason); return this; }
    // The same where the row is also away while something on the page is closed, which RevealBy opens: need says what it needs
    // beyond that, and the reason is given only while that is not met.
    public RowSpec ShowIf(Func<DeckSettings, bool> shown, Func<DeckSettings, bool> need, string? row, LinkedText? reason) { Shown = shown; ShownNeed = new(need, row, reason); return this; }
    public RowSpec RevealBy(Action reveal) { Reveal = reveal; return this; }
    public RowSpec Kind(string name) { Of = name; return this; }
    public RowSpec Kind(Func<string?> name) { _ofNow = name; return this; }
    public RowSpec Message(Func<RowMessage?> message) { MessageNow = message; return this; }
    // The words of the present value and of the default, in lists of what a restore changes and beside the restore button.
    public RowSpec Now(Func<string> text) { ValueNow = text; return this; }
    public RowSpec DefaultText(string text) { DefaultWords = text; return this; }
    // The default where it is not the one of new settings.
    public RowSpec Default(Func<DeckSettings, object?> value) { Value!.Default = value; return this; }
    // What the panels do for a change of this row; all of them lay out again unless said otherwise.
    public RowSpec Refresh(DeckRefresh refresh) { Value!.Refresh = refresh; return this; }
    // when: only while it says so, for a row that some of its values keep from being restored with its page.
    public RowSpec Keeps(string reason, Func<bool>? when = null) { _keepReason = reason; _keepWhen = when; return this; }
    public RowSpec ResetBy(Action reset) { OwnReset = reset; return this; }
    public RowSpec UndoBy(Func<bool> unsaved, Action undo) { Unsaved = unsaved; OwnReset = undo; return this; }
    public RowSpec PlainFonts() { IsPlain = true; return this; }
    public RowSpec Covering(params string[] rows) { Covers = rows; return this; }
    public RowSpec Around(Action<Action> write) { Value!.Around = write; return this; }
    // Runs after the user changes or restores the row.
    public RowSpec ChooseBy(Action<object?> choose) { Chosen = choose; return this; }
    public RowSpec After(Action changed) { Changed = changed; return this; }
}
