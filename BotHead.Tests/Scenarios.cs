using BotHead;
using static BotHead.Util;

internal static partial class Tests
{
    sealed class FakeDesktop : IDesktop
    {
        public readonly List<Stroke> Events = new();
        public bool Locked;
        public int Verifications;
        public void Verify()
        {
            Verifications++;
            Require(!Locked, "locked");
        }
        public Action<Stroke>? AfterSend;
        public void Send(Stroke e)
        {
            Events.Add(e);
            AfterSend?.Invoke(e);
        }
    }
    static bool Denied(Action action)
    {
        try
        {
            action();
            return false;
        }
        catch (InvalidOperationException) { return true; }
    }
    static void Leases()
    {
        var desk = new FakeDesktop();
        long now = 0;
        var control = new Control(desk, new(), () => now);
        string Manual(string c, bool allowed = true, bool busy = false) => control.Acquire(c, "peer-" + c, allowed, () => busy);
        Check(Denied(() => Manual("c", false)) && !control.Busy, "仅观看不能接管");
        Check(Denied(() => Manual("c", true, true)), "忙碌时请求互斥");
        desk.Locked = true;
        Check(Denied(() => Manual("c")) && !control.Busy, "锁屏不发放租约");
        desk.Locked = false;
        string key = Manual("c");
        Check(Denied(() => Manual("d")) && Denied(() => control.Input("d", key, 1, [])), "竞争者不能夺权或发送输入");
        control.Input("c", key, 1, [new("down", Code: 17), new("press", Code: 1)]);
        control.Release("d");
        Check(control.Busy, "无关连接断线不影响当前控制");
        control.Release("c");
        Check(desk.Events.Count == 4 && desk.Events[2].Kind == "up" && desk.Events[3].Kind == "release", "交还会释放按下的键鼠");
        Check(Denied(() => control.Input("c", key, 2, [])), "交还后拒绝旧租约");
        string next = Manual("c");
        Check(next != key && Denied(() => control.Input("c", key, 1, [])), "重连前租约不可复用");
        control.Input("c", next, 1, [new("down", Code: 16)]);
        now += 4600;
        control.Expire();
        Check(!control.Busy && desk.Events.Last().Kind == "up", "心跳丢失自动回到只读");
        next = Manual("c");
        Check(Denied(() => control.Input("c", next, 3, [])) && !control.Busy, "序号跳跃终止控制");
        next = Manual("d");
        Check(Denied(() => control.Input("d", next, 1, [new("press", Code: 1)], () => false)) && !control.Busy, "无实时整机画面即收回键鼠");
        next = Manual("d");
        int n = desk.Verifications;
        control.Input("d", next, 1, [new("press", Code: 1), new("release", Code: 1), new("down", Code: 119), new("up", Code: 119)]);
        Check(desk.Verifications - n == 2 && control.Busy, "切换窗口时先释放鼠标，在下一次按键前重新核对桌面");
        control.Release("d", next);
        next = Manual("d");
        desk.Locked = true;
        Check(Denied(() => control.Input("d", next, 1, [])) && !control.Busy, "控制中锁屏中止输入");
    }
    static async Task Scheduling(string folder)
    {
        var store = new Store(Path.Combine(folder, "queue"));
        const string a = "reader-a", b = "reader-b";
        store.Change(s => { foreach (var owner in new[] { a, b }) s.Friends[owner] = new(owner, owner, "127.0.0.1", new(true), owner); });
        var q = new WorkQueue(store, new());
        var ticket = new Ticket("test-1234", "lab", "雾测试", "绘制晨雾");
        var counter = new System.Collections.Concurrent.ConcurrentBag<string>();
        q.Launch = j => { counter.Add(j.Id); q.Update(j.Id, o => o with { State = "running", Thread = Id(), Turn = Id() }); return Task.CompletedTask; };
        Check(Denied(() => q.Receive("outsider", ticket)), "陌生设备收到拒绝");
        Check(Denied(() => q.Receive(a, ticket with { Project = "none" })), "不存在的项目不能派发");
        var all = await Task.WhenAll(Enumerable.Range(0, 18).Select(_ => Task.Run(() => q.Receive(a, ticket))));
        var first = all.First();
        Check(all.All(j => j == first) && store.Read(s => s.Jobs.Count) == 1, "18 个并发重试只登记一次");
        Check(Denied(() => q.Receive(a, ticket with { Goal = "另一个要求" })), "防止同一编号内容漂移");
        var second = q.Receive(b, ticket);
        Check(first.Id != second.Id && Denied(() => q.Get(a, second.Id)), "不同发起方的相同编号互相隔离");
        store.Change(s => s.Reserved = true);
        q.Tick();
        Check(Denied(() => q.Receive(a, ticket with { Key = "new-self" })) && q.Receive(a, ticket).Id == first.Id, "自用时拒绝新目标，保留既有回执");
        Check(counter.Count == 0 && store.FindJob(first.Id)?.Reason.Contains("本机") == true, "自用时暂停队列");
        store.Change(s => s.Reserved = false);
        q.Controlled = () => true;
        q.Tick();
        Check(counter.Count == 0, "接管期间不新开线程");
        q.Controlled = () => false;
        q.ExternalWork = () => true;
        q.Tick();
        Check(counter.Count == 0, "本机原生线程保留占用");
        q.ExternalWork = () => false;
        await Task.WhenAll(Enumerable.Range(0, 12).Select(_ => Task.Run(q.Tick)));
        await Until(() => store.FindJob(first.Id)?.State == "running");
        Check(counter.Count == 1 && store.FindJob(second.Id)?.State == "queued", "并发调度整机互斥");
        Check(store.FindJob(second.Id)?.BlockedBy == "" && store.FindJob(second.Id)?.Reason == "独占任务未结束",
            "其他发起方只得知占用原因，不披露关联任务号");
        var mine = q.Receive(a, ticket with
        {
            Key = "temporary-wait"
        });
        q.Tick();
        var waitingOn = q.Get(a, mine.Id);
        Check(waitingOn.BlockedBy == first.Id && Obj(Bridge.Brief(waitingOn)).Str("blockedBy") == first.Id &&
            WorkHistory.WaitingFor(waitingOn, [q.Get(a, first.Id)])?.Id == first.Id,
            "同一发起方能从排队回执定位同一台电脑上的占用任务");
        Check(WorkHistory.WaitingFor(waitingOn, [q.Get(a, first.Id) with { Owner = b }]) == null &&
            WorkHistory.WaitingFor(waitingOn, [q.Get(a, first.Id) with { State = "done" }]) == null,
            "已结束或非本人发起的占用任务不展示跳转");
        Check(q.Withdraw(a, mine.Id) is { State: "cancelled", BlockedBy: "" }, "撤回时清空排队的关联编号");
        q.Update(first.Id, j => j with { State = "waiting" });
        q.Tick();
        Check(counter.Count == 1, "等待人处理不视为完成");
        q.Update(first.Id, j => j with { State = "done" });
        q.Tick();
        await Until(() => store.FindJob(second.Id)?.State == "running");
        Check(counter.Count == 2, "第一回合结束后自动启动下一项");
        var third = q.Receive(a, ticket with
        {
            Key = "test-3333"
        });
        Check(q.Withdraw(a, third.Id).State == "cancelled" && Denied(() => q.Withdraw(b, second.Id)), "只允许撤回排队目标");
        var reopened = new Store(store.Root);
        var q2 = new WorkQueue(reopened, new()) { Launch = q.Launch };
        q2.Tick();
        Check(reopened.FindJob(second.Id)?.State == "hold" && counter.Count == 2, "重启保留原线程占用，不重复执行");
        Check(q2.Receive(a, ticket).State == "done", "重启仍能返回原回执");
        var bytes = Utf("灯塔");
        var f = new Reference("色卡.txt", Hash(bytes), bytes);
        var file = q2.Receive(a, ticket with
        {
            Key = "files-1",
            Files = [f]
        });
        Check(WorkQueue.Prompt(file).Contains("色卡.txt") && file.Request.Files![0].Body.Length == 0, "参考资料落盘，记录不重复存文件");
        foreach (string name in new[] { "../x.txt", @"..\x.txt", "x.txt:Zone.Identifier", "nul.pdf", "photo.exe", "com¹.txt", "conout$.pdf", "  hidden.txt", "bad\u202e.png" })
            Check(Denied(() => q2.Receive(a, ticket with { Key = "files-2", Files = [f with { Name = name }] })), "拒绝非法文件名 " + name);
        Check(Denied(() => q2.Receive(a, ticket with { Key = "files-3", Files = [f with { Sha256 = "bad" }] })), "摘要不匹配时拒绝接收");
        var copy = Path.Combine(reopened.Root, "图纸.txt");
        File.WriteAllBytes(copy, bytes);
        var joined = WorkQueue.Attach(ticket, [copy]);
        Check(joined.Files!.Single().Name == "图纸.txt" && joined.Files![0].Sha256 == f.Sha256, "线上只传参考文件名、内容和摘要");
        Check(Denied(() => WorkQueue.Attach(ticket, [copy, copy])) && Denied(() => WorkQueue.Attach(ticket, Enumerable.Repeat(copy, 21).ToArray())), "发起侧检查文件数量与重名");
        Check(!ProjectFiles.LocalPath("//somewhere/share/local.txt") && !ProjectFiles.LocalPath(@"\\somewhere\share\local.txt") &&
            !ProjectFiles.LocalPath(copy + ":metadata") && !ProjectFiles.LocalPath("local.txt"), "拒绝共享路径、相对路径和额外数据流");
        using (var big = File.Create(copy))
            big.SetLength(10_000_001);
        Check(Denied(() => WorkQueue.Attach(ticket, [copy])), "从文件句柄核对大小后再分配空间");
        var destination = Path.Combine(file.Root, ".bothead-files", file.Id, f.Name);
        File.WriteAllText(destination, "已改动");
        Check(Denied(() => WorkQueue.Prompt(file)), "排队期间被改动的资料阻止提交");
        Check(Denied(() => ProjectFiles.Deliver(file.Root, file.Id, [f])) && File.ReadAllText(destination) == "已改动", "传输重试不覆盖目标机已有的不同内容");
        var follow = q2.Receive(a, ticket with
        {
            Key = "followup",
            Parent = first.Id
        });
        Check(follow.Thread == store.FindJob(first.Id)!.Thread, "追加要求沿用原线程 ID");
        foreach (var changed in new[] { ticket with { Mode = "persistent" }, ticket with { Model = "different" }, ticket with { Exclusive = false }, ticket with { Tools = ["extra"] } })
            Check(Denied(() => q2.Receive(a, changed with { Parent = first.Id, Key = "guarded" })), "续作不能更改原线程约束");
        var guid = Guid.NewGuid().ToString("D");
        Check(Codex.Contended("thread " + guid + " already has an active writer", guid) &&
            !Codex.Contended("thread " + guid + " already has an active writer", Guid.NewGuid().ToString("D")) &&
            !Codex.Contended("timeout", guid), "只识别本线程明确的原生写入占用错误");
        q2.Withdraw(a, file.Id);
        q2.Update(second.Id, j => j with { State = "done" });
        q2.NativeWriter = _ => true;
        q2.Tick();
        q2.Tick();
        Check(reopened.FindJob(follow.Id)?.Reason == WorkQueue.WriterReason && counter.Count == 2, "桌面持有相同会话时追问仍可撤回，不向原生核心提交");
        var q3 = new WorkQueue(reopened, new())
        {
            Launch = j =>
            {
                counter.Add(j.Id);
                throw new WriterBusyException();
            }
        };
        q3.Tick();
        await Until(() => reopened.FindJob(follow.Id)?.State == "queued" && counter.Count == 3);
        q3.Tick();
        Check(reopened.FindJob(follow.Id)?.Reason == WorkQueue.WriterReason && counter.Count == 3, "核对后才出现的写入冲突保留原编号并退避");
        var q4 = new WorkQueue(reopened, new());
        q4.Launch = j =>
        {
            counter.Add(j.Id);
            q4.Update(j.Id, x => x with { State = "running", Turn = "continued" });
            return Task.CompletedTask;
        };
        q4.Tick();
        await Until(() => reopened.FindJob(follow.Id)?.State == "running");
        q4.Tick();
        Check(reopened.FindJob(follow.Id)?.Thread == follow.Thread && counter.Count == 4, "原生写入权恢复后原编号只启动一次");
        q4.Update(follow.Id, j => j with { State = "done" });
    }
}
