namespace BotHead;

// The Codex URI handler accepts a request even when no client window opens.
// A process with a window is still not proof of which tab it is displaying.
internal sealed record ThreadOpening(bool Requested, string Thread, bool WindowSeen = false, bool ThreadSeen = false,
    string LocatedJob = "", string LocatedProject = "")
{
    internal ThreadOpening For(Job job)
    {
        Require(Requested && Thread != "" && Thread == job.Thread, "打开回执与当前线程不一致，请回到原应用查看");
        Require(LocatedJob == "" && LocatedProject == "" ||
            job.Request.Client == "codex" && job.Id != "" && job.Id == LocatedJob && job.NativeProject == LocatedProject,
            "本轮任务或原项目与打开回执不符，请重新核对。");
        return this with
        {
            ThreadSeen = WindowSeen && ThreadSeen && job.Request.Client == "antigravity"
        };
    }
    internal string Display => ThreadSeen ? "已在 Antigravity 窗口核实项目和原线程，可再核对本轮消息。" :
        (LocatedJob == "" ? "" : LocatedProject == "" ? "已核对原线程和目录，旧回执缺少项目号。" :
            "已在当前 Codex 账号核对原项目、目录和线程。") +
        (WindowSeen ? "已请求打开并检测到应用窗口。请在窗口中确认当前线程。" :
            "已请求打开，尚未确认桌面窗口。可查看现场或检查应用是否可用。");
    internal static async Task<ThreadOpening> Observe(string thread, Action ensure, Func<bool> visible, int tries = 15, int interval = 300)
    {
        for (int i = 0; i < tries; i++)
        {
            ensure();
            if (visible())
                return new(true, thread, true);
            if (i + 1 < tries)
                await Task.Delay(interval);
        }
        return new(true, thread);
    }
}

internal sealed partial class Studio
{
    volatile bool linkingProject, openingThread;
    public bool ServiceBusy => linkingProject || openingThread;
    public void BeginProjectBinding()
    {
        lock (gate)
        {
            Require(!Queue.Active && !Control.Busy && !ServiceBusy && !Service.Busy,
                "本机有工作、接管或其他操作，请稍后关联项目");
            linkingProject = true;
        }
    }
    public void EndProjectBinding()
    {
        lock (gate)
            linkingProject = false;
    }
    internal void RequireThreadAccess(Job target, Link? link)
    {
        lock (gate)
        {
            Require(target.Thread != "" && target.Request.Client is "codex" or "antigravity", "原生线程尚未确认");
            if (link != null)
            {
                Require(link.Live && Network.Get(link.Peer.Id) == link && target.Owner == link.Peer.Id &&
                    GrantFor(link.Peer.Id) is { Jobs: true, Control: true } && !Store.Read(s => s.Reserved),
                    "连接、权限或自用状态已变化，已停止切换应用");
            }
            Require(!Control.Busy || link != null && Control.HeldBy(link.Session), "正在接管，请先交还控制权");
            Require(!Service.Busy && !linkingProject, "正在维护，暂时不能切换应用");
            Require(!Store.Read(s => s.Jobs.Values.Any(j => j.Busy && j.Request.Exclusive &&
                (j.Thread != target.Thread || j.Request.Client != target.Request.Client))), "当前有其他独占任务");
        }
    }
    public async Task<ThreadOpening> Focus(Job target, Link? link = null)
    {
        long start = Environment.TickCount64;
        void Ensure()
        {
            Require(Environment.TickCount64 - start < 30000, "请求已超时，已停止切换应用");
            RequireThreadAccess(target, link);
            Require(Screen.Available(), "锁屏或桌面不可见，请在本机解锁");
        }
        lock (gate)
        {
            Require(!openingThread, "正在打开另一条会话，请稍后再试");
            RequireThreadAccess(target, link);
            openingThread = true;
        }
        try
        {
            Ensure();
            if (target.Request.Client == "antigravity")
            {
                await Agy.Focus(target, Ensure);
                Ensure();
                return new(true, target.Thread, true, true);
            }
            var checkSource = await Codex.Locate(target).WaitAsync(TimeSpan.FromSeconds(22));
            bool stopped = !Clients.Running("codex");
            Ensure();
            checkSource();
            Clients.Open("codex", target.Thread, target.Root);
            if (stopped)
                Service.WatchOpened("codex");
            var observed = await ThreadOpening.Observe(target.Thread, Ensure, () => Clients.IsOpen("codex"));
            Ensure();
            checkSource();
            return observed with { LocatedJob = target.Id, LocatedProject = target.NativeProject };
        }
        finally { lock (gate) openingThread = false; }
    }
}
