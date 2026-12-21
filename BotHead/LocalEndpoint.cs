namespace BotHead;

// The two local sockets have independent lifetimes. Losing discovery or
// a listen socket must never restart an established authenticated session.
internal sealed record EndpointStatus(bool Ready = false, string Issue = "", long RetryAt = 0)
{
    internal string Label(string ready, long now)
    {
        if (Ready)
            return ready;
        if (Issue == "")
            return "正在启动";
        long seconds = Math.Max(0, (RetryAt - now + 999) / 1000);
        return Issue + (seconds > 0 ? $"，{seconds} 秒后重试" : "，正在重试");
    }
}

internal sealed class LocalEndpoint(string name, Action<string> note)
{
    volatile EndpointStatus status = new();
    internal EndpointStatus Status => status;
    internal static int DelayMs(int failures) => Math.Min(30000, 1500 << Math.Clamp(failures - 1, 0, 5));
    internal async Task Run(Func<Action, Task> open, CancellationToken token)
    {
        int failures = 0;
        long began = 0;
        void Bound()
        {
            bool recovered = status.Issue != "";
            began = Environment.TickCount64;
            status = new(true);
            if (recovered)
                note(name + "已恢复");
        }
        try
        {
            while (!token.IsCancellationRequested)
            {
                try
                {
                    await open(Bound).ConfigureAwait(false);
                    if (token.IsCancellationRequested)
                        break;
                    throw new IOException("本机连接端口已停止");
                }
                catch (Exception ex)
                {
                    if (token.IsCancellationRequested)
                        break;
                    long now = Environment.TickCount64;
                    if (status.Ready && now - began >= 60000)
                        failures = 0;
                    int delay = DelayMs(++failures);
                    string why = ex is SocketException { SocketErrorCode: SocketError.AddressAlreadyInUse } ?
                        "端口被占用" : "暂不可用";
                    if (status.Issue != why)
                    {
                        string detail = ex is SocketException fault ? " · Windows " + fault.ErrorCode : " · " + Short(ex.Message, 100);
                        note(name + "失败 · " + why + "，将自动重试" + detail);
                    }
                    status = new(false, why, now + delay);
                    await Task.Delay(delay, token).ConfigureAwait(false);
                }
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        finally { status = new(); }
    }
}

internal sealed partial class Network
{
    readonly LocalEndpoint incoming = new("局域网监听", store.Note);
    readonly LocalEndpoint discovery = new("局域网发现", store.Note);
    int started;
    public string Issue => incoming.Status.Issue is { Length: > 0 } why ? "监听" + why + "，将重试" : "";
    internal string DiscoveryIssue => discovery.Status.Issue;
    internal bool Listening => incoming.Status.Ready;
    internal bool Discovering => discovery.Status.Ready;
    internal bool RetryPending => Issue != "" || DiscoveryIssue != "";
    internal string Remedy => Issue != "" && DiscoveryIssue != "" ? "可输入对方的地址主动连接，先前的连接继续使用。" :
        Issue != "" ? "仍可从本机发起连接。端口恢复后，对方也可主动连入。" :
        DiscoveryIssue != "" ? "暂时无法自动发现电脑。请在添加电脑时输入对方的局域网地址。" : "";
    // A LAN announcement is an address hint, never identity evidence.
    // Alternate with the stored authenticated address on retries, even when
    // the same unhelpful hint continues to arrive. Do one dial per interval.
    readonly ConcurrentDictionary<string, byte> trySaved = new();
    internal string NextAddress(Friend peer, Offer? hint, long at)
    {
        if (!trySaved.TryRemove(peer.Id, out _) && hint != null && hint.Id == peer.Id &&
            at - hint.Seen is >= 0 and < 12000 && hint.Address != peer.Address)
        {
            trySaved[peer.Id] = 1;
            return hint.Address;
        }
        return peer.Address;
    }
    internal string Endpoints
    {
        get
        {
            if (Volatile.Read(ref started) == 0)
                return "";
            if (OutboundOnly)
                return "只主动连接    ·    建立连接后可双向使用";
            long now = Environment.TickCount64;
            string listen = "接收连接    " + incoming.Status.Label("已监听", now);
            return loopback ? listen : listen + "     ·     发现电脑    " + discovery.Status.Label("已开启", now);
        }
    }
}
