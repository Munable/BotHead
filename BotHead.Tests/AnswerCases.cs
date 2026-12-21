using BotHead;
using System.Text;
using System.Text.Json.Nodes;
using static BotHead.Util;

internal static partial class Tests
{
    static void AnswerCases()
    {
        const string tool = "bothead_result";
        var job = new Job("job", "owner", new("key", "lab", "长答复", "不要另开线程"), "done", "", 1, 2, "thread", "turn");
        var initial = Obj(new
        {
            id = job.Id,
            pageSize = 8
        });
        var defaults = Obj(new
        {
            id = job.Id
        });
        string combined = "1234567🚀\r\n原文_e\u0301 末尾\n\n";
        var first = AnswerPages.Read(job, combined, initial);
        var next = Obj(new
        {
            id = job.Id,
            cursor = first.Str("nextCursor")
        });
        AnswerPages.Check(initial, first, job);
        ToolArguments.Validate(tool, next);
        var final = AnswerPages.Read(job, combined, next);
        ToolArguments.CheckReply(tool, next, final);
        Check(first.Str("text") == "1234567" && next.Str("cursor").StartsWith("7.") &&
            first.Flag("hasMore") && final.Num("offset") == 7 && final["nextCursor"] == null &&
            !final.Flag("hasMore") && first.Str("text") + final.Str("text") == combined,
            "按指定分段读取，边界保留完整表情，换行和末尾空白逐字还原");
        Check(Denied(() => AnswerPages.Read(job, combined + "变", next)) &&
            Denied(() => AnswerPages.Read(job with { Thread = "else" }, combined, next)) &&
            Denied(() => AnswerPages.Read(job with { Turn = "later" }, combined, next)) &&
            Denied(() => AnswerPages.Read(job with { Owner = "other" }, combined, next)) &&
            Denied(() => AnswerPages.Read(job with { Request = job.Request with { Client = "antigravity" } }, combined, next)),
            "续读校验全文、线程、回合、发起方和客户端，不能拼接变化后的答复");
        var foreign = job with
        {
            Id = "job2"
        };
        Check(Denied(() => AnswerPages.Read(foreign, combined, Obj(new { id = foreign.Id, cursor = next.Str("cursor") }))) &&
            Denied(() => AnswerPages.Read(job with { State = "running" }, combined, initial)) &&
            Denied(() => AnswerPages.Read(job with { Turn = "" }, combined, initial)) &&
            Denied(() => AnswerPages.Read(job, "", initial)), "不能用同一个游标切换任务、提前读取或假装存在答复");
        Check(Denied(() => AnswerPages.Read(job, combined, Obj(new { id = job.Id, cursor = "9" + next.Str("cursor")[1..] }))) &&
            Denied(() => AnswerPages.Read(job, "👨‍👩‍👧‍👧第一段", initial)), "游标位置变化或单个组合字超限时不拆段");
        foreach (var invalid in new[] { "", "-3.x", "3.", "07." + new string('A', 64), "8." + new string('!', 64),
            "2147483649." + new string('F', 64), "3." + new string('F', 65) })
            Check(Denied(() => ToolArguments.Validate(tool, Obj(new { id = job.Id, cursor = invalid }))), "拒绝无效答复游标");
        Check(Denied(() => ToolArguments.Validate(tool, Obj(new { id = job.Id, offset = 0 }))) &&
            Denied(() => ToolArguments.Validate(tool, Obj(new { id = job.Id, pageSize = 7 }))) &&
            Denied(() => ToolArguments.Validate(tool, Obj(new { id = job.Id, pageSize = 12001 }))) &&
            Denied(() => ToolArguments.Validate(tool, Obj(new { id = job.Id, pageSize = "8" }))), "回读工具只接受已声明的参数和正确分段长度");
        string longText = string.Concat(Enumerable.Repeat("原始工具测验👨‍👩‍👧‍👧\r\n_🚀e\u0301", 3701));
        var builder = new StringBuilder();
        var request = Obj(new
        {
            id = job.Id,
            pageSize = 4096
        });
        int parts = 0;
        while (++parts < 100)
        {
            var result = AnswerPages.Read(job, longText, request);
            ToolArguments.CheckReply(tool, request, result);
            string piece = result.Str("text");
            if (piece.Length > 4096 || result.Num("offset") != builder.Length || result.Num("totalLength") != longText.Length)
                throw new InvalidOperationException("页长度或位置不符");
            builder.Append(piece);
            if (!result.Flag("hasMore"))
                break;
            request["cursor"] = result.Str("nextCursor");
        }
        Check(longText.Length > 50000 && parts is > 10 and < 100 && builder.ToString() == longText &&
            Denied(() => AnswerPages.Read(job, longText, defaults)), "原文超过旧版上限也可分段拼回，发给旧版的结果不会静默截断");
        var legacy = Obj(new
        {
            thread = job.Thread,
            turn = job.Turn,
            text = "旧版原文"
        });
        ToolArguments.CheckReply(tool, defaults, legacy);
        Check(legacy.Str("notice").Contains("旧版") && Denied(() => ToolArguments.CheckReply(tool, next, legacy)) &&
            Denied(() => ToolArguments.CheckReply(tool, initial, legacy)), "旧版结果提示覆盖范围，明确分页时旧版不得返回第一页");
        legacy["text"] = new string('字', 50000);
        Check(Denied(() => ToolArguments.CheckReply(tool, defaults, legacy)) &&
            Denied(() => AnswerPages.Check(initial, first, job with { Turn = "other" })) &&
            Denied(() => AnswerPages.Check(next, first, job)) && Denied(() => AnswerPages.Check(initial, final, job)),
            "旧版上限、错误回合、前段重放、跳段一律拒绝");
        bool Reject(string key, JsonNode? field)
        {
            var copy = first.DeepClone().AsObject();
            copy[key] = field;
            return Denied(() => ToolArguments.CheckReply(tool, initial, copy));
        }
        Check(Reject("length", 666) && Reject("totalLength", int.MinValue) && Reject("id", "other") &&
            Reject("pageFormat", 2) && Reject("hasMore", false) && Reject("nextCursor", null) &&
            Reject("nextCursor", "5." + new string('A', 64)) && Reject("offset", int.MaxValue) &&
            Reject("unit", "UTF-8"), "长度、页码、任务、后文标记或续读位置错误不能冒充原生答复");
    }
    sealed class AnswerServer(Studio receiver)
    {
        internal int Calls;
        internal string Answer = "对话原文\n  保留缩进__ ✅ 末行🚀🚀";
        internal Task<object> Read(Link link, JsonObject data)
        {
            Interlocked.Increment(ref Calls);
            var job = receiver.Queue.Get(link.Peer.Id, data.Str("id"));
            return Task.FromResult<object>(AnswerPages.Read(job, Answer, data));
        }
    }
    static async Task AnswerWire(Studio receiver, AnswerServer server, Bridge bridge, Job done)
    {
        var request = Obj(new
        {
            id = done.Id,
            pageSize = 8
        });
        var one = Obj(await bridge.Call("bothead_result", request));
        var two = Obj(await bridge.Call("bothead_result", Obj(new
        {
            id = done.Id,
            cursor = one.Str("nextCursor")
        })));
        var both = Obj(await bridge.Call("bothead_result", Obj(new
        {
            id = done.Id
        })));
        Check(server.Calls == 3 && one.Num("length") == 8 && one.Flag("hasMore") && !two.Flag("hasMore") &&
            one.Str("text") + two.Str("text") == both.Str("text") && both.Str("text") == server.Answer &&
            both.Str("turn") == done.Turn && both.Str("source") == AnswerPages.Source(done.Request.Client),
            "真实回环连接上按同一回执读两段与一次读取一致，没有启动客户端或新派活");
        server.Answer = "内容有变化";
        bool stopped = false;
        try
        {
            await bridge.Call("bothead_result", Obj(new
            {
                id = done.Id,
                cursor = one.Str("nextCursor")
            }));
        }
        catch (Exception e) when (e.Message.Contains("原文已变化")) { stopped = true; }
        Check(stopped && server.Calls == 4 && receiver.Store.FindJob(done.Id) == done, "回环原答复变化后拒绝拼接，保持原任务");
    }
}
