using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using BrimDeck.Core;

namespace BrimDeck;

// How see-through the panel is: the background's and the content's slider, each setting every part of it at once. Its arrow shows a
// slider for each part, collapsed and expanded. While the parts differ, the number reads "自定义", and moving the slider sets them all
// alike again. Moving a slider shows the panel in the form its part belongs to; the first ones show the expanded panel.
public sealed partial class SettingsWindow
{
    private sealed record SeeThroughPart(string Id, string Title, bool Expanded, Func<DeckSettings, int> Get, Action<DeckSettings, int> Set);
    // The sliders whose parts are shown, kept while the window is open.
    private readonly HashSet<string> _openSeeThrough = [];
    // The arrow's column at the right, empty beside the parts, so that the sliders and the numbers of the section line up.
    private const double SeeThroughArrow = 28;

    private List<RowSpec> TransparencyRows() =>
    [
        .. SeeThrough("tBg", Loc.T("背景透明度", "Background transparency"), DeckSettings.MaxSurfaceTransparency, Loc.T("面板底色和边框的透明程度。", "How see-through the panel's background and outline are."),
            new("tCompactSurface", Loc.T("收起时的底色", "Collapsed background"), false, s => s.CompactSurfaceTransparency, (s, value) => s.CompactSurfaceTransparency = value),
            new("tCompactRim", Loc.T("收起时的边框", "Collapsed outline"), false, s => s.CompactRimTransparency, (s, value) => s.CompactRimTransparency = value),
            new("tExpandedSurface", Loc.T("展开时的底色", "Expanded background"), true, s => s.ExpandedSurfaceTransparency, (s, value) => s.ExpandedSurfaceTransparency = value),
            new("tExpandedRim", Loc.T("展开时的边框", "Expanded outline"), true, s => s.ExpandedRimTransparency, (s, value) => s.ExpandedRimTransparency = value)),
        .. SeeThrough("tFg", Loc.T("文字与图标透明度", "Text and icon transparency"), DeckSettings.MaxContentTransparency, Loc.T("面板上的文字、图标和图片一起变淡。", "The text, icons and pictures on the panel fade together."),
            new("tCompactContent", Loc.T("收起时的内容", "Collapsed content"), false, s => s.CompactContentTransparency, (s, value) => s.CompactContentTransparency = value),
            new("tExpandedContent", Loc.T("展开时的内容", "Expanded content"), true, s => s.ExpandedContentTransparency, (s, value) => s.ExpandedContentTransparency = value))
    ];

    private IEnumerable<RowSpec> SeeThrough(string id, string title, int max, string help, params SeeThroughPart[] parts)
    {
        string mixed = Loc.T("自定义", "Mixed");
        int? Shared() { int first = parts[0].Get(S); return parts.All(part => part.Get(S) == first) ? first : null; }
        void Open(bool open) { if (open) _openSeeThrough.Add(id); else _openSeeThrough.Remove(id); }
        yield return new RowSpec(id, title)
        {
            Control = _ =>
            {
                var made = ScaleControl(title, 0, max, 5, "%", () => Shared() ?? parts.Max(part => part.Get(S)),
                    now => { SetRows(parts.Select(part => (_rows[part.Id], (object?)(int)now))); ShowPreview(true); }, words: () => Shared() is null ? mixed : null);
                Button arrow = null!;
                arrow = ChevronButton(Loc.T("分别设置" + title, "Set the parts of " + title), () => { Open(!_openSeeThrough.Contains(id)); RefreshRows(); });
                AutomationProperties.SetAutomationId(arrow, "transparency-" + id);
                var line = Beside(made, arrow);
                return line with { Update = () => { made.Update(); PointArrow(arrow, _openSeeThrough.Contains(id)); } };
            }
        }.Covering([.. parts.Select(part => part.Id)]).DefaultText("0%").Now(() => Shared() is { } shared ? shared + "%" : mixed).Help(help).Words("透明", "半透明", "see-through");
        foreach (var part in parts)
            yield return new RowSpec(part.Id, part.Title)
            {
                Value = Bind(part.Get, part.Set), OptionText = now => now + "%",
                Control = row => Beside(ScaleControl(part.Title, 0, max, 5, "%", () => part.Get(S), now => { SetRow(row, (int)now); ShowPreview(part.Expanded); }), null)
            }.Under().ShowIf(_ => _openSeeThrough.Contains(id)).RevealBy(() => { Open(true); RefreshRows(); }).Words("透明", "半透明", "see-through");
    }
    private static RowControl Beside(RowControl slider, FrameworkElement? arrow)
    {
        KeepPreview(slider.Element); slider.Element.Width = double.NaN;
        var end = new Border { Width = SeeThroughArrow, Child = arrow }; if (arrow is not null) arrow.HorizontalAlignment = HorizontalAlignment.Right; DockPanel.SetDock(end, Dock.Right);
        var line = new DockPanel { Width = 380 }; line.Children.Add(end); line.Children.Add(slider.Element);
        return slider with { Element = line };
    }
}
