using BrimDeck.Core;

namespace BrimDeck;

// The demonstrations: a small desktop that plays what a setting does, for settings that words alone do not explain.
public sealed partial class SettingsWindow
{
    private void OpenDemo(string name, string? argument, RowSpec row) => Toast(Loc.T("演示尚未完成", "This demo is not ready yet"));
}
