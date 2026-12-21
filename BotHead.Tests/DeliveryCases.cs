using BotHead;
using System.Net;
using System.IO;
using static BotHead.Util;

internal static partial class Tests
{
    static async Task DeliveryCases(string root)
    {
        string home = Path.Combine(root, "submitter");
        int port = Free();
        using var receiver = new Studio(Path.Combine(root, "inbox"), port);
        var original = receiver.Network.Handle;
        receiver.Network.PairMode(true);
        receiver.Network.Confirm = _ => Task.FromResult<Access?>(new(true));
        string peer = receiver.Identity.Key;
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int submitted = 0, receivedFiles = 0, checkedKeys = 0;
        int scenario = 0;
        receiver.Network.Handle = async (link, op, data) =>
        {
            var step = Volatile.Read(ref scenario);
            if (op == "submit")
            {
                if (step == 5)
                {
                    link.Dispose();
                    return new
                    {
                    };
                }
                Interlocked.Increment(ref submitted);
                Interlocked.Add(ref receivedFiles, data.As<Ticket>().Files?.Length ?? 0);
                if (step == 0)
                {
                    started.TrySetResult();
                    await release.Task.WaitAsync(TimeSpan.FromSeconds(12));
                }
            }
            if (op == "query" && data.Flag("checkMissing"))
            {
                Interlocked.Increment(ref checkedKeys);
                if (step == 2)
                    throw new InvalidOperationException("暂不允许读取");
                if (step == 3 || step == 6)
                    return new
                    {
                        missingReceipt = true,
                        id = data.Str("id"),
                        requestId = data.Str("requestId"),
                        owner = step == 3 ? link.Peer.Id : "wrong"
                    };
            }
            // Do not let the automatic background refresh rescue this test.
            if (op == "query" && !data.Flag("checkMissing") && step >= 4)
                throw new InvalidOperationException("模拟自动补查尚无结果");
            var result = await original(link, op, data);
            if (op == "submit" && step == 4)
                link.Dispose();
            if (op == "status" && result is Device d && step >= 4)
                return d with
                {
                    Jobs = []
                };
            return result;
        };
        receiver.Network.Start();
        var source = Path.Combine(root, "一次投递.txt");
        await File.WriteAllTextAsync(source, "已提交的附件无需重发");
        var order = WorkQueue.Attach(new Ticket("delivery-" + Id(), "lab", "断点续查", "只检验收件"), [source]);
        var lost = order with
        {
            Key = "after-" + Id()
        };
        var early = order with
        {
            Key = "before-" + Id()
        };
        static async Task<bool> Stops(Task<Job> request)
        {
            try
            {
                await request;
                return false;
            }
            catch (Exception ex) when (ex is InvalidOperationException or IOException) { return true; }
        }
        async Task Connect(Studio viewer, bool first)
        {
            viewer.Network.Confirm = _ => Task.FromResult<Access?>(new(true));
            await viewer.Network.Join(IPAddress.Loopback, peer, first, port);
            await Until(() => viewer.IsFresh(peer));
        }
        string committed;
        using (var sender = new Studio(home, Free()))
        {
            await Task.Delay(160);
            await Connect(sender, true);
            var first = sender.Dispatch(peer, order);
            await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
            var others = Enumerable.Range(0, 16).Select(_ => sender.Dispatch(peer, order)).ToArray();
            bool conflict = await Stops(sender.Dispatch(peer, order with
            {
                Goal = "不同内容"
            }));
            release.TrySetResult();
            var result = await first;
            var more = await Task.WhenAll(others);
            Check(conflict && more.All(j => j.Id == result.Id) && submitted == 1 && receivedFiles == 1,
                "17 个并发同号目标只发一次任务和一份附件，拒绝改变内容");
            Volatile.Write(ref scenario, 1);
            var repeated = await sender.Dispatch("auto", order);
            Check(repeated.Id == result.Id && checkedKeys == 1 && submitted == 1 && receivedFiles == 1,
                "重复请求先按原设备查询，已经送达不再发送目标与附件");
            Volatile.Write(ref scenario, 2);
            bool noPermission = await Stops(sender.Dispatch(peer, order));
            Volatile.Write(ref scenario, 3);
            Check(noPermission && await Stops(sender.Dispatch(peer, order)) && submitted == 1,
                "回执暂不可读或对方遗失已知记录时均不再次投递");
            Volatile.Write(ref scenario, 4);
            committed = WorkQueue.RequestId(sender.Identity.Key, lost.Key);
            Check(await Stops(sender.Dispatch(peer, lost)) && receiver.Store.FindJob(committed) != null &&
                sender.Store.Read(s => s.Sent[committed].State) == "unknown" && submitted == 2,
                "接收端写入后断线，发起端记录为回执不明");
        }
        await Until(() => receiver.Network.Online.Length == 0);
        string absent;
        using (var reopened = new Studio(home, Free()))
        {
            await Connect(reopened, false);
            var saved = await reopened.Dispatch("auto", lost);
            Check(saved.Id == committed && saved.State == "queued" && submitted == 2 && receivedFiles == 2,
                "发起程序重启后从同一收件记录恢复，网络没有二次传送");
            Volatile.Write(ref scenario, 5);
            absent = WorkQueue.RequestId(reopened.Identity.Key, early.Key);
            Check(await Stops(reopened.Dispatch(peer, early)) && receiver.Store.FindJob(absent) == null &&
                reopened.Store.Read(s => s.Sent[absent].State) == "unknown", "写入前断开，保留未确认的请求号");
        }
        await Until(() => receiver.Network.Online.Length == 0);
        using (var again = new Studio(home, Free()))
        {
            Volatile.Write(ref scenario, 6);
            await Connect(again, false);
            Check(await Stops(again.Dispatch("auto", early)) && submitted == 2 && receiver.Store.FindJob(absent) == null,
                "缺失回执标记未匹配原发送者，拒绝重发");
            Volatile.Write(ref scenario, 7);
            var recovered = await again.Dispatch("auto", early);
            Check(recovered.Id == absent && submitted == 3 && receivedFiles == 3 && receiver.Store.Read(s => s.Jobs.Count) == 3,
                "仅在用户再次要求执行且原电脑明确无此收件时，使用原编号完成首次收件");
            var foreign = Obj(new
            {
                id = absent,
                requestId = lost.Key,
                checkMissing = true
            });
            Check(Denied(() => receiver.DeliveryStatus(again.Identity.Key, foreign)),
                "收件查询只接受同一发送者的匹配工作编号和请求号");
        }
    }
}
