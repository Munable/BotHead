using Microsoft.Win32.SafeHandles;
using System.ComponentModel;

namespace BotHead;

// A named, process-owned SystemRequired request. Nothing touches the
// display timeout, system plan, screen lock, wake timers or away mode.
internal sealed class PowerRequest : IDisposable
{
    const uint SystemRequired = 1;
    const uint SimpleString = 1;
    // REASON_CONTEXT has a union. Reserve its full size (including the
    // detailed-resource variant), even though only the string is used.
    [StructLayout(LayoutKind.Sequential)]
    struct Reason
    {
        public uint Version, Flags;
        public nint Simple;
        public uint Reserved1, Reserved2;
        public nint Reserved3;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct PowerStatus
    {
        public byte Line, Battery, Percent, Saver;
        public uint Life, FullLife;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern SafeFileHandle PowerCreateRequest(ref Reason context);
    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool PowerSetRequest(SafeFileHandle handle, uint kind);
    [DllImport("kernel32.dll")]
    static extern bool PowerClearRequest(SafeFileHandle handle, uint kind);
    [DllImport("kernel32.dll")]
    static extern bool GetSystemPowerStatus(out PowerStatus status);

    internal static Supply SupplyNow() => GetSystemPowerStatus(out var s) ? s.Line switch
    {
        1 => Supply.Online,
        0 => Supply.Battery,
        _ => Supply.Unknown
    } : Supply.Unknown;

    readonly SafeFileHandle handle;
    public PowerRequest()
    {
        var reason = new Reason
        {
            Version = 0,
            Flags = SimpleString,
            Simple = Marshal.StringToHGlobalUni("BotHead · 本机工作或临时保持唤醒")
        };
        try
        {
            handle = PowerCreateRequest(ref reason);
            if (handle.IsInvalid || !PowerSetRequest(handle, SystemRequired))
            {
                var error = Marshal.GetLastPInvokeError();
                handle.Dispose();
                throw new Win32Exception(error);
            }
        }
        finally { Marshal.FreeHGlobal(reason.Simple); }
    }
    public void Dispose()
    {
        if (handle.IsClosed)
            return;
        try { PowerClearRequest(handle, SystemRequired); }
        finally { handle.Dispose(); }
    }
}
