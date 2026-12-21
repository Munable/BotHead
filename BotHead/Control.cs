namespace BotHead;

// A lease belongs to exactly one TLS session. Nothing here is persisted.
internal record Stroke(string Kind, int X = 0, int Y = 0, int Code = 0, int Delta = 0);
internal interface IDesktop
{
    void Verify();
    void Send(Stroke e);
}
internal sealed class WindowsInput : IDesktop
{
    [StructLayout(LayoutKind.Sequential)]
    struct Mouse
    {
        public int x, y, data, flags, time; public nuint extra;
    }
    [StructLayout(LayoutKind.Sequential)]
    struct Keyboard
    {
        public ushort code, scan; public int flags, time; public nuint extra;
    }
    [StructLayout(LayoutKind.Explicit)]
    struct Payload
    {
        [FieldOffset(0)] public Mouse mouse; [FieldOffset(0)] public Keyboard key;
    }
    [StructLayout(LayoutKind.Sequential)]
    struct Input
    {
        public int type; public Payload payload;
    }
    [DllImport("user32", SetLastError = true)] static extern uint SendInput(uint number, Input[] inputs, int size);
    [DllImport("advapi32", SetLastError = true)] static extern bool OpenProcessToken(nint process, int access, out nint handle);
    [DllImport("advapi32")] static extern bool GetTokenInformation(nint token, int kind, out int value, int size, out int length);
    [DllImport("kernel32")] static extern nint OpenProcess(int access, bool inherit, int id);
    [DllImport("kernel32")] static extern bool CloseHandle(nint handle);
    static bool Accessible(int pid)
    {
        nint process = OpenProcess(0x1000, false, pid);
        if (process == 0)
            return false;
        try
        {
            if (!OpenProcessToken(process, 8, out nint token))
                return false;
            try
            {
                return GetTokenInformation(token, 20, out int elevated, 4, out _) && elevated == 0;
            }
            finally { CloseHandle(token); }
        }
        finally { CloseHandle(process); }
    }
    public void Verify()
    {
        Require(Screen.Available(), "锁屏或安全桌面，不能接管");
        var fg = Screen.GetForegroundWindow();
        // Windows can briefly have no foreground window during activation.
        // Never inject during the gap or wait through a secure desktop switch.
        for (int n = 0; n < 6 && fg == 0; n++)
        {
            Thread.Sleep(10);
            Require(Screen.Available(), "桌面不可用，已交还控制");
            fg = Screen.GetForegroundWindow();
        }
        Require(fg != 0, "没有可用的前台窗口");
        Screen.GetWindowThreadProcessId(fg, out int pid);
        Require(Accessible(pid), "前台窗口权限较高或不可访问，已停止控制");
    }
    public void Send(Stroke e)
    {
        var input = new Input();
        if (e.Kind is "down" or "up")
        {
            Require(e.Code is > 0 and <= 254, "无效键值");
            bool ext = e.Code is >= 33 and <= 46 or 91 or 92 or 93 or 111 or 144 or 163 or 165;
            input.type = 1;
            input.payload.key = new()
            {
                code = (ushort)e.Code,
                flags = (ext ? 1 : 0) | (e.Kind == "up" ? 2 : 0)
            };
        }
        else
        {
            if (e.Kind == "move")
                Require(DisplayLayout.Hit(e.X, e.Y), "鼠标不在可用显示器上，已交还");
            int flags = e.Kind switch
            {
                "move" => 0xC001,
                "press" => e.Code switch { 1 => 2, 2 => 8, 3 => 32, _ => 0 },
                "release" => e.Code switch { 1 => 4, 2 => 16, 3 => 64, _ => 0 },
                "wheel" => 0x800,
                _ => 0
            };
            Require(flags != 0, "无效鼠标事件");
            input.payload.mouse = new()
            {
                flags = flags,
                x = Math.Clamp(e.X, 0, 65535),
                y = Math.Clamp(e.Y, 0, 65535),
                data = e.Kind == "wheel" ? Math.Clamp(e.Delta, -1200, 1200) : 0
            };
        }
        Require(SendInput(1, [input], Marshal.SizeOf<Input>()) == 1, "Windows 未接受输入，已交还控制");
    }
}
internal sealed class Control(IDesktop desktop, object gate, Func<long>? clock = null)
{
    readonly Func<long> time = clock ?? (() => Environment.TickCount64);
    readonly HashSet<int> keys = new(), buttons = new();
    // Signal a release before waiting on the machine lock. A long input
    // batch must notice a local reclaim between events. The signal belongs
    // to one lease, so a late packet cannot revoke a newer controller.
    sealed class Lease(string connection, string owner)
    {
        public readonly string Session = connection, Owner = owner, Token = Id();
        string? reason;
        public string? Stop => Volatile.Read(ref reason);
        public void Cancel(string message) => Interlocked.CompareExchange(ref reason, message, null);
    }
    volatile Lease? active;
    internal bool AcceptingInput => active is { Stop: null };
    internal void StopAccepting(string reason) => active?.Cancel(reason);
    int last;
    long expires;
    Func<bool>? stillReviewed;
    public event Action<string>? Changed;
    public event Action<string, string, string>? Released;
#if BOTHEAD_LAB
    public Action<Stroke>? TestGuard;
#endif
    public string Owner
    {
        get
        {
            lock (gate)
                return active?.Owner ?? "";
        }
    }
    public bool Busy => Owner != "";
    public bool HeldBy(string connection, string? token = null)
    {
        lock (gate)
            return active is { Stop: null } lease && lease.Session == connection &&
                (token == null || token == lease.Token) && expires > time();
    }
    public string Acquire(string connection, string name, bool allowed, Func<bool> interlocked, Func<bool>? reviewed = null)
    {
        lock (gate)
        {
            Require(allowed, "此电脑未授权接管");
            Expire();
            Require(active == null, "已有控制端 · " + active?.Owner);
            Require(!interlocked(), "已保留本机，或桌面任务正在操作，需先暂停");
            desktop.Verify();
            Require(reviewed == null || reviewed(), "接管前对方的原生工作已变化");
            stillReviewed = reviewed;
            Require(connection != "" && !string.IsNullOrWhiteSpace(name), "操作方身份不完整");
            var lease = new Lease(connection, name);
            last = 0;
            expires = time() + 4500;
            active = lease;
            Changed?.Invoke(name);
            return lease.Token;
        }
    }
    public void Input(string connection, string key, int sequence, Stroke[] events, Func<bool>? live = null)
    {
        lock (gate)
        {
            Expire();
            var lease = active;
            Require(lease != null && lease.Session == connection && lease.Token == key, "控制权已失效，当前只读");
            void CheckLease()
            {
                Require(active == lease && lease!.Stop == null && expires > time(), "控制已结束，已停止本批输入");
                Require(stillReviewed == null || stillReviewed(), "对方的原生工作已变化，已停止输入");
                Require(live == null || live(), "整机画面已失效或屏幕布局已改变，已交还");
                Require(active == lease && lease!.Stop == null && expires > time(), "核对期间控制已结束，已停止输入");
            }
            try
            {
                Require(sequence == last + 1 && events.Length <= 96, "输入顺序已失效");
                CheckLease();
                last = sequence;
                desktop.Verify();
                bool check = false;
                foreach (var e in events)
                {
#if BOTHEAD_LAB
                    TestGuard?.Invoke(e);
#endif
                    if (check && e.Kind is not ("release" or "up"))
                        desktop.Verify();
                    CheckLease();
                    check = e.Kind is "press" or "release" or "down" or "up";
                    if (e.Kind == "down")
                        keys.Add(e.Code);
                    if (e.Kind == "press")
                        buttons.Add(e.Code);
                    if (e.Kind == "up" && !keys.Contains(e.Code))
                        continue;
                    if (e.Kind == "release" && !buttons.Contains(e.Code))
                        continue;
                    desktop.Send(e);
                    if (e.Kind == "up")
                        keys.Remove(e.Code);
                    if (e.Kind == "release")
                        buttons.Remove(e.Code);
                }
                CheckLease();
                expires = time() + 4500;
            }
            catch { Release(connection, key); throw; }
        }
    }
    public void Expire()
    {
        lock (gate)
        {
            if (active == null)
                return;
            if (active.Stop != null || expires <= time())
                Release();
            else if (stillReviewed != null && !stillReviewed())
                Release(reason: "原生工作有变化或状态已过期，已交还并恢复只读");
        }
    }
    public void Release(string? connection = null, string? key = null, string reason = "")
    {
        var lease = active;
        if (lease == null || connection != null && connection != lease.Session || key != null && key != lease.Token)
            return;
        lease.Cancel(reason);
        lock (gate)
        {
            if (active != lease)
                return;
            active = null;
            stillReviewed = null;
            foreach (int k in keys)
                try
                {
                    desktop.Send(new("up", Code: k));
                }
                catch { }
            foreach (int b in buttons)
                try
                {
                    desktop.Send(new("release", Code: b));
                }
                catch { }
            keys.Clear();
            buttons.Clear();
            Changed?.Invoke("");
            Released?.Invoke(lease.Session, lease.Token, lease.Stop ?? reason);
        }
    }
}
