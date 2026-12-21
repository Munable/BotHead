namespace BotHead;

// Do not keep the lock while awaiting an RPC. Recheck the source and version
// together under the lock just before publishing the completed read.
internal sealed class NativeInventoryLock
{
    // The installed schema explicitly marks initial routing discovery for the
    // SAME authenticated owner. Other or missing reasons require a fresh read.
    internal static bool RequiresReset(JsonObject data) => data.Str("reason") != "workspaceRoutingReady";
    readonly object gate = new();
    long version;
    internal long Version => Interlocked.Read(ref version);
    internal T Read<T>(Func<T> snapshot)
    {
        lock (gate)
            return snapshot();
    }
    // Do not hold the inventory lock while entering the dispatch queue.
    internal bool Matches(long observed, Func<bool> live) => observed == Version && live() && observed == Version;
    public void Reset(Action clear)
    {
        lock (gate)
        {
            Interlocked.Increment(ref version);
            clear();
        }
    }
    public bool Publish(long observed, Func<bool> live, Action update)
    {
        lock (gate)
        {
            if (observed != version || !live())
                return false;
            update();
            return true;
        }
    }
}
