#if BOTHEAD_VERSION_PAIR
// Compiled twice by tools/Test-VersionPair.ps1 against two independently
// built assemblies. Both endpoints exercise the real binary wire protocol.
// No Studio.Start(), native client, physical capture or input is used.
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using BotHead;
using static BotHead.Util;

internal static class VersionPair
{
    sealed class NoInput : IDesktop
    {
        public void Verify() => throw new InvalidOperationException("No physical desktop in this test");
        public void Send(Stroke e) => throw new InvalidOperationException("No input in this test");
    }
    static async Task Wait(Func<bool> done, string step)
    {
        using var ts = new CancellationTokenSource(18500);
        while (!done())
        {
            if (ts.IsCancellationRequested)
                throw new TimeoutException(step);
            await Task.Delay(35);
        }
    }
    static byte[] Sample(int color)
    {
        var data = new byte[8 * 4 * 3];
        for (int i = 0; i < data.Length; i++)
            data[i] = (byte)(color + i);
        var image = BitmapSource.Create(8, 4, 96, 96, PixelFormats.Rgb24, null, data, 24);
        var wire = new PngBitmapEncoder();
        wire.Frames.Add(BitmapFrame.Create(image));
        using var s = new MemoryStream();
        wire.Save(s);
        return s.ToArray();
    }
    static int PortNumber()
    {
        using var service = new TcpListener(IPAddress.Loopback, 0);
        service.Start();
        return ((IPEndPoint)service.LocalEndpoint).Port;
    }
    public static async Task Main(string[] args)
    {
        Require(args.Length == 5 && args[0] is "red" or "blue" &&
            args[1] is "1" or "2" or "3" or "4" && args[2] == BotHead.Util.Version &&
            args[3] is "0.3.1" or "0.3.2" && Guid.TryParseExact(args[4], "N", out _), "bad runner arguments");
        string root = Path.Combine(AppContext.BaseDirectory, "..", "..", "wire-" + args[4]);
        root = Path.GetFullPath(root);
        Require(Directory.Exists(root) && !File.GetAttributes(root).HasFlag(FileAttributes.ReparsePoint), "test root missing");
        string side = args[0], other = side == "red" ? "blue" : "red";
        int stage = int.Parse(args[1]);
        bool listen = (side == "red") == (stage % 2 == 1), initial = stage == 1;
        string Mark(string who, string key) => Path.Combine(root, $"{who}-{stage}-{key}");
        void Publish(string key, string value = "ok")
        {
            string file = Mark(side, key);
            File.WriteAllText(file + ".tmp", value);
            File.Move(file + ".tmp", file);
        }
        async Task Sync(string key)
        {
            Publish(key);
            await Wait(() => File.Exists(Mark(other, key)), key);
        }
        var pixels = Sample(side == "red" ? 37 : 95);
        var expected = Sample(side == "red" ? 95 : 37);
        int port = PortNumber(), submits = 0, frames = 0, unauthorized = 0, launched = 0;
        using var studio = new Studio(Path.Combine(root, side), port, new NoInput());
        var local = studio.Identity.Key;
        if (initial)
            studio.Store.Change(s => s.Alias = "兼容测试 " + side);
        Publish("key", local);
        await Wait(() => File.Exists(Mark(other, "key")), "machine keys");
        string remote = File.ReadAllText(Mark(other, "key"));
        Require(remote.Length == local.Length && remote != local && remote.All(Uri.IsHexDigit), "unexpected test identity");
        Require(initial ? studio.Store.Find(remote) == null : studio.Store.Find(remote)?.Grant is { Jobs: true, View: true, Control: false },
            "upgrade did not retain the peer and grants");
        var queue = studio.Queue;
        queue.NativeWriter = _ => false;
        queue.ExternalWork = () => false;
        queue.Launch = j =>
        {
            Interlocked.Increment(ref launched);
            queue.Update(j.Id, x => x with
            {
                State = "running", Started = Now, Turn = Guid.NewGuid().ToString(),
                Thread = x.Thread == "" ? Guid.NewGuid().ToString() : x.Thread,
                Reason = "模拟执行中"
            });
            return Task.CompletedTask;
        };
        var network = studio.Network;
        network.Confirm = review => Task.FromResult<Access?>(
            initial && review.Key == remote && IPAddress.IsLoopback(IPAddress.Parse(review.Ip)) ? new(true, true) : null);
        var actual = network.Handle;
        network.Handle = async (l, op, packet) =>
        {
            Require(l.Peer.Id == remote, "unpaired peer");
            if (op == "frame")
            {
                Require(l.Peer.Grant.View && !l.Peer.Grant.Control, "unexpected viewing scope");
                int n = Interlocked.Increment(ref frames);
                bool window = n > 2;
                Require(packet["hwnd"]!.GetValue<long>() == (window ? 719 : 0) && packet.Num("pid") == (window ? 71 : 0),
                    "crossed preview scope");
                var frame = new Frame(pixels, 8, 4, Now, window ? 719 : 0, window ? 71 : 0,
                    Caption: window ? "合成单窗" : null);
#if BOTHEAD_DISPLAY_LAYOUT
                if (!window)
                    frame = frame with { Displays = [new(0,0,4,4,true), new(4,0,4,4)] };
#endif
                return frame.ForReader(packet.Str("known"));
            }
            if (op is not ("status" or "submit" or "withdraw" or "query" or "checkFiles"))
            {
                Interlocked.Increment(ref unauthorized);
                throw new InvalidDataException("unexpected command");
            }
            if (op == "submit")
                Interlocked.Increment(ref submits);
            return await actual(l, op, packet);
        };
        network.Start(!listen);
        if (listen)
        {
            await Wait(() => network.Listening, "local listener");
            if (initial)
                network.PairMode(true);
            Publish("port", port.ToString());
        }
        else
        {
            await Wait(() => File.Exists(Mark(other, "port")), "port number");
            int destination = int.Parse(File.ReadAllText(Mark(other, "port")));
            await network.Join(IPAddress.Loopback, remote, initial, destination);
        }
        await Wait(() => studio.IsFresh(remote), "fresh status");
        var link = network.Get(remote)!;
        var d = studio.Remote[remote];
        Require(network.Online.Length == 1 && d.Build == args[3] && d.Allowed is { Jobs: true, View: true, Control: false } &&
            d.Projects.Contains("lab") && d.Controller == "" && d.Name == "兼容测试 " + other, "incompatible remote status");
        foreach (var target in new[] { new ViewTarget(0, 0, "合成桌面"), new ViewTarget(719, 71, "合成单窗") })
        {
            var first = await LiveFrames.Get(link, target, 800, 0, 0);
            var second = await LiveFrames.Get(link, target, 800, 0, 0);
            Require(first.Digest == Hash(expected) && first.TransferBytes > 0 && second.TransferBytes == 0 &&
                first.Image == second.Image && first.Width == 8 && first.Height == 4 &&
                (target.Hwnd == 0 ? second.Caption == null : second.Caption == "合成单窗"), "frame replay or source mismatch");
#if BOTHEAD_DISPLAY_LAYOUT
            Require(target.Hwnd != 0 || args[3] == "0.3.1" ? second.Displays == null : second.Displays is { Length: 2 },
                "unexpected monitor information");
#endif
        }
        string Key(int n) => "peer-test-" + n;
        string Slot(string who, int n) => WorkQueue.RequestId(who, Key(n));
        Ticket Work(string source, string id, int n)
        {
            string body = "兼容检查 · " + source + " · " + n;
            byte[] bytes = Utf(body);
            return new(Key(n), "lab", "清单校对", body, Mode: "persistent", Parent: n == 1 ? "" : Slot(id, n - 1),
                Files: [new("合成清单.txt", Hash(bytes), bytes)]);
        }
        if (!initial)
        {
            var earlier = await studio.Dispatch(remote, Work(side, local, stage - 1));
            Require(earlier.State == "done" && earlier.Id == Slot(local, stage - 1) &&
                earlier.Thread == studio.Store.Read(s => s.Sent[Slot(local, 1)].Snapshot!.Thread), "lost thread on reload");
            var manifest = (await link.Call("checkFiles", new { id = earlier.Id })).As<FileCheck>();
            Require(manifest.IsFor(earlier) && manifest.Verified == 1, "old attachment changed after upgrade");
            var withdrawn = await studio.ReadJob(link, WorkQueue.RequestId(local, "withdraw-" + (stage - 1)));
            Require(withdrawn.State == "cancelled", "withdrawn job revived on restart");
        }
        var ticket = Work(side, local, stage);
        var submissions = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => studio.Dispatch(remote, ticket)));
        var id = Slot(local, stage);
        Require(submissions.All(j => j.Id == id && j.Digest == WorkQueue.Digest(ticket) && j.State == "queued"),
            "receipt collision");
        await Sync("received");
        var received = queue.Get(remote, Slot(remote, stage));
        Require(received.Request.Files is [{ Body.Length: 0 }] && received.Request.Goal == Work(other, remote, stage).Goal &&
            File.ReadAllText(Path.Combine(received.Root, ".bothead-files", received.Id, "合成清单.txt")) == received.Request.Goal,
            "attachment delivery");
        queue.Tick();
        await Wait(() => studio.Store.FindJob(received.Id)?.State == "running", "simulated turn start");
        await Sync("started");
        var running = await studio.ReadJob(link, id);
        Require(running.State == "running" && running.Thread != "" && running.Turn != "" &&
            (initial || running.Thread == studio.Store.Read(s => s.Sent[Slot(local, 1)].Snapshot!.Thread)),
            "wrong thread after resume");
        var cancel = new Ticket("withdraw-" + stage, "lab", "另一项", "此项等待撤回");
        var pending = await studio.Dispatch(remote, cancel);
        await Sync("queued");
        queue.Tick();
        await Sync("blocked");
        var blocked = await studio.ReadJob(link, pending.Id);
        Require(blocked.State == "queued" && blocked.BlockedBy == id &&
            (await studio.ReadJob(link, pending.Id, true)).State == "cancelled", "exclusive queue or withdrawal");
        await Sync("withdrawn");
        queue.Update(received.Id, x => x with { State = "done", Reason = "模拟执行已结束" });
        queue.Tick();
        await Sync("done");
        var replay = await studio.Dispatch(remote, ticket);
        Require(replay.State == "done" && replay.Thread == running.Thread && replay.Turn == running.Turn, "replayed native work");
        Require(submits == 2 && launched == 1 && frames == 4 && unauthorized == 0 &&
            studio.Store.Read(s => s.Jobs.Count == stage * 2 && s.Sent.Count == stage * 2 && s.Friends.Count == 1),
            "unexpected requests or duplicates");
        await Sync("checked");
        Console.WriteLine(JsonSerializer.Serialize(new
        {
            stage, side, listen, version = BotHead.Util.Version, paired = initial, submits, launched, frames,
            unauthorized, resumed = !initial, withdrew = true, stored = stage * 2, sameThread = true,
            sent = Hash(Utf(replay.Id + replay.Thread + replay.Turn)), received = Hash(Utf(received.Id +
                queue.Get(remote, received.Id).Thread + queue.Get(remote, received.Id).Turn))
        }));
    }
}
#endif
