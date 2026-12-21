using System.Diagnostics;
using System.Net;
using System.Text.Json;
using BotHead;
using static BotHead.Util;

internal static partial class Tests
{
    // All three studios are isolated and loopback-only. Starting the Network
    // objects directly keeps scheduling, native clients and real input off.
    static async Task SyncCycles(int count, int period, string output)
    {
        Require(count is >= 4 and <= 1500 && period is >= 7 and <= 300 && (long)count * period <= 43200, "检查轮数与间隔");
        Require(!Directory.Exists(output), "请选择未使用的测试目录");
        Directory.CreateDirectory(output);
        string log = Path.Combine(output, "samples.jsonl");
        int port = Free();
        using var hub = new Studio(Path.Combine(output, "hub"), port);
        using var left = new Studio(Path.Combine(output, "left"), Free());
        using var right = new Studio(Path.Combine(output, "right"), Free());
        using var proc = Process.GetCurrentProcess();
        string id = hub.Identity.Key;
        var clients = new[] { left, right };
        var active = new Job[2];
        int[] waits = [0, 0], ends = [0, 0], samples = [0, 0], invalid = [0, 0];
        long[] last = [0, 0];
        string[] names = [left.Identity.Key, right.Identity.Key];
        int otherOps = 0, reconnects = 0;
        long full = 0, reuse = 0, up = 0, down = 0;
        var now = Now;
        var handler = hub.Network.Handle;
        hub.Network.Handle = (l, op, data) =>
        {
            if (op != "status")
                Interlocked.Increment(ref otherOps);
            return handler(l, op, data);
        };
        foreach (var studio in clients.Append(hub))
            studio.Network.Confirm = _ => Task.FromResult<Access?>(new(true));
        hub.Store.Change(s =>
        {
            s.Alias = "测试执行机";
            for (int j = 0; j < 32; j++)
            {
                int p = j % 2;
                var req = new Ticket("receipt-" + j, "lab", "图稿 " + j, "仅本次发起方 " + j, Mode: "persistent", Tools: ["sample"]);
                string key = WorkQueue.RequestId(names[p], req.Key);
                long at = now - 7200000 + j * 1000;
                var job = new Job(key, names[p], req, j < 2 ? "running" : "done", "内部回执", at, at + 10, "thread-" + j, "turn-" + j, at + 5,
                   "persistent", "模型", "test-" + p, WorkQueue.Digest(req), NativeProject: "project-" + p, CompletedTools: ["完成测试"]);
                s.Jobs.Add(key, job);
                if (j < 2)
                    active[p] = job;
            }
        });
        bool Verify(Device d, int p, bool allowed, int jobs)
        {
            if (d.Batch != null || d.Allowed.Jobs != allowed || d.Jobs.Length != jobs || d.Id != id || d.Controller != "")
                return false;
            foreach (var row in d.Jobs)
            {
                bool own = allowed && names[p] == row.Owner;
                if (own)
                {
                    if (row.Request.Key == "" || row.Request.Goal == "" || row.Root != "test-" + p || row.NativeProject != "project-" + p ||
                        row.Request.Tools?.Length != 1 || row.CompletedTools?.Length != 1)
                        return false;
                }
                else if (row.Owner != "" || row.Request.Key != "" || row.Request.Goal != "" || row.CompletedTools != null ||
                    row.Request.Tools != null || row.Root != "" || row.Digest != "" || row.NativeProject != "")
                    return false;
            }
            return d.Jobs.Count(x => x.Owner == names[p]) == (allowed ? jobs / 2 : 0);
        }
        bool finalizing = false;
        hub.Network.Start();
        await Task.Delay(220);
        for (int slot = 0; slot < 2; slot++)
        {
            int p = slot;
            var client = clients[p];
            var j = active[p];
            client.Store.Change(s => s.Sent.Add(j.Id, new(id, j.Id, j.Digest, j.State, j.Request.Title, Now, j)));
            client.Notice += row =>
            {
                if (row.Id != j.Id)
                    Interlocked.Increment(ref invalid[p]);
                else if (row.State == "waiting")
                    Interlocked.Increment(ref waits[p]);
                else if (row.State == "done")
                    Interlocked.Increment(ref ends[p]);
                else
                    Interlocked.Increment(ref invalid[p]);
            };
            client.Updated += () =>
            {
                if (!client.IsFresh(id) || !client.Remote.TryGetValue(id, out var d) || Interlocked.Exchange(ref last[p], d.At) == d.At)
                    return;
                Interlocked.Increment(ref samples[p]);
                if (!Verify(d, p, d.Allowed.Jobs, Volatile.Read(ref finalizing) && d.Jobs.Length == 30 ? 30 : 32))
                    Interlocked.Increment(ref invalid[p]);
            };
            hub.Network.PairMode(true);
            await client.Network.Join(IPAddress.Loopback, id, true, port);
            await Until(() => client.IsFresh(id), 6500);
        }
        var steady = right.Network.Get(id)!;
        void Retire(Link l)
        {
            full += l.Receiver.Complete;
            reuse += l.Receiver.Reused;
            up += l.Uploaded;
            down += l.Downloaded;
        }
        var start = DateTimeOffset.UtcNow;
        var watch = Stopwatch.StartNew();
        long longest = 0;
        var expected = new int[2];
        for (int index = 1; index <= count; index++)
        {
            long before = watch.ElapsedMilliseconds;
            int stage = (index - 1) % 4;
            bool[] grants = [stage != 2, stage != 1];
            string state = stage == 3 ? "waiting" : "running";
            string alias = "测试执行机 " + index;
            hub.Store.Change(s =>
            {
                s.Alias = alias;
                s.Reserved = stage == 2;
                for (int p = 0; p < 2; p++)
                {
                    string node = names[p];
                    s.Friends[node] = s.Friends[node] with
                    {
                        Grant = new(grants[p])
                    };
                    s.Jobs[active[p].Id] = active[p] with
                    {
                        Updated = Now,
                        State = state,
                        Reason = "测试轮次 " + index
                    };
                    if (state == "waiting")
                        expected[p]++;
                }
            });
            if (stage == 3)
            {
                var old = left.Network.Get(id)!;
                old.Dispose();
                await Until(() => left.Network.Get(id) == null && hub.Network.Get(names[0]) == null);
                Retire(old);
                await left.Network.Join(IPAddress.Loopback, id, false, port);
                reconnects++;
            }
            for (int p = 0; p < 2; p++)
            {
                var client = clients[p];
                await Until(() => client.IsFresh(id) && client.Remote[id].Name == alias && client.Store.Find(id)?.Name == alias &&
                    client.Store.Read(s => s.LastKnown.GetValueOrDefault(id)?.Last.Name) == alias &&
                    waits[p] >= expected[p], 8500);
                var d = client.Remote[id];
                var cached = client.Store.Read(s => s.LastKnown[id].Last);
                Require(Verify(d, p, grants[p], 32) && Verify(cached, p, grants[p], 32) && d.Reserved == (stage == 2) &&
                    cached.Reserved == d.Reserved && d.Jobs.Single(j => j.Id == active[p].Id).State == state, "权限、收件或离线记录不一致");
                if (grants[p])
                    await Until(() => client.Store.Read(s => s.Sent[active[p].Id].Snapshot!.Reason) == "测试轮次 " + index, 2000);
                Require(waits[p] == expected[p] && ends[p] == 0 && invalid[p] == 0, "提醒重复、状态不符或未脱敏");
            }
            long lag = watch.ElapsedMilliseconds - before;
            longest = Math.Max(lag, longest);
            int remaining = (int)((long)index * period * 1000 - watch.ElapsedMilliseconds);
            if (remaining > 0)
                await Task.Delay(remaining);
            Require(right.Network.Get(id) == steady && clients.All(s => s.IsFresh(id)) && otherOps == 0, "另一条会话中断或出现非状态请求");
            Record(index, false, lag);
        }
        Volatile.Write(ref finalizing, true);
        hub.Store.Change(s =>
        {
            foreach (var j in active)
                s.Jobs[j.Id] = j with
                {
                    State = "done",
                    Updated = Now
                };
            foreach (string node in names)
                s.Friends[node] = s.Friends[node] with
                {
                    Grant = new(true)
                };
        });
        await Until(() => ends.All(x => x == 1), 9000);
        long checkedAt = right.Remote[id].At;
        await Until(() => right.Remote[id].At > checkedAt, 7500);
        Require(right.Network.Get(id) == steady && ends.All(x => x == 1) && invalid.Sum() == 0 && otherOps == 0 &&
            waits.SequenceEqual(expected) && samples.Min() > count && clients.All(s => s.IsFresh(id)), "结束核对异常");
        Record(count, true, 0);

        void Record(int index, bool done, long lag)
        {
            proc.Refresh();
            var current = clients.Select(x => x.Network.Get(id)!).ToArray();
            string row = JsonSerializer.Serialize(new
            {
                utc = DateTimeOffset.UtcNow,
                started = start,
                index,
                count,
                period,
                elapsedMs = watch.ElapsedMilliseconds,
                final = done,
                samples,
                invalid,
                waits,
                ends,
                reconnects,
                otherOps,
                settleMs = lag,
                maxSettleMs = longest,
                full = full + current.Sum(l => l.Receiver.Complete),
                reused = reuse + current.Sum(l => l.Receiver.Reused),
                uploaded = up + current.Sum(l => l.Uploaded),
                downloaded = down + current.Sum(l => l.Downloaded),
                cpuMs = (long)proc.TotalProcessorTime.TotalMilliseconds,
                handles = proc.HandleCount,
                privateMiB = proc.PrivateMemorySize64 / 1048576
            }, Json);
            File.AppendAllText(log, row + Environment.NewLine);
            if (done)
            {
                Atomic(Path.Combine(output, "complete.json"), Utf(row));
                Console.WriteLine(row);
            }
        }
    }
}
