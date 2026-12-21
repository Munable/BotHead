using System.Diagnostics;
using System.Net;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using BotHead;
using static BotHead.Util;

internal static partial class Tests
{
    // No screen or input adapters are instantiated. Both test senders can
    // connect only over loopback, and have no handler except synthetic frames.
    sealed class TwoSources : IDisposable
    {
        readonly Identity ka, kb, kc;
        readonly Network viewer, left, right;
        readonly int lb, lc;
        Link second = null!;
        public TwoSources(string folder, Func<int, string, Frame> next)
        {
            var a = new Store(Path.Combine(folder, "reader"));
            var b = new Store(Path.Combine(folder, "left"));
            var c = new Store(Path.Combine(folder, "right"));
            ka = new Identity(a.Root);
            kb = new Identity(b.Root);
            kc = new Identity(c.Root);
            lb = Free();
            lc = Free();
            while (lb == lc)
                lc = Free();
            viewer = new Network(a, ka, Free(), true);
            left = new Network(b, kb, lb, true);
            right = new Network(c, kc, lc, true);
            viewer.Confirm = left.Confirm = right.Confirm = _ => Task.FromResult<Access?>(new Access(View: true));
            viewer.Closed += LiveFrames.Clear;
            void Start(Network host, int index)
            {
                host.Handle = (link, op, payload) =>
                {
                    Require(op == "frame" && payload.Num("width") == 800 && link.Peer.Grant.View, "只提供合成画面");
                    return Task.FromResult<object>(next(index, payload.Str("known")));
                };
                host.PairMode(true);
                host.Start();
            }
            Start(left, 0);
            Start(right, 1);
        }
        public async Task Open()
        {
            await Task.Delay(150);
            await viewer.Join(IPAddress.Loopback, kb.Key, true, lb);
            await viewer.Join(IPAddress.Loopback, kc.Key, true, lc);
            await Until(() => viewer.Online.Length == 2 && left.Online.Length == 1 && right.Online.Length == 1);
            second = viewer.Get(kc.Key)!;
        }
        public async Task Reconnect()
        {
            var old = viewer.Get(kb.Key)!;
            old.Dispose();
            await Until(() => left.Online.Length == 0 && viewer.Get(kb.Key) == null);
            await viewer.Join(IPAddress.Loopback, kb.Key, false, lb);
            await Until(() => left.Online.Length == 1 && viewer.Get(kb.Key) != null);
            Require(viewer.Get(kb.Key)!.Session != old.Session && viewer.Get(kc.Key) == second && second.Live, "重连影响另一视图");
        }
        public Task<LiveFrames.Sample> Fetch(int lane, ViewTarget target) =>
            LiveFrames.Get(lane == 0 ? viewer.Get(kb.Key)! : second, target, 800, 0, 0);
        public void Dispose()
        {
            viewer.Dispose();
            left.Dispose();
            right.Dispose();
            ka.Dispose();
            kb.Dispose();
            kc.Dispose();
        }
    }
    static async Task PreviewEndurance(int duration, bool loopback)
    {
        var folder = Path.GetFullPath(Path.Combine("artifacts", "endurance", "test-" + Id()[..10]));
        Directory.CreateDirectory(folder);
        string log = Path.Combine(folder, "progress.jsonl");
        string kind = loopback ? "synthetic-loopback" : "synthetic-memory";
        Console.WriteLine(kind + " · " + duration + " s · " + log);
        using var current = Process.GetCurrentProcess();
        void Step(string state) => File.AppendAllText(Path.Combine(folder, "stages.log"), DateTimeOffset.UtcNow.ToString("o") + " " + state + Environment.NewLine);
        Step("synthetic-images");
        var pixels = new[] { MakeSamples(false), MakeSamples(true) };
        var hashes = pixels.Select(samples => samples.Select(Hash).ToArray()).ToArray();
        int[] requests = new int[2];
        Frame Next(int index, string known)
        {
            int serial = Interlocked.Increment(ref requests[index]) - 1;
            int i = (index == 0 ? serial / 5 : serial) % pixels[index].Length;
            return new Frame(pixels[index][i], 800, 450, Now, 0, 0).ForReader(known);
        }
        Step(kind);
        using var tls = loopback ? new TwoSources(folder, Next) : null;
        if (tls != null)
            await tls.Open();
        var target = new ViewTarget(0, 0, "synthetic");
        var prior = new LiveFrames.Sample?[2];
        Task<LiveFrames.Sample> Get(int lane)
        {
            if (tls != null)
                return tls.Fetch(lane, target);
            // Also runnable in a constrained project process with no certificate,
            // socket or external device. Use the same frame format and decoder.
            return Task.Run(() =>
            {
                long start = Stopwatch.GetTimestamp();
                byte[] packet = JsonSerializer.SerializeToUtf8Bytes(Next(lane, prior[lane]?.Digest ?? ""), Json);
                var frame = JsonSerializer.Deserialize<Frame>(packet, Json)!;
                var result = LiveFrames.DecodeSample(frame, target, prior[lane], start);
                prior[lane] = result;
                return result;
            });
        }
        Step("render");
        int renders = 0, omitted = 0, reconnects = 0, errors = 0;
        int late = 0;
        long bytes = 0, worst = 0;
        var times = new List<long>();
        long Pos(double q) => times.Count == 0 ? 0 : times.Order().ElementAt((int)Math.Ceiling(times.Count * q) - 1);
        var started = DateTimeOffset.UtcNow;
        double initialCpu = current.TotalProcessorTime.TotalMilliseconds;
        var clock = Stopwatch.StartNew();
        string Progress(bool final = false)
        {
            current.Refresh();
            string line = JsonSerializer.Serialize(new
            {
                utc = DateTimeOffset.UtcNow,
                started,
                elapsedMs = clock.ElapsedMilliseconds,
                targetSec = duration,
                final,
                kind,
                renders,
                frames = requests.Sum(),
                left = requests[0],
                right = requests[1],
                omitted,
                bytes,
                reconnects = tls == null ? 0 : reconnects,
                resetCount = reconnects,
                errors,
                late,
                p50 = Pos(.5),
                p95 = Pos(.95),
                maxMs = worst,
                memoryMiB = current.PrivateMemorySize64 / (1024 * 1024),
                handles = current.HandleCount,
                cpuMs = (long)(current.TotalProcessorTime.TotalMilliseconds - initialCpu)
            }, Json);
            File.AppendAllText(log, line + Environment.NewLine);
            return line;
        }
        var period = duration < 90 ? 220L : 1250L;
        long due = 0, span = duration * 1000L, logDue = 0;
        long rotate = Math.Clamp(span / 3, 1800L, 600000L), nextRotate = rotate;
        await OnSta(async () =>
        {
            var output = new RenderTargetBitmap(640, 180, 96, 96, PixelFormats.Pbgra32);
            var window = new DrawingVisual();
            var check = new byte[4];
            long aTime = 0, bTime = 0;
            while (clock.ElapsedMilliseconds < span)
            {
                if (clock.ElapsedMilliseconds >= nextRotate)
                {
                    if (tls != null)
                        await tls.Reconnect();
                    else
                        prior[0] = null;
                    reconnects++;
                    nextRotate += rotate;
                }
                try
                {
                    var frames = await Task.WhenAll(Get(0), Get(1));
                    Require(frames[0].Captured > aTime && frames[1].Captured > bTime, "采样时间未推进");
                    aTime = frames[0].Captured;
                    bTime = frames[1].Captured;
                    for (int i = 0; i < 2; i++)
                    {
                        var frame = frames[i];
                        int seq = requests[i] - 1;
                        int n = (i == 0 ? seq / 5 : seq) % pixels[i].Length;
                        Require(frame.Digest == hashes[i][n] && frame.Image.IsFrozen &&
                            frame.Image.PixelWidth == 800 && frame.Image.PixelHeight == 450, "图像内容、尺寸或来源错误");
                        if (frame.TransferBytes == 0)
                            omitted++;
                        bytes += frame.TransferBytes;
                        times.Add(frame.Latency);
                        worst = Math.Max(worst, frame.Latency);
                    }
                    using (var drawing = window.RenderOpen())
                    {
                        drawing.DrawImage(frames[0].Image, new Rect(0, 0, 320, 180));
                        drawing.DrawImage(frames[1].Image, new Rect(320, 0, 320, 180));
                    }
                    output.Render(window);
                    output.CopyPixels(new Int32Rect(8, 8, 1, 1), check, 4, 0);
                    Require(check[1] > check[2] + 70 && check[3] == 255, "左侧图像校验失败");
                    output.CopyPixels(new Int32Rect(328, 8, 1, 1), check, 4, 0);
                    Require(check[2] > check[1] + 70 && check[3] == 255, "右侧图像校验失败");
                    renders++;
                }
                catch
                {
                    errors++;
                    Progress();
                    throw;
                }
                if (clock.ElapsedMilliseconds >= logDue)
                {
                    Progress();
                    logDue = clock.ElapsedMilliseconds + 60000;
                }
                due += period;
                if (clock.ElapsedMilliseconds > due)
                {
                    late++;
                    due = clock.ElapsedMilliseconds + period;
                }
                var delay = Math.Min(due, span) - clock.ElapsedMilliseconds;
                if (delay > 0)
                    await Task.Delay((int)delay);
            }
        });
        string last = Progress(true);
        Console.WriteLine(last);
        Require(errors == 0 && requests[0] == renders && requests[1] == renders && renders >= span / period * .95 &&
            reconnects > 0 && omitted > 0 && clock.ElapsedMilliseconds + 10 >= span, "预览覆盖率不足，请核对进程或休眠");
        Atomic(Path.Combine(folder, "complete.json"), Utf(last));
    }

