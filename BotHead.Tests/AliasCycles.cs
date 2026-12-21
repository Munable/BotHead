using BotHead;
using System.Net;
using System.Diagnostics;
using static BotHead.Util;

internal static partial class Tests
{
    // Two independent loopback identities. No Studio, native client, user
    // project or screen is involved. Each name has exactly one publisher.
    static async Task AliasCycles(string root, int cycles)
    {
        Require(cycles is >= 4 and <= 4000, "别名测试轮数无效");
        var first = new Store(Path.Combine(root, "alias-client"));
        var second = new Store(Path.Combine(root, "alias-server"));
        first.Change(s => s.Alias = "收件台");
        second.Change(s => s.Alias = "工作站");
        using var caller = new Identity(first.Root);
        using var receiver = new Identity(second.Root);
        int port = Free();
        using var client = new Network(first, caller, Free(), true);
        using var server = new Network(second, receiver, port, true);
        client.Confirm = server.Confirm = _ => Task.FromResult<Access?>(new(true, true));
        server.PairMode(true);
        server.Start();
        await Task.Delay(160);
        await client.Join(IPAddress.Loopback, receiver.Key, true, port);
        await Until(() => client.Get(receiver.Key) != null && server.Get(caller.Key) != null);
        var link = client.Get(receiver.Key)!;
        var original = link.Peer;
        int duplicate = 0, reconnect = 0, verified = 0;
        void Publish(Link destination, string name) =>
            client.RefreshAlias(destination, Candidate(receiver.Key, name) with { MachineName = Machine });
        var timer = Stopwatch.StartNew();
        int batch = Math.Min(32, cycles);
        for (int offset = 0; offset < cycles; offset += batch)
        {
            if (offset > 0 && offset % (batch * 2) == 0)
            {
                var old = link;
                old.Dispose();
                await Until(() => client.Get(receiver.Key) == null && server.Get(caller.Key) == null);
                await client.Reconnect(receiver.Key, IPAddress.Loopback, port);
                await Until(() => client.Get(receiver.Key) != null && server.Get(caller.Key) != null);
                link = client.Get(receiver.Key)!;
                Publish(old, "断线前的名字");
                Require(link.Session != old.Session && first.Find(receiver.Key) == link.Peer &&
                    link.Peer.Name == second.Read(s => s.Alias), "迟到的改名覆盖重连会话");
                reconnect++;
            }
            int end = Math.Min(cycles, offset + batch);
            using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            int expected = offset, observed = offset;
            var reader = Task.Factory.StartNew(() =>
            {
                try
                {
                    for (int i = offset; i < end; i++)
                    {
                        string name = "工作台-" + i;
                        Volatile.Write(ref expected, i + 1);
                        while (first.Find(receiver.Key)?.Name != name)
                        {
                            stop.Token.ThrowIfCancellationRequested();
                            Thread.Yield();
                        }
                        Require(client.Named(name) == link && link.Peer == original with { Name = name },
                            "选择设备时的名称、授权、地址或连接不一致");
                        Volatile.Write(ref observed, i + 1);
                    }
                }
                catch { stop.Cancel(); throw; }
            }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
            try
            {
                for (int i = offset; i < end; i++)
                {
                    while (Volatile.Read(ref expected) != i + 1)
                    {
                        stop.Token.ThrowIfCancellationRequested();
                        Thread.Yield();
                    }
                    Publish(link, "工作台-" + i);
                    while (Volatile.Read(ref observed) != i + 1)
                    {
                        stop.Token.ThrowIfCancellationRequested();
                        Thread.Yield();
                    }
                    verified++;
                }
            }
            finally
            {
                stop.Cancel();
                await reader;
            }
            string current = "工作台-" + (end - 1);
            second.Change(s => s.Alias = "第二路握手-" + end);
            await client.Join(IPAddress.Loopback, receiver.Key, false, port);
            Require(client.Named(current) == link && link.Peer == first.Find(receiver.Key) &&
                new Store(first.Root).Find(receiver.Key) == link.Peer, "重复连接写入名称或破坏连接");
            duplicate++;
        }
        Console.WriteLine($"Alias changes {verified}, duplicate connections {duplicate}, reconnects {reconnect}, elapsed {timer.ElapsedMilliseconds} ms");
        Check(verified == cycles && duplicate > 0, "台账公布新别名即可按名选择同一会话，重复握手不会改名");
    }
}
