namespace BotHead;

// Per-turn counts from the requested native record. Do not return process
// arguments, paths, chat messages, result payloads or another turn's items.
internal sealed record RoundTools(int Read, int Finished, int CommandsOk, int Errors, string[] Labels, bool Partial,
    ToolIssue[]? ToolIssues = null, int? ReturnedWithoutError = null)
{
    [JsonIgnore]
    internal string Display
    {
        get
        {
            string where = Partial ? "本轮部分记录" : "本轮已读记录";
            string text = Finished == 0 ? where + "中没有已完成的工具记录" : where + "    ·    " + Finished + " 次工具完成记录";
            if (ReturnedWithoutError is > 0)
                text = where + "    ·    " + ReturnedWithoutError + " 次工具返回未报错";
            else if (ReturnedWithoutError == 0)
                text = where + (Errors == 0 ? "中暂无工具结束记录" : "中有工具异常");
            if (Labels.Length > 0)
                text += "    ·    " + string.Join("、", Labels.Take(5)) + (Labels.Length > 5 ? " 等" : "");
            if (CommandsOk > 0)
                text += "    ·    " + CommandsOk + " 次命令返回 0";
            if (Errors > 0)
                text += "    ·    " + Errors + " 次调用需核对";
            return text;
        }
    }
}

internal sealed class RoundReader(string turnId)
{
    readonly HashSet<string> seen = [];
    readonly List<string> labels = [];
    readonly List<ToolIssue> issues = [];
    int read, finished, ok, errors, returns;
    bool incomplete;
    static readonly Regex safe = new(@"^[\p{L}\p{Nd} _./:+-]{1,108}\z", RegexOptions.CultureInvariant);
    internal static string Plain(string? value) => value != null && safe.IsMatch(value) ? value : "";
    internal void Page(JsonObject page)
    {
        if (page["data"] is not JsonArray items)
        {
            incomplete = true;
            return;
        }
        foreach (var row in items)
        {
            if (row.Str("turnId") != turnId || row?["item"] is not JsonObject item)
                continue;
            string id = item.Str("id");
            if (id == "")
            {
                incomplete = true;
                continue;
            }
            if (!seen.Add(id))
                continue;
            read++;
            if (ToolEvent.Read(item) is not { } tool)
                continue;
            if (tool.Issue is { } issue)
            {
                errors++;
                if (issues.Count < 12 && !issues.Contains(issue))
                    issues.Add(issue);
            }
            if (!tool.Completed)
                continue;
            if (tool.Issue == null)
                returns++;
            if (tool.CommandOk)
                ok++;
            finished++;
            var label = tool.Name;
            if (labels.Count < 12 && !labels.Contains(label))
                labels.Add(label);
        }
    }
    internal RoundTools Summary(bool partial) => new(read, finished, ok, errors, labels.ToArray(), partial || incomplete,
        issues.Count == 0 ? null : issues.ToArray(), returns);

    // The original clientId is verified on the first page. A later timeout
    // or lack of pagination must not invalidate that receipt or block resume.
    internal static async Task<RoundTools> Inspect(CodexRpc rpc, Job j, JsonObject first)
    {
        var reader = new RoundReader(j.Turn);
        var cursors = new HashSet<string>();
        var page = first;
        long start = Environment.TickCount64;
        try
        {
            while (true)
            {
                reader.Page(page);
                var cursor = page.Str("nextCursor");
                if (cursor == "")
                    return reader.Summary(false);
                if (cursors.Count >= 4 || !cursors.Add(cursor) || Environment.TickCount64 - start > 2400)
                    break;
                page = await rpc.Call("thread/items/list", new
                {
                    threadId = j.Thread,
                    turnId = j.Turn,
                    cursor,
                    sortDirection = "asc",
                    limit = 36,
                    deferImages = true,
                    deferOutput = new
                    {
                        mcpToolCall = true,
                        commandExecution = true
                    }
                }, 3);
            }
        }
        catch (Exception) { /* report only the bounded subset that was actually read */ }
        return reader.Summary(true);
    }
}
