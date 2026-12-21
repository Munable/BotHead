namespace BotHead;

// Passive timings of the status requests already used by Studio. They include
// the peer's processing time. No probes, desktop pixels or history on disk.
internal readonly record struct StatusSample(long At, int ResponseMs)
{
    public bool Ok => ResponseMs >= 0;
}
internal readonly record struct ProtocolTraffic(long Uploaded, long Downloaded, long Full, long Reused)
{
    internal static ProtocolTraffic Read(Link link) => new(link.Uploaded, link.Downloaded, link.Receiver.Complete, link.Receiver.Reused);
    internal static string Size(long bytes) => bytes switch
    {
        < 1024 => $"{bytes} B",
        < 1048576 => $"{bytes / 1024d:0.#} KiB",
        < 1073741824 => $"{bytes / 1048576d:0.##} MiB",
        _ => $"{bytes / 1073741824d:0.##} GiB"
    };
    public string Line => $"本次连接    ·    已收 {Size(Downloaded)}    ·    已发 {Size(Uploaded)}    ·    完整状态 {Full} 次    ·    复用清单 {Reused} 次";
    public const string Hint = "统计本次连接的协议数据，包括状态、画面、参考文件和输入等，不含加密和网络开销。重连后重新计数。\n仅复用未变化的工作记录和模型清单。占用、权限和当前工作状态每次核对。";
}
// This measures time between successful observations. It is not a
// measurement of the duration or cause of an outage.
internal readonly record struct StatusGap(long Before, long After, int Missed)
{
    internal string Duration
    {
        get
        {
            long seconds = (After - Before) / 1000;
            if (seconds < 1) return "不足 1 秒";
            if (seconds < 60) return seconds + " 秒";
            if (seconds < 3600) return $"{seconds / 60} 分 {seconds % 60} 秒";
            return $"{seconds / 3600} 小时 {seconds / 60 % 60} 分";
        }
    }
    internal string Summary => "上次恢复 " + Ui.When(After) + "   ·   两次确认间隔 " + Duration;
    internal string Info => Ui.When(Before, true) + " → " + Ui.When(After, true) +
        (Missed > 0 ? $"，其间 {Missed} 次未确认。" : "，其间没有记录。") + "间隔包括休眠或未采样的时间。";
}
internal sealed class ConnectionTrace
{
    public const int Limit = 28;
    readonly object gate = new();
    readonly Dictionary<string, Queue<StatusSample>> samples = new(StringComparer.Ordinal);
    readonly Dictionary<string, (long Last, int Missing, StatusGap? Gap)> recentGap = new(StringComparer.Ordinal);
    internal StatusGap? Recovery(string id)
    {
        lock (gate)
            return recentGap.GetValueOrDefault(id).Gap;
    }
    public void Record(string id, int milliseconds, long? at = null)
    {
        lock (gate)
        {
            if (!samples.TryGetValue(id, out var recent))
                samples[id] = recent = new();
            if (recent.Count == Limit)
                recent.Dequeue();
            long stamp = at ?? Now;
            var progress = recentGap.GetValueOrDefault(id);
            if (stamp < progress.Last)
                progress = default;
            if (milliseconds < 0)
                progress.Missing++;
            else
            {
                if (progress.Last > 0 && (progress.Missing > 0 || stamp - progress.Last >= PeerObservation.ValidMs))
                    progress.Gap = new(progress.Last, stamp, progress.Missing);
                progress.Last = stamp;
                progress.Missing = 0;
            }
            recentGap[id] = progress;
            recent.Enqueue(new(stamp, milliseconds));
        }
    }
    public void Forget(string id)
    {
        lock (gate)
        {
            samples.Remove(id);
            recentGap.Remove(id);
        }
    }
    public StatusSample[] Read(string id)
    {
        lock (gate)
            return samples.TryGetValue(id, out var recent) ? recent.ToArray() : [];
    }
    public static string Snapshot(Studio studio)
    {
        // This explicit copy action deliberately excludes names, addresses,
        // request ids, project paths, user text and native log contents.
        var rows = new List<string> {
            "BotHead " + Util.Version + " / Windows",
            "Codex " + (studio.Codex.Info.LoggedIn ? "已登录" : "登录待核对"),
            "画面共享 " + (studio.Store.Read(s=>s.SharingPaused) ? "已暂停" : "按设备授权"),
            "本机接管 " + (studio.Control.Busy ? "使用中" : "无"),
            "本机工作 " + studio.Store.Read(s=>s.Jobs.Values.Count(j=>j.Busy)) + " 项占用"
        };
        if (studio.Network.Endpoints is { Length: > 0 } endpoints)
            rows.Add(endpoints);
        int i = 0;
        foreach (var p in studio.Store.Read(s => s.Friends.Keys.ToArray()))
        {
            var data = studio.Trace.Read(p);
            string mark = studio.IsFresh(p) ? "在线" : "未确认在线";
            var last = data.LastOrDefault();
            string delay = data.Length > 0 && last.Ok && studio.IsFresh(p) ? $" · 状态响应 {last.ResponseMs} ms" : "";
            rows.Add($"设备 {++i} · {mark} · 最近 {data.Length} 次记录中 {data.Count(s => !s.Ok)} 次未确认{delay}");
            if (studio.Trace.Recovery(p) is { } recovery)
                rows.Add($"  上次恢复前后两次确认间隔 {recovery.Duration}");
            if (studio.Network.Get(p) is Link link)
                rows.Add("  " + ProtocolTraffic.Read(link).Line);
        }
        return string.Join(Environment.NewLine, rows);
    }
}
