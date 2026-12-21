using System.Net;
using BotHead;
using static BotHead.Util;

internal static partial class Tests
{
    static async Task SlowReceipts(string root)
    {
        int port = Free();
        using var a = new Studio(Path.Combine(root, "slow-sender"), Free());
        using var b = new Studio(Path.Combine(root, "slow-receiver"), port);
        a.Network.Confirm = b.Network.Confirm = _ => Task.FromResult<Access?>(new(true));
        b.Network.PairMode(true);
        var waiting = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var handle = b.Network.Handle;
        int queries = 0, statuses = 0, submissions = 0;
        var t = new Ticket("slow-" + Id(), "lab", "慢查询验证", "不执行");
        string owner = a.Identity.Key, peer = b.Identity.Key;
        string id = WorkQueue.RequestId(owner, t.Key), digest = WorkQueue.Digest(t);
        var stub = new Job(id, owner, t, "unknown", "尚无回执", Now, Now, Digest: digest);
        a.Store.Change(s => s.Sent.Add(id, new(peer, id, digest, stub.State, t.Title, Now, stub)));
        int ended = 0;
        a.Ended += _ => Interlocked.Increment(ref ended);
        int notices = 0;
        a.Notice += _ => Interlocked.Increment(ref notices);
        b.Network.Handle = async (link, op, payload) =>
        {
            if (op == "submit")
                Interlocked.Increment(ref submissions);
            if (op == "status")
            {
                int n = Interlocked.Increment(ref statuses);
                var status = b.Status(owner);
                return status with
                {
                    Name = "第" + n + "次核对",
                    Jobs = []
                };
            }
            if (op == "query")
            {
                int n = Interlocked.Increment(ref queries);
                waiting.TrySetResult();
                if (n == 1)
                    await release.Task.WaitAsync(TimeSpan.FromSeconds(8));
                // Even an exact job and digest cannot substitute a different request.
                return stub with
                {
                    Request = n == 1 ? t with
                    {
                        Key = "wrong-" + Id()
                    } : t,
                    State = "done",
                    Updated = Now
                };
            }
            return await handle(link, op, payload);
        };
        b.Network.Start();
        await Task.Delay(150);
        await a.Network.Join(IPAddress.Loopback, peer, true, port);
        await waiting.Task.WaitAsync(TimeSpan.FromSeconds(5));
        try
        {
            await Until(() => a.Remote.TryGetValue(peer, out var d) && d.Name == "第2次核对", 4050);
            Check(queries == 1 && a.IsFresh(peer) && !release.Task.IsCompleted,
                "历史查询被挂起时仍及时收取第二次状态，且每个会话只有一组补查");
        }
        finally { release.TrySetResult(); }
        await Until(() => statuses >= 3, 5300);
        Check(a.Store.Read(s => s.Sent[id].State) == "unknown" && queries == 1 && ended == 0,
            "历史回执的请求号不匹配时既不覆盖也不重复提醒");
        a.Network.Get(peer)!.Dispose();
        await Until(() => b.Network.Online.Length == 0);
        await a.Network.Join(IPAddress.Loopback, peer, false, port);
        await Until(() => a.Store.Read(s => s.Sent[id].State) == "done" && Volatile.Read(ref ended) == 1, 5000);
        Check(queries == 2 && submissions == 0 && ended == 1 && notices == 1,
            "重连后立即补查同一回执，跳过旧连接退避，不重发并只提醒一次");
    }
}
