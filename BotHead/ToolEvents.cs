namespace BotHead;

// Only the kind and name of a tool, broad status and numeric exit code
// belong on a receipt. Command text, arguments and results stay in Codex.
internal sealed record ToolIssue(string Tool, string Kind, int? ExitCode = null)
{
    [JsonIgnore] internal bool Review => Kind is "denied" or "failed" or "error";
    [JsonIgnore]
    internal string Description => Kind switch
    {
        "denied" => "调用被拒绝",
        "failed" => "调用失败",
        "error" => "返回错误",
        "cancelled" => "调用已取消",
        "exit" when ExitCode.HasValue => "返回码 " + ExitCode.Value,
        _ => "结果待核对"
    };
    internal static bool NeedsReview(Job j) => j.ToolIssues?.Any(i => i.Review) == true;
    internal static Job Observe(Job j, ToolIssue issue, long at)
    {
        var list = j.ToolIssues ?? [];
        if (list.Contains(issue))
            return j;
        // Make sure a stream of distinct return codes cannot hide the
        // first refusal or failure, without growing the saved job forever.
        if (list.Length >= 12)
        {
            if (!issue.Review || list.All(i => i.Review))
                return j;
            list = list.Where(i => i.Review).Concat(list.Where(i => !i.Review)).Take(11).ToArray();
        }
        return j with
        {
            ToolIssues = [.. list, issue],
            LastConfirmed = at
        };
    }
}

internal sealed record ToolEvent(string Name, bool Completed, bool CommandOk, ToolIssue? Issue)
{
    static readonly Regex name = new(@"^[\p{L}\p{Nd}_.:+-]{1,96}\z", RegexOptions.CultureInvariant);
    static string Field(JsonObject item, string key) =>
        item[key] is JsonValue v && v.TryGetValue<string>(out var value) ? value : "";
    static string Safe(string value) => value.Length <= 96 && name.IsMatch(value) ? value : "";
    internal static ToolEvent? Read(JsonNode? item)
    {
        if (item is not JsonObject record)
            return null;
        string state = Field(record, "status");
        if (state is not ("completed" or "failed" or "declined" or "denied" or "canceled" or "cancelled"))
            return null;
        string type = Field(record, "type");
        string tool = Safe(Field(record, "tool"));
        string server = Safe(Field(record, "server"));
        string label = type switch
        {
            "mcpToolCall" when tool != "" && server != "" && tool.Length + server.Length <= 105 => server + " / " + tool,
            "mcpToolCall" => "MCP 工具",
            "commandExecution" => "命令执行",
            "fileChange" => "文件变更",
            "computerUse" => "Computer Use",
            "dynamicToolCall" => tool != "" ? "动态工具 / " + tool : "原生工具",
            _ => ""
        };
        if (label == "")
            return null;
        int? code = type == "commandExecution" && record["exitCode"] is JsonValue v && v.TryGetValue<int>(out var n) ? n : null;
        bool failed = record["error"] != null || record["result"] is JsonObject result &&
            result["isError"] is JsonValue err && err.TryGetValue<bool>(out var bad) && bad ||
            record["success"] is JsonValue value && value.TryGetValue<bool>(out var ok) && !ok;
        ToolIssue? issue = state switch
        {
            "denied" or "declined" => new(label, "denied"),
            "canceled" or "cancelled" => new(label, "cancelled"),
            _ when code is not null and not 0 => new(label, "exit", code),
            "failed" => new(label, "failed"),
            _ when failed => new(label, "error"),
            _ => null
        };
        return new(label, state == "completed", code == 0 && issue == null, issue);
    }
}
