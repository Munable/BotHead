namespace BotHead;

// Observe only a native turn that held a writer in this session, or a
// previously observed turn awaiting proof. This is local metadata. No
// prompts, replies, project paths, or account identifiers in the journal.
internal sealed record LocalRun(string Thread, string Turn, long Started, long Ended = 0, string Result = "", long Received = 0)
{
    [JsonIgnore] public bool Pending => Ended == 0;
    [JsonIgnore]
    public string Label => Result switch
    {
        "completed" => "已结束",
        "interrupted" => "已中断",
        "failed" => "失败",
        _ => "待核对"
    };
    public static LocalRun? StartedRun(string thread, JsonNode? turn)
    {
        string key = turn.Str("id");
        long since = NativeReceipts.Timestamp(turn, "startedAt");
        if (!Guid.TryParseExact(thread, "D", out _) || !Guid.TryParseExact(key, "D", out _) ||
            turn.Str("status") is not ("inProgress" or "interrupted") || since <= 0 || NativeTurns.Ended(turn))
            return null;
        return new(thread, key, since);
    }
    public LocalRun? Finish(JsonNode? turn)
    {
        if (!Pending || turn.Str("id") != Turn || NativeReceipts.Timestamp(turn, "startedAt") != Started || !NativeTurns.Ended(turn))
            return null;
        return this with
        {
            Ended = NativeReceipts.Timestamp(turn, "completedAt"),
            Result = turn.Str("status"),
            Received = Now
        };
    }
}
internal sealed record LocalResult(LocalRun Run, string Title, string Project)
{
    internal static LocalResult Describe(LocalRun run, JsonNode? current) => new(run,
        Short(current.Str("name", "本机原生会话"), 80), Path.GetFileName(current.Str("cwd").TrimEnd('\\', '/')));
}

