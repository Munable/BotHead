using BotHead;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using static BotHead.Util;

internal static partial class Tests
{
    // Capture only known windows created by this test process. Validate
    // their colors in memory, persist only measurements, never the pixels.
    static void Sources(int count, string output)
    {
        Require(count is >= 6 and <= 600, "统计每组 6 至 600 次");
        Exception? error = null;
        var thread = new Thread(() =>
        {
            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            app.Resources = new ResourceDictionary { Source = new Uri("/BotHead;component/Theme.xaml", UriKind.Relative) };
            Dispatcher.CurrentDispatcher.BeginInvoke(async () =>
            {
                try
                {
                    await SourceExercise(count, output);
                }
                catch (Exception ex) { error = ex; }
                finally { app.Shutdown(); }
            });
            app.Run();
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (error != null)
            throw error;
    }

    static async Task SourceExercise(int count, string output)
    {
        Directory.CreateDirectory(output);
        string log = Path.Combine(output, "measure.jsonl");
        Require(!File.Exists(log), "该测量已存在");
        using var current = Process.GetCurrentProcess();
        var windows = new Window[3];
        var bars = new Border[2];
        var tags = new TextBlock[2];
        var stamps = new long[3];
        var originalWidths = new int[2];
        var desktop = SystemParameters.WorkArea;
        long start = Environment.TickCount64;
        for (int k = 0; k < 2; k++)
        {
            var area = new Grid();
            var lane = new Border { Background = Ui.Brush(k == 0 ? "#37BF9D" : "#9368DC"), CornerRadius = new(8), Margin = new(18, 65, 18, 45) };
            var title = Ui.Text("BotHead     /     窗口采集测试   " + (k == 0 ? "A" : "B"), 18, "Ink", true);
            title.Margin = new(19, 16, 14, 0);
            title.VerticalAlignment = VerticalAlignment.Top;
            area.Children.Add(lane);
            area.Children.Add(title);
            var bar = bars[k] = new Border
            {
                Width = 24,
                Height = 14,
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Bottom,
                Background = lane.Background,
                CornerRadius = new(3),
                Margin = new(18, 0, 0, 16)
            };
            area.Children.Add(bar);
            var tag = tags[k] = Ui.Text("", 12, "Sub");
            tag.HorizontalAlignment = HorizontalAlignment.Right;
            tag.VerticalAlignment = VerticalAlignment.Bottom;
            tag.Margin = new(0, 0, 20, 14);
            area.Children.Add(tag);
            var w = windows[k] = new Window
            {
                Title = "BotHead · 仅测试此窗口 " + (k == 0 ? "A" : "B"),
                Content = area,
                ShowActivated = false,
                Background = Ui.Brush("Back"),
                Width = 480,
                Height = 285,
                Left = desktop.Left + 30 + k * 148,
                Top = desktop.Top + 32 + k * 124
            };
            w.Show();
            stamps[k] = new WindowInteropHelper(w).Handle;
            Require(stamps[k] != 0 && stamps[0] != (k == 1 ? stamps[1] : -1), "测试窗口编号无效");
        }
        int ticks = 0;
        var paint = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(65) };
        paint.Tick += (_, _) =>
        {
            ticks++;
            for (int i = 0; i < 2; i++)
            {
                bars[i].Width = 20 + (ticks * 6 + i * 25) % 258;
                tags[i].Text = "自测画面    " + ticks.ToString("D4");
            }
        };
        paint.Start();
        using var feed = new Pictures();
        int all = 0, wrong = 0, failures = 0, focused = 0;
        async Task<BotHead.Frame> Grab(int index)
        {
            var w = windows[index];
            long id = new WindowInteropHelper(w).Handle;
            Require(id == stamps[index] && id != 0, "仅允许测试进程创建的窗口");
            var sample = await Task.Run(() => feed.Grab(id, current.Id, 800));
            Require(sample.Window == id && sample.Pid == current.Id, "单窗口来源改变");
            Require(sample.Caption == w.Title && sample.ForReader(Hash(sample.Jpeg)).Caption == w.Title, "窗口帧没有携带当前标题");
            return sample;
        }
        async Task Series(string name, int n, int gap, bool alternating, bool resize = false)
        {
            var samples = new List<double>();
            var ages = new List<long>();
            int oldSize = 0;
            int mismatches = 0, errors = 0, changes = 0;
            int minWidth = int.MaxValue, maxWidth = 0;
            string[] previous = ["", ""];
            current.Refresh();
            long cpu = (long)current.TotalProcessorTime.TotalMilliseconds;
            long allocated = GC.GetTotalAllocatedBytes();
            var timer = Stopwatch.StartNew();
            for (int i = 0; i < n; i++)
            {
                int index = alternating ? i % 2 : 0;
                if (resize)
                {
                    windows[index].Width = 480 + (i / 2 % 2) * 150;
                    windows[index].Height = 285 + (i / 2 % 2) * 65;
                }
                await Task.Delay(gap);
                long at = Stopwatch.GetTimestamp();
                try
                {
                    var sample = await Grab(index);
                    samples.Add(Stopwatch.GetElapsedTime(at).TotalMilliseconds);
                    ages.Add(Now - sample.Captured);
                    if (!resize && name != "still" && name != "restored")
                        originalWidths[index] = sample.W;
                    if (resize && originalWidths[index] > 0 && (sample.W - originalWidths[index] > 80) != (i / 2 % 2 == 1))
                        oldSize++;
                    using var stream = new MemoryStream(sample.Jpeg);
                    using var image = new System.Drawing.Bitmap(stream);
                    var color = image.GetPixel(image.Width / 2, image.Height / 2);
                    if (index == 0 ? color.G - color.R < 55 : color.B - color.G < 60)
                        mismatches++;
                    string digest = Hash(sample.Jpeg);
                    if (previous[index] != "" && digest != previous[index])
                        changes++;
                    previous[index] = digest;
                    minWidth = Math.Min(minWidth, sample.W);
                    maxWidth = Math.Max(maxWidth, sample.W);
                    long foreground = Screen.GetForegroundWindow();
                    if (stamps.Contains(foreground))
                        focused++;
                }
                catch (Exception ex)
                {
                    if (errors == 0)
                        Console.WriteLine(name + " " + ex.GetType().Name + " " + Short(ex.Message, 120));
                    errors++;
                }
            }
            current.Refresh();
            all += n;
            wrong += mismatches;
            failures += errors;
            samples.Sort();
            ages.Sort();
            double P(double p) => samples.Count == 0 ? -1 : Math.Round(samples[(int)Math.Ceiling(samples.Count * p) - 1], 1);
            long Age(double p) => ages.Count == 0 ? -1 : ages[(int)Math.Ceiling(ages.Count * p) - 1];
            var row = new
            {
                name,
                n,
                errors,
                mismatches,
                changes,
                oldSize,
                age50 = Age(.5),
                age95 = Age(.95),
                ageMax = Age(1),
                minWidth,
                maxWidth,
                median = P(.5),
                p95 = P(.95),
                max = P(1),
                durationMs = timer.ElapsedMilliseconds,
                cpuMs = (long)current.TotalProcessorTime.TotalMilliseconds - cpu,
                allocatedMiB = (GC.GetTotalAllocatedBytes() - allocated) / 1048576,
                privateMiB = current.PrivateMemorySize64 / 1048576,
                handles = current.HandleCount,
                gdi = GetGuiResources(current.Handle, 0),
                focused
            };
            var text = JsonSerializer.Serialize(row, Json);
            File.AppendAllText(log, text + Environment.NewLine);
            Console.WriteLine(text);
            if (resize)
                Require(maxWidth - minWidth > 90, "未能观察实际窗口尺寸改变");
        }
        try
        {
            await Task.Delay(490);
            ViewTarget[] OwnWindows() => Screen.Windows().Where(t => t.Process == current.Id && stamps.Contains(t.Hwnd)).ToArray();
            var first = OwnWindows().Single(t => t.Hwnd == stamps[0]);
            Check(first.Title == windows[0].Title && first.ProcessBorn == current.StartTime.ToFileTimeUtc() &&
                ViewerRoute.Recheck(first, OwnWindows()) != null, "实际单窗能核对标题、程序和进程启动时间");
            await Series("warm", 6, 75, false);
            await Series("single", count, 90, false);
            await Series("alternate", count, 90, true);
            if (count >= 30)
            {
                await Series("smooth", 24, PreviewTiming.For(PreviewPace.Smooth, 0).WaitMs, false);
                await Series("dual", 24, PreviewTiming.For(PreviewPace.Smooth, 0).WaitMs, true);
                await Series("normal", 8, PreviewTiming.For(PreviewPace.Normal, 0).WaitMs, false);
            }
            await Series("resize", Math.Min(count, 24), 125, true, true);
            Check(feed.ActiveWindows == 2, "交替采集只保持两个已选窗口");
            var extra = windows[2] = new Window
            {
                Title = "BotHead · 回收检查 C",
                Content = new Border { Background = Ui.Brush("#DD733E") },
                Width = 305,
                Height = 185,
                Left = desktop.Left + 50,
                Top = desktop.Top + 185,
                ShowActivated = false
            };
            extra.Show();
            stamps[2] = new WindowInteropHelper(extra).Handle;
            await Task.Delay(175);
            var third = await Grab(2);
            using (var stream = new MemoryStream(third.Jpeg))
            using (var image = new System.Drawing.Bitmap(stream))
            {
                var color = image.GetPixel(image.Width / 2, image.Height / 2);
                Check(feed.ActiveWindows == 2 && color.R - color.G > 60, "第三个窗口替换最早访问的窗口，来源和缓存数量正确");
            }
            extra.Close();
            await Task.Delay(180);
            bool closed = false;
            try
            {
                await Task.Run(() => feed.Grab(stamps[2], current.Id, 640));
            }
            catch (InvalidOperationException) { closed = true; }
            Check(closed && feed.ActiveWindows == 1, "关闭原窗口后拒绝旧句柄，仍保留另一个窗口");
            paint.Stop();
            await Task.Delay(450);
            await Series("still", Math.Clamp(count, 12, 20), 335, false);
            feed.Cleanup();
            Check(feed.ActiveWindows == 1, "回收长时间未观看的另一个窗口");
            windows[0].Hide();
            await Task.Delay(200);
            Check(ViewerRoute.Recheck(first, OwnWindows()) == null, "隐藏的真实测试窗口不能通过原范围复核");
            bool rejected = false;
            try
            {
                await Grab(0);
            }
            catch (InvalidOperationException) { rejected = true; }
            Check(rejected && feed.ActiveWindows == 0, "隐藏原窗口后释放采集并且未退回桌面取图");
            windows[0].Show();
            await Task.Delay(300);
            Check(ViewerRoute.Recheck(first, OwnWindows()) != null, "同一真实测试窗口恢复显示后复核通过");
            windows[0].Title = "BotHead · 窗口 A 改名";
            await Task.Delay(150);
            var renamed = OwnWindows();
            Check(renamed.Any(t => t.Hwnd == first.Hwnd && t.ProcessBorn == first.ProcessBorn) &&
                ViewerRoute.Recheck(first, renamed) == null, "真实测试窗口改名后不再沿用原范围");
            await Series("restored", 6, 100, true);
            Check(all >= 36 && wrong == 0 && failures == 0, "动态、静止、交替、缩放和还原窗口都未串图或超时");
            Check(feed.ActiveWindows == 2, "还原后能再次观看两窗口");
            await Task.Delay(4200);
            feed.Cleanup();
            Check(feed.ActiveWindows == 0, "停止观看后两个采集会话全部回收");
            await Grab(0);
            feed.Dispose();
            bool stopped = false;
            try
            {
                await Grab(1);
            }
            catch (InvalidOperationException) { stopped = true; }
            Check(stopped && feed.ActiveWindows == 0, "撤销观看后不能复用采集会话");
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            current.Refresh();
            var summary = new
            {
                all,
                wrong,
                failures,
                focused,
                elapsedMs = Environment.TickCount64 - start,
                handles = current.HandleCount,
                gdi = GetGuiResources(current.Handle, 0),
                privateMiB = current.PrivateMemorySize64 / 1048576
            };
            string text = JsonSerializer.Serialize(summary, Json);
            Atomic(Path.Combine(output, "complete.json"), Utf(text));
            Console.WriteLine(text);
        }
        finally { paint.Stop(); foreach (var w in windows) if (w?.IsVisible == true) w.Close(); }
    }
}
