using System.Windows;
using BrimDeck.Core;

namespace BrimDeck;

// The demonstration of the notch that turns into the indicator under the pointer (DeckSettings.PointerOver).
public sealed partial class SettingsWindow
{
    private Demo PointerDemo(RowSpec row) => Compare(row, new[] { WindowBehavior.Normal, WindowBehavior.Line },
        rule => rule == WindowBehavior.Line ? Loc.T("鼠标移到上面时变成指示条，可以点击它原来挡住的内容；移到指示条上时仍可展开，鼠标离开后恢复原有样式。", "It becomes the indicator as the pointer comes, so what it covered can be clicked. The indicator still opens, and the style comes back once the pointer has left.")
            : Loc.T("鼠标移到上面时会展开，无法点击它挡住的内容。", "Pointing at it opens it, so what it covers cannot be clicked."),
        rule =>
        {
            var usual = DemoIsland.Rest(CompactStyle.Notch, Usual); var line = DemoIsland.Rest(CompactStyle.Line, null); var view = BrimDeck.DemoView.Top(1.5);
            // The third tab of a maximized browser lies under the notch (DemoWindowView.Browser); on its name, beside the indicator.
            var before = Page(DemoWindow.Max); var after = before with { Hit = true }; var tab = new Point(502, 24);
            var start = new DemoStep(Loc.T("刘海挡住了浏览器的标签页", "The notch covers a tab of the browser"), usual) { Window = before, Pointer = new Point(730, 300), View = view, Seconds = 1.6 };
            // As long as the pointer's way there, so that what the island does begins as the pointer arrives.
            var onto = start with { Caption = Loc.T("将鼠标移向标签页", "Move the pointer to the tab"), Pointer = tab, Seconds = DemoPointer.Travel };
            if (rule == WindowBehavior.Normal)
                return [start, onto, onto with { Caption = Loc.T("面板展开，无法单击标签页", "The panel opens, and the tab cannot be clicked"), Island = usual.Opened(UsualPanel), Seconds = 2.6 }];
            return [start, onto, onto with { Caption = Loc.T("BrimDeck 变成指示条，露出标签页", "BrimDeck becomes the indicator, and the tab shows"), Island = line, Seconds = 1.2 },
                onto with { Caption = Loc.T("单击标签页，切换到对应的网页", "Click the tab: its page comes up"), Island = line, Window = after, Act = DemoAct.Click, Leads = false, Seconds = 2.3 },
                onto with { Caption = Loc.T("将鼠标移到指示条上", "Move the pointer to the indicator"), Island = line, Window = after, Pointer = line.On(), Seconds = DemoPointer.Travel },
                onto with { Caption = Loc.T("面板照常展开", "The panel opens as usual"), Island = line.Opened(UsualPanel), Window = after, Pointer = line.On(), Seconds = 2.6 }];
        });
}
