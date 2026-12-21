using BotHead;
using System.Net;
using static BotHead.Util;

internal static partial class Tests
{
    static async Task TakeoverReview(string root)
    {
        int port = Free();
        var input = new FakeDesktop();
        using var b = new Studio(Path.Combine(root, "review-receiver"), port, input);
        using var a = new Studio(Path.Combine(root, "review-sender"), Free());
        b.Network.Start();
        b.Network.PairMode(true);
        b.Network.Confirm = a.Network.Confirm = _ => Task.FromResult<Access?>(new Access(true, true, true));
        int bars = 0;
        b.ShowController = _ => { bars++; return Task.CompletedTask; };
        await Task.Delay(150);
        await a.Network.Join(IPAddress.Loopback, b.Identity.Key, true, port);
        await Until(() => a.IsFresh(b.Identity.Key));
        var link = a.Network.Get(b.Identity.Key)!;
        var peer = b.Network.Get(a.Identity.Key)!;
        b.Codex.Info = b.Codex.Info with
        {
            Status = "已登录",
            Checked = Now
        };
        b.Agy.Info = b.Agy.Info with
        {
            Status = "未打开",
            Checked = Now
        };
        await OpeningCases(b, peer);
        async Task<TakeoverPlan> Plan() => (await link.Call("controlPlan")).As<TakeoverPlan>();
        // Produce only the short-lived geometry proof for the fake device.
        // No capture or OS input takes place in this test.
        async Task<string> Claim(string reviewId = "") =>
            (await link.Call("acquire", new
            {
                proof = peer.Preview.Mint(DisplayLayout.Current),
                reviewId
            })).Str("token");
        async Task<bool> Stale(string id)
        {
            try
            {
                await Claim(id);
                return false;
            }
            catch (InvalidOperationException e) { return e.Message.Contains("原生工作") && !b.Control.Busy; }
        }
        Check((await Plan()) is { Ready: true, ReviewId: "", Review: "" }, "空闲目标接管不引入额外提示");
        var one = new NativeThread(Id(), "仅目标机展示", "未知", "未知", "工作中", "未公开项目", Now);
        var two = one with
        {
            Id = Id()
        };
        b.Codex.Info = b.Codex.Info with
        {
            External = [one]
        };
        var first = await Plan();
        Check(first.ReviewId.Length == 64 && first.Review.Contains("1 条") && !first.Review.Contains(one.Title) &&
            await Stale("") && bars == 0, "独立原生占用需要当次核对，预检不复制会话标题");
        b.Codex.Info = b.Codex.Info with
        {
            External = [two]
        };
        Check(await Stale(first.ReviewId) && bars == 0, "会话数量相同但身份变化时旧确认失效");
        b.Codex.Info = b.Codex.Info with
        {
            External = [one, two]
        };
        var both = await Plan();
        b.Codex.Info = b.Codex.Info with
        {
            External = [two, one with { Title = "新名称" }]
        };
        Check((await Plan()).ReviewId == both.ReviewId, "仅顺序和名称改变不重复确认");
        string token = await Claim(both.ReviewId);
        Check(bars == 1 && b.Control.HeldBy(peer.Session), "已核对现场允许获得一次控制");
        await link.Call("input", new
        {
            token,
            sequence = 1,
            events = new[] { new Stroke("down", Code: 17) }
        });
        b.Codex.Info = b.Codex.Info with
        {
            External = [one]
        };
        b.Control.Expire();
        Check(b.Control.Busy && input.Events.Single().Code == 17, "已核对的后台工作减少不会终止接管");
        b.Codex.Info = b.Codex.Info with
        {
            External = [one with { Since = one.Since + 5000 }]
        };
        b.Control.Expire();
        await Until(() => link.Revoked(token));
        Check(!b.Control.Busy && input.Events.Count == 2 && input.Events[1].Kind == "up" && link.EndedReason(token).Contains("原生工作"),
            "同一线程新回合触发交还，释放按键并通知原控制端");
        b.Codex.Info = b.Codex.Info with
        {
            External = []
        };
        b.Agy.Info = b.Agy.Info with
        {
            OtherWork = true,
            LocalThread = Id()
        };
        var ag = await Plan();
        string next = await Claim(ag.ReviewId);
        b.Agy.Info = b.Agy.Info with
        {
            LocalThread = Id()
        };
        b.Control.Expire();
        await Until(() => link.Revoked(next));
        Check(!b.Control.Busy && ag.Review.Contains("Antigravity") && next != token,
            "Antigravity 切换活动线程同样收回控制，不沿用旧凭据");
        b.Agy.Info = b.Agy.Info with
        {
            OtherWork = false,
            LocalThread = ""
        };
        async Task DuringInput(string kind)
        {
            string lease = await Claim();
            int firstEvent = input.Events.Count;
            var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            using var proceed = new ManualResetEventSlim();
            input.AfterSend = e =>
            {
                if (e.Kind != "down")
                    return;
                entered.TrySetResult();
                if (!proceed.Wait(4800))
                    throw new TimeoutException();
            };
            var batch = link.Call("input", new
            {
                token = lease,
                sequence = 1,
                events = new[]{
                new Stroke("down",Code:17),new Stroke("press",Code:1),new Stroke("release",Code:1)}
            }, 8);
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Task interrupt = kind switch
            {
                "网络交还" => link.Call("release", new { token = lease }, 6),
                "改为自用" => Task.Run(() => b.SetReserved(true)),
                _ => Task.Run(() => b.PauseSharing(true))
            };
            var started = Environment.TickCount64;
            while (b.Control.AcceptingInput && Environment.TickCount64 - started < 1900)
                await Task.Delay(10);
            bool signalled = !b.Control.AcceptingInput;
            proceed.Set();
            bool stopped = false;
            try
            {
                await batch;
            }
            catch (InvalidOperationException) { stopped = true; }
            await interrupt;
            input.AfterSend = null;
            Check(signalled && stopped && !b.Control.Busy && input.Events.Skip(firstEvent).Select(e => e.Kind).SequenceEqual(["down", "up"]),
                kind + "能抢在当前输入包处理完之前生效，只补必要的松键");
            if (kind == "改为自用")
                b.SetReserved(false);
            if (kind == "暂停共享")
                b.PauseSharing(false);
        }
        await DuringInput("网络交还");
        await DuringInput("改为自用");
        await DuringInput("暂停共享");

        // Two separate viewers of one computer can use the same TLS link.
        // Delay the first safety-bar acknowledgement across a local reclaim
        // and an explicit second request. Only the second request is valid.
        var began = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var resume = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int shown = 0;
        b.ShowController = _ =>
        {
            if (Interlocked.Increment(ref shown) > 1)
                return Task.CompletedTask;
            began.TrySetResult();
            return resume.Task;
        };
        int before = input.Events.Count;
        var delayed = Claim();
        await began.Task.WaitAsync(TimeSpan.FromSeconds(3));
        b.Control.Release(reason: "本机已收回");
        string second = await Claim();
        resume.TrySetResult();
        bool refused = false;
        try
        {
            await delayed;
        }
        catch (InvalidOperationException) { refused = true; }
        Check(refused && shown == 2 && input.Events.Count == before && b.Control.HeldBy(peer.Session),
            "同一连接上的旧接管确认迟到时拒绝旧请求，保留新窗口的控制权");
        await link.Call("release", new
        {
            token = second
        });
        await Until(() => link.Revoked(second));
        Check(link.Revoked(next) && link.Revoked(token) && link.Revoked(second) &&
            link.EndedReason(token).Contains("原生工作") && !b.Control.Busy,
            "不同次的收回通知乱序到达也不会恢复已失效的控制或串用原因");
    }
}
