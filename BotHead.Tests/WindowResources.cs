using System.Runtime.InteropServices;
using System.Diagnostics;

internal static partial class Tests
{
    // Handle-class histogram for this test process only. No handle names,
    // thread contexts, memory, screenshots or other processes are inspected.
    static class WindowResources
    {
        [DllImport("kernel32.dll")] static extern nint GetCurrentProcess();
        [DllImport("kernel32.dll")] static extern uint PssCaptureSnapshot(nint process, uint flags, uint context, out nint snapshot);
        [DllImport("kernel32.dll")] static extern uint PssFreeSnapshot(nint process, nint snapshot);
        [DllImport("kernel32.dll")] static extern uint PssWalkMarkerCreate(nint allocator, out nint marker);
        [DllImport("kernel32.dll")] static extern uint PssWalkMarkerFree(nint marker);
        [DllImport("kernel32.dll")] static extern uint PssWalkSnapshot(nint snapshot, int info, nint marker, [Out] byte[] record, int length);
        internal static int[] Counts()
        {
            // PSS_OBJECT_TYPE (unknown, process, thread, mutex, event, section, semaphore).
            // Collect type information only for our own handle table.
            var counts = new int[7];
            if (PssCaptureSnapshot(GetCurrentProcess(), 0x04 | 0x10 | 0x20, 0, out nint snap) != 0)
                return [];
            try
            {
                if (PssWalkMarkerCreate(0, out nint marker) != 0)
                    return [];
                try
                {
                    if (IntPtr.Size != 8)
                        return [];
                    byte[] record = new byte[136]; // sizeof(PSS_HANDLE_ENTRY), Windows x64
                    uint error;
                    while ((error = PssWalkSnapshot(snap, 2, marker, record, record.Length)) == 0)
                    {
                        int kind = BitConverter.ToInt32(record, IntPtr.Size + 4);
                        counts[kind is >= 0 and <= 6 ? kind : 0]++;
                    }
                    return error == 259 ? counts : [];
                }
                finally { PssWalkMarkerFree(marker); }
            }
            finally { PssFreeSnapshot(GetCurrentProcess(), snap); }
        }
    }
}
