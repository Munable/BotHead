namespace BotHead;

// An independent App Server can report notLoaded or a turn without an end
// time while another client is actively waiting. Only explicit active flags
// identify what is needed. The held writer remains occupied either way.
internal static class NativeAttention
{
    internal const string Permission = "等待授权";
    internal const string Input = "等待回复";
    internal const string Both = "等待授权与回复";
    internal const string Unknown = "原生端持有 · 待核对";

    public static bool Waiting(NativeThread item) => item.State is Permission or Input or Both;
    internal static string State(JsonNode? thread, JsonNode? turn)
    {
        if (thread?["status"] is JsonObject state && state["type"] is JsonValue kind &&
            kind.TryGetValue<string>(out var type) && type == "active" && state["activeFlags"] is JsonArray flags)
        {
            bool Has(string code) => flags.OfType<JsonValue>().Any(f => f.TryGetValue<string>(out var value) && value == code);
            bool approval = Has("waitingOnApproval"), input = Has("waitingOnUserInput");
            if (approval || input)
                return approval && input ? Both : approval ? Permission : Input;
        }
        return turn.Str("status") == "inProgress" ? "工作中" : Unknown;
    }
    internal static string Tip(NativeThread item) => item.State switch
    {
        Permission => "回到 Codex 原对话核对工具请求，再决定是否授权。",
        Input => "请在 Codex 原对话中查看问题并回复。",
        Both => "请回到 Codex 原对话查看请求和问题。",
        Unknown => "Codex 仍占用此线程，进度未确认。请回原对话查看是否需要操作。",
        "占用待核对" => "暂时无法核实会话，仍保留占用。请检查 Codex 和当前账号。",
        "结束时间待核对" => "没有收到结束时间。请先回原对话确认工作是否停止。",
        _ => ""
    };
    internal static string Effort(NativeThread item) => item.Mode switch
    {
        "persistent" => "持续参数",
        "xhigh" or "high" or "minimal" or "low" or "medium" or "max" or "ultra" or "none" => "推理 " + item.Mode,
        "未知" or "模式未知" or "" => "模式待确认",
        _ => item.Mode
    };
}
