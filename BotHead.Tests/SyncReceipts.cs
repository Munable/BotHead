using BotHead;
using System.Net;
using static BotHead.Util;

internal static partial class Tests
{
    static async Task SyncReceipts(string root)
    {
        int port = Free();
        using var a = new Studio(Path.Combine(root, "sender-poll"), Free());
        using var b = new Studio(Path.Combine(root, "receiver-poll"), port);
        a.Network.Confirm = b.Network.Confirm = _ => Task.FromResult<Access?>(new(true));
        b.Network.Start();
        b.Network.PairMode(true);
        var t = new Ticket("receipt-a", "lab", "复核撤回", "只测试排队");
        var handle = b.Network.Handle;
        Device? frozen = null;
        var answers = new AnswerServer(b);
        b.Network.Handle = (link, op, payload) => op == "result" ? answers.Read(link, payload) :
            op == "status" && frozen != null ? Task.FromResult<object>(frozen) : handle(link, op, payload);
        await Task.Delay(125);
        await a.Network.Join(IPAddress.Loopback, b.Identity.Key, true, port);
        await Until(() => a.IsFresh(b.Identity.Key));
        var toSender = b.Network.Get(a.Identity.Key)!;
        b.MarkShared(toSender, true);
        Check(!b.Audience().Visible && b.DescribeSharing().Devices.Single().Recent == ViewScope.None,
            "未获观看授权的连接不显示已提供画面");
        b.Store.Change(s => s.Friends[a.Identity.Key] = s.Friends[a.Identity.Key] with { Grant = new(true, true) });
        b.MarkShared(toSender, false);
        Check(b.Audience().Viewers == 1 && b.Audience().Scope == (ViewScope.Desktop | ViewScope.Window) &&
            b.DescribeSharing().Devices.Single().Recent == b.Audience().Scope,
            "合成取图记录与当前会话一起核对，托盘与本机页面的范围一致");
        b.PauseSharing(true);
        b.PauseSharing(false);
        Check(!b.Audience().Visible && b.DescribeSharing().Devices.Single().Recent == ViewScope.None,
            "暂停再恢复不沿用暂停前的观看状态");
        var seen = a.Observation(b.Identity.Key);
        long when = seen.Confirmed;
        Check(seen.Fresh(when) && seen.Age(when) == 0 && seen.Fresh(when + 8999) &&
            !seen.Fresh(when + 9000) && seen.Age(when + 9000) == 9000, "同一现场时间样本在 9 秒边界同时过期");
        Check(seen.Age(when - 58) == -1 && !seen.Fresh(when - 58) && !(seen with
        {
            Current = false
        }).Fresh(when) &&
            !(seen with
            {
                Last = null
            }).Fresh(when) && !(seen with
            {
                Confirmed = 0
            }).Fresh(0),
            "时钟回拨、会话未确认、缺少状态或时间都不能标为新鲜");
        var health = Obj(Health.Snapshot(a));
        var sample = health["peers"]!.AsArray().Single();
        Check(sample.Flag("fresh") && sample.Num("age") >= 0 &&
            health["at"].As<long>() - sample.Num("age") >= when && sample?["at"].As<long>() >= seen.Last!.At,
            "健康检查的在线标记和状态年龄来自同一条本机回执，不与对端时钟相减");
        var first = b.Queue.Receive(a.Identity.Key, t);
        var second = b.Queue.Receive(a.Identity.Key, t with
        {
            Key = "receipt-b"
        });
        frozen = b.Status(a.Identity.Key);
        foreach (var j in new[] { first, second })
            a.Store.Change(s => s.Sent[j.Id] = new(b.Identity.Key, j.Id, j.Digest, j.State, j.Request.Title, j.Updated, j));
        a.Remote[b.Identity.Key] = frozen;
        var bridge = new Bridge(a);
        string machine = b.Identity.Key;
        var noStart = Obj(await bridge.Call("bothead_job", Obj(new
        {
            machine,
            id = first.Id,
            verifyNative = true
        })));
        Check(noStart["nativeCheck"].Str("result") == "not_started" && b.Store.FindJob(first.Id)?.State == "queued",
            "未投到原生客户端的排队记录不唤起客户端、不释放排队");
        Check(a.ReceiptLink("", first.Id).Peer.Id == machine && a.ReceiptLink("auto", first.Id).Peer.Id == machine &&
            Denied(() => a.ReceiptLink("", Id())) && Denied(() => a.ReceiptLink("auto", Id())), "只报任务编号时只找本机原回执，不允许选择其他空闲机");
        var queuedPeer = a.Store.Find(machine)!;
        await Until(() => !string.IsNullOrEmpty(DialogueReceipt.Read(a, queuedPeer, first)?.QueueSession), 5000);
        var pending = DialogueReceipt.Read(a, queuedPeer, first)!;
        var suggestion = pending.Message(ReceiptIntent.Withdraw);
        Check(suggestion.Contains(first.Id) && !suggestion.Contains(second.Id) && !suggestion.Contains(pending.QueueSession) &&
            !suggestion.Contains(machine) && !suggestion.Contains(first.Request.Title) && !suggestion.Contains(first.Request.Goal) &&
            b.Store.FindJob(first.Id)?.State == "queued" && b.Store.FindJob(second.Id)?.State == "queued",
            "预览撤回提示绑定在线队列，只带本项任务编号，不向对方发起操作");
        var reply = Obj(await bridge.Call("bothead_withdraw", Obj(new
        {
            id = first.Id
        })));
        Check(reply.Str("state") == "cancelled" && a.Store.Read(s => s.Sent[first.Id].State) == "cancelled",
            "撤回回执在工具返回前写入本机，断线也保留");
        Check(Denied(() => DialogueReceipt.Read(a, queuedPeer, first)!.Message(ReceiptIntent.Withdraw)) &&
            b.Store.FindJob(second.Id)?.State == "queued", "撤回完成后旧快照不能再复制撤回提示，不影响其他排队项");
        var peer = a.Store.Find(b.Identity.Key)!;
        Check(WorkHistory.On(a, peer).Single(j => j.Id == first.Id).State == "cancelled",
            "上一帧设备状态不能覆盖已核实的撤回");
        var done = b.Queue.Update(second.Id, j => j with { State = "done", Thread = Guid.NewGuid().ToString("D"), Turn = Id(), Started = Now });
        var query = Obj(await bridge.Call("bothead_job", Obj(new
        {
            machine,
            id = second.Id
        })));
        Check(query.Str("turn") == done.Turn && WorkHistory.On(a, peer).Single(j => j.Id == second.Id).Turn == done.Turn,
            "按号查到新回合后立即同步历史");
        Check(Denied(() => DialogueReceipt.Read(a, peer, second)!.Message(ReceiptIntent.Withdraw)) &&
            Denied(() => DialogueReceipt.Read(a, peer, done)!.Message(ReceiptIntent.Withdraw)),
            "已经出现新回合时旧排队画面和新任务回执都不提供撤回提示");
        var byId = Obj(await bridge.Call("bothead_job", Obj(new
        {
            id = done.Id
        })));
        Check(byId.Str("turn") == done.Turn && byId.Str("id") == done.Id, "只报任务号核对到原电脑、原线程和指定回合");
        await AnswerWire(b, answers, bridge, done);
        var follow = Obj(await bridge.Call("bothead_followup", Obj(new
        {
            id = done.Id,
            requestId = "receipt-extra",
            goal = "仅追加一次",
            execute = true
        })));
        var extra = follow["job"].As<Job>();
        Check(follow.Str("target") == machine && extra.Request.Parent == done.Id && extra.Thread == done.Thread && extra.State == "queued" &&
            extra.Request.Mode == done.Request.Mode && extra.Request.Project == done.Request.Project,
            "只报任务号的追加要求沿用原设备、项目、线程和模式");
        var source = await a.Network.Get(machine)!.Call("nativeCheck", new
        {
            id = done.Id
        });
        Check(source.Str("result") == "partial" && b.Store.FindJob(done.Id) == done, "缺少原生项目的旧回执不能冒充已经重新核实");
        a.Network.Get(machine)!.Dispose();
        await Until(() => !a.IsFresh(b.Identity.Key));
        Check(!seen.Fresh(when) && !a.Observation(b.Identity.Key).Fresh(when) && a.Observation(b.Identity.Key).Last != null,
            "断线前已取出的快照不能继续标在线，保留最后状态");
        Check(Denied(() => a.ReceiptLink("", done.Id)) && Denied(() => a.ReceiptLink("auto", first.Id)),
            "本机回执的原电脑离线时禁止改派");
        var file = new Store(a.Store.Root);
        Check(file.Read(s => s.Sent[first.Id].State == "cancelled" && s.Sent[second.Id].Snapshot?.Turn == done.Turn),
            "断线后从磁盘读取撤回和查询结果");
    }
}
