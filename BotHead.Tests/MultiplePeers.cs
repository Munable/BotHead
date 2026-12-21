using System.Net;
using System.Text.Json.Nodes;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using BotHead;
using static BotHead.Util;

internal static partial class Tests
{
    // Three independent TLS identities on loopback. Pixel sources and input
    // are synthetic, so this never captures or controls a real desktop.
    static async Task MultiplePeers(string temp)
    {
        var a = new Store(Path.Combine(temp, "multi-a"));
        var b = new Store(Path.Combine(temp, "multi-b"));
        var c = new Store(Path.Combine(temp, "multi-c"));
        using var ka = new Identity(a.Root);
        using var kb = new Identity(b.Root);
        using var kc = new Identity(c.Root);
        int portB = Free(), portC = Free();
        while (portC == portB)
            portC = Free();
        using var na = new Network(a, ka, Free(), true);
        using var nb = new Network(b, kb, portB, true);
        using var nc = new Network(c, kc, portC, true);
        na.Confirm = nb.Confirm = nc.Confirm = _ => Task.FromResult<Access?>(new(true, true, true));
        var screens = new[] { new FakeDesktop(), new FakeDesktop() };
        var leases = screens.Select(d => new Control(d, new())).ToArray();
        int[] counters = [0, 0];
        static byte[] Sample(int index, int seq)
        {
            var source = BitmapSource.Create(1, 1, 96, 96, PixelFormats.Rgb24, null, new byte[] { (byte)(index * 128), (byte)seq, 1 }, 3);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(source));
            using var output = new MemoryStream();
            encoder.Save(output);
            return output.ToArray();
        }
        void Host(Network network, int index)
        {
            var lease = leases[index];
            network.Closed += l => lease.Release(l.Session);
            network.Handle = (l, op, data) =>
            {
                object reply;
                if (op == "frame")
                {
                    int seq = Interlocked.Increment(ref counters[index]);
                    reply = new Frame(Sample(index, seq), 1, 1, Now, data["hwnd"]!.GetValue<long>(), data.Num("pid"));
                }
                else if (op == "testAcquire")
                    reply = new
                    {
                        token = lease.Acquire(l.Session, l.Peer.Name, l.Peer.Grant.Control, () => false)
                    };
                else if (op == "testInput")
                {
                    lease.Input(l.Session, data.Str("token"), 1, [new("down", Code: 119)]);
                    reply = new
                    {
                        ok = true
                    };
                }
                else
                    throw new InvalidOperationException();
                return Task.FromResult(reply);
            };
            network.Start();
            network.PairMode(true);
        }
        Host(nb, 0);
        Host(nc, 1);
        await Task.Delay(180);
        await na.Join(IPAddress.Loopback, kb.Key, true, portB);
        await na.Join(IPAddress.Loopback, kc.Key, true, portC);
        await Until(() => na.Online.Length == 2 && nb.Online.Length == 1 && nc.Online.Length == 1);
        var left = na.Get(kb.Key)!;
        var right = na.Get(kc.Key)!;
        var target = new ViewTarget(0, 0, "desktop");
        Task<LiveFrames.Sample> Grab(Link l, int limit = 0) => LiveFrames.Get(l, target, 800, limit, 0);
        var pair = await Task.WhenAll(Grab(left), Grab(right));
        Check(pair[0].Digest != pair[1].Digest && pair.All(f => f.Image.IsFrozen), "三节点回环模拟 · 相同范围与尺寸的两台设备图像独立");
        var duplicate = await Grab(left, 4500);
        Check(ReferenceEquals(pair[0], duplicate) && counters[0] == 1, "三节点回环模拟 · 同一连接小屏和卡片共享解码");
        var window = new ViewTarget(46702, 33, "测试单窗");
        Task<LiveFrames.Sample> Pick(ViewTarget view, int size, int reuse, long rev = 4) => LiveFrames.Get(left, view, size, reuse, rev);
        int original = counters[0];
        var bigTask = Pick(window, 1920, 0);
        var smallTask = Pick(window, 640, 1750);
        var large = await bigTask;
        var pin = await smallTask;
        var mini = await Pick(window, 800, 1750);
        var stats = left.Windows.Read();
        Check(large == pin && ReferenceEquals(large, mini) && ReferenceEquals(bigTask, smallTask) &&
            counters[0] == original + 1 && stats.Frames == 1 && stats.WiderRequests == 2 && stats.SharedRequests == 2,
            "同一来源的大图、小图和置顶预览共用一次采集解码，沿用原始时间");
        var sharper = await Pick(window, 2048, 1750);
        var fresh = await Pick(window, 640, 0);
        Check(sharper != large && fresh != large && fresh != sharper && counters[0] == original + 3,
            "提高分辨率和明确要求新帧时不能沿用早先的画面");
        var otherApp = await Pick(window with
        {
            Process = 34
        }, 640, 1750);
        var secondWindow = await Pick(window with
        {
            Hwnd = 46703
        }, 640, 1750);
        var nextGrant = await Pick(window, 640, 1750, 5);
        Check(counters[0] == original + 6 && new[] { fresh, otherApp, secondWindow, nextGrant }.Select(s => s.Digest).Distinct().Count() == 4,
            "窗口句柄、进程或权限版本不同不能借用大图或相同尺寸的画面");
        LiveFrames.Clear(left);
        var afterClear = await Pick(window, 420, 1750, 5);
        Check(counters[0] == original + 7 && !ReferenceEquals(nextGrant, afterClear), "收到停止共享通知后立即丢弃跨分辨率缓存");
        await Task.Delay(42);
        var stale = await Pick(window, 410, 13, 5);
        Check(counters[0] == original + 8 && stale.Digest != afterClear.Digest, "超过当前预览的可复用间隔后重新采集");
        string token = (await left.Call("testAcquire")).Str("token");
        await left.Call("testInput", new
        {
            token
        });
        var continued = await Grab(right);
        Check(continued.Digest != pair[1].Digest && leases[0].Busy && !leases[1].Busy &&
            screens[0].Events.Count == 1 && screens[1].Events.Count == 0, "三节点回环模拟 · 接管一路不影响另一路");
        try
        {
            await right.Call("testInput", new
            {
                token
            });
            throw new Exception("session crossover");
        }
        catch (InvalidOperationException) { Check(screens[1].Events.Count == 0, "三节点回环模拟 · 错机租约无法产生输入"); }
        left.Dispose();
        await Until(() => !leases[0].Busy && na.Online.Length == 1);
        var after = await Grab(right);
        Check(screens[0].Events.Last().Kind == "up" && after.Digest != continued.Digest && right.Live, "三节点回环模拟 · 一路断开释放按键，另一路继续更新");
    }
}