    static Task OnSta(Func<Task> work)
    {
        var result = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            var dispatcher = System.Windows.Threading.Dispatcher.CurrentDispatcher;
            dispatcher.InvokeAsync(async () =>
            {
                try
                {
                    await work();
                    result.TrySetResult();
                }
                catch (Exception ex) { result.TrySetException(ex); }
                finally { dispatcher.InvokeShutdown(); }
            });
            System.Windows.Threading.Dispatcher.Run();
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return result.Task;
    }

    static byte[][] MakeSamples(bool red)
    {
        var images = new List<byte[]>();
        for (int i = 0; i < 12; i++)
        {
            byte[] data = new byte[800 * 450 * 3];
            for (int y = 0; y < 450; y++)
                for (int x = 0; x < 800; x++)
                {
                    int p = (y * 800 + x) * 3;
                    int variation = (x / 8 + y / 6) % 48;
                    bool marker = x > 55 && (x - 55) / 57 == i;
                    data[p] = (byte)((red ? 180 : 25) + variation);
                    data[p + 1] = (byte)((red ? 35 : 164) + variation);
                    data[p + 2] = (byte)(marker ? 230 : 80 + variation);
                }
            var source = BitmapSource.Create(800, 450, 96, 96, PixelFormats.Rgb24, null, data, 800 * 3);
            var encoder = new JpegBitmapEncoder { QualityLevel = 72 };
            encoder.Frames.Add(BitmapFrame.Create(source));
            using var dest = new MemoryStream();
            encoder.Save(dest);
            images.Add(dest.ToArray());
        }
        return images.ToArray();
    }
}
