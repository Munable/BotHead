namespace BotHead;

// A reserved thread can be waiting, interrupted, or held by another native
// client. Keep that distinction in the overview, miniature and work history.
internal readonly record struct Activity(int Running, int Checking, int Queued)
{
    [JsonIgnore] public int Occupied => Running + Checking;
    // Checking is kept for the MCP status contract. Its three parts are
    // disjoint and never add extra occupied threads.
    [JsonIgnore] public int Waiting { get; init; }
    [JsonIgnore] public int Paused { get; init; }
    [JsonIgnore] public int Unconfirmed => Checking - Waiting - Paused;
    // A writer and a managed receipt can briefly be visible together.
    // Only match the current thread on this device. Queue entries, past
    // rounds, anonymous writers and other clients remain separate.
    internal static bool SameThread(Job j, NativeThread t) =>
        j.Request.Client == "codex" && !string.IsNullOrWhiteSpace(j.Thread) &&
        t.Id != null && !t.Id.StartsWith("pending-", StringComparison.OrdinalIgnoreCase) &&
        string.Equals(j.Thread, t.Id, StringComparison.OrdinalIgnoreCase);
    internal static bool Listed(Job j, NativeThread[] native, bool hidePast = false)
    {
        if (!j.Busy && !(hidePast && j.Terminal))
            return false;
        foreach (var thread in native)
            if (SameThread(j, thread))
                return true;
        return false;
    }
    public static Activity Read(Device d)
    {
        var native = d.Codex.External;
        int running = native.Count(t => t.State == "工作中");
        int waiting = native.Count(NativeAttention.Waiting);
        int occupied = native.Length + (d.AntigravityInfo?.OtherWork == true ? 1 : 0);
        int paused = 0, queued = 0;
        foreach (var job in d.Jobs)
        {
            if (job.State == "queued")
                queued++;
            if (!job.Busy || Listed(job, native))
                continue;
            occupied++;
            if (job.State == "running")
                running++;
            else if (job.State == "waiting")
                waiting++;
            else if (job.State == "paused")
                paused++;
        }
        return new(running, occupied - running, queued) { Waiting = waiting, Paused = paused };
    }
    [JsonIgnore]
    public string Breakdown => Occupied == 0 ? "活跃线程  0" :
        string.Join("   ·   ", new[] { Waiting > 0 ? "待处理 " + Waiting : "", Running > 0 ? "运行 " + Running : "",
            Paused > 0 ? "已暂停 " + Paused : "", Unconfirmed > 0 ? "待核对 " + Unconfirmed : "" }.Where(x => x != ""));
    [JsonIgnore]
    public string Threads
    {
        get
        {
            int kinds = (Waiting > 0 ? 1 : 0) + (Running > 0 ? 1 : 0) + (Paused > 0 ? 1 : 0) + (Unconfirmed > 0 ? 1 : 0);
            if (kinds <= 2)
                return Breakdown;
            return Waiting > 0 ? $"待处理 {Waiting}   ·   另 {Occupied - Waiting} 项" :
                $"运行 {Running}   ·   另 {Checking} 项";
        }
    }
    [JsonIgnore]
    public string Short => Waiting > 0 ? $"待处理 {Waiting}" : Paused > 0 ? $"已暂停 {Paused}" :
        Running > 0 && Checking > 0 ? $"运行 {Running} · 待核 {Checking}" :
        Running > 0 ? $"运行 {Running}" : Checking > 0 ? $"待核对 {Checking}" :
        Queued > 0 ? $"排队 {Queued}" : "";
    public static string Status(Device d)
    {
        if (d.Controller != "")
            return "接管中";
        if (d.Reserved)
            return "自用";
        if (d.Jobs.Any(j => j.State == "waiting") || d.Codex.External.Any(NativeAttention.Waiting))
            return "等待处理";
        if (d.Jobs.Any(j => j.State == "hold"))
            return "待核对";
        if (d.Jobs.Any(j => j.State == "paused"))
            return "已暂停";
        if (d.State == "占用" && d.Codex.External.Any(t => t.State != "工作中") && Read(d).Running == 0)
            return "待核对";
        return d.State;
    }
}
