using System.Text.Json.Nodes;
using BotHead;
using static BotHead.Util;

internal static partial class Tests
{
    static async Task JournalCases(string root)
    {
        var dir = Path.Combine(root, "local-journal");
        var store = new Store(dir);
        var journal = new NativeJournal(store);
        string thread = Guid.NewGuid().ToString(), turn = Guid.NewGuid().ToString(), next = Guid.NewGuid().ToString();
        long start = Now / 1000 - 24000;
        string title = "仅本地可读的工作标题";
        bool open = true, listed = true, owned = false;
        int finds = 0, pages = 0, reads = 0, notifications = 0;
        JsonObject Stage(string id, string status = "interrupted", long? end = null, long? at = null) =>
            Obj(new
            {
                id,
                status,
                startedAt = at ?? start,
                completedAt = end
            });
        var current = Stage(turn);
        JsonObject Active(string type, params string[] flags) => Obj(new
        {
            id = thread,
            status = new
            {
                type,
                activeFlags = flags
            }
        });
        Check(NativeAttention.State(Active("active", "waitingOnApproval"), current) == "等待授权" &&
            NativeAttention.State(Active("active", "waitingOnUserInput"), Stage(turn, "inProgress")) == "等待回复" &&
            NativeAttention.State(Active("active", "waitingOnApproval", "waitingOnUserInput"), current) == "等待授权与回复",
            "本机 Codex 对话只根据明确的活跃标记区分授权、回复与同时等待");
        Check(NativeAttention.State(Active("notLoaded", "waitingOnApproval"), current) == NativeAttention.Unknown &&
            NativeAttention.State(Active("active", "other"), current) == NativeAttention.Unknown &&
            NativeAttention.State(Active("active"), Stage(turn, "inProgress")) == "工作中" &&
            NativeAttention.State(Obj(new
            {
                status = "waitingOnApproval"
            }), current) == NativeAttention.Unknown,
            "独立读取未加载、未知标记或无结束时间，不猜测授权状态");
        async Task<NativeThread[]> Held(JsonNode source) => await NativeWriters.Read([thread], new JsonArray(source),
            _ => Task.FromResult<JsonNode?>(current), _ => true, _ => false);
        var attention = (await Held(Active("active", "waitingOnApproval"))).Single();
        Check(NativeAttention.Waiting(attention) && NativeAttention.Tip(attention).Contains("核对") &&
            !NativeAttention.Waiting((await Held(Active("notLoaded"))).Single()) &&
            (await Held(Active("active", "waitingOnUserInput"))).Single().Since == start * 1000,
            "原生线程占用期间提示返回原对话，不写入审批或补答");
        JsonObject? previous = null;
        Task<JsonArray> Accounts(string[] ids)
        {
            pages++;
            Require(ids.SequenceEqual(new[] { thread }), "只应请求已观察到的线程");
            var page = new JsonArray();
            if (listed)
                page.Add(Obj(new
                {
                    id = thread,
                    name = title,
                    cwd = @"C:\隐私工作目录\灯塔",
                    preview = "严禁持久化的消息预览"
                }));
            return Task.FromResult(page);
        }
        Task<JsonNode?> Last(string id)
        {
            reads++;
            return Task.FromResult<JsonNode?>(current);
        }
        Task<JsonObject?> Find(string id, string key)
        {
            finds++;
            return Task.FromResult(previous);
        }
        Task<NativeThread[]> Poll(bool full = false) => journal.Read(open ? [thread] : [], full, Accounts, Last, Find, _ => open, _ => owned);
        journal.Finished += _ => notifications++;
        var ext = await Poll(true);
        var mark = store.Read(s => s.LocalRuns.Single());
        Check(mark.Started == start * 1000 && mark.Pending && mark.Turn == turn &&
              ext.Single().Review == null && journal.Results.Length == 0 && notifications == 0,
            "见到真实编号和原生开始时间才跟踪，独立读取为 interrupted 且无结束时间时保留占用");
        Check(LocalRun.StartedRun(thread, Stage("bad")) == null &&
            LocalRun.StartedRun(thread, Stage(next, "completed", start + 20)) == null &&
            mark.Finish(Stage(next, "completed", start + 20)) == null && mark.Finish(Stage(turn, "completed", start - 2)) == null &&
            mark.Finish(Stage(turn, "completed", start + 400, start + 1)) == null,
            "已有的终态不会冒充新回合，拒绝串号、逆序和不同开始时间的结果");
        open = false;
        previous = Stage(turn);
        var paused = (await Poll()).Single();
        Check(paused.Review == mark && paused.State.Contains("待核对") && notifications == 0 && finds == 1 &&
            !Obj(paused).ToJsonString().Contains(turn) && Denied(() => journal.Release(mark, _ => true)),
            "原生写入权消失但缺少结束证据时继续占用，远端看不到本机核对凭据，活动期间不能手动解除");
        await Poll();
        Check(finds == 1, "查不到结束证据时保留状态并限制重复查询");
        store = new Store(dir);
        journal = new NativeJournal(store);
        journal.Finished += _ => notifications++;
        listed = false;
        var hidden = (await Poll(true)).Single();
        var masked = journal.Unavailable([]).Single();
        Check(!Obj(hidden).ToJsonString().Contains(thread) && !Obj(masked).ToJsonString().Contains(turn) &&
            !hidden.Title.Contains(title) && finds == 1 && reads == 1,
            "重启后保持未决工作，不读其他账号的回合，未知身份只显示匿名占用");
        listed = true;
        previous = Stage(turn, "completed", start + 21623);
        var clear = await Poll();
        var receipt = journal.Results.Single();
        Check(clear.Length == 0 && receipt.Title == title && receipt.Project == "灯塔" &&
            receipt.Run.Ended - receipt.Run.Started == 21623000 && notifications == 1 && finds == 2,
            "从本机直接开始的六小时回合补到结束时间，按原编号只提醒一次");
        string json = File.ReadAllText(Path.Combine(dir, "studio.json"));
        var disk = JsonNode.Parse(json)!.AsObject();
        var run = receipt.Run;
        var allowed = new JsonArray(Obj(new { thread, turn, run.Started, run.Ended, run.Result, run.Received }));
        Check(JsonNode.DeepEquals(disk["localRuns"], allowed) && !disk.ContainsKey("preview") &&
            !json.Contains(title) && !json.Contains("隐私工作目录") && !json.Contains("严禁持久化"),
            "本机结束记录只存编号、状态和时间，不存标题目录与对话预览");
        int before = pages;
        await Poll();
        await Poll();
        Check(before == pages && notifications == 1 && journal.Results.Single() == receipt,
            "待核对列表为空时不为历史记录频繁请求原生清单");
        journal = new NativeJournal(new Store(dir));
        journal.Finished += _ => notifications++;
        await Poll(true);
        Check(journal.Results.Single() == receipt && notifications == 1, "重新加载已结束记录无二次提示");
        open = true;
        listed = false;
        Check((await Poll()).Single().Id != thread && journal.Results.Length == 0,
            "快速核对已明确看不到原线程时，立刻去掉同线程的历史标题");
        open = false;
        await Poll();
        Check(journal.Results.Length == 0, "后续短轮询不会恢复上一账号的线程标题");
        listed = true;
        await Poll(true);
        Check(journal.Results.Single() == receipt && notifications == 1, "重新确认当前账号可见才恢复标题");
        listed = false;
        await Poll(true);
        Check(journal.Results.Length == 0 && notifications == 1, "切换到看不到原线程的账号时，本机完成列表不泄露旧标题");
        listed = true;
        open = true;
        current = Stage(next, "inProgress", at: start + 22000);
        var active = (await Poll()).Single();
        Check(active.State == "工作中" && active.Since == (start + 22000) * 1000,
            "同一原线程能另起后续回合，原通知不影响本次占用");
        current = Stage(next, "failed", start + 22001, start + 22000);
        var closed = await Poll();
        Check(closed.Length == 0 && journal.Results.Length == 2 && journal.Results.Any(r => r.Run.Label == "失败") &&
            notifications == 2, "原生客户端仍持有线程时，带结束时间的失败回合也单独记录");
        store = new Store(dir);
        journal = new NativeJournal(store);
        journal.Finished += _ => notifications++;
        current = Stage(Guid.NewGuid().ToString(), "inProgress", at: start + 22500);
        await Poll();
        open = false;
        previous = null;
        var unknown = (await Poll()).Single();
        journal.Release(unknown.Review!, _ => false);
        Check((await Poll()).Length == 0 && store.Read(s => s.LocalRuns.All(m => !m.Pending)) &&
            notifications == 2 && Denied(() => journal.Release(unknown.Review!, _ => false)),
            "确认已停止只解除特定回合的占用，不生成完成记录，过时的再次操作被拒绝");
        owned = true;
        open = true;
        int calls = reads;
        await Poll();
        Check(reads == calls && store.Read(s => s.LocalRuns.Length) == 2, "托管回合不会重复进入外部工作记录");
        owned = false;
        var job = new Job("pending", "foreign", new("task", "lab", "已托管", ""), "hold", "核对中", 1, 1, thread, current.Str("id"));
        store.Change(s => s.Jobs.Add(job.Id, job));
        await Poll();
        Check(store.Read(s => s.LocalRuns.Length) == 2, "跨重启的托管回合有独立的收件依据，不另记一次本机活动");
        using (var test = new Studio(Path.Combine(dir, "account-status")))
        {
            var client = test.Codex;
            client.Info = new("1", "已登录", true, [new("旧模型", [], true)], ["旧工具"],
                [new(thread, title, "旧模型", "旧模式", "工作中", "旧项目", start * 1000)], Now);
            client.Inventory = new([new("旧项目", "C:\\old")], Now);
            client.InvalidateAccount();
            client.InvalidateAccount();
            var info = test.Status().Codex;
            Check(!info.LoggedIn && Availability.Unknown(info, Now) && info.External.Single().Id.StartsWith("pending-") &&
                !Obj(info).ToJsonString().Contains(thread) && info.Models.Length == 0 && info.Tools.Length == 0 &&
                client.Inventory.Rows.Length == 0 && test.Status().State == "占用",
                "账号变更或失去连接时清空能力、项目提示和线程标题，重复失联也保留匿名占用");
        }
        var inventory = new NativeInventoryLock();
        Check(!NativeInventoryLock.RequiresReset(Obj(new
        {
            reason = "workspaceRoutingReady"
        })) &&
            NativeInventoryLock.RequiresReset(Obj(new
            {
                reason = "unknown"
            })) &&
            NativeInventoryLock.RequiresReset(new()) && NativeInventoryLock.RequiresReset(Obj(new
            {
                reason = "newReason"
            })),
            "同一账号首次路由就绪不会冲掉首轮清单，未说明或未知账号变化仍需重新核对");
        long old = inventory.Version;
        int published = 1;
        inventory.Reset(() => published = 0);
        Check(!inventory.Publish(old, () => true, () => published++) &&
            !inventory.Publish(inventory.Version, () => false, () => published++) && published == 0 &&
            inventory.Publish(inventory.Version, () => true, () => published++) && published == 1,
            "旧账号和断线进程的迟到结果不能覆盖新状态，同一账号与连接仍可更新");
        long currentVersion = inventory.Version;
        Check(inventory.Read(() => (inventory.Version, published)) == (currentVersion, 1) &&
            !inventory.Matches(old, () => true) && inventory.Matches(currentVersion, () => true) &&
            !inventory.Matches(currentVersion, () => false) &&
            !inventory.Matches(currentVersion, () => { inventory.Reset(() => published = 0); return true; }),
            "原生项目、模型与连接同时核对，临提交时发生账号变更也停止");
        string empty = Path.Combine(dir, "writer-fixture");
        using var signal = new WriterWake(empty);
        Check(!signal.Ready, "客户端尚未初始化时，活动事件缺失不影响普通状态核对");
        Directory.CreateDirectory(empty);
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(3));
        var wake = signal.Next(stop.Token);
        Check(signal.Ready, "本机原生目录创建后重新启用活动检查");
        File.WriteAllText(Path.Combine(empty, "other.lock"), "");
        File.WriteAllText(Path.Combine(empty, Guid.NewGuid() + ".txt"), "");
        await Task.Delay(120);
        Check(signal.Events == 0 && !wake.IsCompleted, "非原生编号和无关文件变化不触发检查");
        File.WriteAllText(Path.Combine(empty, Guid.NewGuid() + ".lock"), "");
        await wake;
        Check(signal.Events > 0, "出现原生工作活动时提前唤醒，只进行状态检查");
        using var cancel = new CancellationTokenSource();
        cancel.Cancel();
        try
        {
            await signal.Next(cancel.Token);
            throw new Exception("not cancelled");
        }
        catch (OperationCanceledException) { Check(true, "关闭应用时可以及时结束活动等待"); }
    }
}
