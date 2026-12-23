namespace BotHead;

// Read the device, its local receipt time and its session as one observation.
// Read the clock *after* taking the observation. Remote device clocks are never
// compared to ours and a clock rollback must not make a cached state current.
internal readonly record struct PeerObservation(Link? Link, Device? Last, long Confirmed, bool Current)
{
    internal const int ValidMs = 9000;
    public long Age(long at) => Confirmed <= 0 || at < Confirmed ? -1 : at - Confirmed;
    public bool Fresh(long at) => Current && Last != null && Link?.Live == true && Age(at) is >= 0 and < ValidMs;
    internal string ConnectionLabel(long at) => Fresh(at) ? "已连接" : Link?.Live==true ? "等待确认" : "离线";
    public bool Watchable(long at) => Fresh(at) && Last is { Allowed.View: true, SharingPaused: false } d &&
        Link?.AwaitingViewStatus(d.ViewRevision) == false;
}

internal sealed partial class Studio
{
    readonly object observationLock = new();

    internal PeerObservation Observation(string id)
    {
        lock (observationLock)
        {
            var link = Network.Get(id);
            return new(link, Remote.GetValueOrDefault(id), Seen.GetValueOrDefault(id),
                link != null && observed.GetValueOrDefault(id) == link.Session);
        }
    }

    internal static bool StatusTimely(TimeSpan elapsed) =>
        elapsed.TotalMilliseconds is >= 0 and < PeerObservation.ValidMs;

    bool AcceptObservation(Link link, Device d, long start)
    {
        lock (observationLock)
        {
            if (Network.Get(d.Id) != link)
                return false;
            Require(StatusTimely(Stopwatch.GetElapsedTime(start)), "状态请求耗时过长，等待重新核对");
            Remote[d.Id] = d;
            long at = Now;
            Seen[d.Id] = at;
            observed[d.Id] = link.Session;
            Trace.Record(d.Id, (int)Math.Ceiling(Stopwatch.GetElapsedTime(start).TotalMilliseconds), at);
            return true;
        }
    }

    internal void ForgetObservation(string id)
    {
        lock (observationLock)
        {
            observed.TryRemove(id, out _);
            Seen.TryRemove(id, out _);
            Remote.TryRemove(id, out _);
        }
    }

    internal (Friend Peer, PeerObservation Status)[] ReadPeers() =>
        Store.Read(s => s.Friends.Values.ToArray()).Select(p => (p, Observation(p.Id))).ToArray();
}
