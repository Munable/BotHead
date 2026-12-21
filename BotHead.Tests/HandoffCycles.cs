using System.Diagnostics;
using System.Net;
using System.Text.Json;
using BotHead;
using static BotHead.Util;

internal static partial class Tests
{
    // Start only three loopback network objects. All receivers use fake input
    // and the geometry of an empty test fixture. No image acquisition, native
    // client, scheduler or actual keyboard/mouse path is enabled.
    static async Task HandoffCycles(int count, int period, string output, bool layout = false)
    {
        Require(count is >= 10 and <= 1000 && period is >= 7 and <= 120 && (long)count * period <= 36000,
            "检查测试轮数和间隔");
        Require(!Directory.Exists(output), "请使用新的记录目录");
        Directory.CreateDirectory(output);
        var desktop = new FakeDesktop();
        int port = Free();
        using var hub = new Studio(Path.Combine(output, "host"), port, desktop);
        using var left = new Studio(Path.Combine(output, "left"), Free(), new FakeDesktop());
        using var right = new Studio(Path.Combine(output, "right"), Free(), new FakeDesktop());
        using var proc = Process.GetCurrentProcess();
        var sides = new[] { left, right };
        string target = hub.Identity.Key;
        int admitted = 0, released = 0, reconnects = 0, others = 0, slow = 0, declined = 0;
        var wins = new int[2];
        long maxReturn = 0;
        TaskCompletionSource? hold = null, arrived = null;
        hub.ShowController = _ =>
        {
            Interlocked.Increment(ref admitted);
            var wait = Interlocked.Exchange(ref hold, null);
            if (wait == null)
                return Task.CompletedTask;
            arrived!.TrySetResult();
            return wait.Task;
        };
        hub.Control.Released += (_, _, _) => Interlocked.Increment(ref released);
        int n = 0;
        foreach (var pc in sides.Append(hub))
        {
            string alias = "模拟设备 " + (++n);
            pc.Store.Change(s => s.Alias = alias);
            pc.Network.Confirm = _ => Task.FromResult<Access?>(new(false, true, true));
            var original = pc.Network.Handle;
            pc.Network.Handle = (l, op, data) =>
            {
                if (op is not ("status" or "viewStopped" or "controlPlan" or "acquire" or "input" or "release" or "controlEnded"))
                {
                    Interlocked.Increment(ref others);
                    throw new InvalidOperationException("不属于本次测试");
                }
                return original(l, op, data);
            };
        }
        hub.Network.Start();
        await Task.Delay(180);
        foreach (var pc in sides)
        {
            hub.Network.PairMode(true);
            await pc.Network.Join(IPAddress.Loopback, target, true, port);
            await Until(() => pc.IsFresh(target), 8500);
        }
        Link Out(int p) => sides[p].Network.Get(target)!;
        Link In(int p) => hub.Network.Get(sides[p].Identity.Key)!;
        async Task<string> TryClaim(int p)
        {
            var proof = In(p).Preview.Mint(DisplayLayout.Current);
            try
            {
                var result = await Out(p).Call("acquire", new
                {
                    proof,
                    reviewId = ""
                });
                var token = result.Str("token");
                Require(Guid.TryParseExact(token, "N", out _), "缺少接管回执");
                return token;
            }
            catch (InvalidOperationException ex) when (ex.Message.Contains("已有控制端") ||
                ex.Message.Contains("现场已变化"))
            {
                Interlocked.Increment(ref declined);
                return "";
            }
        }
        async Task<bool> Reject(int p, string token, int sequence)
        {
            try
            {
                await Out(p).Call("input", new
                {
                    token,
                    sequence,
                    events = new[] { new Stroke("move", 25, 40) }
                });
                return false;
            }
            catch (InvalidOperationException) { return true; }
        }
        int phases = layout ? 13 : 10;
        int reshapes = 0, gaps = 0, renewals = 0;
        Require(!layout || count >= phases && period >= 9, "交接扩展场景至少需要 13 轮，每轮至少 9 秒");
        var start = DateTimeOffset.UtcNow;
        var watch = Stopwatch.StartNew();
        long nextBase = 0, overrunMs = 0;
        int shifted = 0;
        for (int index = 1; index <= count; index++)
        {
            long due = nextBase + period * 1000L;
            int stage = (index - 1) % phases;
            var framesBefore = desktop.Events.Count;
            var baseCount = admitted;
            hub.Codex.Info = hub.Codex.Info with
            {
                Checked = Now,
                Status = "模拟就绪",
                External = []
            };
            hub.Agy.Info = hub.Agy.Info with
            {
                Checked = Now,
                Status = "未打开"
            };
            Require(!hub.Control.Busy && await Ready(0) && await Ready(1), "上一轮未交还");
            int p;
            string token;
            if (stage == 8)
            {
                p = index / phases % 2;
                var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                arrived = new(TaskCreationOptions.RunContinuationsAsynchronously);
                Volatile.Write(ref hold, done);
                var delayed = TryClaim(p);
                await arrived.Task.WaitAsync(TimeSpan.FromSeconds(3));
                hub.Control.Release(reason: "测试桌面先收回");
                token = await TryClaim(p);
                done.TrySetResult();
                Require(await delayed == "" && admitted == baseCount + 2, "迟到的窗口确认不能配给另一轮");
                slow++;
            }
            else
            {
                int first = index % 2;
                var pair = await Task.WhenAll(TryClaim(first), TryClaim(1 - first));
                Require(pair.Count(x => x != "") == 1 && admitted == baseCount + 1, "同时申请只能有一方成功");
                p = pair[0] != "" ? first : 1 - first;
                token = pair[0] != "" ? pair[0] : pair[1];
            }
            wins[p]++;
            var connection = Out(p);
            var other = Out(1 - p);
            Require(hub.Control.HeldBy(In(p).Session, token) && !await Ready(1 - p) && await Reject(1 - p, token, 1),
                "未获控制的一端不能输入");
            await connection.Call("input", new
            {
                token,
                sequence = 1,
                events = new[] { new Stroke("down", Code: 119), new Stroke("press", Code: 1) }
            });
            Require(desktop.Events.Count == framesBefore + 2 && hub.Control.AcceptingInput, "测试桌面未收到预期输入");
            if (stage == 9)
                await Task.Delay(4600);
            // Keep the lease alive independently of preview traffic. The
            // old desktop must fail after a lapse, even if a new frame
            // has already arrived. An uninterrupted stream must survive.
            int pulses = stage is 11 ? 1 : stage is 12 ? 5 : 0;
            for (int ping = 0; ping < pulses; ping++)
            {
                await Task.Delay(stage == 11 ? 1600 : 1110);
                if (stage == 12)
                    Require(In(p).Preview.Mint(DisplayLayout.Current) != "", "新帧凭据缺失");
                await connection.Call("input", new { token, sequence = 2 + ping, events = Array.Empty<Stroke>() });
                Require(hub.Control.HeldBy(In(p).Session, token), "连续画面和心跳期间提前交还");
                renewals++;
            }
            if (stage == 11)
                await Task.Delay(2200);
            long now = watch.ElapsedMilliseconds;
            switch (stage)
            {
                case 0:
                case 8:
                    await connection.Call("release", new
                    {
                        token
                    });
                    break;
                case 1:
                    hub.PauseSharing(true);
                    break;
                case 2:
                    desktop.Locked = true;
                    Require(await Reject(p, token, 2), "模拟锁屏未阻止输入");
                    desktop.Locked = false;
                    break;
                case 3:
                    Require(await Reject(p, token, 1), "重复输入序号仍被接收");
                    break;
                case 4:
                    hub.SetReserved(true);
                    break;
                case 5:
                    connection.Dispose();
                    break;
                case 6:
                    hub.Codex.Info = hub.Codex.Info with
                    {
                        External = [new NativeThread(Id(), "测试", "模型", "模式", "工作中", "模拟项目", Now)]
                    };
                    hub.Control.Expire();
                    break;
                case 7:
                    In(p).Preview.Reset();
                    Require(await Reject(p, token, 2), "整机预览失效仍接受输入");
                    break;
                case 9:
                    hub.Control.Expire();
                    break;
                case 10:
                    var area = DisplayLayout.Current;
                    var proof = In(p).Preview;
                    Require(proof.Mint(area with { Arrangement = area.Arrangement + "layout-two" }) != "" &&
                        proof.Mint(area) != "" && await Reject(p, token, 2), "同外框内屏幕换位后恢复，旧控制仍能输入");
                    reshapes++;
                    break;
                case 11:
                    Require(In(p).Preview.Mint(DisplayLayout.Current) != "" && await Reject(p, token, 3),
                        "心跳不断，画面过期后才恢复，旧控制仍能输入");
                    gaps++;
                    break;
                case 12:
                    await connection.Call("release", new { token });
                    break;
            }
            await Until(() => !hub.Control.Busy && released == admitted, 6000);
            long latency = watch.ElapsedMilliseconds - now;
            maxReturn = Math.Max(maxReturn, latency);
            if (stage == 5)
            {
                await Until(() => Out(p) == null && In(p) == null, 6000);
                await sides[p].Network.Join(IPAddress.Loopback, target, false, port);
                await Until(() => sides[p].IsFresh(target), 8000);
                Require(Out(p) != connection, "新连接没有变化");
                reconnects++;
            }
            else
                await Until(() => connection.Revoked(token), 5000);
            if (stage == 1)
                hub.PauseSharing(false);
            if (stage == 4)
                hub.SetReserved(false);
            Require(await Reject(p, token, 2) && !hub.Control.Busy && Out(1 - p) == other && other.Live &&
                desktop.Events.Skip(framesBefore).Select(e => (e.Kind, e.Code)).SequenceEqual([("down", 119), ("press", 1), ("up", 119), ("release", 1)]) &&
                others == 0 && declined == index, "输入未清理、旁路掉线或接管状态不一致");
            // After a real suspend do not run missed turns back-to-back.
            // First verify the local release, then require both viewers
            // to confirm the returned state in a new status observation.
            long[] before = sides.Select(s => s.Seen.GetValueOrDefault(target)).ToArray();
            bool Confirmed() => sides.Select((s, i) => s.Seen.GetValueOrDefault(target) > before[i] &&
                s.IsFresh(target) && s.Remote[target].Controller == "").All(x => x);
            long remaining = due - watch.ElapsedMilliseconds;
            if (remaining > 0)
                await Task.Delay(TimeSpan.FromMilliseconds(remaining));
            Require(!hub.Control.Busy && admitted == released, "交还后仍在转发输入");
            await Until(Confirmed, 8600);
            Require(!hub.Control.Busy && admitted == released && Confirmed(), "交还后有控制端或现场状态未恢复");
            long end = watch.ElapsedMilliseconds;
            if (end - due >= 1000)
            {
                shifted++;
                overrunMs += end - due;
                nextBase = end;
            }
            else
                nextBase = due;
            proc.Refresh();
            string row = JsonSerializer.Serialize(new
            {
                utc = DateTimeOffset.UtcNow,
                started = start,
                index,
                count,
                period,
                stage,
                phases,
                reshapes,
                gaps,
                renewals,
                shifted,
                overrunMs,
                elapsedMs = watch.ElapsedMilliseconds,
                admitted,
                released,
                reconnects,
                declined,
                slow,
                wins,
                events = desktop.Events.Count,
                others,
                returnMs = latency,
                maxReturnMs = maxReturn,
                handles = proc.HandleCount,
                privateMiB = proc.PrivateMemorySize64 / 1048576,
                cpuMs = (long)proc.TotalProcessorTime.TotalMilliseconds,
                final = index == count
            }, Json);
            File.AppendAllText(Path.Combine(output, "samples.jsonl"), row + Environment.NewLine);
            if (index == count)
            {
                Atomic(Path.Combine(output, "complete.json"), Utf(row));
                Console.WriteLine(row);
            }
        }
        async Task<bool> Ready(int peer) => (await Out(peer).Call("controlPlan")).As<TakeoverPlan>().Ready;
    }
}
