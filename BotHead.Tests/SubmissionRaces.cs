using BotHead;
using static BotHead.Util;

internal static partial class Tests
{
    static async Task SubmissionRaces(string root)
    {
        var store = new Store(Path.Combine(root, "late-native"));
        const string peer = "test";
        store.Change(s => s.Friends[peer] = new(peer, peer, "127.0.0.1", new(true), peer));
        var q = new WorkQueue(store, new());
        var external = false;
        bool lateConflict = true;
        int calls = 0;
        q.ExternalWork = () => external;
        q.Launch = j =>
        {
            q.RequireReady(j);
            external = lateConflict;
            q.BeginSubmit(j, x => x with { State = "sending" });
            Interlocked.Increment(ref calls);
            q.Update(j.Id, x => x with { State = "done" });
            return Task.CompletedTask;
        };
        var t = new Ticket("late-conflict", "lab", "核对占用", "没有原生提交");
        var id = q.Receive(peer, t).Id;
        q.Tick();
        await Until(() => store.FindJob(id)?.State == "queued");
        q.Tick();
        Check(calls == 0 && store.FindJob(id)?.Reason == WorkQueue.OtherWorkReason, "准备过程中出现本机原生工作，独占任务返回原队列");
        lateConflict = external = false;
        q.Tick();
        await Until(() => store.FindJob(id)?.State == "done");
        Check(calls == 1 && q.Receive(peer, t).State == "done", "占用解除后原目标只提交一次");
        lateConflict = true;
        id = q.Receive(peer, t with
        {
            Key = "late-draft",
            Client = "antigravity"
        }).Id;
        q.Tick();
        await Until(() => store.FindJob(id)?.Terminal == true);
        Check(calls == 1 && store.FindJob(id) is { State: "rejected" } j && j.Reason.Contains("草稿"), "提交前已有 Antigravity 草稿时禁止自动重填");
        id = q.Receive(peer, t with
        {
            Key = "late-bg",
            Exclusive = false
        }).Id;
        q.Tick();
        await Until(() => store.FindJob(id)?.State == "done");
        Check(calls == 2, "明确标注的独立后台任务不争用整机");

        external = false;
        q.Launch = j =>
        {
            q.BeginSubmit(j, x => x with { State = "sending" });
            q.Update(j.Id, x => x with { State = "running", Thread = Id(), Turn = Id(), Started = Now });
            return Task.CompletedTask;
        };
        var background = q.Receive(peer, t with
        {
            Key = "safe-existing",
            Exclusive = false
        });
        q.Tick();
        await Until(() => store.FindJob(background.Id)?.State == "running");
        var foreground = q.Receive(peer, t with
        {
            Key = "exclusive-named"
        });
        q.Tick();
        Check(store.FindJob(foreground.Id)?.State != "queued", "已有已确认的独立后台线程时，指定目标机的独占工作可以开始");
        await Until(() => store.FindJob(foreground.Id)?.State == "running");
        var nextForeground = q.Receive(peer, t with
        {
            Key = "exclusive-next"
        });
        q.Tick();
        Check(store.FindJob(nextForeground.Id)?.State == "queued" && store.FindJob(background.Id)?.State == "running",
            "整机只启动一个独占回合，不打断原本的后台线程");
        q.Update(background.Id, j => j with { State = "hold" });
        q.Update(foreground.Id, j => j with { State = "done" });
        q.Tick();
        Check(store.FindJob(nextForeground.Id)?.State == "queued", "无法确认后台状态时不开始下一项独占工作");
        q.Update(background.Id, j => j with { State = "done" });
        q.Tick();
        await Until(() => store.FindJob(nextForeground.Id)?.State == "running");
        Check(q.Exclusive, "后台状态核实后队列自动恢复");
    }
}
