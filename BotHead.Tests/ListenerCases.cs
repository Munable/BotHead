using BotHead;
using System.IO;
using System.Net;
using System.Net.Sockets;
using static BotHead.Util;

internal static partial class Tests
{
    static async Task ListenerCases(string root)
    {
        using var held = new TcpListener(IPAddress.Loopback, 0);
        held.Server.ExclusiveAddressUse = true;
        held.Start();
        int port = ((IPEndPoint)held.LocalEndpoint).Port;
        using var a = new Studio(Path.Combine(root, "listener-clash"), port);
        int other = Free();
        using var b = new Studio(Path.Combine(root, "listener-open"), other);
        using var c = new Studio(Path.Combine(root, "listener-dial"), Free());
        var left = a.Network;
        var established = b.Network;
        var dial = c.Network;
        left.Confirm = established.Confirm = dial.Confirm = _ => Task.FromResult<Access?>(new(true));
        var key = b.Identity;
        established.Handle = (l, op, data) => op == "status" ? b.Handle(l, op, data) : Task.FromResult<object>(new { received = op });
        established.Start();
        established.PairMode(true);
        left.Start();
        dial.Start(true);
        await Until(() => left.RetryPending && established.Listening);
        Check(!left.Listening && left.Issue != "" && left.Endpoints.Contains("重试") &&
            ConnectionTrace.Snapshot(a).Contains("重试") && !left.PairingOpen,
            "回环端口占用时显示重试，未擅自开启配对");
        Check(!dial.Listening && dial.OutboundOnly && dial.Endpoints.Contains("只主动连接") && !dial.RetryPending,
            "只主动连接不启动入站监听或端口重试");
        await left.Join(IPAddress.Loopback, key.Key, true, other);
        var live = left.Get(key.Key)!;
        Check(live.Live && (await live.Call("before")).Str("received") == "before", "监听受阻期间可按明确指令主动连接");
        var invite = left.BeginPairing();
        held.Stop();
        await Until(() => left.Listening && !left.RetryPending, 7800);
        var ports = Obj(Health.Snapshot(a));
        Check(ports.Flag("acceptingConnections") && !ports.Flag("retryingPort") && !ports.Flag("discovering") &&
            Obj(Health.Snapshot(c)).Flag("outboundOnly"), "本机诊断区分只主动、已监听、广播发现和重试状态");
        Check(left.Valid(invite) && !left.Endpoints.Contains("重试") && left.Issue == "" &&
            left.Get(key.Key) == live && (await live.Call("after")).Str("received") == "after",
            "端口释放后自动恢复，原配对窗口、已有认证会话和双向请求不变");
        await dial.Join(IPAddress.Loopback, a.Identity.Key, true, port);
        await Until(() => left.Get(c.Identity.Key) != null);
        Check(!left.PairingOpen && left.Online.Length == 2 && !dial.Listening && left.Get(key.Key) == live,
            "恢复的端口允许建立新的受信连接，已连设备未掉线");
        var prior = a.Store.Find(key.Key)! with
        {
            Address = "192.168.50.8"
        };
        var hint = new Offer(prior.Id, prior.Name, "192.168.50.9", 500);
        Check(left.NextAddress(prior, hint, 501) == hint.Address && left.NextAddress(prior, hint, 502) == prior.Address &&
            left.NextAddress(prior, hint, 499) == prior.Address && left.NextAddress(prior, hint, 12500) == prior.Address &&
            left.NextAddress(prior, hint with
            {
                Id = c.Identity.Key
            }, 511) == prior.Address,
            "新广播地址不可长期遮住已认证地址，忽略过期、时间倒退和其他设备的线索");
        Check(LocalEndpoint.DelayMs(1) == 1500 && LocalEndpoint.DelayMs(2) == 3000 &&
            LocalEndpoint.DelayMs(35) == 30000 && new EndpointStatus(false, "端口被占用", 1010).Label("", 11).Contains("1 秒"),
            "监听重试间隔逐步增加，最多 30 秒，显示本机倒计时");
        int attempts = 0;
        using var cancel = new CancellationTokenSource();
        var local = new LocalEndpoint("模拟发现", _ => { });
        var retry = local.Run(_ => { attempts++; throw new SocketException((int)SocketError.AddressAlreadyInUse); }, cancel.Token);
        await Until(() => local.Status.Issue != "");
        cancel.Cancel();
        await retry.WaitAsync(TimeSpan.FromSeconds(1));
        Check(attempts == 1 && local.Status == new EndpointStatus(), "退出会立即取消本机重试，关闭后无额外尝试");
        await UdpListenerCase();
    }
    static async Task UdpListenerCase()
    {
        using var existing = new UdpClient(AddressFamily.InterNetwork) { ExclusiveAddressUse = true };
        existing.Client.Bind(new IPEndPoint(IPAddress.Loopback, 0));
        var address = (IPEndPoint)existing.Client.LocalEndPoint!;
        var notes = new System.Collections.Concurrent.ConcurrentQueue<string>();
        var service = new LocalEndpoint("回环发现", notes.Enqueue);
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        async Task Bind(Action ready)
        {
            using var udp = new UdpClient(address);
            ready();
            await udp.ReceiveAsync(stop.Token);
        }
        var run = service.Run(Bind, stop.Token);
        try
        {
            await Until(() => service.Status.Issue != "");
            Check(!service.Status.Ready && notes.Count == 1 && notes.First().Contains("自动重试"), "UDP 回环端口冲突只记录一次，等待重新绑定");
            existing.Close();
            await Until(() => service.Status.Ready && notes.Count >= 2, 5500);
            Check(service.Status.Issue == "" && notes.Count == 2 && notes.Last().Contains("已恢复"), "原 UDP 端口释放后重新绑定，记录恢复");
        }
        finally { stop.Cancel(); await run.WaitAsync(TimeSpan.FromSeconds(2)); }
        using var released = new UdpClient(address);
        Check(!service.Status.Ready && released.Client.LocalEndPoint!.Equals(address), "取消等待中的 UDP 接收后释放所有权，无广播或数据包");
    }
}
