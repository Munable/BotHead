using BotHead;
using System.Net;
using System.IO;
using System.Text.Json;
using System.Diagnostics;
using System.Collections.Concurrent;
using static BotHead.Util;

internal static partial class Tests
{
    // Two senders, one destination. Reconstruct all three studios twice
    // per round. Only loopback TLS listeners start. A separate dictionary
    // stands in for the native executor and survives the studio lifetimes.
    static async Task DeliveryCycles(int count, int seconds, string output)
    {
        Require(count is >= 1 and <= 300 && seconds is >= 0 and <= 90 && !Directory.Exists(output), "独立重启测试的次数、周期或目录有误");
        Directory.CreateDirectory(output);
        string root = Path.Combine(output, "scratch-" + Id());
        string inbox = Path.Combine(root, "target");
        var paths = new[] { Path.Combine(root, "left"), Path.Combine(root, "right") };
        var executed = new ConcurrentDictionary<string, (string Thread, string Turn)>();
        var writes = new ConcurrentDictionary<string, int>();
        var alerts = new ConcurrentDictionary<string, int>();
        int unexpected = 0, before = 0, after = 0, cold = 0, duplicates = 0, withdrawn = 0, holds = 0, retried = 0;
        var began = DateTimeOffset.UtcNow;
        var time = Stopwatch.StartNew();
        using var self = Process.GetCurrentProcess();
        long longest = 0;
        string[] owners = new string[2];
        string receiver = "";
        for (int index = 1; index <= count; index++)
        {
            long start = time.ElapsedMilliseconds;
            bool miss = index % 2 == 1;
            string crash = new[] { "preparing", "sending", "running", "waiting" }[(index - 1) % 4];
            bool cancel = index % 5 == 0;
            string request = "reopen-" + index;
            var messages = new[] { "左侧 · 灯塔 " + index, "右侧 · 海面 " + index };
            var tickets = messages.Select(text =>
            {
                byte[] bytes = Utf(text);
                return new Ticket(request, "lab", "同号重启检查", text, Mode: "persistent",
                    Files: [new("合成清单.txt", Hash(bytes), bytes)]);
            }).ToArray();
            string first = "", second = "";
            int cut = 0;
            for (int phase = 0; phase < 3; phase++)
            {
                int port = Free();
                using var target = new Studio(inbox, port);
                using var left = new Studio(paths[0], Free());
                using var right = new Studio(paths[1], Free());
                var senders = new[] { left, right };
                bool pair = index == 1 && phase == 0;
                if (pair)
                {
                    owners = senders.Select(s => s.Identity.Key).ToArray();
                    receiver = target.Identity.Key;
                }
                else
                    cold++;
                Require(senders.Select(s => s.Identity.Key).SequenceEqual(owners) && receiver == target.Identity.Key,
                    "重建实例后证书身份变化");
                var ids = owners.Select(k => WorkQueue.RequestId(k, request)).ToArray();
                var stage = phase;
                var mode = crash;
                var queue = target.Queue;
                queue.ExternalWork = () => false;
                queue.NativeWriter = _ => false;
                queue.Launch = j =>
                {
                    if (stage == 1 && mode == "preparing")
                        return Task.CompletedTask;
                    string state = stage == 1 ? mode : "running";
                    var proof = (Thread: Id(), Turn: Id());
                    if (!executed.TryAdd(j.Id, proof))
                        Interlocked.Increment(ref duplicates);
                    queue.Update(j.Id, old => old with
                    {
                        State = state,
                        Started = Now,
                        Thread = proof.Thread,
                        Turn = state == "sending" ? "" : proof.Turn
                    });
                    return Task.CompletedTask;
                };
                var original = target.Network.Handle;
                target.Network.Handle = async (link, op, data) =>
                {
                    if (op is not ("status" or "query" or "submit" or "withdraw"))
                    {
                        Interlocked.Increment(ref unexpected);
                        throw new InvalidDataException("unexpected operation");
                    }
                    bool submit = op == "submit";
                    string id = submit ? WorkQueue.RequestId(link.Peer.Id, data.Str("key")) : "";
                    bool drop = submit && stage == 0 && link.Peer.Id == owners[index % 2] && Interlocked.Exchange(ref cut, 1) == 0;
                    if (drop && miss)
                    {
                        Interlocked.Increment(ref before);
                        link.Dispose();
                        return new
                        {
                        };
                    }
                    var answer = await original(link, op, data);
                    if (submit)
                        writes.AddOrUpdate(id, 1, (_, n) => n + 1);
                    if (drop)
                    {
                        Interlocked.Increment(ref after);
                        link.Dispose();
                    }
                    return answer;
                };
                target.Network.Start();
                await Until(() => target.Network.Listening);
                foreach (var source in senders)
                {
                    source.Ended += j => alerts.AddOrUpdate(j.Id, 1, (_, n) => n + 1);
                    if (pair)
                    {
                        target.Network.PairMode(true);
                        source.Network.Confirm = target.Network.Confirm = _ => Task.FromResult<Access?>(new(true));
                    }
                    await source.Network.Join(IPAddress.Loopback, receiver, pair, port);
                    await Until(() => source.IsFresh(receiver));
                }
                async Task Send(int i)
                {
                    try
                    {
                        var calls = Enumerable.Range(0, 5).Select(_ => senders[i].Dispatch(stage == 0 ? receiver : "auto", tickets[i]));
                        var answers = await Task.WhenAll(calls);
                        Require(answers.All(job => job.Id == ids[i] && job.Owner == owners[i] &&
                            job.Digest == WorkQueue.Digest(tickets[i])), "重启后出现串号");
                        Require(stage != 0 || i != index % 2, "应当缺失第一次回执");
                    }
                    catch (IOException) when (stage == 0 && i == index % 2 && cut == 1) { }
                }
                if (phase < 2)
                    await Task.WhenAll(Send(0), Send(1));
                if (phase == 0)
                {
                    Require(cut == 1 && target.Store.Read(s => s.Jobs.Count) == index * 2 - (miss ? 1 : 0), "收件时断线未落在预期边界");
                    continue;
                }
                foreach (int i in new[] { 0, 1 })
                {
                    var job = queue.Get(owners[i], ids[i]);
                    Require(job.Request.Files is [{ Body.Length: 0 }] && job.Request.Goal == messages[i] &&
                        File.ReadAllText(Path.Combine(job.Root, ".bothead-files", job.Id, "合成清单.txt")) == messages[i] &&
                        Denied(() => queue.Get(owners[1 - i], job.Id)), "异主同号的文件或读取权限不符");
                }
                Require(ids.All(id => writes.GetValueOrDefault(id) == 1), "重复传送已持久化的工作");
                async Task Race() => await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => Task.Run(queue.Tick)));
                if (phase == 1)
                {
                    await Race();
                    await Until(() => ids.Any(id => target.Store.FindJob(id)?.State == crash));
                    first = ids.Single(id => target.Store.FindJob(id)?.State == crash);
                    second = ids.Single(id => id != first);
                    Require(target.Store.FindJob(second) is { State: "queued", BlockedBy: "" } && !executed.ContainsKey(second),
                        "冲突任务提前进入执行或暴露其他发起方任务号");
                    continue;
                }
                if (mode == "preparing")
                {
                    Require(target.Store.FindJob(first)?.State == "queued" && !executed.ContainsKey(first), "未提交项目核对不能算启动");
                    retried++;
                    await Race();
                    await Until(() => target.Store.FindJob(first)?.State == "running");
                }
                else
                {
                    await Race();
                    Require(target.Store.FindJob(first)?.State == "hold" && executed.ContainsKey(first), "在途回合未经核对重发");
                    holds++;
                }
                Require(target.Store.FindJob(second)?.State == "queued" && !executed.ContainsKey(second), "丢失独占占用");
                if (cancel)
                {
                    var owner = senders[Array.IndexOf(ids, second)];
                    var cancelled = await owner.ReadJob(owner.Network.Get(receiver)!, second, true);
                    Require(cancelled.State == "cancelled", "撤回时排队状态不正确");
                    withdrawn++;
                }
                void Recover(string id)
                {
                    var turn = executed[id];
                    var job = target.Store.FindJob(id)!;
                    Require(job.Thread == turn.Thread && (job.Turn == "" || job.Turn == turn.Turn), "原执行凭据改变");
                    queue.Update(id, j => j with { State = "done", Turn = turn.Turn, Reason = "合成执行器核对结束" });
                }
                Recover(first);
                await Race();
                if (!cancel)
                {
                    await Until(() => target.Store.FindJob(second)?.State == "running");
                    Recover(second);
                }
                foreach (int i in new[] { 0, 1 })
                {
                    var source = senders[i];
                    var terminal = await source.ReadJob(source.Network.Get(receiver)!, ids[i]);
                    Require(terminal.State == (cancel && ids[i] == second ? "cancelled" : "done"), "终态不一致");
                    await Send(i);
                    Require(alerts.GetValueOrDefault(ids[i]) == 1 && writes[ids[i]] == 1, "补查重复提醒或提交");
                }
                Require(target.Store.Read(s => s.Jobs.Count == index * 2 && s.Jobs.Values.All(j => j.Terminal)), "残留工作");
            }
            Require(duplicates == 0 && unexpected == 0 && executed.Count + withdrawn == index * 2 && writes.Count == index * 2, "执行数不匹配");
            longest = Math.Max(longest, time.ElapsedMilliseconds - start);
            long wait = index * seconds * 1000L - time.ElapsedMilliseconds;
            if (wait > 0)
                await Task.Delay((int)wait);
            self.Refresh();
            var row = new
            {
                utc = DateTimeOffset.UtcNow,
                began,
                index,
                count,
                seconds,
                elapsedMs = time.ElapsedMilliseconds,
                committed = writes.Count,
                executed = executed.Count,
                ended = alerts.Count,
                withdrawn,
                holds,
                retried,
                cold,
                before,
                after,
                duplicates,
                unexpected,
                longest,
                privateMiB = self.PrivateMemorySize64 / 1048576,
                handles = self.HandleCount
            };
            string text = JsonSerializer.Serialize(row, Json);
            File.AppendAllText(Path.Combine(output, "samples.jsonl"), text + Environment.NewLine);
            if (index <= 2 || index % 10 == 0 || index == count)
                Console.WriteLine(text);
            Require(row.privateMiB < 800 && row.handles < 2800, "重启演练达到资源上限");
            if (index == count)
                Atomic(Path.Combine(output, "complete.json"), Utf(text));
        }
    }
}
