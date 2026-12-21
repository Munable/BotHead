using System.Net;
using BotHead;
using static BotHead.Util;
internal static partial class Tests
{
    // Finite loopback test of the production receipt and handoff paths. No
    // native execution, desktop, client process, or real receiving machine.
    static async Task LostResume(string root)
    {
        int port = Free();
        string sender = Path.Combine(root, "resume-sender");
        using var b = new Studio(Path.Combine(root, "resume-executor"), port);
        b.Network.Start();
        b.Network.PairMode(true);
        b.Network.Confirm = _ => Task.FromResult<Access?>(new Access(true));
        var original = b.Network.Handle;
        var accepted = new TaskCompletionSource<Job>(TaskCreationOptions.RunContinuationsAsynchronously);
        int resumed = 0;
        var queries = new System.Collections.Concurrent.ConcurrentBag<string>();
        b.Network.Handle = async (l, op, data) =>
        {
            var result = await original(l, op, data);
            if (op == "query")
                queries.Add(data.Str("id"));
            if (op == "resumeJob")
            {
                Interlocked.Increment(ref resumed);
                accepted.TrySetResult((Job)result);
                l.Dispose();
            }
            return result;
        };
        using (var a = new Studio(sender, Free()))
        {
            a.Network.Confirm = _ => Task.FromResult<Access?>(new Access(true));
            await Task.Delay(110);
            await a.Network.Join(IPAddress.Loopback, b.Identity.Key, true, port);
            await Until(() => a.IsFresh(b.Identity.Key));
            var request = new Ticket("pause-" + Id(), "lab", "交班与确认", "只记录联调进度");
            var first = b.Queue.Receive(a.Identity.Key, request);
            var paused = b.Queue.Update(first.Id, j => j with { State = "paused", Thread = Id(), Turn = Id(), Started = Now, LastConfirmed = Now });
            a.Store.Change(s => s.Sent.Add(paused.Id, new Outgoing(b.Identity.Key, paused.Id, paused.Digest, paused.State, paused.Request.Title, Now, paused)));
            var friend = a.Store.Find(b.Identity.Key)!;
            bool lost = false;
            try
            {
                await a.ResumeJob(paused, friend);
            }
            catch (IOException) { lost = true; }
            var child = await accepted.Task.WaitAsync(TimeSpan.FromSeconds(4));
            Check(lost && child.Thread == paused.Thread && child.PriorTurn == paused.Turn && resumed == 1,
                "交还续作已送达，模拟回执出站前断线");
            await Until(() => !a.IsFresh(b.Identity.Key));
            var receipt = a.Store.Read(s => s.Sent.GetValueOrDefault(child.Id));
            Check(receipt?.Snapshot is { State: "unknown" } && receipt.Snapshot.Thread == paused.Thread && receipt.Digest == child.Digest,
                "发送前保存续作请求编号，断线保留待核对回执");
            var saved = receipt!.Snapshot!;
            Check(Studio.ResumeAttempt(paused, saved) == child.Request.Key.Split('.').Last() &&
                Denied(() => Studio.ResumeAttempt(paused with { Turn = Id() }, saved)) &&
                Denied(() => Studio.ResumeAttempt(paused, saved with { Digest = "wrong" })),
                "只允许同一暂停回合与同一内容复用已保存的续作凭据");
            b.Queue.Update(first.Id, j => j with { State = "resolved" });
            b.Queue.Update(child.Id, j => j with { State = "done", Turn = Id(), Started = Now });
            b.Store.Change(s =>
            {
                for (int i = 0; i < 32; i++)
                {
                    string key = Id();
                    s.Jobs[key] = new(key, paused.Owner, new Ticket(key, "lab", "后续任务", "无操作"), "done", "已结束", Now + i + 1, Now + i + 1);
                }
            });
            Check(!b.Status(a.Identity.Key).Jobs.Any(j => j.Id == child.Id), "续作已被挤出最近 30 条结果");
        }
        await Until(() => b.Network.Online.Length == 0);
        using var restarted = new Studio(sender, Free());
        await restarted.Network.Join(IPAddress.Loopback, b.Identity.Key, false, port);
        var id = accepted.Task.Result.Id;
        await Until(() => restarted.Store.Read(s => s.Sent.GetValueOrDefault(id)?.State == "done"), 7500);
        var actual = b.Store.FindJob(id)!;
        Check(restarted.Store.Read(s => s.Sent[id].Snapshot?.Turn) == actual.Turn && queries.Count(key => key == id) == 1 && queries.Count(key => key == actual.Request.Parent) == 1 && resumed == 1,
            "发起方重启后对暂停和续作各查一次，找到正确回合且没有重发");
        var history = Obj(ReceiptSearch.Query(restarted, Obj(new
        {
            query = id
        })));
        Check(history.Num("total") == 1 && history["items"]?[0]?["job"].Str("state") == "done",
            "从原生对话查续作历史，只呈现一个已结束回执");
    }
}
