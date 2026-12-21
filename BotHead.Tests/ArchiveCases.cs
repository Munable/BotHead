using BotHead;
using System.Text.Json.Nodes;
using static BotHead.Util;

internal static partial class Tests
{
    static async Task ArchiveCases(string temp)
    {
        string id = Guid.NewGuid().ToString(), turn = Guid.NewGuid().ToString(), stray = Guid.NewGuid().ToString();
        long start = Now / 1000 - 180;
        var mark = new LocalRun(id, turn, start * 1000);
        var store = new Store(Path.Combine(temp, "journal-archive"));
        const string title = "归档的专用会话";
        const string hidden = "另一个账户的内容";
        bool seen = false, current = false, includeEnd = false;
        int lookups = 0, archiveCalls = 0, alerts = 0;
        var requested = Array.Empty<string>();
        var journal = new NativeJournal(store);
        void Received(LocalResult _) => alerts++;
        journal.Finished += Received;
        JsonNode Row() => Obj(new { id, name = title, cwd = @"C:\demo\lab" });
        Task<JsonArray> List(string[] page) => Task.FromResult(current ? new JsonArray(Row()) : new JsonArray());
        Task<JsonArray> Archived(string[] page)
        {
            requested = page;
            archiveCalls++;
            var list = new JsonArray(Obj(new { id = stray, name = hidden }));
            if (seen) list.Add(Row());
            return Task.FromResult(list);
        }
        Task<JsonObject?> Find(string thread, string key)
        {
            lookups++;
            Require(thread == id && key == turn, "只读之前的原生回合");
            return Task.FromResult<JsonObject?>(Obj(new
            {
                id = key, status = "interrupted", startedAt = start,
                completedAt = includeEnd ? (long?)start + 30 : null
            }));
        }
        Task<NativeThread[]> Read(string[] writers, bool full = true, Action? ensure = null, Func<Action, bool>? publish = null) =>
            journal.Read(writers, full, List, _ => throw new Exception("不能将只在归档区找到的元数据用于发现新工作"),
                Find, _ => true, _ => false, Archived, ensure, publish);

        var unknown = await Read([stray]);
        Check(archiveCalls == 0 && unknown.Single().Id != stray && lookups == 0, "新出现的未知写入者不触发归档查询");
        store.Change(s => s.LocalRuns = [mark]);
        var missing = await Read([stray]);
        Check(archiveCalls == 1 && requested.SequenceEqual([id]) && lookups == 0 && missing.Length == 2 &&
            missing.All(t => t.Title != hidden && t.Id != stray && t.Id != id), "仅查已跟踪且未列出的编号，其他账户与无关写入者保持匿名");
        seen = true;
        var pending = await Read([]);
        Check(lookups == 1 && pending.Single().Id != id && !Obj(pending.Single()).ToJsonString().Contains(title) &&
            store.Read(s => s.LocalRuns.Single().Pending) && alerts == 0,
            "归档和 interrupted 本身都不证明结束，归档标题不会进入局域网占用");
        var invalidated = false;
        try { await Read([], ensure: () => throw new InvalidOperationException()); }
        catch (InvalidOperationException) { invalidated = true; }
        Check(invalidated && lookups == 1 && alerts == 0 && journal.Results.Length == 0, "归档清单迟到且账号已变化时不读回合");
        journal = new NativeJournal(store);
        journal.Finished += Received;
        includeEnd = true;
        var done = await Read([]);
        var result = journal.Results.Single();
        Check(done.Length == 0 && alerts == 1 && result.Title == title && result.Run == store.Read(s => s.LocalRuns.Single()) &&
            result.Run.Result == "interrupted" && result.Run.Ended == (start + 30) * 1000, "读取归档的原回合与结束时间，解除占用并只通知一次");
        int before = archiveCalls;
        await Read([], false);
        Check(archiveCalls == before && alerts == 1 && journal.Results.Single() == result, "完成后不在短轮询中重复请求历史归档");
        journal = new NativeJournal(store);
        journal.Finished += Received;
        await Read([], publish: _ => false);
        Check(alerts == 1 && journal.Results.Length == 0, "连接已变更时不会贴回旧的本机归档标题");
        await Read([]);
        Check(alerts == 1 && lookups == 2 && journal.Results.Single().Run == result.Run, "重新连接时复用历史结果，不重发通知也不重新执行");
        current = true;
        before = archiveCalls;
        await Read([]);
        Check(before == archiveCalls && journal.Results.Single().Title == title, "再次出现在当前列表时不额外查归档");
        current = seen = false;
        await Read([]);
        Check(journal.Results.Length == 0 && lookups == 2, "当前账号两个列表都没有对应记录时不展示旧标题");
    }
}
