using BrimDeck.Core;

namespace BrimDeck;

// The demonstration of the collapsed panel that has not been used for a while (DeckSettings.Idle).
public sealed partial class SettingsWindow
{
    private Demo IdleDemo(RowSpec row) => Compare(row, Enum.GetValues<IdleBehavior>(),
        idle => idle switch
        {
            IdleBehavior.Normal => Loc.T("一直保持收起样式。", "It keeps the collapsed style."),
            IdleBehavior.Fade => Loc.T("一段时间没有使用后变透明，可以看清下方的内容；再次使用时恢复。", "After a while without use it fades, so what is beneath can be seen; it comes back when used."),
            IdleBehavior.Line => Loc.T("一段时间没有使用后变成一条细线；再次使用时恢复。", "After a while without use it becomes a thin line; it comes back when used."),
            _ => Loc.T("一段时间没有使用后隐藏；鼠标移到它原来的位置、收到通知或用快捷键展开后，重新显示。", "After a while without use it hides; moving the pointer to its place, a notice or the expand shortcut brings it back.")
        },
        idle =>
        {
            var usual = DemoIsland.Rest(CompactStyle.Notch, Usual); var line = DemoIsland.Rest(CompactStyle.Line, null); var window = Page(DemoWindow.Usual);
            var start = new DemoStep(StageUsual, usual) { Window = window, Pointer = Aside, Seconds = 1.2 };
            if (idle == IdleBehavior.Normal) return [start, start with { Caption = Loc.T("一段时间没有使用，仍保持不变", "After a while without use, it is still the same"), Seconds = 2.6 }];
            var (shown, does) = idle switch
            {
                IdleBehavior.Fade => (usual with { Opacity = 1 - new DeckSettings().IdleTransparency / 100d }, Loc.T("一段时间没有使用，BrimDeck 变透明", "After a while without use, BrimDeck fades")),
                IdleBehavior.Line => (line, Loc.T("一段时间没有使用，BrimDeck 变成指示条", "After a while without use, BrimDeck becomes the indicator")),
                _ => (usual.Hidden, Loc.T("一段时间没有使用，BrimDeck 隐藏", "After a while without use, BrimDeck hides"))
            };
            var gone = start with { Caption = does, Island = shown, Seconds = 2.2 };
            // As long as the pointer's way there, so that it comes back as the pointer arrives.
            var onto = gone with { Caption = idle == IdleBehavior.Hide ? Loc.T("将鼠标移到它原来的位置", "Move the pointer to its place") : Loc.T("将鼠标移到上面", "Move the pointer onto it"), Pointer = shown.On(), Seconds = DemoPointer.Travel };
            return [start, gone, onto, onto with { Caption = Loc.T("BrimDeck 恢复原来的样式", "BrimDeck is back as it was"), Island = usual, Seconds = 1.4 },
                onto with { Caption = Loc.T("面板照常展开", "The panel opens as usual"), Island = usual.Opened(UsualPanel), Seconds = 2.4 }];
        });
}
