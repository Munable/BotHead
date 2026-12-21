using BotHead;
using static BotHead.Util;

internal static partial class Tests
{
    static void ToolEventCases(Job live)
    {
        var denied = Obj(new
        {
            type = "computerUse",
            status = "declined",
            error = new
            {
                message = "private message"
            }
        });
        var result = Obj(new
        {
            type = "mcpToolCall",
            status = "completed",
            server = "lab",
            tool = "inspect",
            result = new
            {
                isError = true,
                content = "private content"
            },
            arguments = "private arguments"
        });
        var code = Obj(new
        {
            type = "commandExecution",
            status = "completed",
            exitCode = -2,
            command = "private command"
        });
        var rejected = ToolEvent.Read(denied)!;
        var problem = ToolEvent.Read(result)!;
        var exit = ToolEvent.Read(code)!;
        Check(rejected.Issue is { Tool: "Computer Use", Kind: "denied" } && problem.Issue is { Tool: "lab / inspect", Kind: "error" } &&
            exit.Issue is { Kind: "exit", ExitCode: -2 } && !exit.CommandOk, "工具结束时明确识别调用被拒、结果出错及带符号的退出码");
        Check(NativeTurns.Evidence(result) == "" && NativeTurns.Evidence(denied) == "" && NativeTurns.Evidence(code) == "" &&
            NativeTurns.Evidence(Obj(new
            {
                type = "dynamicToolCall",
                success = false,
                status = "completed",
                tool = "mock"
            })) == "",
            "调用结束但报告错误的项目不进入普通完成列表");
        var signals = new NativeInteractions();
        var early = live with
        {
            Turn = "",
            State = "sending"
        };
        Job Seen(Job j, ToolEvent call, string turn, string? thread = null) => signals.Tool(j, thread ?? live.Thread, turn, call.Name, call.Issue);
        Check(Seen(early, rejected, "prior") == early && Seen(early, exit, live.Turn, "other") == early &&
            Seen(early, problem, live.Turn) == early, "启动回执前的异常先分回合暂存");
        var observed = signals.Confirm(live);
        Check(observed.ToolIssues?.Single() == problem.Issue && observed.CompletedTools == null &&
            Seen(observed, rejected, "prior") == observed && Seen(observed, problem, live.Turn) == observed,
            "仅合并同一回合异常，不接纳前一轮回报，重复事件不再写入");
        result["result"]!["isError"] = false;
        var success = ToolEvent.Read(result)!;
        var retried = Seen(observed, success, live.Turn);
        var brief = Obj(Bridge.Brief(retried));
        Check(retried.CompletedTools?.Single() == problem.Name && retried.ToolIssues?.Single() == problem.Issue &&
            brief["toolIssues"]?[0].Str("kind") == "error" && !brief.ToJsonString().Contains("private") &&
            !Obj(exit).ToJsonString().Contains("private") && !Obj(rejected).ToJsonString().Contains("private"),
            "相同工具重试可同时有失败与完成，原生对话查询不回传命令、错误详情或工具内容");
        var done = retried with
        {
            State = "done"
        };
        Check(Seen(done, rejected, live.Turn) == done && JobEvidence.CheckOutcome(done) &&
            WorkHistory.SameRows([(null, done)], [(null, Obj(done).As<Job>())]) &&
            !WorkHistory.SameRows([(null, done)], [(null, done with { ToolIssues = null })]),
            "结束后不追加迟到事件，轮询相同异常时保留历史焦点");
        var crowded = live;
        for (int i = 1; i <= 28; i++)
            crowded = ToolIssue.Observe(crowded, new("命令执行", "exit", i), Now);
        crowded = Seen(crowded, rejected, live.Turn);
        Check(crowded.ToolIssues is { Length: 12 } && crowded.ToolIssues.Contains(rejected.Issue!) &&
            ToolEvent.Read(Obj(new
            {
                type = "mcpToolCall",
                server = "private/path",
                tool = "read",
                status = "denied"
            }))?.Name == "MCP 工具",
            "大量命令返回码不能挤掉首次拒绝，异常名称只用通用工具名");
    }
}
