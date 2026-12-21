using System.Windows;
using System.Windows.Interop;
using System.Windows.Controls;
using static BotHead.Ui;

namespace BotHead;

internal sealed class SafetyBar : Window
{
    readonly Control lease;
    readonly TextBlock message;
    nint hwnd;
    [StructLayout(LayoutKind.Sequential)]
    struct RawDevice
    {
        public ushort page, usage; public uint flags; public nint target;
    }
    [DllImport("user32")] static extern bool RegisterRawInputDevices(RawDevice[] list, uint count, uint size);
    [DllImport("user32")] static extern bool RegisterHotKey(nint h, int id, uint modifiers, int key);
    [DllImport("user32")] static extern bool UnregisterHotKey(nint h, int id);
    [DllImport("user32")] static extern uint GetRawInputData(nint raw, uint kind, nint data, ref uint size, uint header);
    public SafetyBar(Control control)
    {
        lease = control;
        ShowActivated = false;
        ShowInTaskbar = false;
        Topmost = true;
        Title = "BotHead · 接管期间";
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        SizeToContent = SizeToContent.Height;
        Width = Math.Min(520, SystemParameters.WorkArea.Width);
        Left = SystemParameters.WorkArea.Left + (SystemParameters.WorkArea.Width - Width) / 2;
        Top = SystemParameters.WorkArea.Top;
        message = Text("", 13, "Ink", true);
        var reclaim = Btn("立即收回", () => lease.Release(reason: "对方已在本机收回控制"), "Release");
        var banner = Box(Docked(Icon("\uE7C9", 17, "Amber").Space(8, 0, 12).DockAt(Dock.Left),
            reclaim.DockAt(Dock.Right), Stack(message, Text("移动本机鼠标或按键也能收回", 12, "Sub")).Space(0, 0, 10)), 8, "Notice");
        banner.BorderBrush = Brush("Amber");
        Content = banner;
        SourceInitialized += (_, _) =>
        {
            hwnd = new WindowInteropHelper(this).Handle;
            HwndSource.FromHwnd(hwnd)?.AddHook(Hook);
        };
        Closing += (_, e) =>
        {
            if (!lease.Busy)
                return;
            e.Cancel = true;
            lease.Release();
            Hide();
        };
        Closed += (_, _) => Unregister();
    }
    nint Hook(nint h, int msg, nint w, nint l, ref bool handled)
    {
        if (msg == 0x0312 && w == 301)
            lease.Release(reason: "对方已在本机收回控制");
        // Only the presence of physical input is relevant, never key data.
        if (msg == 0x00FF && lease.AcceptingInput)
        {
            uint bytes = (uint)(8 + 2 * IntPtr.Size);
            var p = Marshal.AllocHGlobal((int)bytes);
            try
            {
                if (GetRawInputData(l, 0x10000005, p, ref bytes, bytes) != uint.MaxValue && Marshal.ReadIntPtr(p, 8) != 0)
                    lease.Release(reason: "对方已操作本机键鼠，恢复只读");
            }
            finally { Marshal.FreeHGlobal(p); }
        }
        return 0;
    }
    static bool Devices(nint target)
    {
        uint flags = target == 0 ? 1u : 0x100u;
        return RegisterRawInputDevices([new() { page = 1, usage = 2, flags = flags, target = target }, new() { page = 1, usage = 6, flags = flags, target = target }], 2, (uint)Marshal.SizeOf<RawDevice>());
    }
    void Unregister()
    {
        if (hwnd != 0)
        {
            UnregisterHotKey(hwnd, 301);
            Devices(0);
        }
    }
    public void Update(string name)
    {
        if (name == "")
        {
            Unregister();
            if (IsVisible)
                Hide();
            return;
        }
        message.Text = PeerNames.ShortName(name, 18) + " 正在操作这台电脑";
        message.ToolTip = name;
        Show();
        RegisterHotKey(hwnd, 301, 3, 0x7B);
        if (!Devices(hwnd))
            lease.Release();
    }
}
