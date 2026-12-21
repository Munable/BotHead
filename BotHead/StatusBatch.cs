namespace BotHead;

// Only the jobs and model catalogue are reusable. Current permission, control,
// state, project, occupancy and time fields travel on every status response.
// Both stores are owned by one Link and cannot survive its TLS session.
internal sealed record StatusBatch(string Key, bool Reused);
internal sealed record StatusBase(string Key, long At, string Device, string Build, Access Grant, long Revision,
    bool LoggedIn, Job[] Jobs, ModelInfo[] Models)
{
    internal static StatusBase Take(Device d, string key, long now) =>
        new(key, now, d.Id, d.Build, d.Allowed, d.ViewRevision, d.Codex.LoggedIn, d.Jobs, d.Codex.Models);
    internal bool Covers(Device d) => Device == d.Id && Build == d.Build && Grant == d.Allowed &&
        Revision == d.ViewRevision && LoggedIn == d.Codex.LoggedIn;
    internal bool Same(Device d) => Covers(d) && Jobs.SequenceEqual(d.Jobs) && Models.SequenceEqual(d.Codex.Models);
}
internal sealed class StatusPublisher(Func<long>? clock = null)
{
    readonly object gate = new();
    StatusBase? saved;
    internal Device Reply(Device d, JsonObject request)
    {
        if (request.Num("inventory") != 1)
            return d;
        lock (gate)
        {
            long now = clock?.Invoke() ?? Environment.TickCount64;
            if (saved != null && saved.Key == request.Str("known") && now - saved.At is >= 0 and < 60000 && saved.Same(d))
                return d with
                {
                    Batch = new(saved.Key, true),
                    Jobs = [],
                    Codex = d.Codex with
                    {
                        Models = []
                    }
                };
            saved = StatusBase.Take(d, Id(), now);
            return d with
            {
                Batch = new(saved.Key, false)
            };
        }
    }
}
internal sealed class StatusReceiver
{
    StatusBase? saved;
    long full, partial;
    internal long Complete => Interlocked.Read(ref full);
    internal long Reused => Interlocked.Read(ref partial);
    internal object Request() => new { inventory = 1, known = saved?.Key ?? "" };
    // On error the next poll asks for a complete status. Keep the last-known
    // state in the UI until the normal offline handling takes over.
    internal Device Read(Device d, string peer)
    {
        var before = saved;
        saved = null;
        Require(d.Id == peer, "状态证书不匹配");
        if (d.Batch == null)
        {
            Interlocked.Increment(ref full);
            return d;
        }
        var part = d.Batch;
        Require(Guid.TryParseExact(part.Key, "N", out _), "状态版本无效，正在重新核对");
        if (!part.Reused)
        {
            saved = StatusBase.Take(d, part.Key, Environment.TickCount64);
            Interlocked.Increment(ref full);
            return d with
            {
                Batch = null
            };
        }
        Require(before != null && before.Key == part.Key && before.Covers(d) && d.Jobs.Length == 0 && d.Codex.Models.Length == 0,
            "状态依据已变更，正在重新核对");
        saved = before;
        Interlocked.Increment(ref partial);
        return d with
        {
            Batch = null,
            Jobs = before!.Jobs,
            Codex = d.Codex with
            {
                Models = before.Models
            }
        };
    }
    internal void Reset() => saved = null;
}
