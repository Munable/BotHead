using BotHead;
using static BotHead.Util;
using System.IO.Pipes;

internal static partial class Tests
{
    static async Task LocalBridge(string root)
    {
        static bool Rejected(string tool, object data) => Denied(() => ToolArguments.Validate("bothead_" + tool, Obj(data)));
        Check(Rejected("missing", new
        {
        }) && Rejected("status", new
        {
            project = false
        }) &&
            Rejected("status", new
            {
                client = "other"
            }) && Rejected("status", new
            {
                mode = "swarm"
            }) &&
            Rejected("status", new
            {
                tools = new object[] { "ok", 25 }
            }) && Rejected("history", new
            {
                limit = 26
            }),
            "工具参数按原生入口声明检查，类型、工具列表、模式或分页不符时拒绝调用");
        var ask = new
        {
            machine = "auto",
            requestId = "guarded",
            project = "lab",
            title = "核对",
            goal = "独立联调",
            execute = true
        };
        Check(!Rejected("dispatch", ask) && Rejected("dispatch", ask with
        {
            execute = false
        }) &&
            Rejected("dispatch", new
            {
                requestId = "guarded",
                project = "lab",
                title = "核对",
                goal = "只做联调",
                execute = true
            }) &&
            Rejected("followup", new
            {
                id = "prior",
                goal = "核对",
                requestId = "after",
                mode = "persistent",
                execute = true
            }),
            "派活缺少原定目标或明确执行标记时拒绝，追加不能静默丢弃指定模式");
        var exactArgs = Obj(new
        {
            id = "old",
            verifyNative = true,
            verifyFiles = true
        });
        Check(Rejected("job", new
        {
            id = "old",
            verifyFile = true
        }) &&
            Denied(() => ToolArguments.CheckReply("bothead_job", exactArgs, Obj(new { nativeCheck = new { } }))) &&
            Denied(() => ToolArguments.CheckReply("bothead_job", exactArgs, Obj(new { fileCheck = new { } }))) &&
            Denied(() => ToolArguments.CheckReply("bothead_status", Obj(new { project = "lab" }), new())),
            "旧看板返回常规结果时，不把缺失的原生、资料或电脑预检说成已核对");
        Check(!Denied(() => ToolArguments.CheckReply("bothead_status", new(), new())) &&
            !Denied(() => ToolArguments.CheckReply("bothead_job", Obj(new { id = "old" }), new())) &&
            !Rejected("job", exactArgs) && !Rejected("history", new
            {
                limit = 25,
                offset = 0
            }),
            "原有无筛选查询和普通回执不要求新版核对字段");
        var tag = "BotHead.test." + Id();
        using var studio = new Studio(Path.Combine(root, "local-pipe"));
        var app = new Bridge(studio);
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(25));
        var listening = app.Listen(cts.Token, tag);
        var held = new List<NamedPipeClientStream>();
        try
        {
            for (int i = 0; i < 24; i++)
            {
                var client = new NamedPipeClientStream(".", tag, PipeDirection.InOut, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                held.Add(client);
                await client.ConnectAsync(3000, cts.Token);
            }
            await Task.Delay(100);
            Check(!listening.IsCompleted, "24 个并发会话占满后本机 MCP 入口仍在等待");
        }
        finally { foreach (var client in held) client.Dispose(); }
        var response = await Bridge.Send("show", new(), tag);
        Check(response.Flag("ok"), "并发会话断开后仍可处理新请求");
        var bad = false;
        try
        {
            await Bridge.Send("bothead_dispatch", new(), tag);
        }
        catch (InvalidOperationException ex) { bad = ex.Message.Contains("execute"); }
        Check(bad, "MCP 派活必须明确执行");
        var extra = Obj(ask);
        extra["exlusive"] = true;
        try
        {
            await Bridge.Send("bothead_dispatch", extra, tag);
            bad = false;
        }
        catch (InvalidOperationException ex) { bad = ex.Message.Contains("未声明") && ex.Message.Contains("未执行"); }
        Check(bad && studio.Store.Read(s => s.Sent.Count == 0), "旧入口传入拼错的限制字段时，本机看板在选机和投递前拒绝");
        Friend peer = new("p", "草图机", "127.0.0.1", new(true), "PC-ART");
        studio.Store.Change(s =>
        {
            s.Friends[peer.Id] = peer;
            for (int n = 0; n < 5; n++)
            {
                var work = new Job("j" + n, n == 3 ? "unrelated" : studio.Identity.Key,
                    new Ticket("bh-" + n, n == 0 ? "other" : "lab", "交班卡 " + n, "secret content"), "done", "", n, n, "thread-S" + n, Digest: "tag");
                s.Sent[work.Id] = new(n == 4 ? "forgotten" : peer.Id, work.Id, work.Digest, work.State, work.Request.Title, n, work);
            }
        });
        var first = await Bridge.Send("bothead_history", Obj(new
        {
            query = "交班卡",
            machine = "pc-ART",
            project = "lab",
            limit = 1
        }), tag);
        Check(first.Num("total") == 2 && first.Num("nextOffset") == 1 && first["items"]?[0]?["job"].Str("id") == "j2" &&
            first["items"]?[0].Flag("online", true) == false, "原生对话按设备、项目和标题查找，仅返回本机派给现有配对的回执");
        var second = await Bridge.Send("bothead_history", Obj(new
        {
            query = "交班卡",
            project = "lab",
            offset = 1
        }), tag);
        Check(second["nextOffset"] == null && second["items"]?[0]?["job"].Str("id") == "j1" && !second.ToJsonString().Contains("secret content"),
            "翻页不泄露原目标或其他设备正文");
        var exact = await Bridge.Send("bothead_history", Obj(new
        {
            query = "THREAD-S1"
        }), tag);
        Check(exact.Num("total") == 1 && exact["items"]?[0]?["job"].Str("requestId") == "bh-1", "按原线程精确找到派活编号");
        Check(Denied(() => ReceiptSearch.Query(studio, Obj(new { limit = 26 }))) && Denied(() => ReceiptSearch.Query(studio, Obj(new { offset = -1 }))), "回执查找拒绝超限和负偏移");
        Check(studio.Dialogue.Latest("codex") == null && studio.Dialogue.Latest("other") == null,
            "诊断命令不会充当原生 MCP 调用");
        string appName = DialogueEvidence.Source("Codex-mcp-client");
        await Bridge.Send("bothead_history", new(), tag, appName);
        Check(studio.Dialogue.Latest("codex") is { Action: "查找记录", Returned: true, At: > 0 } &&
            studio.Dialogue.Latest("antigravity") == null, "只记录本次实际 MCP 响应的动作与时间，按客户端自报标识区分");
        try
        {
            await Bridge.Send("bothead_dispatch", new(), tag, DialogueEvidence.Source("Antigravity"));
        }
        catch (InvalidOperationException) { }
        Check(studio.Dialogue.Latest("antigravity") is { Action: "派活", Returned: false } &&
            studio.Dialogue.Latest("codex")!.Returned && DialogueEvidence.Source("BotHeadCheck") == "other" &&
            DialogueEvidence.Source("InvalidCodex") == "other", "标记工具调用失败，测试脚本不归入 Codex 或 Antigravity");
        Check(studio.Dialogue.Latest("codex") is { Current: true } current && current.Hint.Contains(Util.Version),
            "工具调用同时核对当前入口的程序版本");
        var old = new DialogueEvidence();
        old.Record("codex", "bothead_status", true, "0.0.1");
        old.Record("antigravity", "bothead_status", true, "x://test");
        Check(old.Latest("codex") is { Current: false } stale && stale.Hint.Contains("重连") &&
            old.Latest("antigravity") is { BridgeVersion: "" } unreported && unreported.Hint.Contains("未上报"),
            "旧工具和未上报版本的调用不能误标为当前版本");
        var schemas = CompactMcp.Tools();
        Check(McpProbe.SameTools(new System.Text.Json.Nodes.JsonArray(schemas.Reverse().ToArray())) &&
            !McpProbe.SameTools(new System.Text.Json.Nodes.JsonArray(CompactMcp.Tools().Skip(1).ToArray())),
            "自检允许工具顺序变化，缺少工具时不能通过");
        var forged = CompactMcp.Tools();
        forged[0]["inputSchema"] = new System.Text.Json.Nodes.JsonObject();
        Check(!McpProbe.SameTools(new System.Text.Json.Nodes.JsonArray(forged)) &&
            !McpProbe.IsLocal(Obj(new
            {
                local = new
                {
                    machineName = "__other__",
                    build = Util.Version,
                    observedAt = Now
                },
                targets = Array.Empty<string>()
            })),
            "同名工具的参数定义改变或返回其他电脑时拒绝确认");
        var before = studio.Dialogue.Latest("codex");
        var helper = typeof(Tests).Assembly.Location;
        var cli = Path.GetFileNameWithoutExtension(Exe).Equals("dotnet", StringComparison.OrdinalIgnoreCase);
        var check = await McpProbe.Inspect(() => Clients.Child(Exe, root, cli ? [helper, "--mcp-probe-fixture", tag] : ["--mcp-probe-fixture", tag]));
        Check(check.Ok && check.Message.Contains($"{CompactMcp.Tools().Length} 项") && studio.Dialogue.Latest("codex") == before &&
            studio.Dialogue.Latest("other") is { Action: "查询执行端", Returned: true },
            "本机 stdio 自检通过独立 MCP 进程和私有命名管道读取状态，不替原生对话背书 · " + check.Message);
        var full = await McpProbe.Inspect(() => Clients.Child(Exe,root,
            cli ? [helper,"--mcp-full-fixture",tag] : ["--mcp-full-fixture",tag]),full:true);
        Check(full.Ok && full.Message.Contains($"{Station.Tools().Length} 项") &&
            !McpProbe.SameTools(new System.Text.Json.Nodes.JsonArray(CompactMcp.Tools()),full:true),
            "完整模式自检按原清单核对，不能误认精简入口 · " + full.Message);
        await cts.CancelAsync();
        try
        {
            await listening;
        }
        catch (OperationCanceledException) { }
        var job = new Job("id", "who", new("ticket", "lab", "例子", "目标"), "done", "", 0, 0, Digest: "hash");
        bool Fits(Job j) => Studio.ReceiptMatches(j, "id", "who", "hash", "ticket");
        Check(Fits(job) && !Fits(job with
        {
            Owner = "other"
        }) && !Fits(job with
        {
            Id = "wrong"
        }) && !Fits(job with
        {
            Digest = ""
        }) &&
            !Fits(job with
            {
                Request = job.Request with
                {
                    Key = "else"
                }
            }), "核对回执的设备、请求编号、目标摘要和任务号");
    }
}
