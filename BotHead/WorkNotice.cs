namespace BotHead;

// The list is reconstructed from existing local records. Sent.Updated is the
// local time at which the sender stored a receipt, even after an offline gap.
// Do not mix the other machine's clock or its unrelated work into this list.
internal static class WorkNotice
{
    public const int Filter = 5;
    public static bool Visible(Job job) => job.State is "done" or "failed" or "cancelled" or "rejected" or "waiting";
    public static bool Sound(Job job) => (job.State is "done" or "failed") && job.Turn != "";
    public static bool Waiting(Job job) => job.State == "waiting";
    public static long At(Friend? peer, Job job, IReadOnlyDictionary<string, Outgoing> sent)
    {
        if (!Visible(job))
            return 0;
        if (peer == null)
            return job.Updated;
        if (!sent.TryGetValue(job.Id, out var row) || row.Peer != peer.Id || row.Id != job.Id ||
           row.State != job.State || row.Snapshot?.Id != job.Id || row.Snapshot.State != job.State || row.Snapshot.Owner != job.Owner ||
           row.Snapshot.Request.Key != job.Request.Key || row.Digest != job.Digest)
            return 0;
        return row.Updated;
    }
    public static string Caption(Job job) => job.State == "waiting" ? "需要在原应用处理" : WorkHistory.Badge(job, true);
    internal sealed record Balloon(string Title, string Body, bool Chime, bool Attention);

    // The Windows notification can outlive the active desktop. No prompt,
    // file path, task id or original tool result is needed to identify it.
    // Bound the UTF-16 length without splitting a surrogate pair.
    static string Fit(string value, int maximum)
    {
        string line = Regex.Replace(value, @"[\s\p{Cc}\u202a-\u202e\u2066-\u2069]+", " ").Trim();
        if (line.Length <= maximum)
            return line;
        int cut = maximum - 1;
        if (char.IsHighSurrogate(line[cut - 1]))
            cut--;
        return line[..cut] + "…";
    }

    public static Balloon? Describe(Ledger records, string local, Job incoming)
    {
        // A waiting notification may still be on the dispatcher when a
        // human has already resumed the job. Check the current receipt.
        string where;
        Job current;
        if (!Visible(incoming))
            return null;
        if (incoming.Owner == local)
        {
            if (!records.Sent.TryGetValue(incoming.Id, out var sent) ||
                !records.Friends.TryGetValue(sent.Peer, out var peer) || sent.Snapshot is not { } snapshot ||
                At(peer, incoming, records.Sent) <= 0)
                return null;
            where = PeerNames.Label(peer, records.Friends.Values, records.Alias);
            current = snapshot;
        }
        else
        {
            if (!records.Jobs.TryGetValue(incoming.Id, out var active) || active.State != incoming.State ||
                active.Owner != incoming.Owner || active.Request.Key != incoming.Request.Key || active.Digest != incoming.Digest)
                return null;
            where = "本机";
            current = active;
        }
        string title = "BotHead  ·  " + Fit(Caption(current), 22) + "  ·  " + Fit(PeerNames.ShortName(where, 20), 21);
        string client = Ui.AppName(current.Request.Client);
        string details = records.PrivateNotices ? "打开工作通知查看" : Fit(current.Request.Title, 68);
        string reason = records.PrivateNotices ? "" : Fit(current.Reason, 95);
        string body = client + "  ·  " + details + (reason == "" ? "" : "\n" + reason);
        return new(title, body, records.Sound && Sound(current),
            Waiting(current) || JobEvidence.CheckOutcome(current) || current.State is "failed" or "rejected");
    }
}
