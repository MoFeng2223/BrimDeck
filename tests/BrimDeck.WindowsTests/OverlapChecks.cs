using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using BrimDeck.Core;
using BrimDeck.Native;

// Which window over the collapsed panel's place the rules answer for (WindowsHost), with real windows of two other apps: this program
// started under two other names, each with a window far off every screen that never takes the focus.
internal static class OverlapChecks
{
    private const string Front = "OverlapFront", Behind = "OverlapBehind", Argument = "--overlap-window";
    [StructLayout(LayoutKind.Sequential)] private struct RECT { public int Left, Top, Right, Bottom; }
    [DllImport("user32")] private static extern bool GetWindowRect(IntPtr window, out RECT rect);
    [DllImport("user32")] private static extern IntPtr MonitorFromWindow(IntPtr window, uint flags);

    // The other app: it tells its window's handle and ends when its input closes.
    internal static int StandIn()
    {
        var window = new Window { WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, ShowActivated = false, ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.Manual, Left = -16000, Top = -16000, Width = 200, Height = 100 };
        window.Show();
        Console.WriteLine(new WindowInteropHelper(window).Handle.ToInt64().ToString(CultureInfo.InvariantCulture));
        _ = Task.Run(() => { Console.In.ReadToEnd(); window.Dispatcher.InvokeShutdown(); });
        System.Windows.Threading.Dispatcher.Run();
        return 0;
    }
    internal static bool Asked(string[] args) => args is [Argument];

    internal static void Run(Action<string, bool> check)
    {
        var started = new List<(Process Process, string File)>();
        IntPtr Start(string name)
        {
            var file = Path.Combine(AppContext.BaseDirectory, name + ".exe");
            File.Copy(Path.Combine(AppContext.BaseDirectory, "BrimDeck.WindowsTests.exe"), file, true);
            var process = Process.Start(new ProcessStartInfo(file, Argument) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true })!;
            started.Add((process, file));
            return new IntPtr(long.Parse(process.StandardOutput.ReadLine()!, CultureInfo.InvariantCulture));
        }
        try
        {
            IntPtr behind = Start(Behind), front = Start(Front);
            WindowsHost.PlaceBelow(behind, front);
            GetWindowRect(front, out var at);
            var place = new Rect(at.Left + 10, at.Top + 10, 50, 20);
            var settings = new DeckSettings();
            bool windowsBehind = true; IntPtr monitor = IntPtr.Zero, foreground = IntPtr.Zero; int looks = 0;
            using var host = new WindowsHost(() => monitor, () => IntPtr.Zero, () => null, backgroundWindows: () => windowsBehind,
                occupiedArea: () => settings.OverlapMatters ? place : null,
                givesWay: (name, path) => settings.Behavior(ScreenContext.Occupied, name, path) != WindowBehavior.Normal) { Foreground = () => { looks++; return foreground; } };
            // The rules, the app that answers and what it answers.
            bool Answers(WindowBehavior global, WindowBehavior? ofFront, WindowBehavior? ofBehind, ScreenContext context, string app, WindowBehavior answer)
            {
                settings = new DeckSettings { Occupied = global, FullscreenRules = [new FullscreenRule(Front) { Occupied = ofFront }, new FullscreenRule(Behind) { Occupied = ofBehind }] };
                return host.DetectNow() == context && host.App.Name == app && settings.Behavior(context, host.App.Name, host.App.Path, host.BackgroundKind) == answer;
            }
            const WindowBehavior keep = WindowBehavior.Normal, line = WindowBehavior.Line, hide = WindowBehavior.Hide;

            // Monitor zero has no windows of its own, so nothing in front there and nothing that fills it: only the overlap is left.
            check("overlap behind: the frontmost window answers, by its app's rule or the global one",
                Answers(line, null, hide, ScreenContext.Occupied, Front, line) && Answers(line, hide, null, ScreenContext.Occupied, Front, hide));
            check("overlap behind: an app that keeps the style does not hide the window behind it from the rules",
                Answers(line, keep, null, ScreenContext.Occupied, Behind, line) && Answers(keep, null, hide, ScreenContext.Occupied, Behind, hide)
                && Answers(line, keep, keep, ScreenContext.Desktop, "", keep) && Answers(keep, null, null, ScreenContext.Desktop, "", keep));

            ScreenContext? changed = null; string? before = null;
            host.ContextChanged += context => changed = context;
            host.AppChanged += previous => before = previous.Name;
            _ = Answers(line, null, hide, ScreenContext.Occupied, Front, line); host.Poll();
            bool first = changed == ScreenContext.Occupied && before is null; changed = null;
            settings.FullscreenRules[0] = settings.FullscreenRules[0] with { Occupied = keep }; host.Poll();
            check("overlap behind: another app answering under the same context is reported as a change of app", first && changed is null && before == Front && host.App.Name == Behind);

            // The panel reads for itself between two polls while the other app is in front, which is gone again by the next poll.
            _ = Answers(line, null, hide, ScreenContext.Occupied, Front, line); host.Poll();
            WindowsHost.PlaceBelow(front, behind); bool between = host.DetectNow() == ScreenContext.Occupied && host.App.Name == Behind;
            WindowsHost.PlaceBelow(behind, front); changed = null; before = null; host.Poll();
            bool reported = changed is null && before == Behind && host.App.Name == Front; before = null; host.Poll();
            check("overlap behind: an app read between two polls and gone by the next is reported once", between && reported && before is null);

            // A panel takes the keyboard after a read that no poll saw: what was read stays, and nothing is reported.
            var over = place; place = new Rect(at.Right + 10, at.Top, 50, 20); host.Poll();
            place = over; bool read = host.DetectNow() == ScreenContext.Occupied; changed = null; before = null;
            WindowsHost.KeyboardPanel = foreground = behind; host.Poll();
            bool held = host.DetectNow() == ScreenContext.Occupied && host.App.Name == Front && changed is null && before is null;
            // It gives the keyboard up: no window is in front at first, and then another one.
            WindowsHost.KeyboardGivenUp(); foreground = IntPtr.Zero; host.Poll(); held &= changed is null && before is null;
            foreground = front; host.Poll();
            check("overlap behind: what was read is kept while a panel has the keyboard and until another window is in front, and reported then",
                read && held && changed == ScreenContext.Occupied);

            // Two looks in one poll could take a panel that gets the keyboard between them for another window.
            looks = 0; host.Poll();
            check("a poll looks at the foreground window once", looks == 1);

            windowsBehind = false;
            check("overlap behind: not looked for while windows behind do not count", Answers(line, null, null, ScreenContext.Desktop, "", keep));

            // The window in front, on its own monitor, with those behind it left out: they could be any window of this computer.
            foreground = front; monitor = MonitorFromWindow(front, 2);
            check("overlap in front: the app's own rule answers first, the global one after it, and one that keeps the style leaves the panel alone",
                Answers(keep, hide, null, ScreenContext.Occupied, Front, hide) && Answers(line, null, null, ScreenContext.Occupied, Front, line) && Answers(line, keep, null, ScreenContext.Desktop, Front, keep));
            place = new Rect(at.Right + 10, at.Top, 50, 20);
            check("overlap in front: a window beside the place does not count", Answers(line, null, null, ScreenContext.Desktop, Front, keep));
        }
        finally
        {
            foreach (var (process, file) in started)
            {
                process.StandardInput.Close();
                if (!process.WaitForExit(5000)) { process.Kill(); process.WaitForExit(); }
                process.Dispose(); File.Delete(file);
            }
        }
    }
}
