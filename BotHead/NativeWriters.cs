namespace BotHead;

// A writer may appear before the thread list catches up. Only ask for
// details of ids returned for the signed-in account. Retain anonymous
// occupancy when a writer is still held but its metadata is unavailable.
internal static class NativeWriters
{
    internal static NativeThread Unknown(string id) =>
        new("pending-" + Hash(Utf(id))[..20], "本机 Codex 会话", "模型未知", "模式未知", "占用待核对", "项目未知", 0);

    internal static async Task<NativeThread[]> Read(IEnumerable<string> handles, JsonArray accounts,
        Func<string, Task<JsonNode?>> last, Func<string, bool> held, Func<string, bool> owns)
    {
        var pending = handles.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var rows = new Dictionary<string, JsonNode?>(StringComparer.OrdinalIgnoreCase);
        foreach (var t in accounts)
        {
            string id = t.Str("id");
            if (pending.Contains(id))
                rows.TryAdd(id, t);
        }
        var result = new List<NativeThread>();
        foreach (var id in pending)
        {
            if (owns(id))
                continue;
            if (!rows.TryGetValue(id, out var t))
            {
                if (held(id))
                    result.Add(Unknown(id));
                continue;
            }
            JsonNode? turn;
            try
            {
                turn = await last(id);
            }
            catch (Exception failure) when (failure is not (OutOfMemoryException or OperationCanceledException))
            {
                // One evicted or unreadable thread must not hide the other writers.
                if (!owns(id) && held(id))
                    result.Add(Unknown(id));
                continue;
            }
            if (NativeTurns.Ended(turn) || owns(id) || !held(id))
                continue;
            result.Add(new(id, Short(t.Str("name", "本机原生会话"), 55), t.Str("model", "未知"), t.Str("reasoningEffort", "未知"),
                NativeAttention.State(t, turn), Path.GetFileName(t.Str("cwd")),
                NativeReceipts.Timestamp(turn, "startedAt")));
        }
        return result.ToArray();
    }
}
