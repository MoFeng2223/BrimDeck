using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using BrimDeck.Native;

// A topmost window is only a cover when it can hide the panel. Cursor and trail overlays are click-through tool windows:
// their bounding box moves with the pointer but almost all of it is transparent. Treating that box as a cover makes the
// mirror copy the translucent panel over itself, leaving a dark rectangle under the pointer.
internal static class TopmostCoverChecks
{
    public static void Run(Action<string, bool> check)
    {
        var window = new Window
        {
            Width = 96, Height = 48, Left = 90, Top = 90, ShowActivated = false, ShowInTaskbar = false,
            WindowStyle = WindowStyle.None, AllowsTransparency = true, Background = Brushes.Transparent,
        };
        Process? overlay = null;
        try
        {
            window.Show();
            nint panel = new WindowInteropHelper(window).Handle;
            if (!GetWindowRect(panel, out var bounds)) { check("topmost cover: test panel has bounds", false); return; }
            var island = new Rect(bounds.Left, bounds.Top, bounds.Right - bounds.Left, bounds.Bottom - bounds.Top);
            int x = (int)island.Left + 12, y = (int)island.Top + 8;
            const int width = 64, height = 36;

            // TopmostCover ignores this process's own windows, so another process creates the covering window.
            overlay = Process.Start(new ProcessStartInfo(Environment.ProcessPath!)
            {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true,
                RedirectStandardOutput = true, RedirectStandardError = true,
                ArgumentList = { "--topmost-overlay-helper", x.ToString(), y.ToString(), width.ToString(), height.ToString() },
            });
            if (overlay is null || overlay.StandardOutput.ReadLine() != "READY")
            {
                check("topmost cover: helper created the topmost window", false);
                return;
            }
            using var host = new WindowsHost(WindowsHost.PrimaryMonitor, () => panel, () => island, () => true);
            var expected = new Rect(x, y, width, height);
            check("topmost cover: a topmost tool window above the panel still counts", host.TopmostCover(island, island) == expected);

            overlay.StandardInput.WriteLine("transparent");
            overlay.StandardInput.Flush();
            check("topmost cover: helper made the overlay click-through", overlay.StandardOutput.ReadLine() == "OK");
            check("topmost cover: a click-through tool overlay is not a cover", host.TopmostCover(island, island) is null);
        }
        finally
        {
            if (overlay is not null)
            {
                if (!overlay.HasExited)
                {
                    overlay.StandardInput.WriteLine("quit");
                    overlay.StandardInput.Flush();
                    if (!overlay.WaitForExit(2000)) overlay.Kill(true);
                }
                overlay.Dispose();
            }
            window.Close();
        }
    }

    // Child-process mode: a real topmost tool window in another process, toggled into FluidCursor's click-through style.
    public static int RunOverlayHelper(string[] args)
    {
        if (args.Length != 5 || !int.TryParse(args[1], out int x) || !int.TryParse(args[2], out int y)
            || !int.TryParse(args[3], out int width) || !int.TryParse(args[4], out int height)) return 2;
        nint overlay = CreateWindowExW(0x8 | 0x80 | 0x08000000, "STATIC", "", 0x80000000 | 0x10000000,
            x, y, width, height, 0, 0, 0, 0);
        if (overlay == 0) return 3;
        try
        {
            SetWindowPos(overlay, new nint(-1), x, y, width, height, 0x10 | 0x40);
            Console.WriteLine("READY");
            Console.Out.Flush();
            while (Console.ReadLine() is { } command)
            {
                if (command == "quit") break;
                if (command != "transparent") continue;
                long exStyle = GetWindowLongPtr(overlay, -20).ToInt64();
                SetWindowLongPtr(overlay, -20, new nint(exStyle | 0x20)); // WS_EX_TRANSPARENT, as on FluidCursor's overlay
                Console.WriteLine("OK");
                Console.Out.Flush();
            }
            return 0;
        }
        finally { DestroyWindow(overlay); }
    }

    [StructLayout(LayoutKind.Sequential)] private struct RECT { public int Left, Top, Right, Bottom; }
    [DllImport("user32", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern nint CreateWindowExW(uint exStyle, string className, string title, uint style,
        int x, int y, int width, int height, nint parent, nint menu, nint instance, nint parameter);
    [DllImport("user32")] private static extern bool DestroyWindow(nint window);
    [DllImport("user32")] private static extern bool SetWindowPos(nint window, nint after, int x, int y, int width, int height, uint flags);
    [DllImport("user32")] private static extern bool GetWindowRect(nint window, out RECT rect);
    [DllImport("user32", EntryPoint = "GetWindowLongPtrW")] private static extern nint GetWindowLongPtr(nint window, int index);
    [DllImport("user32", EntryPoint = "SetWindowLongPtrW")] private static extern nint SetWindowLongPtr(nint window, int index, nint value);
}
