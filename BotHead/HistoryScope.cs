namespace BotHead;

// A sent receipt belongs to this machine's outbox. A job mentioned by
// another machine is never enough to claim authorship. For incoming work,
// the computer picker names the sender rather than the executor.
internal enum RecordSource
{
    All, Sent, Received, Native
}

internal readonly record struct HistoryScope(RecordSource Source, string Computer)
{
    public bool ByCounterpart => Source is RecordSource.Sent or RecordSource.Received;
    public bool NativeOn(string device) => Source is RecordSource.Native or RecordSource.All &&
        (Computer == "" || Computer == device);

    public bool Include(string local, Friend? executor, Job job, IReadOnlyDictionary<string, Outgoing> sent) => Source switch
    {
        RecordSource.Sent => executor != null && (Computer == "" || Computer == executor.Id) &&
            sent.TryGetValue(job.Id, out var row) && row.Peer == executor.Id &&
            job.Id == row.Id && job.Owner == local && row.Digest == job.Digest &&
            row.Snapshot is { } prior && prior.Id == job.Id && prior.Owner == local &&
            prior.Request.Key == job.Request.Key && prior.Digest == row.Digest,
        RecordSource.Received => executor == null && job.Owner != "" && job.Owner != local &&
            (Computer == "" || Computer == job.Owner),
        RecordSource.Native => false,
        _ => Computer == "" || Computer == (executor?.Id ?? local)
    };

    internal static string Label(RecordSource source) => source switch
    {
        RecordSource.Sent => "本机派出",
        RecordSource.Received => "本机收到",
        RecordSource.Native => "原生工作",
        _ => "所有来源"
    };
    internal string Meaning => Source switch
    {
        RecordSource.Sent => "本机保存的派活回执。可按接收电脑筛选。",
        RecordSource.Received => "交给本机执行的工作。可按发起电脑筛选。",
        RecordSource.Native => "各机直接在 Codex 开始的工作。已结束的原生记录仅在本机显示。",
        _ => "派出的工作、接到的工作和直接在原生客户端开始的工作。可按执行电脑筛选。"
    };
    internal string Role => Source == RecordSource.Sent ? "接收电脑" : Source == RecordSource.Received ? "发起电脑" : "执行电脑";

    internal static string SourceName(Store store, string local, string owner)
    {
        if (owner == local)
            return "本机";
        if (owner == "")
            return "来源未共享";
        return store.Find(owner) is { } origin ? PeerNames.Label(store, origin) : "其他电脑";
    }
    internal static string Route(Store store, string local, Friend? destination, string owner)
    {
        var name = destination == null ? "本机" : PeerNames.Label(store, destination);
        if (owner == local && destination == null)
            return name;
        return SourceName(store, local, owner) + "   →   " + name;
    }
}
