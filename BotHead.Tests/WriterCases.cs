using System.Text.Json.Nodes;
using BotHead;
using static BotHead.Util;

internal static partial class Tests
{
    static async Task WriterCases()
    {
        string a = Guid.NewGuid().ToString(), b = Guid.NewGuid().ToString(), c = Guid.NewGuid().ToString(),
            own = Guid.NewGuid().ToString(), unlisted = Guid.NewGuid().ToString(), removed = Guid.NewGuid().ToString();
        var calls = new List<string>();
        var page = new JsonArray();
        foreach (var id in new[] { a, c, own, unlisted, a })
            page.Add(Obj(new
            {
                id,
                name = "本机测试",
                cwd = @"D:\Test\Lab",
                model = "test",
                reasoningEffort = "persistent"
            }));
        Task<JsonNode?> Last(string id)
        {
            calls.Add(id);
            return Task.FromResult<JsonNode?>(id == c ?
                Obj(new
                {
                    status = "completed",
                    startedAt = 200,
                    completedAt = 328
                }) :
                Obj(new
                {
                    status = "interrupted",
                    startedAt = 230
                }));
        }
        var snapshot = await NativeWriters.Read([a, b, c, own, removed], page, Last, id => id != removed, id => id == own);
        Check(calls.Count == 2 && calls.Contains(a) && calls.Contains(c), "持有锁列表与原生当前账号清单取交集，不查询无关对话或重复项");
        Check(snapshot.Length == 2 && snapshot.Any(t => t.Id == a && t.Since == 230000 && t.State.Contains("待核对")) &&
            !snapshot.Any(t => t.Id == c), "有终态时间戳的线程退出占用，未确认的中断保留");
        var pending = snapshot.Single(t => t.Id != a);
        Check(pending == NativeWriters.Unknown(b) && pending.Since == 0 && !Guid.TryParse(pending.Id, out _) &&
            !Obj(pending).ToJsonString().Contains(b), "原生列表暂未返回持有者时保留匿名占用，不暴露未核对编号");
        var other = new CodexInfo("1", "已登录", true, [], [], [pending], Now);
        var agy = new AgyInfo("未安装", "", false, false, [], Now);
        Check(Availability.Describe(false, false, false, [], other, agy, true, false, Now) == "占用" &&
            !new NativeReview(other, agy).Covers(other with
            {
                External = [pending with { Id = b }]
            }, agy),
            "匿名线程不得选为空闲机，重新识别后重新核对接管");
        var broken = await NativeWriters.Read([c, a], page, id => id == c ? throw new IOException("fixture") : Last(id), _ => true, _ => false);
        Check(broken.Length == 2 && broken[0] == NativeWriters.Unknown(c) && broken[1].Id == a,
            "一条原生会话暂时读不到时保留匿名占用，不影响其他工作");
        var released = await NativeWriters.Read([c], page, _ => throw new TimeoutException(), _ => false, _ => false);
        Check(released.Length == 0, "读取失败后锁已释放，不遗留幽灵占用");
        var clear = other with
        {
            External = []
        };
        var stale = clear with
        {
            Checked = Now - 91000
        };
        var uncertain = agy with
        {
            Status = "待核对 · 原生端繁忙"
        };
        var reviewed = new NativeReview(clear, agy);
        var unknown = new NativeReview(stale, uncertain);
        Check(unknown.Id != "" && unknown.Message.Contains("Codex") && unknown.Message.Contains("Antigravity") &&
            unknown.Covers(stale, uncertain) && unknown.Covers(clear, agy),
            "桌面可用但原生状态过期时显式提醒，确认后仍能接手恢复");
        Check(!reviewed.Covers(stale, agy) && !reviewed.Covers(clear, uncertain) && Denied(() => unknown.Check(reviewed.Id)),
            "接管过程中状态过期、无法读取时旧确认失效");
        Check(new NativeReview(stale, uncertain, false, false).Id == "" && !unknown.Covers(other, agy),
            "未安装客户端不影响独立接管，已确认未知状态不能覆盖新会话");
    }
}
