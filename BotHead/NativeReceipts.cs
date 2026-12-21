namespace BotHead;

// Client-supplied message IDs survive a restart. A missing turn/start reply
// may be reconstructed from an exact userMessage in the original project.
// No text similarity, latest-turn guess, new thread or resubmission.
internal static class NativeReceipts
{
    internal static bool Matches(JsonNode? item, string jobId) =>
        item.Str("type") == "userMessage" && Guid.TryParseExact(jobId, "N", out var job) &&
        Guid.TryParse(item.Str("clientId"), out var client) && job == client;

    internal static bool Contains(JsonObject page, string turnId, string jobId) =>
        turnId != "" && page["data"] is JsonArray rows && rows.Any(row => row.Str("turnId") == turnId && Matches(row?["item"], jobId));

    internal static Job Confirm(Job j, string turnId, long at)
    {
        if (j.Terminal || j.State is not ("hold" or "sending") || j.Turn != "" || turnId == "" || j.Thread == "")
            return j;
        return j with
        {
            Turn = turnId,
            Started = at > 0 ? at : j.Started,
            LastConfirmed = Now,
            Reason = "已在原线程找到对应消息，正在核对回合状态"
        };
    }

    internal static long Started(JsonObject turn) => Timestamp(turn, "startedAt");
    internal static long Timestamp(JsonNode? turn, string field)
    {
        if (turn?[field] is not JsonValue v || !v.TryGetValue<long>(out long seconds) ||
            seconds <= 0 || seconds > 253402300799)
            return 0;
        return seconds * 1000;
    }

    internal static Task<JsonObject> Head(CodexRpc rpc, string threadId, string turnId) =>
        rpc.Call("thread/items/list", new
        {
            threadId,
            turnId,
            sortDirection = "asc",
            limit = 6,
            deferImages = true,
            deferOutput = new
            {
                mcpToolCall = true,
                commandExecution = true
            }
        }, 12);

    internal static async Task<JsonObject?> Find(CodexRpc rpc, Job job)
    {
        if (job.Turn != "" || job.Thread == "" || job.NativeProject == "" || !Guid.TryParseExact(job.Id, "N", out _))
            return null;
        string threadId = job.Thread;
        var read = await rpc.Call("thread/read", new
        {
            threadId,
            includeTurns = false
        });
        NativeProjects.Confirm(read["thread"], threadId, job.NativeProject, job.Root);
        await NativeProjects.VerifyProject(rpc, job.Root, job.NativeProject);
        // Restrict inspection to the beginning of each candidate turn. Older
        // native messages and output are not copied into the BotHead ledger.
        string? cursor = null;
        var seen = new HashSet<string>();
        for (int n = 0; n < 4; n++)
        {
            var turns = await rpc.Call("thread/turns/list", new
            {
                threadId,
                cursor,
                sortDirection = "desc",
                limit = 20,
                itemsView = "notLoaded"
            });
            foreach (var turn in turns["data"]?.AsArray().OfType<JsonObject>() ?? [])
            {
                var turnId = turn.Str("id");
                if (turnId == "")
                    continue;
                var start = Started(turn);
                if (start > 0 && start + 300000 < job.Created)
                    return null;
                var page = await Head(rpc, threadId, turnId);
                if (Contains(page, turnId, job.Id))
                    return turn;
            }
            cursor = turns.Str("nextCursor");
            if (cursor == "" || !seen.Add(cursor))
                break;
        }
        return null;
    }
}
