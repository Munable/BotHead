using BotHead;
using System.Net;
using System.Text.Json.Nodes;
using static BotHead.Util;

internal static partial class Tests
{
    // Real loopback TLS sessions and the shipping state machine. The input
    // sink is a list of values. Do not put the hardware into sleep or send
    // the host a single key, button or pointer event.
    static async Task SleepCases(string root)
    {
        var timing = new ConnectionTrace();
        timing.Record("test", -1, 1000);
        timing.Record("test", 10, 2000);
        timing.Record("test", 11, 10999);
        Check(timing.Recovery("test") == null && Studio.StatusTimely(TimeSpan.FromMilliseconds(8999)) &&
            !Studio.StatusTimely(TimeSpan.FromMilliseconds(9000)) && !Studio.StatusTimely(TimeSpan.FromTicks(-1)),
            "首个成功状态不是恢复，响应本身超过新鲜度也不能冒充刚确认");
        timing.Record("test", 9, 19999);
        Check(timing.Recovery("test") is { Before: 10999, After: 19999, Missed: 0, Duration: "9 秒" },
            "即使休眠期间未能轮询，也明确记录两次成功确认的间隔");
        timing.Record("test", -1, 20400);
        timing.Record("test", -1, 20800);
        timing.Record("test", 8, 20900);
        for (int n = 0; n < 48; n++) timing.Record("test", 7, 21000 + n * 2200);
        Check(timing.Recovery("test") is { Before: 19999, After: 20900, Missed: 2, Duration: "不足 1 秒" } &&
            timing.Read("test").All(t => t.Ok), "确认恢复的时间随设备保留，不因最近 28 条记录滚动而立即消失");
        timing.Record("test", 1, 2500);
        Check(timing.Recovery("test") == null, "本机时钟回拨后不保留跨时钟的恢复时间");
        timing.Record("test", 9, 15300);
        timing.Forget("test");
        Check(timing.Recovery("test") == null && timing.Read("test").Length == 0, "忘记设备也移除恢复记录");
        var desktop = new FakeDesktop();
        int port = Free();
        using var hub = new Studio(Path.Combine(root, "sleep-host"), port, desktop);
        using var caller = new Studio(Path.Combine(root, "sleep-caller"), Free(), new FakeDesktop());
        hub.Network.Confirm = caller.Network.Confirm = _ => Task.FromResult<Access?>(new(true, true, true));
        hub.ShowController = _ => Task.CompletedTask;
        string target = hub.Identity.Key, source = caller.Identity.Key;
        int releases = 0, unexpected = 0;
        hub.Control.Released += (_, _, _) => Interlocked.Increment(ref releases);
        foreach (var pc in new[] { hub, caller })
        {
            var handle = pc.Network.Handle;
            pc.Network.Handle = (l, op, data) =>
            {
                if (op is not ("status" or "controlPlan" or "acquire" or "input" or "release" or "controlEnded"))
                {
                    Interlocked.Increment(ref unexpected);
                    throw new InvalidOperationException("非预期的联调请求");
                }
                return handle(l, op, data);
            };
        }
        hub.Codex.Info = hub.Codex.Info with { Checked = Now, Status = "模拟准备完成", External = [] };
        hub.Agy.Info = hub.Agy.Info with { Checked = Now, Status = "未打开" };
        hub.Network.Start();
        await Until(() => hub.Network.Listening);
        hub.Network.BeginPairing();
        async Task<Link> Connect(bool first = false)
        {
            await caller.Network.Join(IPAddress.Loopback, target, first, port);
            await Until(() => caller.IsFresh(target) && hub.IsFresh(source), 8500);
            return caller.Network.Get(target)!;
        }
        static async Task<bool> Refuses(Link link, string cmd, object data)
        {
            try { await link.Call(cmd, data, 3); }
            catch (InvalidOperationException) { return true; }
            return false;
        }
        var old = await Connect(true);
        var oldHub = hub.Network.Get(source)!;
        long revision = caller.Remote[target].ViewRevision;
        var invitation = hub.Network.BeginPairing();
        var initialPlan = (await old.Call("controlPlan")).As<TakeoverPlan>();
        Check(initialPlan.Ready && initialPlan.ReviewId == "", "模拟工作清单完整时才开始申请");
        var mint = oldHub.Preview.Mint(DisplayLayout.Current);
        string token = (await old.Call("acquire", new { proof = mint, reviewId = "" })).Str("token");
        await old.Call("input", new { token, sequence = 1, events = new[] { new Stroke("down", Code: 119), new Stroke("press", Code: 1) } });
        Check(hub.Control.Busy && desktop.Events.Count == 2 && hub.Network.Valid(invitation), "挂起前在真实回环会话上模拟按住键鼠");
        var job = new Job(Id(), source, new("sleep-background", "lab", "本机工作", "核对运行标记", Exclusive: false),
            "running", "", Now, Now, Guid.NewGuid().ToString(), Id());
        hub.Store.Change(s => s.Jobs.Add(job.Id, job));
        hub.SleepChanged(true);
        hub.SleepChanged(true);
        Check(hub.Network.Sleeping && hub.Network.Online.Length == 0 && hub.Network.Get(source) == null && !oldHub.Live &&
            !hub.Control.Busy && !hub.Network.Valid(invitation) && Denied(() => hub.Network.BeginPairing()), "挂起取消旧会话和未完成邀请，重复通知不会重开");
        await Until(() => !old.Live && releases == 1);
        Check(desktop.Events.Select(x => x.Kind).SequenceEqual(new[] { "down", "press", "up", "release" }),
            "挂起时每个按住的模拟键和按钮只释放一次");
        Check(!caller.IsFresh(target) && caller.Remote.ContainsKey(target) && hub.Store.FindJob(job.Id) == job &&
            !hub.Store.Read(s => s.SharingPaused || s.PreviewsPaused), "挂起保留原工作和最后状态，不更改共享和预览偏好");
        bool refused = false;
        try { await hub.Network.Join(IPAddress.Loopback, source, false, port); } catch (InvalidOperationException) { refused = true; }
        Check(refused, "系统仍在挂起时新连接不能发出");
        hub.SleepChanged(false);
        var current = await Connect();
        Check(current != old && caller.Remote[target].ViewRevision > revision && hub.Store.Find(source) != null &&
            !hub.Control.Busy && hub.LastResume > 0 && !hub.Network.PairingOpen, "自动核实原配对，恢复后新会话保持只读，未恢复旧邀请");
        var injection = new { token, sequence = 2, events = new[] { new Stroke("move", 25, 40) } };
        Check(await Refuses(current, "input", injection) && await Refuses(current, "acquire", new { proof = mint, reviewId = "" }) &&
            desktop.Events.Count == 4 && !hub.Control.Busy, "重连后旧令牌和旧画面均不能恢复控制");
        var fresh = hub.Network.Get(source)!;
        var resumedPlan = (await current.Call("controlPlan")).As<TakeoverPlan>();
        Check(resumedPlan.Ready && resumedPlan.ReviewId == "", "重新核对接管条件，不沿用之前的确认");
        var proof = fresh.Preview.Mint(DisplayLayout.Current);
        var confirmation = (await current.Call("acquire", new { proof, reviewId = "" })).Str("token");
        Check(confirmation != token && hub.Control.HeldBy(fresh.Session, confirmation), "只有用户重新申请并核对新画面才可接管");
        caller.SleepChanged(true);
        await Until(() => !hub.Control.Busy && releases == 2 && !fresh.Live);
        Check(!current.Live && desktop.Events.Count == 4 && !caller.IsFresh(target), "控制端挂起也停止操作，执行端交还并保留原任务");
        caller.SleepChanged(false);
        var again = await Connect();
        Check(!hub.Control.Busy && !caller.Control.Busy && caller.Remote[target].Controller == "" &&
            hub.Store.FindJob(job.Id) == job && unexpected == 0, "任一端恢复后先读同一笔工作，没有额外指令");
        caller.SleepChanged(false);
        Check(!again.Live && !caller.IsFresh(target), "仅收到恢复通知时也清除可能遗留的旧会话");
    }
}