internal sealed class NativeJournal(Store store)
{
    internal const int Retain = 80;
    public event Action<LocalResult>? Finished;
    volatile LocalResult[] results = [];
    public LocalResult[] Results => results;
    readonly Dictionary<LocalRun, long> checkAfter = new();
    // Never expose the stored IDs of a thread which is not in the current
    // account. Local release is possible only after checking its writer.
    static NativeThread Pending(LocalRun mark, JsonNode? row, bool stillHeld)
    {
        var summary = LocalResult.Describe(mark, row);
        var thread = row == null ? NativeWriters.Unknown(mark.Thread) :
            new NativeThread(mark.Thread, summary.Title, row.Str("model", "未知"), row.Str("reasoningEffort", "未知"),
                "结束时间待核对", summary.Project, mark.Started);
        return stillHeld ? thread : thread with
        {
            Review = mark
        };
    }
    public NativeThread[] Unavailable(IEnumerable<string> writers)
    {
        results = [];
        var data = writers.Distinct().ToDictionary(id => id, NativeWriters.Unknown);
        foreach (var r in store.Read(s => s.LocalRuns).Where(r => r.Pending))
            data.TryAdd(r.Thread, Pending(r, null, false));
        return data.Values.ToArray();
    }
    public void Release(LocalRun mark, Func<string, bool> held)
    {
        Require(mark.Pending && !held(mark.Thread), "本机原生线程仍在使用，未解除占用");
        store.Change(s =>
        {
            Require(s.LocalRuns.Contains(mark) && !held(mark.Thread), "原生回合已经变化，请重新核对");
            s.LocalRuns = s.LocalRuns.Where(r => r != mark).ToArray();
        });
    }
    internal async Task<NativeThread[]> Read(string[] writers, bool full, Func<string[], Task<JsonArray>> list,
        Func<string, Task<JsonNode?>> latest, Func<string, string, Task<JsonObject?>> find,
        Func<string, bool> held, Func<string, bool> owns, Func<string[], Task<JsonArray>>? archived = null,
        Action? ensure = null, Func<Action, bool>? publish = null)
    {
        var prior = store.Read(s => s.LocalRuns);
        var activeIds = writers.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        var ids = activeIds.Concat(prior.Where(r => full || r.Pending).Select(r => r.Thread)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var rows = new Dictionary<string, JsonNode?>(StringComparer.OrdinalIgnoreCase);
        var archiveRows = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var knownIds = prior.Select(m => m.Thread).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var last = new Dictionary<string, JsonNode?>(StringComparer.OrdinalIgnoreCase);
        var incoming = new List<NativeThread>();
        foreach (var page in ids.Chunk(100))
        {
            var included = new HashSet<string>(page, StringComparer.OrdinalIgnoreCase);
            var data = await list(page);
            foreach (var t in data)
                if (included.Contains(t.Str("id")))
                    rows.TryAdd(t.Str("id"), t);
            // Archiving while an approval is pending removes a thread from the
            // regular list. Ask for saved IDs only, using the same account.
            // A missing row or the act of archiving never proves an end.
            if (archived != null)
            {
                var missing = page.Where(id => knownIds.Contains(id) && !rows.ContainsKey(id)).ToArray();
                if (missing.Length > 0)
                {
                    var more = await archived(missing);
                    ensure?.Invoke();
                    foreach (var t in more)
                    {
                        string id = t.Str("id");
                        if (missing.Contains(id, StringComparer.OrdinalIgnoreCase) && rows.TryAdd(id, t))
                            archiveRows.Add(id);
                    }
                }
            }
            incoming.AddRange(await NativeWriters.Read(activeIds.Where(included.Contains), data,
                async id => last[id] = await latest(id), held, owns));
        }
        // A managed turn might have been bound while the list request was in
        // flight. Exclude durable receipts as well as the current client map.
        var managed = store.Read(s => s.Jobs.Values.Where(j => j.Request.Client == "codex" && j.Turn != "")
            .Select(j => (j.Thread, j.Turn)).ToHashSet());
        bool Managed(LocalRun m) => managed.Contains((m.Thread, m.Turn));
        var opened = new List<LocalRun>();
        foreach (var t in incoming)
        {
            if (!last.TryGetValue(t.Id, out var turn) || owns(t.Id) || LocalRun.StartedRun(t.Id, turn) is not { } m ||
                Managed(m) || prior.Any(old => old.Thread == m.Thread && old.Turn == m.Turn))
                continue;
            opened.Add(m);
        }
        var closed = new Dictionary<LocalRun, LocalRun>();
        int budget = 6;
        long tick = Environment.TickCount64;
        foreach (var m in prior.Where(r => r.Pending && !Managed(r)))
        {
            if (!rows.ContainsKey(m.Thread) || owns(m.Thread))
                continue;
            last.TryGetValue(m.Thread, out var turn);
            if (turn.Str("id") != m.Turn)
            {
                if (checkAfter.GetValueOrDefault(m) > tick || budget-- <= 0)
                    continue;
                checkAfter[m] = tick + 30000;
                try
                {
                    ensure?.Invoke();
                    turn = await find(m.Thread, m.Turn);
                }
                catch (Exception ex) when (ex is not (OperationCanceledException or OutOfMemoryException)) { continue; }
            }
            if (m.Finish(turn) is { } stopped)
                closed.Add(m, stopped);
        }
        ensure?.Invoke();
        var notices = new List<LocalResult>();
        if (opened.Count > 0 || closed.Count > 0 || prior.Any(Managed))
            store.Change(s =>
            {
                var current = s.LocalRuns;
                bool Routed(LocalRun mark) => s.Jobs.Values.Any(j => j.Request.Client == "codex" &&
                    j.Thread == mark.Thread && j.Turn == mark.Turn);
                var saved = new List<LocalRun>();
                foreach (var m in opened.Concat(current))
                {
                    if (Managed(m) || (m.Pending && Routed(m)))
                        continue;
                    if (closed.TryGetValue(m, out var finished))
                    {
                        saved.Add(finished);
                        notices.Add(LocalResult.Describe(finished, rows[m.Thread]));
                    }
                    else
                        saved.Add(m);
                }
                s.LocalRuns = saved.Where(m => m.Pending)
                    .Concat(saved.Where(m => !m.Pending).OrderByDescending(m => m.Received).Take(Retain)).ToArray();
            });
        var known = store.Read(s => s.LocalRuns);
        foreach (var key in checkAfter.Keys.Where(k => !known.Contains(k)).ToArray())
            checkAfter.Remove(key);
        var past = full ? new Dictionary<LocalRun, LocalResult>() : results.ToDictionary(s => s.Run);
        var visible = new List<LocalResult>();
        var listed = incoming.Select(t => t.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var m in known)
        {
            var t = rows.GetValueOrDefault(m.Thread);
            if (m.Pending)
            {
                if (owns(m.Thread) || listed.Contains(NativeWriters.Unknown(m.Thread).Id) || !listed.Add(m.Thread))
                    continue;
                // Keep archive-only titles out of the LAN activity list.
                incoming.Add(Pending(m, archiveRows.Contains(m.Thread) ? null : t, held(m.Thread)));
            }
            else if (t != null)
                visible.Add(LocalResult.Describe(m, t));
            // An omitted row in a current-account lookup is negative evidence,
            // even during a short poll. Do not restore the old account's label.
            else if (!full && !ids.Contains(m.Thread) && past.TryGetValue(m, out var previous))
                visible.Add(previous);
        }
        void ShowResults()
        {
            results = visible.ToArray();
            foreach (var entry in notices)
                Finished?.Invoke(entry);
        }
        if (publish == null)
            ShowResults();
        else if (!publish(ShowResults))
            return [];
        return incoming.ToArray();
    }
}
