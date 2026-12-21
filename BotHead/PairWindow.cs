namespace BotHead;

// An invitation is valid only for a single opening of Add Computer.
// A reconnect or a previous dialog's delayed answer never renews it.
internal sealed class PairWindow
{
    readonly Func<long> read;
    readonly long start;
    internal PairWindow(Func<long>? clock = null)
    {
        read = clock ?? (() => Environment.TickCount64);
        start = read();
    }
    internal long Remaining
    {
        get
        {
            long elapsed = read() - start;
            return elapsed is >= 0 and < 180000 ? 180000 - elapsed : 0;
        }
    }
    internal static string Time(long left)
    {
        long seconds = (Math.Clamp(left, 0, 180000) + 999) / 1000;
        return $"{seconds / 60:00}:{seconds % 60:00}";
    }
}
internal sealed partial class Network
{
    readonly object pairGate = new();
    volatile PairWindow? invite;
    internal bool OutboundOnly
    {
        get; private set;
    }
    internal PairWindow? Invitation => !Sleeping && invite is { Remaining: > 0 } active ? active : null;
    public bool PairingOpen => Invitation != null;
    internal PairWindow BeginPairing()
    {
        lock (pairGate)
        {
            Require(!Sleeping, "请等电脑恢复后再配对");
            return invite = new();
        }
    }
    public void PairMode(bool open)
    {
        lock (pairGate)
            invite = open && !Sleeping ? new() : null;
    }
    internal void ClosePairing(PairWindow window)
    {
        lock (pairGate)
            if (invite == window)
                invite = null;
    }
    internal bool Valid(PairWindow? window) => window != null && Invitation == window && !stop.IsCancellationRequested;
    void SavePairing(PairWindow? window, Friend friend)
    {
        lock (pairGate)
        {
            Require(Valid(window), "本轮配对已关闭，未保存");
            store.Change(s => s.Friends[friend.Id] = friend);
            invite = null;
        }
    }
}
