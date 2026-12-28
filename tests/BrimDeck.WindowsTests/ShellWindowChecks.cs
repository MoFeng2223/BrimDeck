using BrimDeck.Native;

internal static class ShellWindowChecks
{
    public static void Run(Action<string, bool> check)
    {
        check("Windows 11 explorer XAML host and taskbars count as shell surfaces while folder windows stay apps",
            WindowsHost.IsShellClass("XamlExplorerHostIslandWindow")
            && WindowsHost.IsShellClass("Shell_TrayWnd") && WindowsHost.IsShellClass("Progman")
            && !WindowsHost.IsShellClass("CabinetWClass") && !WindowsHost.IsShellClass("Chrome_WidgetWin_1"));
    }
}
