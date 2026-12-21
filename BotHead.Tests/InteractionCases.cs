using BotHead;
using static BotHead.Util;

internal static partial class Tests
{
    static void InteractionCases(Job working)
    {
        const string command = "item/commandExecution/requestApproval";
        const string question = "item/tool/requestUserInput";
        var early = working with
        {
            State = "sending",
            Turn = "",
            Started = 0,
            LastConfirmed = 0
        };
        var r = new NativeInteractions();
        var notice = Obj(new
        {
            threadId = working.Thread,
            turnId = working.Turn,
            questions = new[] { "sensitive-sample" },
            command = "unrelated-argument",
            reason = "private-reason"
        });
        var other = Obj(new
        {
            threadId = working.Thread,
            turnId = "old-turn"
        });
        Check(r.Request(early, command, other) == early && r.Request(early, question, notice) == early &&
            r.Tool(early, working.Thread, "old-turn", "不属于本轮") == early &&
            r.Tool(early, working.Thread, working.Turn, "本轮工具") == early && r.Confirm(early) == early,
            "启动回执之前不推断交互和原生工具属于本轮");
        var current = r.Confirm(working);
        Check(current.Interaction == "需要补充信息" && current.CompletedTools?.Single() == "本轮工具" &&
            WorkHistory.Badge(current, true).Contains("交互待核对") && r.Confirm(working) == working,
            "仅合并同一回合号的提前交互和工具事件，合并后清空临时记录");
        Check(r.Request(current, command, other) == current &&
            r.Request(current, command, Obj(new
            {
                threadId = "other",
                turnId = working.Turn
            })) == current &&
            r.Tool(current, working.Thread, "", "未知回合") == current &&
            r.Tool(current, "other", working.Turn, "来自其他线程") == current &&
            r.Tool(current, working.Thread, "old-turn", "来自上一轮") == current,
            "同线程上一轮、其他线程、缺失回合号的工具不会记到当前工作");
        foreach (string method in new[] { command, command, "item/fileChange/requestApproval", "item/permissions/requestApproval", "mcpServer/elicitation/request", "item/tool/call" })
            current = r.Request(current, method, notice);
        string[] expected = ["需要补充信息", "命令执行授权", "文件更改授权", "额外权限", "MCP 工具确认", "客户端工具调用"];
        Check(current.Interaction.Split('、').SequenceEqual(expected) && !current.Reason.Contains("sensitive-sample"),
            "区分六类请求，重复请求只显示一次，不保存问题或命令");
        var brief = Obj(Bridge.Brief(current));
        Check(brief.Str("interaction") == current.Interaction && brief.Str("interactionHelp").Contains("原线程") &&
            brief.Str("status").Contains("工作中") && brief["evidence"].Flag("review") &&
            !brief.ToJsonString().Contains("private-reason") && !brief.ToJsonString().Contains("unrelated-argument"),
            "原生对话读到交互类别和下一步提示，不返回原请求参数、问题或路径");
        var finished = NativeTurns.Finish(current, Obj(new
        {
            id = working.Turn,
            status = "completed"
        }), false);
        Check(finished.State == "done" && WorkNotice.Caption(finished).Contains("需核对") && NativeInteractions.Hint(finished).Contains("本轮已经结束") &&
            r.Request(finished, command, notice) == finished &&
            r.Request(working with
            {
                State = "paused"
            }, question, notice).Interaction == "",
            "已结束与暂停回合不接受后续请求，已结束的工作通知带需核对提示");
        var noTurn = r.Request(working, "mcpServer/elicitation/request", Obj(new
        {
            threadId = working.Thread
        }));
        var legacy = r.Request(working, "applyPatchApproval", Obj(new
        {
            conversationId = working.Thread
        }));
        Check(noTurn.Interaction == legacy.Interaction && noTurn.Interaction.Contains("具体回合待核对") &&
            !noTurn.Interaction.Contains("授权") && NativeInteractions.Format("未代为批准 · " + command) == "命令执行授权",
            "缺少回合号时限定在线程级，老版本回执能还原可读类型");
        Check(r.Request(working, "attestation/generate", notice) == working &&
            r.Request(working, "account/chatgptAuthTokens/refresh", notice) == working &&
            r.Request(working, "private/method", notice).Interaction == "其它原生请求" &&
            NativeInteractions.Format("未代为批准 · 无法识别的旧值") == "其它原生请求",
            "账号类请求不标记任务，未知方法不在详情或对话里展开");
        r.Request(early, question, notice);
        r.Forget(early.Id);
        Check(r.Confirm(working) == working, "释放线程后不再合并提前到达的请求");
        r.Tool(early, working.Thread, working.Turn, "旧工具");
        r.Clear();
        Check(r.Confirm(working) == working, "原生连接断开后清除未对上的工具记录");
    }
}
