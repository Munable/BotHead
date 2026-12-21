namespace BotHead;

internal enum Supply { Unknown, Online, Battery }

internal sealed record PowerView(bool Automatic, bool Working, long Until, Supply Supply, bool Applied, bool Failed)
{
    internal bool Timed => Until > 0;
    internal bool Wanted => Timed || Automatic && Working;
    internal string End
    {
        get
        {
            if (!Timed) return "";
            var end = DateTimeOffset.FromUnixTimeMilliseconds(Until).LocalDateTime;
            return (end.Date == DateTime.Today ? "今天 " : end.Date == DateTime.Today.AddDays(1) ? "明天 " : end.ToString("MM/dd ")) +
                end.ToString("HH:mm");
        }
    }
    internal string Label => Failed ? "系统未接受请求" : Applied ?
        Timed ? "计时至 " + End : "本机工作中" :
        Wanted ? "等待接通电源" : Automatic ? "等待本机工作" : "已关闭";
    internal string Detail => Failed ? "将自动重试。当前仍可能睡眠。" :
        Wanted && Supply != Supply.Online ? (Supply == Supply.Battery ? "正在使用电池。" : "未能确认电源状态。") +
            (Timed ? "计时继续，接通电源后按剩余时间生效。" : "接通电源后再申请保持唤醒。") :
        Applied && Timed && Automatic && Working ? "计时结束时，若本机仍在工作，将按自动设置继续。" :
        Applied && Timed ? "计时内即使空闲，也会请求系统保持唤醒。" :
        Applied ? "本机工作结束后自动释放请求。" :
        Automatic ? "开始工作后自动申请。仅排队时允许睡眠。" : "当前按 Windows 的睡眠设置运行。";
}

internal sealed class WorkPower : IDisposable
{
    internal static readonly int[] Durations = [1, 3, 6, 12];

    internal static bool Working(IEnumerable<Job> local, CodexInfo code, AgyInfo ag, long now) =>
        local.Any(j => j.State is "preparing" or "sending" or "running" or "waiting" or "pausing") ||
        !Availability.Unknown(code, now) && code.External.Any(t => t.State == "工作中" || NativeAttention.Waiting(t)) ||
        !Availability.Unknown(ag, now) && ag.OtherWork && ag.LocalThread != "";

    readonly Store store;
    readonly Func<bool> work;
    readonly Func<Supply> source;
    readonly Func<IDisposable> acquire;
    readonly Func<long> clock, elapsed;
    readonly object gate = new();
    IDisposable? request;
    System.Threading.Timer? poll;
    long until, deadline, retry, previous;
    bool stopped, suspended;
    volatile PowerView view;

    public WorkPower(Store store, Func<bool> work, Func<Supply>? source = null, Func<IDisposable>? acquire = null,
        Func<long>? clock = null, Func<long>? elapsed = null)
    {
        this.store = store;
        this.work = work;
        this.source = source ?? PowerRequest.SupplyNow;
        this.acquire = acquire ?? (() => new PowerRequest());
        this.clock = clock ?? (() => Now);
        this.elapsed = elapsed ?? (() => Environment.TickCount64);
        view = new(store.Read(s => s.AwakeOnWork), false, 0, Supply.Unknown, false, false);
    }

    internal PowerView View => view;

    internal void Start()
    {
        lock (gate)
        {
            if (stopped || poll != null) return;
            poll = new System.Threading.Timer(_ => Refresh(), null, 0, 2500);
        }
    }

    internal void SetTimer(int hours)
    {
        Require(hours == 0 || Durations.Contains(hours), "请选择列表中的时长");
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(stopped, this);
            long duration = hours * 3600000L;
            until = hours == 0 ? 0 : clock() + duration;
            deadline = hours == 0 ? 0 : elapsed() + duration;
            retry = 0;
            Update();
        }
    }
    internal void SetAutomatic(bool enabled)
    {
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(stopped, this);
            store.Change(s => s.AwakeOnWork = enabled);
            retry = 0;
            Update();
        }
    }
    internal void Suspend(bool value)
    {
        lock (gate)
        {
            if (stopped) return;
            suspended = value;
            Release();
            retry = 0;
            Update();
        }
    }
    internal void Refresh()
    {
        lock (gate)
            if (!stopped)
                Update();
    }
    void Release()
    {
        request?.Dispose();
        request = null;
    }
    void Update()
    {
        bool auto = store.Read(s => s.AwakeOnWork);
        long now = clock(), tick = elapsed();
        if (now >= until || tick >= deadline)
            until = 0;
        // A manually initiated sleep can retire the OS request. Re-issue
        // after a long timer gap even when Windows missed a resume message.
        if (tick - previous > 30000)
            Release();
        previous = tick;
        var supply = Supply.Unknown;
        bool active = false;
        try
        {
            if (!suspended && (auto || until != 0))
            {
                active = auto && work();
                supply = source();
            }
            if (supply != Supply.Online || !active && until == 0)
            {
                Release();
                retry = 0;
            }
            else if (request == null && tick >= retry)
            {
                request = acquire();
                retry = 0;
            }
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            Release();
            if (tick >= retry)
            {
                retry = tick + 30000;
                store.Note("保持唤醒失败 · " + e.Message);
            }
        }
        // Bound by both clocks so a backward wall clock change cannot
        // turn a short local timer into an unbounded power request.
        long end = until > 0 ? Math.Min(until, now + deadline - tick) : 0;
        var next = new PowerView(auto, active, end, supply, request != null, retry != 0);
        if (view != next)
            view = next;
    }
    public void Dispose()
    {
        lock (gate)
        {
            if (stopped) return;
            stopped = true;
            poll?.Dispose();
            Release();
            view = new(view.Automatic, false, 0, Supply.Unknown, false, false);
        }
    }
}
