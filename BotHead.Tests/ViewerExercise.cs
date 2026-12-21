using BotHead;
using System.IO;
using System.Net;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Input;
using System.Windows.Controls;
using static BotHead.Util;

internal static partial class Tests
{
    // Optional visible UI exercise. Every endpoint uses a new loopback
    // identity and a synthetic image. Neither OS input nor app launch is wired.
    static async Task ViewerExercise(string folder, bool scenesOnly = false)
    {
        Directory.CreateDirectory(folder);
        var root = Path.Combine(folder, "scratch-" + Id());
        int port = Free(), frames = 0, lookups = 0, orders = 0, bars = 0;
        using var a = new Studio(Path.Combine(root, "sender"), Free(), new FakeDesktop());
        var keys = new System.Collections.Concurrent.ConcurrentQueue<Stroke>();
        using var b = new Studio(Path.Combine(root, "demo"), port, new FakeDesktop { AfterSend = e => keys.Enqueue(e) });
        using var c = new PatternPeer(Path.Combine(root, "other"), false);
        b.Store.Change(s => s.Alias = scenesOnly ? "办公室" : "合成测试机");
        b.Queue.Launch = _ => throw new InvalidOperationException("测试禁止实际执行");
        b.Codex.Info = b.Codex.Info with
        {
            Checked = Now,
            Status = "模拟就绪"
        };
        b.Agy.Info = b.Agy.Info with
        {
            Checked = Now,
            Status = "未打开"
        };
        b.ShowController = _ => { bars++; return Task.CompletedTask; };
        a.Network.Confirm = b.Network.Confirm = _ => Task.FromResult<Access?>(new(true, true, true));
        a.Network.Handle = (l, op, data) => op is "status" or "controlEnded" ? a.Handle(l, op, data) :
            throw new InvalidOperationException("测试发起端仅返回设备状态和接收交还通知");
        Job paused = null!;
        var home = new ViewTarget(442, 123, scenesOnly ? "销售周报" : "联调 · 同一窗口", "BotHead", ProcessBorn: 100);
        var selected = home;
        int desktopReads = 0;
        int advanced = 0;
        string delayOp = "";
        TaskCompletionSource? waiting = null, proceed = null;
        var doc = scenesOnly ? DocumentSample() : null;
        var path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Web", "Wallpaper", "Windows", "img0.jpg");
        BotHead.Frame? wallpaper = null;
        if (scenesOnly && File.Exists(path))
        {
            using var image = new System.Drawing.Bitmap(path);
            wallpaper = BotHead.Screen.Encode(image, 1280, 0, 0);
        }
        b.Network.Handle = async (link, op, data) =>
        {
            if (op == "windows")
                return new
                {
                    items = new[] { Volatile.Read(ref selected) }
                };
            if (op == "frame")
            {
                if (data["hwnd"]?.GetValue<long>() != 0)
                {
                    var target = Volatile.Read(ref selected);
                    Require(data["hwnd"]?.GetValue<long>() == target.Hwnd && data.Num("pid") == target.Process, "非演练窗口");
                    int sequence = Interlocked.Increment(ref frames);
                    if (doc != null)
                        return new BotHead.Frame(doc, 1184, 704, Now, target.Hwnd, target.Process, Caption: target.Title);
                    return PatternPeer.DrawPattern(true, sequence, data.Num("width"), target.Hwnd, target.Process)
                        with
                    {
                        Caption = target.Title
                    };
                }
                Interlocked.Increment(ref desktopReads);
                int serial = Interlocked.Increment(ref frames);
                var frame = wallpaper == null ? PatternPeer.DrawPattern(true, serial, data.Num("width"), 0, 0)
                    : wallpaper with { Captured = Now };
                return frame with
                {
                    Proof = link.Preview.Mint(DisplayLayout.Current)
                };
            }
            if (op == "nativeCheck")
            {
                Require(data.Str("id") == paused.Id && !b.Control.Busy, "交还前不能继续");
                Interlocked.Increment(ref lookups);
                await Task.Delay(175);
                return Volatile.Read(ref advanced) > 0 ? NativeCheck.For(paused, "advanced", "后续测试回合已出现") :
                    NativeCheck.For(paused, "verified", "模拟中断回执", "interrupted");
            }
            if (op == "resumeJob")
            {
                Require(!b.Control.Busy && Volatile.Read(ref advanced) == 0, "已改变的回合不能继续");
                Interlocked.Increment(ref orders);
            }
            Require(op is "status" or "query" or "controlPlan" or "acquire" or "release" or "input" or "resumeJob",
                "不支持此联调操作");
            var reply = await b.Handle(link, op, data);
            if (op == Volatile.Read(ref delayOp))
            {
                var wait = proceed!.Task;
                waiting!.TrySetResult();
                await wait.WaitAsync(TimeSpan.FromSeconds(4));
            }
            return reply;
        };
        b.Network.Start();
        b.Network.PairMode(true);
        await Task.Delay(150);
        await a.Network.Join(IPAddress.Loopback, b.Identity.Key, true, port);
        await c.Join(a);
        var job = b.Queue.Receive(a.Identity.Key, new("test-handoff", "lab", scenesOnly ? "核对本周的销售报表" : "窗口联调 · 测试场景的晨雾与能见度", "仅用于回环"));
        paused = b.Queue.Update(job.Id, j => j with
        {
            State = "paused",
            Reason = "原生回合已中断，可在同一线程继续",
            Started = Now,
            Turn = Guid.NewGuid().ToString(),
            Thread = Guid.NewGuid().ToString(),
            NativeProject = Guid.NewGuid().ToString(),
            LastConfirmed = Now
        });
        a.Store.Change(s => s.Sent.Add(job.Id, new(b.Identity.Key, job.Id, job.Digest, paused.State, job.Request.Title, Now, paused)));
        await Until(() => a.IsFresh(b.Identity.Key) && a.IsFresh(c.Key) &&
            a.Remote[b.Identity.Key].Jobs.Any(j => j.Id == paused.Id), 10000);
        var peer = a.Store.Find(b.Identity.Key)!;
        var first = new Mini(a, peer, new(0, 0, "整个桌面"));
        var next = new Mini(a, a.Store.Find(c.Key)!, new(0, 0, "整个桌面")) { Left = SystemParameters.WorkArea.Left + 14, Top = SystemParameters.WorkArea.Top + 14 };
        var route = new ViewerRoute(new Dictionary<string, ViewTarget> { [peer.Id] = home })
        {
            Receipt = ViewerReceipt.From(a, peer, paused)
        };
        var window = new Viewer(a, peer, route: route)
        {
            Width = scenesOnly ? 940 : 728,
            Height = scenesOnly ? 636 : 492,
            Title = "BotHead · 仅回环交接演练"
        };
        var content = (FrameworkElement)window.Content;
        Button? ButtonFor(string label) => Elements(content).OfType<Button>().FirstOrDefault(u =>
            u.IsVisible && u.IsEnabled && (u.Content as string == label || AutomationProperties.GetName(u) == label));
        string Texts() => string.Join(" ", Elements(content).OfType<TextBlock>().Where(n => n.IsVisible).Select(n => n.Text));
        bool Has(string text) => Texts().Contains(text);
        void Save(string file)
        {
            content.UpdateLayout();
            Ui.Snapshot(content, Path.Combine(folder, file + ".png"));
        }
        void Click(string label)
        {
            var btn = ButtonFor(label) ?? throw new Exception("缺少测试入口 " + label);
            btn.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }
        bool ReadKey(Key key)
        {
            var input = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(window)!, Environment.TickCount, key)
            {
                RoutedEvent = Keyboard.PreviewKeyDownEvent
            };
            window.RaiseEvent(input);
            return input.Handled;
        }
        bool CycleViewer()
        {
            var input = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(window)!, Environment.TickCount, Key.F6)
            {
                RoutedEvent = Keyboard.PreviewKeyDownEvent
            };
            window.RaiseEvent(input);
            var release = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(window)!, Environment.TickCount, Key.F6)
            {
                RoutedEvent = Keyboard.PreviewKeyUpEvent
            };
            window.RaiseEvent(release);
            return input.Handled;
        }
        async Task Acquire()
        {
            await Until(() => window.IsActive && ButtonFor("接管整机") != null, 14000);
            Click("接管整机");
            await Until(() => b.Control.Busy && ButtonFor("交还并继续") != null, 5500);
        }
        try
        {
            first.Show();
            next.Show();
            await Until(() => frames > 0 && c.Count > 0);
            window.Show();
            window.Activate();
            await Until(() => window.Preview.Fresh && window.IsActive, 6500);
            var preview = window.Preview;
            Check(preview.Target == home && preview.Proof == "", "按原范围打开时只读指定窗口，不提前获取整机凭据");
            if (scenesOnly)
            {
                await Acquire();
                await Until(() => a.Remote[peer.Id].Controller != "", 5500);
                Save("take");
                Check(ReadKey(Key.Escape), "Esc 只交还键鼠");
                await Until(() => !b.Control.Busy && preview.Fresh && preview.Target == home &&
                    ButtonFor("继续原线程") != null, 6000);
                var takeButton = Elements(content).OfType<Button>().Single(u => AutomationProperties.GetAutomationId(u) == "BotHead.Takeover");
                Check(!AutomationProperties.GetName(takeButton).Contains("正在操作"), "已确认交还后按钮不沿用过期的操作状态");
                await Until(() => ButtonFor("接管整机") != null, 7500);
                Save("returned");
                Check(keys.IsEmpty && orders == 0 && preview.Proof == "", "交还后恢复原单窗，不发送键鼠，不启动新回合");
                Click("继续原线程");
                await Until(() => !b.Control.Busy && orders == 1 && Has("同一线程续作"), 6500);
                var resumed = b.Store.Read(s => s.Jobs.Values.Single(j => j.Request.Parent == paused.Id));
                Check(resumed.State == "queued" && resumed.Thread == paused.Thread && resumed.PriorTurn == paused.Turn &&
                    keys.IsEmpty && orders == 1, "明确继续后只排入一项原线程工作，未启动真实客户端");
                Save("resumed");
                return;
            }
            Button StatAction(Border panel, string name) => Elements(panel).OfType<Button>()
                .Single(u => AutomationProperties.GetName(u) == name);
            await Until(() => preview.RecentUpdates >= 5);
            int beforeStats = Volatile.Read(ref desktopReads);
            Click("画面质量");
            Check(preview.StatsVisible, "首次点击打开画面质量和间隔面板");
            await Until(() => preview.StatsPanel?.IsVisible == true);
            var quality = preview.StatsPanel!;
            quality.UpdateLayout();
            Ui.Snapshot(quality, Path.Combine(folder, "viewer-updates.png"));
            var oldSetting = StatAction(quality, "节流");
            int beforeTick = preview.RecentUpdates;
            await Until(() => preview.RecentUpdates > beforeTick || preview.RecentUpdates == PreviewTrend.Limit);
            Check(preview.StatsVisible && preview.Target == home && preview.Quality == "自动" &&
                !b.Control.Busy && keys.IsEmpty && preview.Proof == "" && Volatile.Read(ref desktopReads) == beforeStats,
                "单窗画面设置随原有更新刷新，不读取整机画面或申请控制");
            StatAction(quality, "高清").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await Until(() => !preview.StatsVisible && window.IsActive);
            Check(preview.Quality == "高清" && preview.Target == home && keys.IsEmpty, "选择高清仅改变这一处的画面质量");
            Click("画面质量");
            Check(preview.StatsVisible, "更改画质后立即重新打开，仍然显示本窗口的更新情况");
            await Until(() => preview.StatsPanel?.IsVisible == true && preview.StatsPanel != quality);
            oldSetting.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(preview.StatsVisible && preview.Quality == "高清" && ButtonFor("画面质量")?.IsHitTestVisible == false,
                "迟到的旧菜单事件不覆盖新设置、关闭新面板或提前恢复按钮");
            StatAction(preview.StatsPanel!, "自动").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await Until(() => !preview.StatsVisible && window.IsActive && preview.Quality == "自动");
            await Until(() => ButtonFor("返回详情") != null);
            Save("receipt");
            Check(ReadKey(Key.F7), "只读时 F7 打开对应的本机工作详情");
            var details = Application.Current.Windows.OfType<Window>().Single(w => w.Title.Contains("工作详情"));
            details.UpdateLayout();
            Check(Elements((FrameworkElement)details.Content).OfType<TextBlock>().Any(t => t.Text == "任务 " + job.Id) &&
                keys.IsEmpty && orders == 0 && !b.Control.Busy && preview.Target == home,
                "工作详情指向原任务编号，未切换观看范围、启动任务或发送按键");
            details.Close();
            window.Activate();
            await Until(() => window.IsActive && preview.Fresh);
            // Model an ordinary large view started from the dashboard. This
            // uses the same popup and job handler as a real F7 / pointer click.
            int beforeWork = Volatile.Read(ref desktopReads);
            var origin = route.Receipt;
            route.Receipt = null;
            await Until(() => ButtonFor("查看工作") != null);
            Check(ReadKey(Key.F7) && window.WorkVisible, "大图未指定回执时 F7 先展示本机工作列表");
            await Until(() => window.WorkContent?.IsVisible == true);
            var sheet = window.WorkContent!;
            sheet.UpdateLayout();
            Ui.Snapshot(sheet, Path.Combine(folder, "viewer-work.png"));
            Button ForJob(Border panel) => Elements(panel).OfType<Button>().Single(u =>
                AutomationProperties.GetName(u) == "工作详情 · " + paused.Request.Title);
            var expired = ForJob(sheet);
            var dismiss = Elements(sheet).OfType<Button>().Single(u => AutomationProperties.GetName(u) == "收起大图工作列表");
            dismiss.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await Until(() => window.IsActive && !window.WorkVisible);
            Click("查看工作");
            await Until(() => window.WorkContent?.IsVisible == true && window.WorkContent != sheet);
            expired.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(window.WorkVisible && !Application.Current.Windows.OfType<Window>().Any(w => w.Title.Contains("工作详情")),
                "已收起的工作列表不能从过期入口再打开详情");
            ForJob(window.WorkContent!).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            details = Application.Current.Windows.OfType<Window>().Single(w => w.Title.Contains("工作详情"));
            details.UpdateLayout();
            Check(!window.WorkVisible && Elements((FrameworkElement)details.Content).OfType<TextBlock>().Any(t => t.Text == "任务 " + paused.Id) &&
                keys.IsEmpty && preview.Target == home && !b.Control.Busy && orders == 0 && Volatile.Read(ref desktopReads) == beforeWork,
                "选择大图列表的一项工作只开本机详情，保留同一单窗，未读取整机画面或发送输入");
            details.Close();
            window.Activate();
            await Until(() => window.IsActive && preview.Fresh);
            var originalSize = new Size(window.ActualWidth, window.ActualHeight);
            var originalLink = preview.LastLink;
            Check(ReadKey(Key.F11) && window.WindowStyle == WindowStyle.None, "只读大图用 F11 进入全屏");
            await Until(() => window.IsActive && preview.Fresh && ButtonFor("退出全屏") != null);
            await Task.Delay(300);
            Save("full-view");
            double fullWidth = preview.View.ActualWidth, fullHeight = preview.View.ActualHeight;
            Check(fullHeight >= content.ActualHeight - 2 && fullWidth >= content.ActualWidth - 2 &&
                preview.LastLink == originalLink && preview.Target == home && preview.Proof == "",
                "全屏读图覆盖内容区，不重建连接或扩大观看范围");
            await Until(() => window.BarsHidden, 8800);
            Save("full-quiet");
            Check(ButtonFor("接管整机") == null && ButtonFor("退出全屏") == null && Has("只读") && Has("合成测试机") &&
                Has("单窗") && preview.View.ActualHeight == fullHeight && preview.View.ActualWidth == fullWidth &&
                keys.IsEmpty && !b.Control.Busy, "只读全屏闲置后保留设备与范围，画面不移动，接管入口不可误触");
            ReadKey(Key.Tab);
            content.UpdateLayout();
            Check(!window.BarsHidden && ButtonFor("退出全屏") != null && ButtonFor("接管整机") != null &&
                preview.View.ActualHeight == fullHeight && keys.IsEmpty, "Tab 唤回控制条，仍只读并保持画面尺寸");
            await Until(() => window.BarsHidden, 8800);
            Check(ReadKey(Key.F7) && window.WorkVisible, "全屏工具栏收起后 F7 可调出当前电脑工作");
            await Until(() => window.WorkContent?.IsVisible == true);
            await Task.Delay(ViewerScreen.Delay + 380);
            Check(!window.BarsHidden && window.WorkVisible && keys.IsEmpty && !b.Control.Busy, "只读全屏查看工作时工具栏保持可见");
            var target = Elements(window.WorkContent!).OfType<Button>().First();
            var closeKey = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(target)!, Environment.TickCount, Key.Escape)
            {
                RoutedEvent = Keyboard.PreviewKeyDownEvent
            };
            target.RaiseEvent(closeKey);
            await Until(() => !window.WorkVisible && window.IsActive);
            Check(closeKey.Handled && window.WindowStyle == WindowStyle.None && preview.Target == home, "Esc 先收起工作列表，仍在原单窗全屏");
            route.Receipt = origin;
            await Until(() => ButtonFor("返回详情") != null);
            Click("固定工具栏");
            await Task.Delay(ViewerScreen.Delay + 450);
            Save("full-pinned");
            Check(preview.View.ActualHeight < fullHeight - 75 && !window.BarsHidden && ButtonFor("取消固定工具栏") != null &&
                preview.Fresh && originalLink == preview.LastLink && keys.IsEmpty, "固定工具栏时保留完整的可见画面，不因闲置消失");
            Click("取消固定工具栏");
            content.UpdateLayout();
            Check(preview.View.ActualHeight == fullHeight && !window.BarsHidden &&
                ButtonFor("固定工具栏") != null, "解除固定后先显示工具栏，恢复全屏画面");
            Check(ReadKey(Key.Escape) && window.WindowStyle == WindowStyle.SingleBorderWindow, "只读全屏用 Esc 恢复窗口");
            await Task.Delay(400);
            Check(Math.Abs(window.ActualWidth - originalSize.Width) < 3 && Math.Abs(window.ActualHeight - originalSize.Height) < 3 &&
                preview.LastLink == originalLink && preview.Fresh && preview.Target == home && keys.IsEmpty && orders == 0,
                "返回原窗口恢复尺寸与同一单窗，未交接或发送按键");
            var pinnedAfter = new Mini(a, peer, new(0, 0, "整个桌面"));
            try
            {
                window.RegisterPin(pinnedAfter);
                pinnedAfter.SetShelved(false);
                Check(!pinnedAfter.IsVisible && !pinnedAfter.Preview.Active && !pinnedAfter.Preview.Fresh &&
                    !first.IsVisible && next.IsVisible && window.IsActive,
                    "已有大图时新增同机置顶小屏也让位，不抢焦点或遮挡大图");
                pinnedAfter.SetShelved(true);
                pinnedAfter.TrackViewer(a, peer.Id, window, false);
                Check(!pinnedAfter.IsVisible && pinnedAfter.Preview.Proof == "" && pinnedAfter.Shelved,
                    "大图解除让位时不会恢复手动隐藏的小屏");
            }
            finally { pinnedAfter.Close(); }
            var scope = new ViewTarget(43, 33, "灯塔海岸 · 镜头清单", "Codex");
            await Until(() => next.Preview.Fresh);
            next.Preview.RevealBadge();
            Check(next.Preview.OpenSpeeds(), "置顶小屏从时间按钮展开此次更新间隔");
            await Until(() => next.Preview.StatsPanel?.IsVisible == true);
            var speeds = next.Preview.StatsPanel!;
            speeds.UpdateLayout();
            Ui.Snapshot(speeds, Path.Combine(folder, "mini-updates.png"));
            var staleSpeed = StatAction(speeds, "低频");
            StatAction(speeds, "流畅").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(next.Preview.Pace == PreviewPace.Smooth && !next.Preview.StatsVisible &&
                preview.Quality == "自动" && next.Preview.RecentUpdates == 0, "速度切换清空此前的更新统计，另一台的画质不变");
            await Until(() => next.Preview.Fresh && next.Preview.RecentUpdates > 0);
            next.Preview.RevealBadge();
            Check(next.Preview.OpenSpeeds(), "更换速度后可重新查看统计");
            await Until(() => next.Preview.StatsPanel?.IsVisible == true);
            var oldSurface = StatAction(next.Preview.StatsPanel!, "只看状态");
            next.Preview.SetPace(PreviewPace.Smooth);
            next.Preview.SetTarget(scope);
            staleSpeed.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            oldSurface.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(!next.Preview.StatsVisible && next.Preview.RecentUpdates == 0 &&
                next.Preview.Pace == PreviewPace.Smooth && !next.Preview.Paused && keys.IsEmpty && !b.Control.Busy,
                "观看范围改变立即清除图表，过期按钮不能改变速度或暂停新的窗口");
            window.Activate();
            await Until(() => next.Preview.Fresh && next.Preview.Proof == "");
            first.SetShelved(true);
            next.SetShelved(true);
            await Task.Delay(350);
            int quiet = c.Count;
            await Task.Delay(1350);
            Check(!next.IsVisible && !next.Preview.Fresh && !next.Preview.ClockActive && next.Preview.RecentUpdates == 0 && next.Preview.Proof == "" &&
                c.Count == quiet && preview.Fresh && window.IsActive && keys.IsEmpty,
                "临时隐藏清空小屏和凭据并停止取帧，正在看的大图不受影响");
            first.SetShelved(false);
            next.SetShelved(false);
            await Until(() => next.Preview.Fresh);
            Check(!first.IsVisible && next.IsVisible && next.Preview.Target == scope &&
                next.Preview.Pace == PreviewPace.Smooth && !next.IsActive && window.IsActive && keys.IsEmpty,
                "恢复置顶时保留单窗和原速度，不抢焦点，不遮住同机大图");
            var packed = PinLayout.Pack(SystemParameters.WorkArea, 2, true);
            Require(packed.Length == 2, "需要能并排放两台小屏的工作区");
            next.DockCompact(packed[0]);
            await Until(() => next.IsVisible && next.Compact && next.Preview.Fresh);
            Check(next.Preview.Target == scope && next.Preview.Pace == PreviewPace.Smooth &&
                Math.Abs(next.Left - packed[0].Left) < 3 && Math.Abs(next.Top - packed[0].Top) < 3 &&
                window.IsActive && !first.IsVisible && keys.IsEmpty,
                "小屏靠边排列会精简工具栏，保留范围、速度和大图焦点");
            next.Preview.SetPace(PreviewPace.Normal);
            Check(CycleViewer() && window.PickerVisible && keys.IsEmpty && next.IsVisible,
                "只读时 F6 打开电脑选择器，没有键鼠事件发往任何测试端");
            foreach (var stage in new[] { "controlPlan", "acquire" })
            {
                waiting = new(TaskCreationOptions.RunContinuationsAsynchronously);
                proceed = new(TaskCreationOptions.RunContinuationsAsynchronously);
                Volatile.Write(ref delayOp, stage);
                var start = window.BeginControl();
                await waiting.Task.WaitAsync(TimeSpan.FromSeconds(5));
                CycleViewer();
                Check(!window.PickerVisible && keys.IsEmpty, "等待 " + stage + " 时已收起菜单，F6 不打开菜单也不转发按键");
                Save("await-" + stage);
                Check(ButtonFor("取消接管  Esc") != null && ButtonFor("接管整机") == null &&
                    !preview.Controlling && !Has("接管中") && keys.IsEmpty,
                    "等待 " + stage + " 回执时显示取消，仍为只读");
                if (stage == "controlPlan")
                    Click("取消接管  Esc");
                else
                {
                    var cancel = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(window)!, Environment.TickCount, Key.Escape)
                    {
                        RoutedEvent = Keyboard.PreviewKeyDownEvent
                    };
                    window.RaiseEvent(cancel);
                    Check(cancel.Handled && b.Control.Busy && !preview.Controlling, "模拟对方已授予而确认迟到，Esc 仍然取消本次接管");
                }
                Check(preview.Target == home && preview.Proof == "" && !preview.Fresh && !preview.Controlling,
                    "取消 " + stage + " 时立即抹除整机桌面并回到原窗口，先于迟到回执");
                Volatile.Write(ref delayOp, "");
                proceed.TrySetResult();
                await start.WaitAsync(TimeSpan.FromSeconds(5));
                await Until(() => !b.Control.Busy && !preview.Controlling && preview.Fresh && ButtonFor("接管整机") != null);
                Check(Has("已取消接管") && orders == 0 && keys.IsEmpty && bars == (stage == "controlPlan" ? 0 : 1),
                    "取消 " + stage + " 后不转发键鼠，不触发续作，迟到的授予自动释放");
            }
            Save("cancelled");
            waiting = new(TaskCreationOptions.RunContinuationsAsynchronously);
            proceed = new(TaskCreationOptions.RunContinuationsAsynchronously);
            Volatile.Write(ref delayOp, "acquire");
            var pending = window.BeginControl();
            await waiting.Task.WaitAsync(TimeSpan.FromSeconds(6));
            a.Previews.Pause(true);
            Check(!preview.CanWatch && !preview.Controlling && preview.Proof == "" && !next.Preview.CanWatch &&
                !preview.Fresh && preview.Target == home && Elements(content).OfType<Image>().All(i => i.Source == null),
                "接管未确认时总暂停立即清除大图和小屏，退回原先选择的单窗");
            Volatile.Write(ref delayOp, "");
            proceed.TrySetResult();
            await pending.WaitAsync(TimeSpan.FromSeconds(6));
            await Until(() => !b.Control.Busy && ButtonFor("恢复全部预览") != null);
            Save("paused-while-waiting");
            int oldQueries = c.Lookups;
            CycleViewer();
            Check(!window.PickerVisible && c.Lookups == oldQueries && keys.IsEmpty,
                "总暂停时 F6 不触发电脑菜单、窗口查询或键鼠");
            Check(keys.IsEmpty && bars == 2 && orders == 0 && !preview.Controlling && ButtonFor("接管整机") == null,
                "总暂停后接管迟到也自动释放，无输入或自动续作");
            Click("恢复全部预览");
            await Until(() => preview.Fresh && next.Preview.Fresh && ButtonFor("接管整机") != null);
            Check(preview.Proof == "" && preview.Target == home && !b.Control.Busy && keys.IsEmpty,
                "恢复只读不会重试接管或获取整机凭据");
            int lateBars = bars;
            Check(preview.ZoomKey(Key.Add, ModifierKeys.Control) && preview.Zoom > 1 &&
                !preview.ZoomKey(Key.D0, ModifierKeys.None) && preview.ZoomKey(Key.D0, ModifierKeys.Control) && preview.Zoom == 1,
                "只读窗口的缩放快捷键需同时按 Ctrl，普通数字不改变画面");
            preview.Magnify(2.3);
            preview.CenterAt(new(.33, .84));
            Save("inspect");
            Check(preview.Zoom > 2 && Elements(content).OfType<Image>().Count(v => v.Source != null) == 2 &&
                !preview.PointAt(new(270, 140), out _, out _) && keys.IsEmpty, "查看放大位置时没有控制坐标或模拟按键");
            Click("框选放大");
            Check(preview.Selecting && keys.IsEmpty && preview.Zoom > 2, "打开框选时保留缩放，不发送任何输入");
            await Acquire();
            await Until(() => a.Remote[peer.Id].Controller != "", 8000);
            Save("take");
            Check(ButtonFor("返回详情") == null && ButtonFor("查看工作") == null && !window.ViewWork() && !window.ReturnToReceipt(), "控制中不能打开本机工作详情");
            preview.ArmSelection();
            Check(!preview.Selecting && !preview.StartSelection(new(260, 130)) && !preview.FocusDisplay(0) && keys.IsEmpty,
                "接管清除选框，控制时不能切换到本机局部放大或定位屏幕");
            Check(preview.Zoom == 1 && !preview.ZoomKey(Key.Add, ModifierKeys.Control) && preview.Zoom == 1 &&
                Elements(content).OfType<Image>().Count(v => v.Source != null) == 1 &&
                !Elements(content).OfType<Border>().Any(v => v.IsVisible && AutomationProperties.GetName(v).StartsWith("放大位置")),
                "进入控制前还原整机画面、清除定位图，控制期不拦截缩放快捷键");
            Check(Has("接管中") && Has("合成测试机") && ButtonFor("整个桌面  ▾") == null, "控制时显示对方名称，隐藏关闭的范围菜单");
            var escape = ButtonFor("发送 Esc")!;
            Check(escape != null && escape.ActualWidth >= 62 && keys.IsEmpty, "接管不发送按键，窄屏保留独立的远端 Esc");
            Click("发送 Esc");
            await Until(() => keys.Count == 2);
            Check(b.Control.Busy && keys.Select(e => (e.Kind, e.Code)).SequenceEqual([("down", 27), ("up", 27)]),
                "发送 Esc 仅向测试桌面传一次按下和释放，保持接管");
            Click("切换应用");
            await Until(() => keys.Count == 6);
            Check(b.Control.Busy && keys.Skip(2).Select(e => (e.Kind, e.Code)).SequenceEqual([("down", 18), ("down", 9), ("up", 9), ("up", 18)]),
                "模拟桌面切换应用的键序与 Esc 分开，不操作系统");
            int baseline = c.Count;
            Check(!first.IsVisible && next.IsVisible && bars == lateBars + 1 && Has("按 Esc"), "同机小屏自动收起，另一台继续显示，暂停信息和交还入口可见");
            window.WindowState = WindowState.Minimized;
            await Until(() => first.IsVisible && !b.Control.Busy && lookups == 1 && c.Count > baseline, 8000);
            Check(orders == 0 && bars == lateBars + 1 && next.IsVisible, "最小化导致失焦，停止输入并回查暂停记录，另一路画面持续更新");
            await Task.Delay(2900);
            window.WindowState = WindowState.Normal;
            window.Activate();
            await Task.Delay(800);
            Save("returned");
            escape!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await Task.Delay(100);
            Check(keys.Count == 6 && ButtonFor("发送 Esc") == null && !Has("接管中"), "交还后旧的远端按键入口不可用");
            Check(ButtonFor("继续原线程") != null && !b.Control.Busy && orders == 0, "恢复后只读，刚核实的暂停回合仍可选择继续");
            Check(preview.Target == home && preview.Fresh && preview.Proof == "", "失焦交还后重查原窗口，单窗不持有整机凭据");
            await Acquire();
            Check(preview.Target.Hwnd == 0 && preview.Controlling, "单窗接管先切换整机，控制期始终用整机坐标");
            Click("全屏");
            await Task.Delay(ViewerScreen.Delay + 520);
            Save("full-held");
            Check(!window.BarsHidden && ButtonFor("交还  Esc") != null && Has("接管中") && Has("原任务已暂停") &&
                preview.View.ActualHeight < content.ActualHeight - 80 && b.Control.Busy &&
                preview.Controlling && keys.Count == 6, "全屏接管保持工具栏、暂停状态和交还入口常显，不能遮住远端可操作区域");
            var localEscape = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(window)!, Environment.TickCount, Key.Escape)
            {
                RoutedEvent = Keyboard.PreviewKeyDownEvent
            };
            window.RaiseEvent(localEscape);
            await Until(() => !b.Control.Busy && lookups == 2 && ButtonFor("继续原线程") != null, 6500);
            Check(localEscape.Handled && keys.Count == 6 && orders == 0, "键盘 Esc 只交还，不发给对方，不启动续作");
            await Until(() => preview.Fresh && preview.Target == home);
            Check(preview.Proof == "", "键盘 Esc 交还后恢复原单窗，未沿用整机凭据");
            await Task.Delay(ViewerScreen.Delay + 520);
            Save("full-returned");
            Check(!window.BarsHidden && window.WindowStyle == WindowStyle.None && ButtonFor("继续原线程") != null &&
                preview.Target == home && !b.Control.Busy && keys.Count == 6 && orders == 0,
                "全屏第一次 Esc 只交还，停留在已核对的原单窗和续作入口");
            Check(ReadKey(Key.Escape) && window.WindowStyle == WindowStyle.SingleBorderWindow && keys.Count == 6,
                "之后的 Esc 只退出全屏，不影响等待确认的回合");
            await Acquire();
            CycleViewer();
            await Until(() => keys.Count == 8, 2500);
            Check(!window.PickerVisible && b.Control.Busy && keys.Skip(6).Select(k => (k.Kind, k.Code)).SequenceEqual([("down", 117), ("up", 117)]) &&
                c.Unexpected == 0, "已接管时 F6 只进入所选模拟桌面，不激活本机切换器");
            Volatile.Write(ref advanced, 1);
            Click("交还并继续");
            await Until(() => !b.Control.Busy && Has("回合已变"), 6500);
            Save("advanced");
            Check(lookups == 3 && orders == 0 && ButtonFor("继续原线程") == null, "交还前原生线程改变时停止续作，保留查看详情入口");
            Volatile.Write(ref advanced, 0);
            await Acquire();
            a.Network.Get(peer.Id)!.Dispose();
            await Until(() => !b.Control.Busy && !a.IsFresh(peer.Id), 5000);
            baseline = c.Count;
            await Task.Delay(700);
            Save("dropped");
            Check(Has("最后画面") && (Has("未收到新帧") || Has("已等待新帧")) && Elements(content).OfType<Image>().All(i => i.Source == null),
                "断开后立即抹除画面，窄屏完整显示最后时间和本地帧龄");
            await a.Network.Join(IPAddress.Loopback, peer.Id, false, port);
            Check(!a.Network.Get(peer.Id)!.Windows.Read().Present &&
                a.Network.Get(peer.Id)!.Desktops.Read().Frames < frames, "新连接不沿用断线前的画面统计");
            await Until(() => a.IsFresh(peer.Id) && ButtonFor("接管整机") != null && c.Count > baseline, 10000);
            await Until(() => Has("画面已恢复") && ButtonFor("重新核对") != null, 4000);
            Save("restored");
            Check(!Has("未收到新帧") && !Has("最后画面") && ButtonFor("继续原线程") == null,
                "恢复提示必须等到新帧，重连不沿用旧的暂停核对结果");
            Check(preview.Target == home && preview.Proof == "" && !preview.Controlling && preview.Fresh,
                "接管中断线再连仍按先前的单窗只读，无整机凭据");
            int oldLookups = lookups;
            Click("重新核对");
            await Until(() => lookups > oldLookups && ButtonFor("继续原线程") != null);
            Check(!b.Control.Busy && bars == lateBars + 4 && orders == 0 && next.IsVisible && c.Unexpected == 0,
                "交接中断线后重新连接默认只读，无自动续作，另一台持续更新");
            Check(CycleViewer() && window.PickerVisible && keys.Count == 8, "重连后 F6 恢复为只读入口，未自动传递给对方");
            await Acquire();
            int priorLookups = lookups;
            var oldEscape = ButtonFor("发送 Esc")!;
            a.Previews.Pause(true);
            Check(!preview.Controlling && !preview.Fresh && preview.Proof == "" && !next.Preview.Fresh &&
                !next.Preview.CanWatch && preview.Target == home && Elements(content).OfType<Image>().All(i => i.Source == null),
                "已接管时总暂停不等下一帧，立即中止转发并抹除大图和置顶小屏");
            await Until(() => !b.Control.Busy && lookups > priorLookups && ButtonFor("恢复全部预览") != null, 6100);
            oldEscape.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await Task.Delay(550);
            Save("paused-after-control");
            int afterPause = frames, otherPaused = c.Count;
            await Task.Delay(1250);
            Check(!b.Control.Busy && frames == afterPause && c.Count == otherPaused && keys.Count == 8 &&
                orders == 0 && bars == lateBars + 5 && !Has("接管中") && Has("已暂停全部预览") &&
                Has("已停止取帧") && !Has("已等待新帧") && !Has("未收到新帧"),
                "暂停后大图和小屏均停流，旧按键无效，只核对交还状态，不自动续作");
            Click("恢复全部预览");
            await Until(() => preview.Fresh && next.Preview.Fresh && ButtonFor("接管整机") != null);
            Check(!preview.Controlling && preview.Proof == "" && preview.Target == home && !b.Control.Busy && orders == 0 &&
                bars == lateBars + 5 && frames > afterPause && c.Count > otherPaused, "恢复可看时仍须显式请求接管");
            await Acquire();
            Volatile.Write(ref selected, home with
            {
                Title = "另一个文档"
            });
            Click("交还并继续");
            await Until(() => !b.Control.Busy && orders == 1 && Has("同一线程续作"), 7000);
            await Until(() => preview.NeedsWindow);
            Save("continued");
            int afterReturn = Volatile.Read(ref desktopReads);
            await Task.Delay(580);
            Check(!preview.Fresh && preview.Target == home && preview.Proof == "" && desktopReads == afterReturn &&
                ButtonFor("重新选窗  ▾") != null && ButtonFor("重新选择窗口") != null && Elements(content).OfType<Image>().All(i => i.Source == null),
                "接管期间切换文档，交还后清屏并要求重选，不扩大观看范围或阻止明确续作");
            Save("reselect-after-control");
            var continuation = b.Store.Read(s => s.Jobs.Values.Single(j => j.Request.Parent == paused.Id));
            Check(continuation.State == "queued" && continuation.Thread == paused.Thread && continuation.PriorTurn == paused.Turn &&
                orders == 1 && bars == lateBars + 6, "明确交还并继续时只有一个原线程排队请求，未接入任何原生客户端");
            window.Close();
            await Until(() => first.IsVisible && next.IsVisible);
            Check(c.Unexpected == 0 && !b.Control.Busy && orders == 1, "关闭放大窗口后两张小屏仍可见，另一台从未收到输入");
            var beforeMini = first.Preview.Target;
            int beforeKeys = keys.Count;
            var fromMini = new Viewer(a, peer, beforeMini, origin: first) { Width = 744, Height = 486 };
            try
            {
                fromMini.Show();
                await Until(() => fromMini.Preview.Fresh && first.CanReturn(fromMini) && !first.IsVisible);
                var back = Elements((FrameworkElement)fromMini.Content).OfType<Button>()
                    .Single(b => AutomationProperties.GetName(b) == "回到小屏");
                Check(back.IsVisible && back.IsEnabled && next.IsVisible && !fromMini.Preview.Controlling,
                    "从小屏打开只读现场，同机让位、另一台保留，可一键回小屏");
                Ui.Snapshot((FrameworkElement)fromMini.Content, Path.Combine(folder, "back-to-mini.png"));
                bool EscapeMini()
                {
                    var esc = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(fromMini)!, Environment.TickCount, Key.Escape)
                    {
                        RoutedEvent = Keyboard.PreviewKeyDownEvent
                    };
                    fromMini.RaiseEvent(esc);
                    return esc.Handled;
                }
                fromMini.Preview.Magnify(1.6);
                Check(EscapeMini() && fromMini.IsVisible && fromMini.Preview.Zoom == 1, "按 Esc 先还原缩放，保留现场");
                Check(EscapeMini() && !fromMini.IsVisible && first.IsVisible && first.Preview.Target == beforeMini &&
                    next.IsVisible && keys.Count == beforeKeys && orders == 1 && !b.Control.Busy, "再次 Esc 回到原小屏，不切换范围、发送键鼠或追加请求");
            }
            finally { if (fromMini.IsVisible) fromMini.Close(); }
            Console.WriteLine("Viewer exercise completed");
        }
        catch
        {
            Console.WriteLine($"Flow diagnostic bars {bars} lookups {lookups} requests {orders} active {window.IsActive}");
            if (window.IsVisible)
                Console.WriteLine(Texts());
            throw;
        }
        finally
        {
            if (window.IsVisible)
                window.Close();
            first.Close();
            next.Close();
        }
    }
}
