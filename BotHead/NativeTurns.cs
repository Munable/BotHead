namespace BotHead;

internal static class NativeTurns
{
    internal static string Evidence(JsonNode? item) => ToolEvent.Read(item) is { Completed: true, Issue: null } e ? e.Name : "";
    internal static Job Observed(Job job, string label, long now)
    {
        var existing = job.CompletedTools ?? [];
        if (existing.Length < 24 && !existing.Contains(label))
            return job with
            {
                CompletedTools = [.. existing, label],
                LastConfirmed = now
            };
        return now - job.LastConfirmed > 30000 ? job with
        {
            LastConfirmed = now
        } : job;
    }
    // An independent reader can see "interrupted" during a live turn.
    // Only a terminal timestamp or a push from the owning client is conclusive.
    internal static bool Ended(JsonNode? turn)
    {
        if (turn.Str("status") is not ("completed" or "failed" or "interrupted"))
            return false;
        long end = NativeReceipts.Timestamp(turn, "completedAt");
        long start = NativeReceipts.Timestamp(turn, "startedAt");
        return end > 0 && end >= start;
    }
    internal static Job WithSpan(Job j, long span)
    {
        if (span is < 0 or > 253402300799999)
            return j;
        bool persistent = j.Request.Mode == "persistent" && j.NativeMode.StartsWith("persistent · ", StringComparison.Ordinal);
        return j with
        {
            NativeElapsedMs = span,
            NativeMode = persistent ? "persistent · 参数已确认，原生回合跨度 " + Ui.VerifiedSpan(span) : j.NativeMode
        };
    }
    internal static Job Finish(Job j, JsonObject turn, bool recovering)
    {
        if (j.Terminal || j.State == "paused" || j.Turn == "" || turn.Str("id") != j.Turn)
            return j;
        string status = turn.Str("status");
        if (status is "completed" or "interrupted" or "failed")
        {
            bool timed = Ended(turn);
            if (recovering && !timed)
                return j;
            long start = NativeReceipts.Started(turn);
            if (timed && start > 0)
            {
                long span = NativeReceipts.Timestamp(turn, "completedAt") - start;
                j = WithSpan(j, span);
            }
        }
        if ((j.State == "pausing" || recovering) && status == "interrupted")
            return j with
            {
                State = "paused",
                Reason = "原生回合已中断，可在同一线程继续",
                LastConfirmed = Now
            };
        if (status == "completed")
            return j with
            {
                State = "done",
                Reason = "原生回合已结束" + (j.Interaction == "" ? "" : "，有原生请求未处理，请核对结果"),
                LastConfirmed = Now
            };
        if (status is "interrupted" or "failed")
            return j with
            {
                State = "failed",
                Reason = (status == "interrupted" ? "原生回合已中断" : "原生回合失败") + " · " + Short(turn["error"].Str("message"), 200),
                LastConfirmed = Now
            };
        return j with
        {
            State = "hold",
            Reason = "原生回合状态待核对，未重复提交",
            LastConfirmed = Now
        };
    }
    internal static async Task<JsonObject?> Find(CodexRpc rpc, string threadId, string turnId, int pages = 100)
    {
        string? cursor = null;
        var seen = new HashSet<string>();
        do
        {
            var page = await rpc.Call("thread/turns/list", new
            {
                threadId,
                cursor,
                sortDirection = "desc",
                limit = 100,
                itemsView = "notLoaded"
            });
            var target = page["data"]?.AsArray().FirstOrDefault(t => t.Str("id") == turnId);
            if (target != null)
                return target.AsObject();
            cursor = page.Str("nextCursor");
        } while (cursor != "" && seen.Add(cursor) && seen.Count < pages);
        return null;
    }
    // Never return another turn's text, intermediate commentary or raw tool output.
    internal static string Answer(JsonObject page, string turnId)
    {
        foreach (var row in page["data"]?.AsArray() ?? [])
        {
            if (row.Str("turnId") != turnId)
                continue;
            var item = row?["item"];
            if (item.Str("type") != "agentMessage" || item.Str("phase") is not ("" or "final_answer"))
                continue;
            string text = item.Str("text");
            if (text != "")
                return text;
        }
        return "";
    }
    internal static async Task<string> ReadAnswer(CodexRpc rpc, string threadId, string turnId)
    {
        var seen = new HashSet<string>();
        string? cursor = null;
        do
        {
            var page = await rpc.Call("thread/items/list", new
            {
                threadId,
                turnId,
                cursor,
                limit = 20,
                sortDirection = "desc",
                deferImages = true,
                deferOutput = new
                {
                    mcpToolCall = true,
                    commandExecution = true
                }
            }, 20);
            string answer = Answer(page, turnId);
            if (answer != "")
                return answer;
            cursor = page.Str("nextCursor");
        } while (cursor != "" && seen.Add(cursor) && seen.Count < 100);
        throw new InvalidOperationException("没有找到该回合的正式答复，请到原生应用查看");
    }
}
