namespace BotHead;

// Per-process observations, never authorization. The MCP client name is a
// self-description. An installed command is not evidence of a tool call.
internal sealed class DialogueEvidence
{
    internal record Entry(string Action, bool Returned, long At, string BridgeVersion)
    {
        internal bool Current => BridgeVersion == Util.Version;
        internal string Hint => Current ? "入口 " + BridgeVersion :
            BridgeVersion == "" ? "入口版本未上报，请在客户端核对 MCP" : "入口 " + BridgeVersion + " 与看板版本不同，请重连 MCP";
    }
    readonly ConcurrentDictionary<string, Entry> latest = new();

    internal static string Source(string? clientName)
    {
        string name = (clientName ?? "").Trim().ToLowerInvariant();
        return Regex.IsMatch(name, @"^codex([ _./-]|$)") ? "codex" :
            Regex.IsMatch(name, @"^(google[ _.-])?antigravity([ _./-]|$)") ? "antigravity" : "other";
    }

    internal static string ActionFor(string name) => name switch
    {
        "task_targets" => "查询执行端",
        "task_submit" => "提交直接任务",
        "task_cancel" => "停止直接任务",
        "task_status" => "核对直接任务",
        "task_history" => "查询任务记录",
        "resource_find" => "查询资源",
        "resource_use" => "使用资源",
        "resource_propose" => "建议资源",
        "resource_receipt" => "查询回执",
        "bothead_history" => "查找记录",
        "bothead_status" => "查询状态",
        "bothead_dispatch" => "派活",
        "bothead_followup" => "追加要求",
        "bothead_job" => "查询工作",
        "bothead_result" => "读回结果",
        "bothead_withdraw" => "撤回工作",
        _ => ""
    };

    internal void Record(string source, string tool, bool returned, string version = "")
    {
        string action = ActionFor(tool);
        if (action != "" && source is "codex" or "antigravity" or "other")
            latest[source] = new(action, returned, Now, Regex.IsMatch(version, @"^\d{1,4}\.\d{1,4}\.\d{1,4}\z") ? version : "");
    }

    internal Entry? Latest(string source) => latest.GetValueOrDefault(source);
}
