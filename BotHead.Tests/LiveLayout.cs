using BotHead;
using System.IO;
using System.Net;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Threading;
using static BotHead.Util;
using G = System.Drawing;

// Exercise the actual asynchronous WPF card, miniature and viewer with
// clearly labelled test patterns, two loopback TLS peers and no input routes.
internal static partial class Tests
{
    sealed class PatternPeer : IDisposable
    {
        readonly Store store;
        readonly Identity key;
        readonly Network peer;
        readonly int port;
        readonly string name;
        readonly bool left;
        readonly long since = Now - 21342000;
        int count, unexpected, lookups;
        public int Lookups => Volatile.Read(ref lookups);
        public ViewTarget WindowSample { get; init; } = new(42,32,"灯塔海岸 · 关卡预览","UnrealEditor",true);
        public bool VerifiedReceipt { get; init; }
        public Func<Device, Device>? Customize { get; set; }
        public Func<int, long, int, BotHead.Frame>? Render { get; set; }
        public volatile bool WindowHidden;
        public volatile int Screens;
        public volatile string ControlState = "";
        public void ChangeSharing() => Interlocked.Increment(ref revision);
        public volatile string WindowTitle = "灯塔海岸 · 镜头清单";
        public volatile TaskCompletionSource? HoldList;
        public int Count => Volatile.Read(ref count);
        public int Unexpected => Volatile.Read(ref unexpected);
        long revision;
        volatile bool paused;
        public string Key => key.Key;
        public readonly Access Grant;
        readonly string lane;
        public PatternPeer(string folder, bool first, string label = "")
        {
            left = first;
            lane = label;
            store = new(folder);
            name = label == "C" ? "南侧 · 灯光机" : label == "D" ? "北侧 · 文档机" : first ? "东侧 · 美术机" : "西侧 · 玩法机 / 较长的测试机别名";
            store.Change(s => s.Alias = name);
            key = new(folder);
            port = Free();
            peer = new(store, key, port, true);
            Grant = new(true, true, first);
            peer.Confirm = _ => Task.FromResult<Access?>(Grant);
            peer.Handle = (l, op, payload) =>
            {
                switch (op)
                {
                    case "status":
                        var snapshot = Status(l.Peer.Id);
                        return Task.FromResult<object>(Customize?.Invoke(snapshot) ?? snapshot);
                    case "windows":
                        Require(!paused, "已暂停");
                        var block = HoldList;
                        var items = new ViewTarget[]{
                            WindowSample,
                            new(43,33,WindowTitle,"Codex"),
                            new(44,34,"试验_2.blend","Blender"),
                            new(45,34,"试验_2.blend","Blender"),
                            new(46,35,"会议记录（草稿） - 编辑器")}
                            .Where(w => !WindowHidden || w.Hwnd != 43).ToArray();
                        Interlocked.Increment(ref lookups);
                        async Task<object> Reply()
                        {
                            if (block != null)
                                await block.Task.WaitAsync(TimeSpan.FromSeconds(4));
                            return new
                            {
                                items
                            };
                        }
                        return Reply();
                    case "frame":
                        Require(!paused, "已暂停");
                        var frame = Pattern(payload.Num("width"), payload["hwnd"]!.GetValue<long>(), payload.Num("pid"));
                        if (frame.Window == 43)
                            frame = frame with
                            {
                                Caption = WindowTitle
                            };
                        return Task.FromResult<object>(frame.ForReader(payload.Str("known")));
                    default:
                        Console.WriteLine("Unexpected test request: " + op);
                        Interlocked.Increment(ref unexpected);
                        throw new InvalidOperationException("回环画面仅支持状态和取帧");
                }
            };
            peer.PairMode(true);
            peer.Start();
        }
        Device Status(string sender)
        {
            var running = new Job(IdFor(1), sender, new("test-01", "lab", lane == "C" ? "日照 · 下午四点的窗影" : lane == "D" ? "对白 · 格式校对" : left ? "灯塔 · 预览清晨海岸的逆光和薄雾" : "场景切换 · 核对手柄反馈", "", Mode: "persistent"),
                "running", "原生回合已启动", since, since, "thread" + left, "turn" + left, since, "persistent · 已确认参数", "模型 A", LastConfirmed: Now - 20000);
            if (VerifiedReceipt)
                running = running with { Id = WorkQueue.RequestId(sender, running.Request.Key), Digest = Hash(Utf(running.Request.Key)) };
            var waiting = new Job(IdFor(2), sender, new("test-02", "lab", "测试关卡 · 调整环境亮度", ""), "queued", "独占任务未结束", since + 21042000, since + 21042000, BlockedBy: running.Id);
            var other = new NativeThread("c6c93ec9-06a5-42cb-96da-e515f46cfc34", "音效 · 分段校对", "模型 B", "默认", "原生端持有 · 待核对", "lab", since - 42000);
            var code = new CodexInfo("1", "已登录", true, [], [], left ? [] : [other], Now);
            return new(Key, name, name, Util.Version, paused ? Grant with
            {
                View = false,
                Control = false
            } : ControlState == "deny" ? Grant with { Control = false } : Grant, ["lab"],
                ControlState == "reserved", ControlState == "other" ? "另一台测试机" : "", ControlState == "service" ? "维护中" : "占用",
                left ? [running, waiting] : [running], code, true, false, false, Now, SharingPaused: paused, ViewRevision: Interlocked.Read(ref revision));
        }
        string IdFor(int index) => Hash(Utf(name + index))[..32];
        BotHead.Frame Pattern(int width, long hwnd, int pid)
        {
            var n = Interlocked.Increment(ref count);
            if (Render != null)
                return Render(width, hwnd, pid);
            int monitors = Screens;
            return hwnd == 0 && monitors > 0 ? DisplayPattern(monitors, n, width) :
                DrawPattern(left, n, width, hwnd, pid, lane);
        }
        internal static BotHead.Frame DrawPattern(bool left, int n, int width, long hwnd, int pid, string lane = "")
        {
            using var canvas = new G.Bitmap(800, 450);
            using var g = G.Graphics.FromImage(canvas);
            using var gradient = new G.Drawing2D.LinearGradientBrush(new G.Rectangle(0, 0, 800, 450),
                lane == "C" ? G.Color.FromArgb(83, 47, 32) : lane == "D" ? G.Color.FromArgb(23, 56, 93) : G.Color.FromArgb(left ? 22 : 39, left ? 63 : 44, left ? 68 : 82), G.Color.FromArgb(19, 24, 37), 65f);
            using var grid = new G.Pen(G.Color.FromArgb(34, 218, 234, 249), 1);
            using var white = new G.SolidBrush(G.Color.FromArgb(243, 246, 251));
            using var shade = new G.SolidBrush(lane == "C" ? G.Color.FromArgb(244, 176, 112) : lane == "D" ? G.Color.FromArgb(140, 191, 255) : left ? G.Color.FromArgb(138, 237, 205) : G.Color.FromArgb(184, 177, 252));
            using var big = new G.Font("Microsoft YaHei UI", 37, G.FontStyle.Bold, G.GraphicsUnit.Pixel);
            using var small = new G.Font("Microsoft YaHei UI", 23, G.FontStyle.Regular, G.GraphicsUnit.Pixel);
            g.FillRectangle(gradient, 0, 0, 800, 450);
            for (int x = 0; x < 800; x += 50)
                g.DrawLine(grid, x, 0, x, 450);
            for (int y = 0; y < 450; y += 50)
                g.DrawLine(grid, 0, y, 800, y);
            g.DrawString((lane != "" ? lane : left ? "A" : "B") + "  /  本机回环测试", big, white, 54, 80);
            g.DrawString((hwnd == 0 ? "整机" : "单窗") + "合成画面     ·     帧  " + n.ToString("D3"), small, shade, 57, 155);
            for (int x = 0; x < 16; x++)
                g.FillRectangle(x == n % 16 ? white : shade, 60 + x * 42, 266, 34, x == n % 16 ? 58 : 32);
            return Screen.Encode(canvas, width, hwnd, pid);
        }
        public Task Join(Studio viewer) => viewer.Network.Join(IPAddress.Loopback, Key, true, port);
        public Task Reconnect(Studio viewer) => viewer.Network.Join(IPAddress.Loopback, Key, false, port);
        public Task<JsonObject> Echo() => peer.Online.Single().Call("receipt", new { run = "ui-loopback" });
        public void Disconnect() => peer.Online.Single().Dispose();
        public async Task Pause()
        {
            paused = true;
            long step = Interlocked.Increment(ref revision);
            await peer.Online.Single().Call("viewStopped", new
            {
                revision = step
            });
        }
        public void Dispose()
        {
            peer.Dispose();
            key.Dispose();
        }
    }
    // Optional manual check of the actual popup and keyboard behavior.
    // Only the loopback peer above is started. No real screen or input.
    static void PreviewUi(bool watch = false, bool inspect = false, bool hold = false)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            app.Resources = new ResourceDictionary { Source = new Uri("/BotHead;component/Theme.xaml", UriKind.Relative) };
            Dispatcher.CurrentDispatcher.BeginInvoke(async () =>
            {
                try
                {
                    var root = Path.Combine(Path.GetTempPath(), "BotHead-Tests", Id());
                    using var studio = new Studio(Path.Combine(root, "local"), Free());
                    studio.Network.Confirm = _ => Task.FromResult<Access?>(new(true, true));
                    using var peer = new PatternPeer(Path.Combine(root, "peer"), true);
                    await Task.Delay(150);
                    await peer.Join(studio);
                    await Until(() => studio.IsFresh(peer.Key));
                    if (hold)
                    {
                        await HoldUi(studio, peer);
                        return;
                    }
                    if (inspect)
                    {
                        await InspectUi(studio, peer);
                        return;
                    }
                    if (watch)
                    {
                        using var right = new PatternPeer(Path.Combine(root, "peer2"), false);
                        await right.Join(studio);
                        await Until(() => studio.IsFresh(right.Key));
                        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                        var panel = new Dashboard(studio, () => true, () => done.TrySetResult())
                        {
                            Title = "BotHead · 专注看屏联调",
                            Width = 1070,
                            Height = 718,
                            ShowActivated = true
                        };
                        panel.Closed += (_, _) => done.TrySetResult();
                        panel.Show();
                        await Task.WhenAny(done.Task, Task.Delay(TimeSpan.FromMinutes(6)));
                        if (panel.IsVisible)
                            panel.Close();
                        Check(peer.Unexpected + right.Unexpected == 0, "专注看屏只访问合成窗口、画面和状态");
                        Console.WriteLine($"合成画面请求 {peer.Count} / {right.Count}");
                        return;
                    }
                    var mini = new Mini(studio, studio.Store.Find(peer.Key)!, new(0, 0, "整个桌面"))
                    {
                        Title = "BotHead · 小屏界面联调",
                        ShowActivated = true,
                        WindowStartupLocation = WindowStartupLocation.CenterScreen
                    };
                    var close = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                    mini.Closed += (_, _) => close.TrySetResult();
                    mini.Show();
                    await Task.WhenAny(close.Task, Task.Delay(TimeSpan.FromMinutes(6)));
                    if (mini.IsVisible)
                        mini.Close();
                    Check(peer.Unexpected == 0, "仅访问模拟窗口、画面和状态");
                    Console.WriteLine("合成画面请求 " + peer.Count);
                }
                catch (Exception ex) { failure = ex; }
                finally { app.Shutdown(); }
            });
            app.Run();
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (failure != null)
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
    }
    static void ProfileLive(string folder, bool handoff = false, bool cover = false, bool review = false, bool scenes = false)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            app.Resources = new ResourceDictionary { Source = new Uri("/BotHead;component/Theme.xaml", UriKind.Relative) };
            var dispatcher = Dispatcher.CurrentDispatcher;
            dispatcher.BeginInvoke(async () =>
            {
                try
                {
                    if (scenes && handoff)
                        await ViewerExercise(Path.GetFullPath(folder), true);
                    else if (scenes)
                        await SceneReview(Path.GetFullPath(folder));
                    else if (review)
                        await StudioReview(Path.GetFullPath(folder));
                    else if (cover)
                        await CoverExercise(Path.GetFullPath(folder));
                    else if (handoff)
                        await ViewerExercise(Path.GetFullPath(folder));
                    else
                        await LiveLayout(Path.GetFullPath(folder));
                }
                catch (Exception e) { failure = e; }
                finally { app.Shutdown(); }
            });
            app.Run();
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (failure != null)
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
    }

    // For a separate control run, preserve the same three native targets
    // across all cycles, including the periods with no attached contents.
    sealed class FixedSurface : IDisposable
    {
        internal readonly Grid Parent;
        internal readonly HwndSource Source;
        internal FixedSurface(int width, int height)
        {
            Source = new HwndSource(new HwndSourceParameters("BotHead fixed fixture", width, height)
            {
                WindowStyle = unchecked((int)0x80000000),
                UsesPerPixelOpacity = false
            });
            Source.SizeToContent = SizeToContent.WidthAndHeight;
            Source.RootVisual = Parent = new Grid { Width = width, Height = height };
            Parent.UpdateLayout();
        }
        public void Dispose()
        {
            Source.RootVisual = null;
            Source.Dispose();
        }
    }
    // Default fixtures never set WS_VISIBLE. Only --soak-present explicitly
    // uses Window.Show, with activation and topmost behavior disabled.
    sealed class TestSurface : IDisposable
    {
        readonly HwndSource? source;
        readonly FixedSurface? reusable;
        readonly Window window;
        bool activated;
        internal bool Presented
        {
            get; private set;
        }
        public readonly FrameworkElement Content;
        public TestSurface(Window window, int width, int height, bool show = false, FixedSurface? reusable = null)
        {
            this.window = window;
            Content = (FrameworkElement)window.Content;
            if (show)
            {
                window.ShowActivated = false;
                window.Topmost = false;
                window.ShowInTaskbar = false;
                window.Width = width;
                window.Height = height;
                window.Activated += (_, _) => activated = true;
                window.ContentRendered += (_, _) => Presented = true;
                window.Show();
                Content.UpdateLayout();
                return;
            }
            window.Content = null;
            if (Content is Panel panel)
                panel.Background ??= Ui.Brush("Back");
            Content.Width = width;
            Content.Height = height;
            if (reusable != null)
            {
                Require(reusable.Parent.Children.Count == 0, "固定窗口仍有旧内容");
                this.reusable = reusable;
                source = reusable.Source;
                reusable.Parent.Children.Add(Content);
                reusable.Parent.UpdateLayout();
                return;
            }
            source = new HwndSource(new HwndSourceParameters("BotHead UI fixture", width, height)
            {
                WindowStyle = unchecked((int)0x80000000),
                UsesPerPixelOpacity = false
            });
            source.SizeToContent = SizeToContent.WidthAndHeight;
            source.RootVisual = Content;
            Content.UpdateLayout();
        }
        internal void Resize(int width, int height)
        {
            if (source != null)
            {
                Content.Width = width;
                Content.Height = height;
            }
            else
            {
                window.Width = width;
                window.Height = height;
            }
            Content.UpdateLayout();
        }
        public IEnumerable<Image> Frames => Elements(Content).OfType<Image>();
        public void Save(string folder, string name)
        {
            Content.UpdateLayout();
            Require(Content.IsVisible && Content.RenderSize.Width >= Content.Width - 1, "内容未完整布局");
            Ui.Snapshot(Content, Path.Combine(folder, name + ".png"));
        }
        public void Dispose()
        {
            window.Close();
            if (reusable != null)
            {
                reusable.Parent.Children.Remove(Content);
                reusable.Parent.UpdateLayout();
            }
            else if (source != null)
            {
                source.RootVisual = null;
                source.Dispose();
            }
            else
                Require(!activated && Presented, $"{window.GetType().Name} activated={activated} presented={Presented}");
        }
    }
    static async Task LiveLayout(string folder)
    {
        Directory.CreateDirectory(folder);
        var root = Path.Combine(folder, "scratch-" + Id());
        using var studio = new Studio(Path.Combine(root, "local"), Free());
        studio.Store.Change(s => s.Alias = "本地回环");
        studio.Network.Confirm = _ => Task.FromResult<Access?>(new(true, true, true));
        using var a = new PatternPeer(Path.Combine(root, "a"), true);
        using var b = new PatternPeer(Path.Combine(root, "b"), false);
        await Task.Delay(160);
        await a.Join(studio);
        await Until(() => studio.IsFresh(a.Key));
        var fromTray = new Dashboard(studio, () => true, () => { }) { Addresses = () => "192.0.2.14" };
        using (var notices = new TestSurface(fromTray, 825, 529))
        {
            int framesBeforeTray = a.Count;
            fromTray.ShowNotices();
            fromTray.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent));
            await Task.Delay(490);
            Check(a.Count == framesBeforeTray && !fromTray.WatchMode && fromTray.Previews.Count == 0 &&
                Elements(notices.Content).OfType<TextBlock>().Any(t => t.Text.Contains("还没有工作通知")),
                "首次从托盘打开通知不会短暂进入设备总览或开始桌面取帧");
        }
        var solo = new Dashboard(studio, () => true, () => { }) { Addresses = () => "192.0.2.14" };
        using (var first = new TestSurface(solo, 1295, 796))
        {
            solo.ShowPage(0);
            await Until(() => first.Frames.Any(i => i.Source != null), 6500);
            solo.Refresh();
            first.Save(folder, "live-one-wide");
            var how = Elements(first.Content).OfType<Button>().Single(b => System.Windows.Automation.AutomationProperties.GetName(b) == "如何派活");
            Check(how.IsVisible && how.IsEnabled, "首页保留原生派活引导入口");
            var originalView = solo.Previews.Single();
            solo.SetWatch(true);
            await Task.Delay(300);
            first.Save(folder, "watch-one-wide");
            Check(!how.IsVisible, "专注看屏不占用派活引导的空间");
            Check(originalView == solo.Previews.Single() && originalView.Fresh && originalView.View.ActualWidth > 1120 &&
                Elements(first.Content).OfType<Button>().Any(b => b.Content is "工作记录" && b.IsVisible),
                "单路专注模式扩大图像、保留工作记录入口");
            first.Content.Width = 826;
            first.Content.Height = 529;
            first.Content.UpdateLayout();
            solo.Refresh();
            await Task.Delay(190);
            first.Save(folder, "watch-one-narrow");
            Check(originalView.Fresh && originalView.View.ActualHeight > 300 && originalView.View.ActualWidth > 710 &&
                Elements(first.Content).OfType<Button>().Any(b => b.Content is "暂停本机共享" && b.IsVisible),
                "窄屏单路上方保留本机停止共享");
            studio.Previews.Pause(true);
            solo.Refresh();
            first.Save(folder, "watch-one-paused");
            Check(!originalView.View.IsVisible && !originalView.ClockActive && !originalView.Fresh &&
                Elements(first.Content).OfType<TextBlock>().Any(t => t.IsVisible && t.Text.StartsWith("最后画面")) &&
                Elements(first.Content).OfType<TextBlock>().Any(t => t.IsVisible && t.Text.StartsWith("灯塔")),
                "窄屏单路总暂停显示工作列表和最后时间，隐藏空白屏幕及接管操作");
            studio.Previews.Pause(false);
            solo.Refresh();
            first.Content.UpdateLayout();
            await Until(() => originalView.Fresh && originalView.ClockActive);
            Check(originalView == solo.Previews.Single(), "窄屏恢复后沿用原订阅，仍能取到新帧");
            solo.ShowNotices();
            await Task.Delay(230);
            int countAfter = a.Count;
            await Task.Delay(680);
            Check(!solo.WatchMode && solo.Previews.Count == 0 && first.Frames.All(i => i.Source == null) &&
                Elements(first.Content).OfType<TextBlock>().Any(t => t.Text.Contains("还没有工作通知")) && a.Count == countAfter,
                "从专注界面打开通知后停止取帧，不打开远端应用");
        }
        await b.Join(studio);
        await Until(() => studio.IsFresh(a.Key) && studio.IsFresh(b.Key));
        var navigation = new ViewerRoute();
        var leftDesk = navigation.Others(studio, b.Key).Single();
        var rightDesk = navigation.Others(studio, a.Key).Single();
        Check(leftDesk.Ready && rightDesk.Ready && leftDesk.Id == a.Key && rightDesk.Id == b.Key,
            "两台回环设备在放大窗口分别列出当前电脑以外的观看来源");
        var original = studio.Network.Handle;
        bool uiThread = false;
        studio.Network.Handle = (link, op, body) =>
        {
            if (op == "receipt")
                uiThread = Application.Current.Dispatcher.CheckAccess();
            return original(link, op, body);
        };
        Check((await a.Echo()).Str("run") == "ui-loopback" && !uiThread, "界面发起配对后收件循环不占用 WPF 调度线程");
        var dashboard = new Dashboard(studio, () => true, () => { }) { Addresses = () => "192.0.2.14" };
        using var desk = new TestSurface(dashboard, 826, 529);
        dashboard.ShowPage(0);
        await Task.Delay(600);
        dashboard.Refresh();
        Console.WriteLine($"layout visible {desk.Content.IsVisible}, {desk.Content.ActualWidth} × {desk.Content.ActualHeight}, frames {desk.Frames.Count()}, {a.Count}/{b.Count}");
        await Until(() => desk.Frames.Count(i => i.Source != null) == 2, 6500);
        dashboard.Refresh();
        desk.Save(folder, "live-pair");
        var buttons = Elements(desk.Content).OfType<Button>().Where(TakeAction).ToArray();
        Check(buttons.Length == 2 && buttons[0].IsEnabled && buttons[0].Content is "接管" && !buttons[1].IsEnabled && buttons[1].Content is "只读", "两张真实 WPF 卡片同时显示合成帧，仅开启获授权的一侧");
        Check(Elements(desk.Content).OfType<TextBlock>().Any(t => t.Text.StartsWith("已运行 5 时")), "总览卡按设备时间显示长任务跨度");
        var firstPreview = dashboard.Previews.First();
        var secondPreview = dashboard.Previews.Last();
        var widthBefore = firstPreview.View.ActualWidth;
        // Register the windows without showing them. Read the row actions before
        // returning to the dispatcher so periodic status refresh cannot mask lag.
        Button[] PinActions(string name) => Elements(desk.Content).OfType<Button>().Where(btn =>
            btn.IsVisible && ControlName(btn) == name).ToArray();
        var leftPin = new Mini(studio, studio.Store.Find(a.Key)!, firstPreview.Target);
        var rightPin = new Mini(studio, studio.Store.Find(b.Key)!, secondPreview.Target);
        dashboard.AttachPin(a.Key, leftPin);
        dashboard.AttachPin(b.Key, rightPin);
        Check(PinActions("收起小屏").Length == 2 && PinActions("置顶小屏").Length == 0 &&
            PinActions("管理置顶小屏 2").Length == 1, "新增两张小屏时卡片和看板立即同步");
        desk.Save(folder, "pins-pair");
        dashboard.TogglePins();
        Check(PinActions("显示小屏").Length == 2 && dashboard.PinsHidden &&
            PinActions("管理置顶小屏 2，已隐藏").Length == 1 && !leftPin.Preview.Active && !rightPin.Preview.Active,
            "隐藏时立即保留两张单独恢复入口，并停止小屏取帧");
        desk.Save(folder, "pins-hidden");
        bool CompleteHint(string prefix, string shortWord) => Elements(desk.Content).OfType<TextBlock>().Any(t =>
            t.IsVisible && (t.ToolTip as string)?.StartsWith(prefix) == true && t.Text.Contains(shortWord) &&
            FittedName.Width(t, t.Text) <= t.ActualWidth + 1 && System.Windows.Automation.AutomationProperties.GetName(t) == t.ToolTip as string);
        Check(CompleteHint("2 / 2 台远端在线", "默认只读"), "隐藏小屏后总览的只读提示完整可见");
        var go = Elements(desk.Content).OfType<Button>().Single(button => System.Windows.Automation.AutomationProperties.GetName(button) == "专注看屏");
        go.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        desk.Save(folder, "pins-watch");
        Check(CompleteHint("仅观看", "单击放大"), "隐藏小屏后专注模式仍显示完整的只读与放大提示");
        Check(PinActions("管理置顶小屏 2，已隐藏").Single().ActualWidth > 64 &&
            PinActions("显示小屏").All(b => b.ActualWidth > 32) && PinActions("显示小屏").Length == 2 &&
            Elements(desk.Content).OfType<Button>().Any(b => b.IsVisible && b.Content is "暂停本机共享" && b.ActualWidth >= 80),
            "专注窄屏保留小屏管理、逐台恢复和暂停共享入口");
        leftPin.Close();
        Check(PinActions("管理置顶小屏 1，已隐藏").Length == 1 && PinActions("置顶小屏").Length == 1 &&
            PinActions("显示小屏").Length == 1, "单独关闭一张时，另一张仍保持隐藏");
        dashboard.ClosePins();
        Check(PinActions("置顶小屏").Length == 2 && dashboard.PinCount == 0 &&
            PinActions("管理置顶小屏 1，已隐藏").Length == 0 && dashboard.Previews.SequenceEqual(new[] { firstPreview, secondPreview }),
            "一次关闭全部小屏立即更新两张卡片，不依赖下一轮状态刷新");
        await Task.Delay(220);
        desk.Save(folder, "watch-pair-narrow");
        string ControlName(Button b) => System.Windows.Automation.AutomationProperties.GetName(b);
        var entries = Elements(desk.Content).OfType<Button>().Where(b => b.IsVisible).ToArray();
        Check(entries.Count(b => ControlName(b).EndsWith("查看工作列表")) == 2 &&
            entries.Count(b => ControlName(b) == "查看本机工作") == 1,
            "窄屏专注下两台设备各有工作入口，本机入口可直接使用");
        var menu = dashboard.WorkPanel(studio.Store.Find(a.Key)!);
        PanelSnapshot(menu, "peek-remote");
        Check(Elements(menu.Panel).OfType<TextBlock>().Any(t => t.Text.Contains("等待  ·  灯塔")) &&
            Elements(menu.Panel).OfType<Button>().Any(b => ControlName(b).Contains("测试关卡")) &&
            dashboard.WatchMode && dashboard.Previews.SequenceEqual(new[] { firstPreview, secondPreview }),
            "从电脑状态展开等待来源和排队任务，不切换页面或取帧源");
        var here = studio.Status();
        var tid = Guid.NewGuid().ToString("D");
        var own = new NativeThread(tid, "动画 · 核对节奏", "模型 C", "persistent", "工作中", "动画样片", Now - 127000);
        var example = here with
        {
            Name = "剪辑台",
            State = "占用",
            Codex = here.Codex with
            {
                External = [own]
            },
            Jobs = studio.Remote[a.Key].Jobs
        };
        string target = "", opened = "";
        var localMenu = new MiniWork(studio, null, () => { }, job => opened = job.Id, () => { }, () => example, id => target = id);
        PanelSnapshot(localMenu, "peek-local");
        Button[] Pick() => Elements(localMenu.Panel).OfType<Button>().ToArray();
        bool Shows(string part) => Elements(localMenu.Panel).OfType<TextBlock>().Any(t => t.Text.Contains(part));
        Check(Shows("本机") && Shows("运行 2") && Shows("排队 1") && Shows("模型 C") &&
            Shows("持续") && Shows("独占任务未结束") && Shows("动画样片"),
            "本机工作同时列出直接开始的原生线程、已接工作和排队原因");
        var before = Pick();
        var active = example.Jobs.Single(j => j.State == "running");
        var queued = example.Jobs.Single(j => j.State == "queued");
        example = example with
        {
            At = example.At + 120000,
            Jobs = [active with { Updated = Now, LastConfirmed = Now }, queued]
        };
        PanelSnapshot(localMenu, "peek-tick");
        Check(Pick().SequenceEqual(before) && Shows("4 分"), "只更新时间时原工作按钮保持不变");
        before.Single(b => ControlName(b).StartsWith("查看原生线程记录")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(target == tid && opened == "", "原生行只向记录筛选传递确切线程号");
        before.Single(b => ControlName(b).Contains("测试关卡")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(opened == queued.Id, "排队行传递正确任务号给详情入口");
        example = example with
        {
            Codex = here.Codex with
            {
                External = [own with { Id = "", Mode = "默认", State = "等待核对" }]
            },
            Jobs = [active, queued with { Reason = "暂留给自己", BlockedBy = "" }]
        };
        PanelSnapshot(localMenu, "peek-change");
        Check(Shows("暂留给自己") && !Shows("等待  ·  灯塔") && Shows("等待核对") &&
            !Pick().Any(b => ControlName(b).StartsWith("查看原生线程记录")), "占用来源变化时清除旧等待项，未知线程号不提供查找按钮");
        Check(Elements(desk.Content).OfType<TextBlock>().Any(t => t.IsVisible && t.Text.Contains("独占任务未结束")) &&
            Elements(desk.Content).OfType<TextBlock>().Any(t => t.IsVisible && t.Text.Contains("已运行 5 时")),
            "双路专注在可用空间中保留当前工作时长和排队原因");
        Check(dashboard.WatchMode && widthBefore < firstPreview.View.ActualWidth && dashboard.Previews.SequenceEqual(new[] { firstPreview, secondPreview }) &&
            firstPreview.Fresh && secondPreview.Fresh, "窄屏专注模式让两路画面变宽，保留原订阅和实时状态");
        desk.Content.Width = 1295;
        desk.Content.Height = 796;
        desk.Content.UpdateLayout();
        dashboard.Refresh();
        await Task.Delay(220);
        desk.Save(folder, "watch-pair-wide");
        Check(dashboard.Previews.First() == firstPreview && dashboard.Previews.Last() == secondPreview &&
            firstPreview.View.ActualWidth > 500 && secondPreview.View.ActualWidth > 500 &&
            Elements(desk.Content).OfType<Button>().Any(b => b.Content is "暂停本机共享" && b.IsVisible) &&
            Elements(desk.Content).OfType<TextBlock>().Any(t => t.IsVisible && t.Text.Contains("排队 1") && t.Text.Contains("确认")),
            "专注模式保留当前任务、排队计数和本机共享开关，跨宽度调整不重连");
        var back = Elements(desk.Content).OfType<Button>().Single(button => System.Windows.Automation.AutomationProperties.GetName(button) == "返回总览");
        back.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await Task.Delay(240);
        desk.Save(folder, "live-pair-wide");
        Check(!dashboard.WatchMode && dashboard.Previews.SequenceEqual(new[] { firstPreview, secondPreview }) &&
            firstPreview.Fresh && secondPreview.Fresh, "返回总览恢复工作列表，不重置原画面");
        desk.Content.Width = 826;
        desk.Content.Height = 529;
        desk.Content.UpdateLayout();
        firstPreview.SetTarget(new ViewTarget(43, 33, "灯塔海岸 · 镜头清单", "Codex"));
        dashboard.Refresh();
        await Until(() => firstPreview.Fresh);
        dashboard.SetWatch(true);
        await Task.Delay(280);
        desk.Save(folder, "watch-scope");
        var paceOption = Elements(firstPreview.View).OfType<Button>().Single(b => System.Windows.Automation.AutomationProperties.GetName(b).StartsWith("预览速度"));
        string Help() => System.Windows.Automation.AutomationProperties.GetHelpText(paceOption);
        Check(Help().Contains("镜头清单") && Help().Contains("正在更新") &&
            Elements(desk.Content).OfType<TextBlock>().Any(t => t.IsVisible && t.Text.StartsWith("Codex") && t.ToolTip is "灯塔海岸 · 镜头清单"),
            "小卡直接显示当前窗口来源，预览速度朗读新选择而非之前的桌面");
        dashboard.SetWatch(false);
        firstPreview.SetPace(PreviewPace.Smooth);
        var baseline = a.Count;
        await Until(() => a.Count >= baseline + 4, 4200);
        Check(firstPreview.Fresh && secondPreview.Fresh && secondPreview.Pace == PreviewPace.Follow, "流畅预览保持双屏工作，不改变邻屏模式");
        firstPreview.SetPace(PreviewPace.Paused);
        dashboard.Refresh();
        Check(!firstPreview.Fresh && !buttons[0].IsEnabled && firstPreview.Proof == "" && desk.Frames.First().Source == null,
            "只看状态立即抹除图像与凭据并禁用接管");
        await Task.Delay(420);
        Check(Help().Contains("已停止取帧") && !Help().Contains("正在更新") &&
            paceOption.ToolTip?.ToString()?.Contains("800 × 450") == false,
            "暂停后立即更新辅助功能说明，清除上次快照中的时延和尺寸");
        int heldCount = a.Count, expectedProgress = b.Count;
        await Task.Delay(2050);
        desk.Save(folder, "live-local-pause");
        Check(a.Count == heldCount && b.Count > expectedProgress && studio.IsFresh(a.Key) && secondPreview.Fresh,
            "只看状态停发此路请求，邻屏更新，状态照常");
        dashboard.SetWatch(true);
        await Task.Delay(350);
        desk.Save(folder, "watch-local-pause");
        Check(firstPreview.Paused && a.Count == heldCount && !buttons[0].IsEnabled && secondPreview.Fresh, "切换专注布局不能恢复已关闭的预览、凭据和控制");
        dashboard.ShowPage(1);
        desk.Content.UpdateLayout();
        var watchHistory = Elements(desk.Content).OfType<Button>().Single(b => ControlName(b).StartsWith("观看现场，先"));
        var receipt = studio.Remote[a.Key].Jobs.Single(j => j.State == "running");
        (Friend? Peer, Job Job)[] expected = [(studio.Store.Find(a.Key)!, receipt)];
        bool Same(Job copy) => WorkHistory.SameRows(expected, [(expected[0].Peer, copy)]);
        Check(Same(receipt with
        {
            Updated = Now,
            LastConfirmed = Now,
            CompletedTools = ["read"],
            Request = receipt.Request with
            {
                Tools = []
            }
        }) &&
            !Same(receipt with
            {
                State = "waiting"
            }) && !Same(receipt with
            {
                Reason = "请查看原生对话"
            }) && !Same(receipt with
            {
                Owner = ""
            }) &&
            !Same(receipt with
            {
                Request = receipt.Request with
                {
                    Goal = "修改目标"
                }
            }) && !Same(receipt with
            {
                Interaction = "await"
            }),
            "工作记录仅略过非显示的心跳和工具数组，不忽略等待、授权、目标与用户可见状态的变化");
        await Task.Delay(550);
        int quietA = a.Count, quietB = b.Count;
        await Until(() => studio.Remote[a.Key].Jobs[0].LastConfirmed != receipt.LastConfirmed, 5100);
        dashboard.Refresh();
        desk.Content.UpdateLayout();
        Check(ReferenceEquals(watchHistory, Elements(desk.Content).OfType<Button>().Single(b => ControlName(b).StartsWith("观看现场，先"))) &&
            quietA == a.Count && quietB == b.Count, "底层心跳变化不替换观看入口，工作记录页面不请求桌面帧");
        Check(!dashboard.WatchMode, "切换工作记录时还原主导航");
        int requests = b.Lookups;
        var delayed = b.HoldList = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var peerB = studio.Store.Find(b.Key)!;
        long beforePause = studio.Previews.Revision;
        var selection = Scopes.Choose(watchHistory, studio, peerB, null, _ => throw new Exception("迟到的窗口列表不可切换范围"));
        await Until(() => b.Lookups > requests, 3200);
        studio.Previews.Pause(true);
        dashboard.Refresh();
        desk.Save(folder, "history-paused");
        var historyLink = studio.Network.Get(b.Key)!;
        var orig = studio.Remote[b.Key].ViewRevision;
        Check(!watchHistory.IsEnabled && watchHistory.Content as string == "预览已停" &&
            !Scopes.CurrentView(studio, b.Key, historyLink, orig) &&
            navigation.Others(studio, a.Key).All(p => !p.Ready && p.Blocked == studio.Previews.Message),
            "总暂停同步关闭工作记录和切换电脑的观看入口，暂停时不能列出窗口");
        await Scopes.Choose(watchHistory, studio, peerB, null, _ => throw new Exception("暂停期间不得选择窗口"));
        Check(b.Lookups == requests + 1 && quietA == a.Count && quietB == b.Count, "暂停观看时工作记录既不查窗口，也不请求画面");
        studio.Previews.Pause(false);
        dashboard.Refresh();
        b.HoldList = null;
        delayed.TrySetResult();
        await selection.WaitAsync(TimeSpan.FromSeconds(4));
        Check(!studio.Previews.Current(beforePause) && studio.Previews.Current(studio.Previews.Revision) &&
            watchHistory.IsEnabled && Scopes.CurrentView(studio, b.Key, historyLink, orig) && b.Lookups == requests + 1 &&
            navigation.Others(studio, a.Key).All(p => p.Ready) && quietA == a.Count && quietB == b.Count,
            "在窗口列表返回前暂停再恢复，旧查询失效，记录页面继续只显示状态");
        dashboard.ShowPage(0);
        await Task.Delay(450);
        dashboard.Refresh();
        firstPreview = dashboard.Previews.First();
        Check(a.Count == heldCount && firstPreview.Paused && !firstPreview.Fresh, "切回总览保留此路仅状态选择");
        var resume = Elements(firstPreview.View).OfType<Button>().Single(btn => System.Windows.Automation.AutomationProperties.GetName(btn) == "恢复观看");
        resume.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await Until(() => firstPreview.Fresh && a.Count > heldCount);
        Check(!firstPreview.Paused && firstPreview.Proof == "" && desk.Frames.First().Source != null, "恢复后首先等到独立新帧，无控制凭据时只读");
        buttons = Elements(desk.Content).OfType<Button>().Where(TakeAction).ToArray();
        Check(buttons.Length == 2, "恢复后两台设备保留各自接管入口");
        using (var standalone = new MonitorFeed(studio, a.Key, false))
        {
            standalone.SetPace(PreviewPace.Smooth);
            standalone.Target = new(44, 34, "试验_2.blend", "Blender");
            standalone.Begin();
            standalone.View.Height = 160;
            var stack = new StackPanel();
            stack.Children.Add(standalone.View);
            stack.Children.Add(new Border { Height = 850 });
            var scroller = new ScrollViewer { Content = stack };
            using var scene = new TestSurface(new Window { Content = scroller }, 420, 285);
            await Until(() => standalone.Fresh);
            var lastAt = standalone.Last;
            scroller.ScrollToBottom();
            await Until(() => !MonitorFeed.InViewport(standalone.View) && !standalone.Fresh && scene.Frames.Single().Source == null);
            await Task.Delay(890);
            Check(!standalone.Fresh && standalone.Last == lastAt && firstPreview.Fresh, "完全滚出可视区后停止刷新并清空画面，仍可见的小屏继续工作");
            scroller.ScrollToTop();
            await Until(() => standalone.Fresh && standalone.Last > lastAt);
            Check(MonitorFeed.InViewport(standalone.View), "滚回可见区域后重新获取画面");
            var visibleAt = firstPreview.Last;
            lastAt = standalone.Last;
            standalone.View.Visibility = Visibility.Collapsed;
            Check(!standalone.ClockActive && !standalone.Fresh && standalone.Proof == "" && scene.Frames.Single().Source == null,
                "隐藏预览时立即停表，清空旧图和接管凭据");
            await Until(() => firstPreview.Fresh && firstPreview.Last > visibleAt, 6500);
            Check(!standalone.ClockActive && standalone.Last == lastAt && firstPreview.ClockActive,
                "隐藏预览不会唤醒计时器，独立画面仍在更新");
            standalone.View.Visibility = Visibility.Visible;
            await Until(() => standalone.Fresh && standalone.Last > lastAt);
            Check(standalone.ClockActive, "再次显示后唤醒取帧并重启过期检查");
        }
        var friend = studio.Store.Find(a.Key)!;
        var little = new Mini(studio, friend, new(0, 0, "整个桌面")) { ShowRecords = _ => throw new InvalidOperationException("未点击记录") };
        using var mini = new TestSurface(little, 330, 234);
        var largePreview = new Viewer(studio, friend, new(42, 32, "灯塔海岸 · 关卡预览", "UnrealEditor", true));
        using var viewer = new TestSurface(largePreview, 715, 424);
        await Until(() => mini.Frames.Any(i => i.Source != null) && viewer.Frames.Any(i => i.Source != null));
        await Task.Delay(700);
        mini.Save(folder, "live-mini");
        viewer.Save(folder, "live-viewer");
        var viewFeed = largePreview.Preview;
        viewFeed.Magnify(2.25);
        viewFeed.CenterAt(new(.43, .51));
        viewer.Save(folder, "live-viewer-zoom");
        Check(viewer.Frames.Count() == 2 && viewer.Frames.First().Source != null &&
            ReferenceEquals(viewer.Frames.First().Source, viewer.Frames.Last().Source) &&
            !viewFeed.PointAt(new(360, 210), out _, out _),
            "只读放大显示定位图，共用同一个解码对象，放大时不输出控制坐标");
        Check(little.Preview.View.ToolTip == null && viewFeed.View.ToolTip == null && firstPreview.View.ToolTip == null,
            "观看画面本身不再弹出遮盖内容的浮动提示");
        viewFeed.Magnify(0);
        Check(viewer.Frames.Last().Source == null && viewFeed.Zoom == 1 &&
            viewer.Frames.First().Source != null, "恢复适应大小同时清空定位图而保留主图");
        Check(Elements(mini.Content).OfType<Button>().Any(u => u.Content is "接管" && u.IsEnabled),
            "最小尺寸置顶小屏能识别控制权限");
        var fold = Elements(mini.Content).OfType<Button>().Single(u => u.Content is "精简");
        void ChangeMini()
        {
            fold.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            mini.Content.Width = little.Width;
            mini.Content.Height = little.Height;
            mini.Content.UpdateLayout();
        }
        little.Width = 330;
        little.Height = 234;
        ChangeMini();
        await Task.Delay(320);
        mini.Save(folder, "live-mini-compact");
        var smallSource = Elements(mini.Content).OfType<Button>().Single(b => ControlName(b).StartsWith("切换观看范围 · "));
        var sourceBox = (Border)smallSource.Parent;
        Check(smallSource.IsVisible && smallSource.IsEnabled && smallSource.IsHitTestVisible &&
            smallSource.Content is "整个桌面  ▾" && sourceBox.TranslatePoint(new(), mini.Content).Y < 68,
            "精简后可直接从左上角切换观看范围");
        var timeButton = Elements(mini.Content).OfType<Button>().Single(b => System.Windows.Automation.AutomationProperties.GetName(b).StartsWith("预览速度"));
        var neighborButton = Elements(firstPreview.View).OfType<Button>().Single(b => System.Windows.Automation.AutomationProperties.GetName(b).StartsWith("预览速度"));
        little.Preview.RevealBadge();
        firstPreview.PinBadge(true);
        var beforeIdle = little.Preview.Last;
        await Until(() => timeButton.Opacity == 0, 5200);
        mini.Save(folder, "live-mini-clean");
        Check(sourceBox.Opacity == 0 && !smallSource.IsHitTestVisible && smallSource.Focusable,
            "精简范围按钮和时间条一起收起，隐藏时不会挡住鼠标，仍可按 Tab 调出");
        Check(timeButton.IsVisible && timeButton.Focusable && !timeButton.IsHitTestVisible &&
            little.Preview.Fresh && little.Preview.Last > beforeIdle && firstPreview.Fresh && neighborButton.Opacity == 1 &&
            neighborButton.IsHitTestVisible, "精简小屏自动让出全幅画面，隐藏的时间条不挡点击，另一张卡可独立常显");
        firstPreview.PinBadge(false);
        little.Preview.RevealBadge();
        Check(timeButton.Opacity == 1 && timeButton.IsHitTestVisible && little.Preview.Fresh &&
            ToolTipService.GetShowsToolTipOnKeyboardFocus(timeButton) == false,
            "调出时间与速度时保留最新一帧，不重置预览");
        var priorSource = little.Preview.Target;
        var otherSource = firstPreview.Target;
        little.Preview.SetTarget(new(43, 33, "灯塔海岸 · 镜头清单", "Codex"));
        await Until(() => little.Preview.Fresh);
        mini.Save(folder, "live-mini-source");
        Check(sourceBox.Opacity == 1 && smallSource.IsHitTestVisible &&
            smallSource.Content is "单窗 · Codex  ▾" && ControlName(smallSource).EndsWith("灯塔海岸 · 镜头清单") &&
            firstPreview.Target == otherSource && little.Preview.Proof == "",
            "精简小屏可辨认单窗所属应用，无整机凭据，总览观看范围独立");
        little.Preview.Magnify(2.5);
        little.Preview.CenterAt(new(.3, .48));
        mini.Save(folder, "live-mini-zoom");
        var map = Elements(mini.Content).OfType<Border>().Single(u => System.Windows.Automation.AutomationProperties.GetName(u).StartsWith("放大位置"));
        Check(smallSource.TranslatePoint(new(smallSource.ActualWidth, 0), mini.Content).X + 4 <
            map.TranslatePoint(new(), mini.Content).X, "最小精简尺寸左上角的范围选择与右侧定位图互不遮挡");
        Check(map.IsVisible && map.ActualWidth < little.Width * .32 &&
            map.TranslatePoint(new(map.ActualWidth, map.ActualHeight), mini.Content).Y < little.Height - 48,
            "精简小屏的放大定位图不遮挡底部状态和速度入口");
        little.Preview.Magnify(0);
        little.Preview.SetTarget(priorSource);
        await Until(() => little.Preview.Fresh);
        Check(little.Compact && little.Width == 282 && fold.Content is "展开" &&
            Elements(mini.Content).OfType<Button>().Any(u => u.Content is "接管" && u.IsVisible && u.IsEnabled) &&
            Elements(mini.Content).OfType<Button>().All(u => u.Content is not "放大" || !u.IsVisible) &&
            mini.Frames.Any(i => i.Source != null), "精简小屏保留新帧和接管按钮，收起工具栏");
        var activityChip = Elements(mini.Content).OfType<Button>().Single(b => System.Windows.Automation.AutomationProperties.GetName(b).StartsWith("运行 1，查看工作列表"));
        var chipName = Elements(mini.Content).OfType<TextBlock>().Single(b => b.Text == friend.Name);
        Check(activityChip.IsVisible && activityChip.ActualWidth >= 38 && activityChip.ActualHeight >= 20 &&
            chipName.ActualWidth >= FittedName.Width(chipName, friend.Name) - 1 && chipName.TranslatePoint(new(chipName.ActualWidth, 0), mini.Content).X <= activityChip.TranslatePoint(new(), mini.Content).X + 1,
            "精简小屏标题不挤压工作入口，当前状态可以直接打开列表");
        var liveA = studio.Remote[a.Key];
        Check(Mini.CompactActivity(liveA, false).Label == "离线" &&
            Mini.CompactActivity(liveA with
            {
                Controller = "丙机"
            }, true).Label == "接管中" &&
            Mini.CompactActivity(liveA with
            {
                Reserved = true
            }, true).Label == "自用" &&
            Mini.CompactActivity(liveA with
            {
                Jobs = [liveA.Jobs[1]]
            }, true).Label == "排队 1" &&
            Mini.CompactActivity(liveA with
            {
                Jobs = [liveA.Jobs[0] with { State = "waiting" }]
            }, true).Label == "待处理",
            "精简角标优先呈现断线、接管、自用和待处理，区别排队与运行");
        ChangeMini();
        Check(!smallSource.IsVisible && ControlName(smallSource) == "" && smallSource.Content is "",
            "展开后移除精简入口及所在窗口标题");
        Check(!activityChip.IsVisible, "展开后只显示底部的工作列表入口");
        Check(!little.Compact && little.Width == 330 && little.Height == 234 && fold.Content is "精简" &&
            Elements(mini.Content).OfType<Button>().Any(u => u.Content is "放大" && u.IsVisible),
            "再次展开恢复尺寸、工具栏与放大入口");
        using (var passive = new TestSurface(new Mini(studio, friend, new(0, 0, "整个桌面"), PreviewPace.Paused), 330, 234))
        {
            await Task.Delay(700);
            Check(!passive.Frames.Any(f => f.Source != null) &&
                Elements(passive.Content).OfType<Button>().Where(u => u.Content is "放大" || TakeAction(u)).All(u => !u.IsEnabled),
                "只看状态的小屏初次打开不取帧，不提供失效的放大或接管");
        }
        var work = little.WorkPanel();
        void PanelSnapshot(MiniWork popup, string file)
        {
            var view = popup.Panel;
            popup.Refresh();
            view.Measure(new(view.Width, double.PositiveInfinity));
            view.Arrange(new Rect(view.DesiredSize));
            view.UpdateLayout();
            Ui.Snapshot(view, Path.Combine(folder, file + ".png"));
        }
        PanelSnapshot(work, "live-mini-work");
        Check(Elements(work.Panel).OfType<TextBlock>().Any(t => t.Text.Contains("独占任务未结束")) &&
            Elements(work.Panel).OfType<TextBlock>().Any(t => t.Text.Contains("已运行")) &&
            Elements(work.Panel).OfType<Button>().Count(u => System.Windows.Automation.AutomationProperties.GetName(u).StartsWith("工作详情 · ")) == 2,
            "小屏直接列出正在执行和排队原因，并可点开两项详情");
        string pickedThread = "?";
        var rightMini = new Mini(studio, studio.Store.Find(b.Key)!, firstPreview.Target) { ShowRecords = id => pickedThread = id };
        var workB = rightMini.WorkPanel();
        PanelSnapshot(workB, "live-mini-native");
        Check(Elements(workB.Panel).OfType<TextBlock>().Any(t => t.Text.Contains("原生端持有")),
            "小屏工作列表保留原生线程待核对提示");
        Elements(workB.Panel).OfType<Button>().Single(btn => ControlName(btn).StartsWith("查看原生线程记录")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(pickedThread == studio.Remote[b.Key].Codex.External.Single().Id, "置顶小屏工作列表向看板传递原生线程号");
        Elements(workB.Panel).OfType<Button>().Single(btn => ControlName(btn) == "查看全部记录" ||
            Elements(btn).OfType<TextBlock>().Any(t => t.Text == "查看全部记录")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(pickedThread == "", "置顶小屏的全部记录不会沿用之前的线程筛选");
        rightMini.Close();
        var pickedA = dashboard.Previews[0];
        var pickedB = dashboard.Previews[1];
        var linkA = studio.Network.Get(a.Key)!;
        var linkB = studio.Network.Get(b.Key)!;
        long revisionA = studio.Remote[a.Key].ViewRevision;
        long revisionB = studio.Remote[b.Key].ViewRevision;
        Check(Scopes.Valid(studio, a.Key, linkA, pickedA, revisionA) && !Scopes.Valid(studio, a.Key, linkA, pickedA, revisionA - 1) &&
            !Scopes.Valid(studio, a.Key, linkB, pickedA, revisionA), "窗口菜单绑定当前设备、会话和共享版本");
        var beforeA = linkA.Desktops.Read();
        var winA = linkA.Windows.Read();
        Check(beforeA.Frames > 0 && winA.Frames > 0 && beforeA.JpegBytes > 0 && winA.JpegBytes > 0 &&
            beforeA.Frames + winA.Frames <= a.Count && !linkB.Windows.Read().Present,
            "共享的单窗和整机画面按连接分别计数，不因多个消费界面重复累计");
        var privateMetrics = Obj(Health.Snapshot(studio))["peers"]!.AsArray();
        var localMetrics = Obj(Health.Snapshot(studio, true))["peers"]!.AsArray().Single(p => p.Str("key") == a.Key)!;
        var timing = localMetrics["windowPreview"]!["samples"]!.AsArray();
        Check(privateMetrics.All(p => p!["windowPreview"]?["samples"] == null) && timing.Count > 0 &&
            timing.All(t => t!.AsObject().Count == 5 && t.AsObject().All(kv => kv.Value is System.Text.Json.Nodes.JsonValue n &&
                n.GetValueKind() == System.Text.Json.JsonValueKind.Number)),
            "本机只读诊断只按需返回序号、时间、时延、画面年龄估计和字节数");
        var diagnostics = new EventPanel(studio);
        diagnostics.Refresh();
        var pane = new Grid { Width = 664, Height = 336, Background = Ui.Brush("Back"), ClipToBounds = true };
        pane.Children.Add(diagnostics.Body);
        pane.Measure(new Size(664, 336));
        pane.Arrange(new Rect(0, 0, 664, 336));
        pane.UpdateLayout();
        Ui.Snapshot(pane, Path.Combine(folder, "live-stats.png"));
        Check(Elements(pane).OfType<TextBlock>().Count(t => t.Text.Contains("重复画面")) == 3,
            "活动页显示两台测试机的三路取帧信息");
        var second = desk.Frames.Last().Source;
        viewFeed.Magnify(3);
        little.Preview.Magnify(2.5);
        await Until(() => viewer.Frames.All(i => i.Source != null) && mini.Frames.All(i => i.Source != null));
        await a.Pause();
        Check(!leftDesk.Current(navigation.Others(studio, b.Key).Single()) && rightDesk.Current(navigation.Others(studio, a.Key).Single()),
            "切换看屏菜单在停止共享通知到达时立即使本路选择失效，其它电脑保持可选");
        Check(!Scopes.CurrentView(studio, a.Key, linkA, revisionA) && Scopes.CurrentView(studio, b.Key, linkB, revisionB),
            "工作详情的观看入口在授权变化后停止接受旧名单，其余设备可选");
        Check(!Scopes.Valid(studio, a.Key, linkA, pickedA, revisionA) && Scopes.Valid(studio, b.Key, linkB, pickedB, revisionB),
            "停止共享通知立即作废本路窗口选择，邻屏不受影响");
        await Until(() => desk.Frames.First().Source == null && mini.Frames.All(i => i.Source == null) && viewer.Frames.All(i => i.Source == null));
        Check(!map.IsVisible && !viewFeed.Fresh && viewFeed.Proof == "" && little.Preview.Proof == "",
            "暂停共享立即清除小屏和单窗的主图、放大定位图与整机凭据");
        await Until(() => desk.Frames.Last().Source != null && !ReferenceEquals(second, desk.Frames.Last().Source));
        dashboard.Refresh();
        desk.Save(folder, "live-paused");
        PanelSnapshot(work, "live-mini-no-preview");
        Check(Elements(work.Panel).OfType<TextBlock>().Any(t => t.Text.Contains("独占任务未结束")) &&
            !Elements(work.Panel).OfType<TextBlock>().Any(t => t.Text.Contains("离线快照")),
            "对方暂停共享画面时仍能看工作和队列");
        Check(buttons.All(u => !u.IsEnabled), "一路暂停，卡片、小屏及单窗抹除旧画面，另一路继续接收新帧");
        b.Disconnect();
        await Until(() => !studio.IsFresh(b.Key) && desk.Frames.Last().Source == null);
        dashboard.Refresh();
        desk.Save(folder, "live-disconnected");
        Check(!Scopes.CurrentView(studio, b.Key, linkB, revisionB), "断开后工作记录的旧窗口列表无法开启观看");
        Check(!Scopes.Valid(studio, b.Key, linkB, pickedB, revisionB), "断线后不能复用旧窗口菜单");
        Check(!rightDesk.Current(navigation.Others(studio, a.Key).Single()), "断开的观看目标不能继续使用原先设备列表");
        PanelSnapshot(workB, "live-mini-offline");
        Check(Elements(workB.Panel).OfType<TextBlock>().Any(t => t.Text.Contains("离线快照")) &&
            Elements(workB.Panel).OfType<TextBlock>().Any(t => t.Text.Contains("断线前记录")) &&
            !Elements(workB.Panel).OfType<TextBlock>().Any(t => t.Text.Contains("已运行")),
            "小屏展开时断线，工作记录立即切为离线快照");
        Check(Elements(desk.Content).OfType<TextBlock>().Any(t => t.Text.StartsWith("最后画面")),
            "断线清除旧图并显示最后取帧时间");
        Check(Elements(desk.Content).OfType<TextBlock>().Any(t => t.Text == "上次 · 工作中") &&
            Elements(desk.Content).OfType<TextBlock>().Any(t => t.Text.StartsWith("断线前记录")), "离线执行和时长明确标为历史快照");
        Check(a.Unexpected == 0 && b.Unexpected == 0, "整个联调只查询状态和画面，未尝试键鼠、切换或控制");
        await ScreenWallChecks(folder, root);
        await WindowReviewChecks(root, folder);
        await OverviewChoiceChecks(root, folder);
        await EndpointUi(root, folder);
        await EntryPanelChecks(folder, root);
        ProjectPaneChecks(folder);
        GuideCases(folder);
        await ZoomExercise(folder, root);
        await RouteChecks(folder);
    }
}
