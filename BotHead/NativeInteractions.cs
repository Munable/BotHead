namespace BotHead;

// Requests are never approved here. Keep only the category and enough
// routing information to avoid putting a late request on a resumed turn.
// No questions, paths, arguments, permissions or answers are retained.
internal sealed class NativeInteractions
{
    const string Unknown = "其它原生请求";
    const string Unassigned = "线程请求（具体回合待核对）";
    const string Old = "未代为批准 · ";
    static string Category(string method) => method switch
    {
        "item/commandExecution/requestApproval" or "execCommandApproval" => "命令执行授权",
        "item/fileChange/requestApproval" or "applyPatchApproval" => "文件更改授权",
        "item/permissions/requestApproval" => "额外权限",
        "item/tool/requestUserInput" => "需要补充信息",
        "mcpServer/elicitation/request" => "MCP 工具确认",
        "item/tool/call" => "客户端工具调用",
        _ => Unknown
    };
    internal static string Source(string method, JsonObject request)
    {
        if (method is "account/chatgptAuthTokens/refresh" or "attestation/generate")
            return "";
        var thread = request.Str("threadId");
        return thread == "" && method is "applyPatchApproval" or "execCommandApproval" ? request.Str("conversationId") : thread;
    }
    static readonly string[] names = ["命令执行授权", "文件更改授权", "额外权限", "需要补充信息", "MCP 工具确认", "客户端工具调用", Unknown, Unassigned];
    // .3.0 recorded a single method, including method names from older clients.
    internal static string Format(string value)
    {
        if (string.IsNullOrEmpty(value))
            return "";
        if (value.StartsWith(Old, StringComparison.Ordinal))
            return Category(value[Old.Length..]);
        var parts = value.Split('、');
        return parts.All(names.Contains) ? string.Join("、", parts.Distinct()) : Unknown;
    }
    internal static string Hint(Job job)
    {
        if (job.Interaction == "")
            return "";
        string where = job.Thread == "" ? "原生应用" : " " + Ui.AppName(job.Request.Client) + " 的原线程";
        string next = job.Terminal ? "本轮已经结束，先核对原结果再决定是否追加。" :
            job.State == "paused" ? "本轮已暂停，继续前请核对已完成的部分。" :
            "本轮结束情况待核对，先不要重新派活。";
        return "BotHead 没有代为回应。请回到" + where + "查看。" + next;
    }
    static Job Mark(Job j, string label)
    {
        var previous = Format(j.Interaction);
        var items = previous == "" ? [] : previous.Split('、');
        if (items.Contains(label))
            return j;
        string note = string.Join("、", items.Append(label));
        return j with
        {
            Interaction = note,
            Reason = j.State is "sending" or "running" ? "有原生请求未处理，请核对回合进展" : j.Reason,
            LastConfirmed = Now
        };
    }

    sealed class Early
    {
        internal readonly List<string> Issues = [];
        internal readonly List<string> Tools = [];
        internal readonly List<ToolIssue> ToolIssues = [];
    }
    readonly object gate = new();
    readonly Dictionary<string, Dictionary<string, Early>> pending = [];
    // WorkQueue.Update serializes this with the receipt update. Bounded also
    // when a connection drops before turn/start returns.
    void Stage(string id, string turn, string label, bool tool, ToolIssue? issue = null)
    {
        lock (gate)
        {
            if (!pending.TryGetValue(id, out var group))
                pending[id] = group = new();
            if (!group.TryGetValue(turn, out var state))
            {
                if (group.Count >= 8)
                    return;
                group[turn] = state = new();
            }
            if (issue != null)
            {
                if (state.ToolIssues.Count < 24 && !state.ToolIssues.Contains(issue))
                    state.ToolIssues.Add(issue);
                return;
            }
            var target = tool ? state.Tools : state.Issues;
            if (target.Count < 24 && !target.Contains(label))
                target.Add(label);
        }
    }
    static bool Accept(Job j, string thread) => !j.Terminal && j.State != "paused" && thread != "" && j.Thread == thread;
    public Job Request(Job j, string method, JsonObject parameters)
    {
        if (!Accept(j, Source(method, parameters)))
            return j;
        var turn = parameters.Str("turnId");
        if (turn == "")
            return Mark(j, Unassigned);
        if (j.Turn != "")
            return j.Turn == turn ? Mark(j, Category(method)) : j;
        Stage(j.Id, turn, Category(method), false);
        return j;
    }
    internal Job Tool(Job j, string thread, string turn, string label, ToolIssue? issue = null)
    {
        if (!Accept(j, thread) || turn == "" || label == "")
            return j;
        if (j.Turn != "")
            return j.Turn != turn ? j : issue == null ? NativeTurns.Observed(j, label, Now) : ToolIssue.Observe(j, issue, Now);
        Stage(j.Id, turn, label, true, issue);
        return j;
    }
    public Job Confirm(Job j)
    {
        if (j.Turn == "")
            return j;
        lock (gate)
        {
            if (!pending.Remove(j.Id, out var group) || !group.TryGetValue(j.Turn, out var state) ||
                j.Terminal || j.State == "paused")
                return j;
            foreach (string label in state.Issues)
                j = Mark(j, label);
            foreach (string tool in state.Tools)
                j = NativeTurns.Observed(j, tool, Now);
            foreach (var issue in state.ToolIssues)
                j = ToolIssue.Observe(j, issue, Now);
            return j;
        }
    }
    internal void Forget(string id)
    {
        lock (gate)
            pending.Remove(id);
    }
    internal void Clear()
    {
        lock (gate)
            pending.Clear();
    }
}
