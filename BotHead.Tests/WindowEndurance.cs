using BotHead;
using System.Diagnostics;
using System.Text.Json;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Threading;
using static BotHead.Util;

internal static partial class Tests
{
    [DllImport("user32.dll")] static extern uint GetGuiResources(IntPtr process, uint type);

    // This is a finite lifecycle test, not a background service. Each run is
    // isolated. Only synthetic frames, known loopback certificates and
    // isolated presentation sources are used. The tray variant briefly
    // shows a non-activating dashboard. No real input or desktop.
    static void SoakUi(int cycles, int dwell, string output, bool tray, bool show, bool reuse, bool regions = false)
    {
        Require(cycles is >= 2 and <= 2000 && dwell is >= 0 and <= 120, "检查循环数或停留时间");
        Require(!show || cycles <= 32 && dwell <= 3, "实窗演练最多 32 轮，每轮停留不超过 3 秒");
        Require(!Directory.Exists(output), "本次测试需要一个未使用的目录");
        Exception? failed = null;
        var thread = new Thread(() =>
        {
            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            app.Resources = new ResourceDictionary { Source = new Uri("/BotHead;component/Theme.xaml", UriKind.Relative) };
            var dispatcher = Dispatcher.CurrentDispatcher;
            dispatcher.BeginInvoke(async () =>
            {
                try
                {
                    await WindowCycles(cycles, dwell, output, tray, show, reuse, regions);
                }
                catch (Exception e) { failed = e; }
                finally { app.Shutdown(); }
            });
            app.Run();
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (failed != null)
            throw new Exception("小屏循环测试失败", failed);
    }

    static async Task WindowCycles(int cycles, int dwell, string output, bool tray, bool show, bool reuse, bool regions)
    {
        Directory.CreateDirectory(output);
        var root = Path.Combine(output, "scratch-" + Id());
        using var studio = new Studio(Path.Combine(root, "ui"), Free());
        studio.Network.Confirm = _ => Task.FromResult<Access?>(new(true, true));
        using var left = new PatternPeer(Path.Combine(root, "left"), true);
        using var right = new PatternPeer(Path.Combine(root, "right"), false);
        await Task.Delay(150);
        await left.Join(studio);
        await right.Join(studio);
        await Until(() => studio.IsFresh(left.Key) && studio.IsFresh(right.Key));
        bool exit = false;
        Dashboard? anchor = null;
        IntPtr handle = IntPtr.Zero;
        void CheckHidden()
        {
            if (anchor == null)
                return;
            Require(handle != IntPtr.Zero && new System.Windows.Interop.WindowInteropHelper(anchor).Handle == handle &&
                !anchor.IsVisible && !anchor.ClockActive && anchor.Previews.Count == 2 &&
                anchor.Previews.All(f => !f.Fresh && f.Proof == "" && !f.ClockActive && !f.View.IsVisible),
                "收回托盘后应保留看板窗口，停掉两路预览和看板的刷新");
        }
        if (tray)
        {
            anchor = new Dashboard(studio, () => exit, () => { })
            {
                Title = "BotHead · 托盘联调",
                ShowActivated = false,
                ShowInTaskbar = false,
                Width = 1060,
                Height = 660,
                Addresses = () => "192.0.2.14"
            };
            anchor.Show();
            await Until(() => anchor.ClockActive && anchor.Previews.Count == 2 && anchor.Previews.All(f => f.Fresh && f.ClockActive), 9000);
            handle = new System.Windows.Interop.WindowInteropHelper(anchor).Handle;
            var mini = new Mini(studio, studio.Store.Find(left.Key)!, new(0, 0, "整个桌面"), PreviewPace.Smooth);
            using (var small = new TestSurface(mini, 330, 234))
            {
                await Until(() => small.Frames.Any(i => i.Source != null), 5000);
                anchor.Close();
                CheckHidden();
                await Task.Delay(650);
                var beforePin = (left.Count, right.Count);
                await Until(() => left.Count >= beforePin.Item1 + 2 && small.Frames.Any(i => i.Source != null), 7000);
                Require(right.Count == beforePin.Item2, "看板收起后没有独立小屏的另一路仍在取帧");
            }
            await Task.Delay(425);
            var stopped = left.Count + right.Count;
            await Task.Delay(1350);
            Require(stopped == left.Count + right.Count, "独立小屏关闭后仍在取帧");
        }
        using var grid = reuse ? new FixedSurface(1295, 796) : null;
        using var pin = reuse ? new FixedSurface(330, 234) : null;
        using var zoom = reuse ? new FixedSurface(715, 424) : null;
        using var process = Process.GetCurrentProcess();
        var elapsed = Stopwatch.StartNew();
        var weak = new List<(int Number, string Kind, WeakReference Ref)>();
        var file = Path.Combine(output, "cycles.jsonl");
        Console.WriteLine(file);
        bool testPreviews = reuse && !tray;
        int reconnects = 0, maxRetained = 0, minHandles = int.MaxValue, maxHandles = 0;
        for (int index = 1; index <= cycles; index++)
        {
            bool reconnect = index % 4 == 0 || index == cycles;
            if (reconnect)
                reconnects++;
            if (regions)
                left.Screens = 1;
            var before = (left.Count, right.Count);
            await WindowCycle(studio, left, right, index, dwell, reconnect, weak, show, grid, pin, zoom, testPreviews, regions);
            await Application.Current.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            await Task.Delay(425);
            int stopped = left.Count + right.Count;
            await Task.Delay(1225);
            Require(left.Count + right.Count == stopped, "已关闭的窗口仍在取帧");
            Require(left.Unexpected + right.Unexpected == 0, "调用了模拟画面之外的方法");
            Require(left.Count > before.Item1 && right.Count > before.Item2, "至少有一路画面未更新");
            bool sample = index <= 3 || index % 5 == 0 || index == cycles;
            if (sample)
            {
                GC.Collect();
                GC.WaitForPendingFinalizers();
                await Task.Delay(110);
                GC.Collect();
            }
            weak.RemoveAll(x => !x.Ref.IsAlive);
            var kept = weak.Where(x => x.Number < index - 1).ToArray();
            if (sample)
                maxRetained = Math.Max(kept.Length, maxRetained);
            CheckHidden();
            process.Refresh();
            int handles = process.HandleCount;
            minHandles = Math.Min(minHandles, handles);
            maxHandles = Math.Max(maxHandles, handles);
            var point = new
            {
                utc = DateTimeOffset.UtcNow,
                index,
                cycles,
                dwell,
                tray,
                show,
                reuse,
                regions,
                completedSelections = regions ? 2 * index : 0,
                relocatedDisplays = regions ? index : 0,
                manualPauses = testPreviews ? (index + 1) / 2 : 0,
                unavailableDesktop = testPreviews ? index / 2 : 0,
                elapsedMs = elapsed.ElapsedMilliseconds,
                framesA = left.Count,
                framesB = right.Count,
                reconnects,
                extraRequests = left.Unexpected + right.Unexpected,
                gdi = GetGuiResources(process.Handle, 0),
                user = GetGuiResources(process.Handle, 1),
                handles,
                minHandles,
                maxHandles,
                cpuMs = (long)process.TotalProcessorTime.TotalMilliseconds,
                privateMiB = process.PrivateMemorySize64 / 1048576,
                workingMiB = process.WorkingSet64 / 1048576,
                managedKiB = GC.GetTotalMemory(false) / 1024,
                sample,
                retained = kept.Length,
                peakRetained = maxRetained,
                kinds = kept.GroupBy(x => x.Kind).ToDictionary(g => g.Key, g => g.Count())
            };
            var row = JsonSerializer.Serialize(point, Json);
            File.AppendAllText(file, row + Environment.NewLine);
            if (index == 1 || index == cycles || index % 30 == 0)
                Console.WriteLine(row);
            Require(kept.Length < 80 && handles < 3000 && point.gdi < 1800 && point.privateMiB < 1400, "资源未释放，结束本次测试");
            if (index == cycles)
            {
                Require(kept.Length == 0, "两轮以前的窗口或画面对象仍被引用");
                if (anchor != null)
                {
                    var last = anchor.Previews.Max(f => f.Last);
                    anchor.Show();
                    await Until(() => anchor.ClockActive && anchor.Previews.Count == 2 &&
                        anchor.Previews.All(f => f.Fresh && f.ClockActive && f.Last > last), 9000);
                    Require(new System.Windows.Interop.WindowInteropHelper(anchor).Handle == handle, "恢复时看板已被重新创建");
                    exit = true;
                    anchor.Close();
                    Require(!anchor.ClockActive && anchor.Previews.Count == 0, "看板退出未释放预览");
                    Console.WriteLine("托盘看板保留，独立小屏继续取帧，恢复两路新画面，退出清空");
                }
                Atomic(Path.Combine(output, "complete.json"), Utf(row));
            }
        }
    }
    static async Task WindowCycle(Studio studio, PatternPeer a, PatternPeer b, int index, int dwell, bool reconnect,
        List<(int Number, string Kind, WeakReference Ref)> weak, bool show, FixedSurface? grid, FixedSurface? pin, FixedSurface? zoom, bool testPreviews, bool regions)
    {
        void Track(object target) => weak.Add((index, target.GetType().Name, new WeakReference(target)));
        var dashboard = new Dashboard(studio, () => true, () => { });
        Track(dashboard);
        using var desk = new TestSurface(dashboard, index % 2 == 0 ? 826 : 1236, index % 2 == 0 ? 529 : 769, show, grid);
        if (!show)
            dashboard.ShowPage(0);
        await Until(() => dashboard.Previews.Count == 2 && dashboard.Previews.All(f => f.Fresh), 7500);
        foreach (var preview in dashboard.Previews)
            Track(preview);
        var right = dashboard.Previews[1];
        var left = dashboard.Previews[0];
        dashboard.SetWatch(true);
        desk.Content.UpdateLayout();
        left.SetPace(PreviewPace.Smooth);
        var target = studio.Store.Find(a.Key)!;
        var little = new Mini(studio, target, new(0, 0, "整个桌面"));
        var full = new Viewer(studio, target, new(42, 32, "灯塔海岸 · 关卡预览", "UnrealEditor", true));
        Track(little);
        Track(full);
        using (var small = new TestSurface(little, 330, 234, show, pin))
        {
            if (show)
                await Until(() => little.IsVisible && small.Frames.Any(i => i.Source != null));
            bool PinOkay() => show ? !little.IsVisible && small.Frames.All(i => i.Source == null) : small.Frames.Any(i => i.Source != null);
            using (var large = new TestSurface(full, 715, 424, show, zoom))
            {
                var work = little.WorkPanel();
                Track(work);
                await Until(() => PinOkay() && large.Frames.Any(i => i.Source != null), 7200);
                work.Refresh();
                left.SetPace(PreviewPace.Paused);
                Require(!left.Fresh && left.Proof == "" && right.Fresh, "单屏暂停影响另一屏");
                dashboard.SetWatch(false);
                desk.Resize(index % 2 == 0 ? 1295 : 844, index % 2 == 0 ? 796 : 530);
                await Task.Delay(Math.Max(260, dwell * 500));
                dashboard.SetWatch(true);
                desk.Content.UpdateLayout();
                Require(left.Paused && !left.Fresh && left == dashboard.Previews[0] && right == dashboard.Previews[1] && right.Fresh, "切换专注布局改变了订阅或暂停状态");
                if (testPreviews)
                {
                    bool manual = index % 2 != 0;
                    void Toggle(bool off)
                    {
                        if (manual)
                            studio.Previews.Pause(off);
                        else
                            studio.Previews.SetDesktop(!off);
                        dashboard.Refresh();
                        desk.Content.UpdateLayout();
                    }
                    if (regions)
                        await ExerciseRegions(a, little.Preview, full.Preview, small, large, index);
                    var seen = right.Last;
                    Toggle(true);
                    var screens = new[] { left, right, little.Preview, full.Preview };
                    foreach (var f in screens.Skip(2))
                        Track(f);
                    Require(screens.All(f => !f.Fresh && !f.CanWatch && f.Proof == "" && f.LastLink == null) &&
                        desk.Frames.Concat(large.Frames).Concat(small.Frames).All(i => i.Source == null),
                        "预览暂停后仍有图像或接管凭据");
                    if (regions)
                        Require(screens.All(f => !f.CanInspect && !f.Selecting && !f.MultiDisplay) &&
                            !full.Preview.FocusDisplay(0) && !little.Preview.StartSelection(new(64, 90)),
                            "暂停后仍可选择或定位画面");
                    await Task.Delay(425);
                    var stopped = (a.Count, b.Count, a.Lookups, b.Lookups);
                    await Task.Delay(1250);
                    Require(stopped == (a.Count, b.Count, a.Lookups, b.Lookups) && studio.IsFresh(a.Key) && studio.IsFresh(b.Key),
                        "预览暂停后仍在取图或查窗口，或状态通道失效");
                    Toggle(false);
                    await Until(() => right.Fresh && little.Preview.Fresh && full.Preview.Fresh, 7100);
                    Require(right.Last > seen && a.Lookups > stopped.Item3 && left.Paused && !left.Fresh &&
                        full.Preview.Target.Hwnd == 42 && full.Preview.Proof == "" && screens.All(f => !f.Controlling),
                        "恢复后未重新核对单窗、越过单屏暂停或恢复了控制");
                }
                left.SetPace(PreviewPace.Normal);
                await Until(() => left.Fresh && right.Fresh, 6500);
                if (reconnect)
                {
                    var old = studio.Network.Get(a.Key)!;
                    long stamp = left.Last;
                    a.Disconnect();
                    await Until(() => !studio.IsFresh(a.Key) && !left.Fresh && !small.Frames.Any(i => i.Source != null) && !large.Frames.Any(i => i.Source != null));
                    dashboard.Refresh();
                    Require(right.Fresh, "断线影响邻屏");
                    await a.Reconnect(studio);
                    await Until(() => studio.Network.Get(a.Key) != old && left.Fresh && left.Last > stamp && PinOkay() && large.Frames.Any(i => i.Source != null), 8500);
                    Require(!left.Controlling && !right.Controlling, "重连恢复了输入");
                }
                if (dwell > 0)
                    await Task.Delay(dwell * 500);
            }
            if (show)
                await Until(() => little.IsVisible && small.Frames.Any(i => i.Source != null));
        }
        dashboard.ShowPage(1);
        dashboard.Refresh();
        if (testPreviews)
        {
            desk.Content.UpdateLayout();
            await Application.Current.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            var entries = Elements(desk.Content).OfType<System.Windows.Controls.Button>().Where(b =>
                System.Windows.Automation.AutomationProperties.GetName(b).StartsWith("观看现场，先")).ToArray();
            Require(entries.Length == 1, "工作记录缺少授权的模拟观看入口");
            Track(entries[0]);
        }
        dashboard.ShowPage(0);
        await Until(() => dashboard.Previews.Count == 2 && dashboard.Previews.All(f => f.Fresh), 7200);
        foreach (var feed in dashboard.Previews)
            Track(feed);
    }
}
