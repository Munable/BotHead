namespace BotHead;

// Only BotHead's own goal and delivery metadata belong in this view.
// The native client remains the authoritative UI for the conversation.
internal static class WorkHistory
{
    // Heartbeats and re-deserialized reference/tool arrays are not row
    // edits. Preserve focus, menus and button identities through polling.
    // The details view reads the current full receipt on every open.
    internal static bool SameRows(IReadOnlyList<(Friend? Peer, Job Job)> left,
        IReadOnlyList<(Friend? Peer, Job Job)> right)
    {
        if (left.Count != right.Count)
            return false;
        for (int i = 0; i < left.Count; i++)
        {
            var (peer, a) = left[i];
            var (current, b) = right[i];
            if (peer != current)
                return false;
            if (ReferenceEquals(a, b))
                continue;
            if (a.Request != b.Request && a.Request with
            {
                Files = b.Request.Files,
                Tools = b.Request.Tools
            } != b.Request)
                return false;
            if (!(a.ToolIssues ?? []).SequenceEqual(b.ToolIssues ?? []))
                return false;
            if (a with
            {
                Request = b.Request,
                CompletedTools = b.CompletedTools,
                ToolIssues = b.ToolIssues,
                Updated = a.State == "running" ? b.Updated : a.Updated,
                LastConfirmed = a.State == "resolved" ? a.LastConfirmed : b.LastConfirmed
            } != b)
                return false;
        }
        return true;
    }
    public static Job[] On(Studio studio, Friend? peer)
    {
        if (peer == null)
            return studio.Store.Read(s => s.Jobs.Values.ToArray());
        var current = studio.Remote.GetValueOrDefault(peer.Id);
        var prior = studio.Store.Read(s => s.Sent.Values.Where(o => o.Peer == peer.Id && o.Snapshot != null).Select(o => o.Snapshot!).ToArray());
        // A direct query or withdrawal can be ahead of the last device
        // inventory, including the last inventory cached across a restart.
        var known = prior.ToDictionary(j => j.Id, StringComparer.Ordinal);
        foreach (var live in current?.Jobs ?? [])
        {
            if (known.TryGetValue(live.Id, out var saved) && saved.State != "unknown" &&
                !saved.Reason.StartsWith("对方未接收") && (saved.Terminal || saved.Updated >= live.Updated))
                continue;
            known[live.Id] = live;
        }
        return known.Values.ToArray();
    }
    public static Job? WaitingFor(Job selected, IEnumerable<Job> jobs) => selected.State == "queued" && selected.BlockedBy != "" && selected.Owner != "" ?
        jobs.FirstOrDefault(j => j.Id == selected.BlockedBy && j.Id != selected.Id && j.Busy && j.Owner == selected.Owner) : null;
    public static Job[] Rounds(Job selected, IEnumerable<Job> records)
    {
        return records.Append(selected)
            .Where(j => j.Id == selected.Id || HistoryKey.Of(null, j) == HistoryKey.Of(null, selected))
            .DistinctBy(j => j.Id)
            .OrderBy(j => j.Created).ThenBy(j => j.Id, StringComparer.Ordinal).ToArray();
    }
    public static bool InFilter(NativeThread n, int category, bool online)
    {
        bool running = online && n.State == "工作中";
        return category == 0 || category == (running ? 1 : 3);
    }
    public static bool InFilter(Job j, int category, bool online = true) => !online && !j.Terminal || JobEvidence.CheckOutcome(j) ? category is 0 or 3 : category switch
    {
        1 => j.State is "running" or "sending" or "preparing" or "pausing",
        2 => j.State == "queued",
        3 => j.State is "unknown" or "waiting" or "hold" or "failed" or "rejected" or "paused",
        4 => j.State is "done" or "cancelled" or "resolved",
        _ => true
    };
    public static string Badge(Job j, bool online) => !online && !j.Terminal ? "上次 · " + j.Label : JobEvidence.CheckOutcome(j) ? "已结束 · 需核对" : j.Interaction != "" && j.State == "running" ? "工作中 · 交互待核对" : j.InitialModel != "" && !j.Terminal ? j.Label + " · 模型变化" : j.Label;
    public static string Elapsed(Job j, bool online, long lastDeviceTime = 0)
    {
        if ((j.Terminal || j.State == "paused") && j.NativeElapsedMs is >= 0 and <= 253402300799999)
            return "原生回合 " + Ui.SpanLabel(j.NativeElapsedMs.Value);
        if (j.Started == 0)
            return "尚未确认启动";
        long to = j.State == "running" && (online || lastDeviceTime > 0) ? lastDeviceTime :
            j.State == "resolved" && j.LastConfirmed > 0 ? j.LastConfirmed : j.Updated;
        string duration = Ui.Duration(j.Started, to);
        if (duration == "时长待核对")
            return online || j.Terminal ? duration : "断线前记录 · " + duration;
        if (j.Terminal)
            return "用时 " + duration;
        if (!online)
            return "断线前记录 " + duration;
        return j.State switch
        {
            "running" => "已运行 " + duration,
            "paused" => "暂停前运行 " + duration,
            _ => "最近记录 " + duration
        };
    }
    internal static string Followup(string job) =>
        $"请用 BotHead 按本机回执核对任务 {job}。只在原电脑的原线程继续，保留原项目和模式。补充要求为空时先等我说明。\n\n补充要求\n";
    public static string Kind(Job j) => j.PriorTurn != "" ? "交还后继续" : j.Request.Parent != "" ? "补充要求" : "任务目标";
}
