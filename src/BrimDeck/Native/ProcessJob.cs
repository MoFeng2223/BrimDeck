using System.Diagnostics;
using System.Runtime.InteropServices;

namespace BrimDeck.Native;

// Ends the processes added to it when it is closed, and with BrimDeck however that ends. alone: only those, not what they start (a program
// that signs in opens the browser, which must stay).
internal sealed class ProcessJob : IDisposable
{
    private const int KillOnClose = 0x2000, SilentBreakaway = 0x1000;
    private IntPtr _job;

    public ProcessJob(bool alone = false)
    {
        _job = CreateJobObjectW(IntPtr.Zero, null);
        if (_job == IntPtr.Zero) return;
        // JOBOBJECT_EXTENDED_LIMIT_INFORMATION: LimitFlags at offset 16 of the basic information.
        int size = IntPtr.Size == 8 ? 144 : 112; var info = Marshal.AllocHGlobal(size);
        try
        {
            for (int i = 0; i < size; i += 8) Marshal.WriteInt64(info, i, 0);
            Marshal.WriteInt32(info, 16, KillOnClose | (alone ? SilentBreakaway : 0));
            if (!SetInformationJobObject(_job, 9, info, (uint)size)) Dispose();
        }
        finally { Marshal.FreeHGlobal(info); }
    }

    public void Add(Process process) { if (_job != IntPtr.Zero) AssignProcessToJobObject(_job, process.Handle); }
    public void Dispose() { if (_job != IntPtr.Zero) CloseHandle(_job); _job = IntPtr.Zero; }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr CreateJobObjectW(IntPtr attributes, string? name);
    [DllImport("kernel32.dll")] private static extern bool SetInformationJobObject(IntPtr job, int informationClass, IntPtr information, uint length);
    [DllImport("kernel32.dll")] private static extern bool AssignProcessToJobObject(IntPtr job, IntPtr process);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr handle);
}
