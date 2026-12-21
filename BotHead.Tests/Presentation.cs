using BotHead;
using static BotHead.Util;
using System.Drawing;
using System.Windows.Input;

internal static partial class Tests
{
    static void Presentation()
    {
        Check(Ui.MenuJump(Key.Home, ModifierKeys.None, 18) == 0 && Ui.MenuJump(Key.End, ModifierKeys.None, 18) == 17 &&
            Ui.MenuJump(Key.End, ModifierKeys.None, 0) < 0 && Ui.MenuJump(Key.Up, ModifierKeys.None, 3) < 0 &&
            Ui.MenuJump(Key.Home, ModifierKeys.Control, 2) < 0, "菜单的 Home、End 只移动焦点，保留其他键的默认行为");
        Check(Short("美术🚀机", 3) == "美术…" && Short("美术🚀机", 4) == "美术🚀…" &&
            Short("abX\u0308z", 3) == "ab…" && Short("ab👨‍👩‍👧‍👧z", 8) == "ab…" &&
            Short("Bot_Head", 8) == "Bot_Head", "短标题不截断表情、组合字符或改变下划线");
        Check(!ViewerScreen.MayFold(false, false, false, 999, 1) && !ViewerScreen.MayFold(true, true, false, 999, 1) &&
            !ViewerScreen.MayFold(true, false, true, 999, 1) && !ViewerScreen.MayFold(true, false, false, 0, 1) &&
            ViewerScreen.MayFold(true, false, false, 1, 1), "只有读图空闲且没有聚焦或捕获时才可自动收起工具栏");
        Check(ViewerScreen.WakingClick(true, 0, 80) && ViewerScreen.WakingClick(false, 80, 379) &&
            !ViewerScreen.WakingClick(false, 80, 380) && !ViewerScreen.WakingClick(false, 0, 3),
            "唤醒工具栏的触碰不能同时按下刚显现的接管按钮");
        var box = ZoomBox.Fit(new(1000, 900), new(3840, 1080), 2, new(600, 600));
        Check(Math.Abs(box.Offset.X - 500) < 1e-8 && box.Offset.Y == 0 && box.Visible.TopLeft == new System.Windows.Point() &&
            Math.Abs(box.Visible.Width - .5) < 1e-8 && box.Visible.Height == 1,
            "横向多屏缩放保留上下留白，最左侧显示半幅");
        var vertical = ZoomBox.Fit(new(360, 100), new(900, 1600), 4, new(0, -3000));
        Check(vertical.Offset.X == 0 && vertical.Offset.Y == -150 && vertical.Visible == new System.Windows.Rect(0, .75, 1, .25),
            "竖屏放大到四倍后只在垂直方向定位，并限制底部边界");
        bool accurate = true;
        foreach (var view in new[] { new System.Windows.Size(294, 136), new(711, 315), new(1350, 790) })
            foreach (var dimensions in new[] { new System.Windows.Size(3840, 2160), new(5120, 1080), new(1024, 2048) })
                foreach (var zoom in new[] { 1.001, 1.5, 2.5, 4 })
                    for (int i = 0; i <= 20; i++)
                    {
                        var image = ZoomBox.Fit(view, dimensions, zoom, new());
                        var at = new System.Windows.Point(i / 20d, 1 - i / 20d);
                        var visible = ZoomBox.Fit(view, dimensions, zoom, image.CenterAt(at)).Visible;
                        visible.Inflate(1e-8, 1e-8);
                        accurate &= visible.Contains(at) && visible.X >= -1e-6 && visible.Right <= 1.000001 && visible.Y >= -1e-6 && visible.Bottom <= 1.000001;
                    }
        Check(accurate, "756 组视口和定位点在可见区域内，变更尺寸不越过原图边界");
        var wall = WatchLayout.Fit(1240, 796, 4, true);
        Check(wall.Columns == 2 && wall.TileWidth >= 580 && wall.ImageHeight >= 210, "四屏布局优先两行两列并保留操作空间");
        bool widths = true;
        foreach (var width in new[] { 725, 769, 897, 1295, 1890, 2560 })
            foreach (var height in new[] { 495, 529, 645, 740, 825, 1080, 1440 })
                for (int count = 2; count <= 12; count++)
                {
                    var fit = WatchLayout.Fit(width, height, count, true);
                    widths &= fit.Columns >= 2 && fit.Columns <= count && fit.TileWidth >= 287 &&
                        (fit.TileWidth + 12) * fit.Columns <= width && fit.ImageHeight >= 130;
                }
        Check(widths, "462 组多路画面尺寸组合都能容纳各自的操作控件");
        var desktop = new System.Windows.Rect(-1920, -50, 1470, 860);
        var tile = new System.Windows.Size(448, 354);
        var one = new System.Windows.Rect(Mini.Place(desktop, tile, []), tile);
        var two = new System.Windows.Rect(Mini.Place(desktop, tile, [one]), tile);
        var three = new System.Windows.Rect(Mini.Place(desktop, tile, [one, two]), tile);
        Check(desktop.Contains(one) && desktop.Contains(two) && desktop.Contains(three) && !one.IntersectsWith(two) && !one.IntersectsWith(three) && !two.IntersectsWith(three), "小屏在负坐标工作区自动错开");
        Check(Mini.Place(desktop, tile, [one, three]) == two.TopLeft, "关闭中间一块小屏，再打开会补入空位");
        var compact = Mini.Fold(tile);
        var small = Mini.ResizeNearEdge(desktop, one, compact);
        var full = Mini.ResizeNearEdge(desktop, small, tile);
        Check(one == full && small.BottomRight == one.BottomRight && small.Height < tile.Height &&
            small.Width < tile.Width && small.Width >= Mini.CompactMin.Width,
            "精简和展开保留靠屏幕边缘的锚点，尺寸可往返");
        Check(desktop.Contains(Mini.ResizeNearEdge(desktop, new(desktop.Left - 28, desktop.Top - 12, 282, 180), tile)) &&
            Mini.Fold(new(880, 790)).Width <= 420, "移动精简小屏后在所在工作区展开，标题可见");
        bool fits = true;
        int arrangements = 0;
        foreach (var room in new[] { desktop, new System.Windows.Rect(0, 0, 821, 509), new(-1070, -1820, 1060, 1775), new(0, 0, 3820, 2100) })
            foreach (var left in new[] { true, false })
                for (int n = 1; n <= 18; n++)
                {
                    var group = PinLayout.Pack(room, n, left);
                    int capacity = (int)((room.Width - 12) / 290) * (int)((room.Height - 12) / 188);
                    fits &= group.Length == (n <= capacity ? n : 0);
                    if (group.Length > 0)
                        fits &= left ? group[0].Left == room.Left + 10 : group[0].Right == room.Right - 10;
                    fits &= group.All(r => r.Width >= Mini.CompactMin.Width && r.Height >= Mini.CompactMin.Height &&
                        room.Contains(r) && group.Count(q => q.IntersectsWith(r)) == 1);
                    arrangements++;
                }
        Check(fits && arrangements == 144, "144 组小屏排列组合留出任务栏和间隙，左右边缘、横竖与负坐标工作区不重叠");
        Check(PinLayout.Pack(System.Windows.Rect.Empty, 2, true).Length == 0 &&
            PinLayout.Pack(desktop, 0, true).Length == 0 &&
            PinLayout.Pack(new(0, 0, 210, 500), 1, false).Length == 0,
            "小屏放不下时不给出裁切或溢出方案");
        var seen = new RecentFrames().Seen(true, 500).Seen(false, 2100);
        Check(seen.At(499) == ViewScope.None && seen.At(500) == ViewScope.Desktop && seen.At(4499) == (ViewScope.Desktop | ViewScope.Window) &&
            seen.At(4500) == ViewScope.Window && seen.At(6100) == ViewScope.None,
            "整机和单窗最近活动独立计时，四秒到期，不把负时差当作新画面");
        var shared = ShareAudience.Build(new[] { ("甲机", seen.At(4350)), ("乙机", ViewScope.Window), ("丙机", ViewScope.None) });
        Check(shared.Caption == "2 台查看整机与单窗" && shared.Detail.Contains("甲机 · 整机与单窗") &&
            shared.Detail.Contains("乙机 · 单窗") && !shared.Detail.Contains("丙机"), "共享提示列出近期有画面的每台电脑以及各自范围");
        Check(TrayIcons.State("乙机", false, true) == TrayState.Controlling && TrayIcons.State("", true, true) == TrayState.Paused &&
            TrayIcons.State("", false, true) == TrayState.Viewing && TrayIcons.State("", false, false) == TrayState.Default,
            "控制、暂停、近期观看及无观看的托盘优先级明确");
        foreach (var size in new[] { 16, 24, 32, 48 })
        {
            using var icons = new TrayIcons(size);
            var images = Enum.GetValues<TrayState>().Select(icons.Image).ToArray();
            Check(images.All(icon => icon.Width == size && icon.Height == size) && images.Distinct().Count() == 4 &&
                Enumerable.Range(0, 500).All(i => ReferenceEquals(images[i % 4], icons.Image((TrayState)(i % 4)))),
                "Windows 托盘四种图标按像素尺寸加载并重用 · " + size);
        }
        Check(DesktopApp.TrayStatus("乙机", "乙机", false, false, 2).Contains("接管") && DesktopApp.TrayStatus("", "丙机", false, false, 2).Contains("丙机"), "托盘优先显示操作方或观看方");
        Check(!DesktopApp.TrayStatus("", "丙机", true, false, 2).Contains("丙机"), "暂停共享时托盘不再显示原观看者");
        Check(PreviewTiming.Resolve(PreviewPace.Follow, false) == PreviewPace.Normal && PreviewTiming.Resolve(PreviewPace.Follow, true) == PreviewPace.Low &&
            PreviewTiming.Resolve(PreviewPace.Smooth, true) == PreviewPace.Smooth, "全局低频与各屏独立设置分开");
        var smooth = PreviewTiming.For(PreviewPace.Smooth, 1);
        var normal = PreviewTiming.For(PreviewPace.Normal, 1);
        var saving = PreviewTiming.For(PreviewPace.Low, 1);
        Check(smooth.WaitMs >= 250 && smooth.WaitMs < normal.WaitMs && normal.WaitMs < saving.WaitMs && saving.WaitMs < 2600 &&
            new[] { smooth, normal, saving }.All(t => t.ReuseMs < t.WaitMs), "三种刷新节奏，并为低频下一张画面留出余量");
        Check(PreviewTiming.For(PreviewPace.Smooth, 4).WaitMs >= 2 * smooth.WaitMs, "流畅模式连续静帧后自动降低请求频率");
        long sharedAge = PreviewTiming.Age(1010, 60, 2800);
        Check(sharedAge == 1850 && sharedAge + PreviewTiming.NextPoll(saving.WaitMs, sharedAge) <= 2600 &&
            PreviewTiming.NextPoll(saving.WaitMs, 40) == saving.WaitMs,
            "低频小屏复用另一张界面的画面时提前取下一帧，避免在两次刷新之间闪黑");
        Check(PreviewTiming.Age(3300, 2450, 3700) > PreviewTiming.AcceptMs &&
            PreviewTiming.Age(3300, 1700, 4950) > PreviewTiming.FreshMs &&
            PreviewTiming.Age(3300, 60, 3500) < PreviewTiming.AcceptMs,
            "画面有效期包含本机发起到解码完成的耗时，不依赖两台电脑校时");
        var stats = new PreviewStats();
        Check(!stats.Read().Present && stats.Read().MedianMs == 0, "空连接没有取帧数据，不显示无效的速度");
        stats.Complete(1200, 1990, 1010);
        for (int i = 1; i <= 128; i++)
            stats.Complete(i % 2 == 0 ? 0 : 128, i, 1010 + i);
        stats.Miss();
        var metrics = stats.Read();
        Check(metrics.Frames == 129 && metrics.JpegBytes == 9392 && metrics.StaticFrames == 64 && metrics.Failed == 1 &&
            metrics.Recent == 128 && metrics.MedianMs == 64 && metrics.P95Ms == 122 && metrics.WorstMs == 128 && metrics.LastAt == 1138,
            "画面数据量和失败次数按连接累积，延迟只统计最近 128 次成功取帧");
        Check(metrics.Describe("整机").Contains("重复画面 64 帧") && metrics.Describe("单窗").Contains("未取得 1"),
            "单窗和整机信息标明省传和失败数，取帧耗时与状态响应分开");
        var sampled = stats.Read(true);
        Check(metrics.Samples == null && sampled.Samples is { Length: 128 } raw && raw[0].Index == 2 && raw[^1].Index == 129 &&
            raw[0].Bytes == 128 && raw[^1].Bytes == 0 && raw[^1].At == 1138 && raw.All(x => x.Age == x.Request),
            "仅按需提供最近的取帧数值，环形记录按连接序号排序");
        var bufferedStats = new PreviewStats();
        for (int i = 1; i <= 10; i++)
            bufferedStats.Complete(64, 10 * i, i, 81 - i);
        var ages = bufferedStats.Read();
        Check(ages.P95Ms == 100 && ages.P95InitialAgeMs == 171, "取帧解码耗时和含源端缓冲的画面年龄分别统计");
        long time = 12000;
        var proof = new DesktopProof(() => time);
        byte[] pixels = [5, 12, 23, 78, 99, 123];
        var original = new Frame(pixels, 1440, 820, 3100, 10, 33, "proof");
        string stamp = Hash(pixels);
        var prior = new LiveFrames.Sample(null!, 1440, 820, 3100, "proof", 1, 10, stamp, pixels.Length);
        var same = (original with
        {
            Captured = 3400,
            Proof = "new"
        }).ForReader(stamp);
        Check(same.Jpeg.Length == 0 && same.Captured == 3400 && same.Proof == "new" && LiveFrames.Reusable(same, prior), "相同帧仅省略像素，仍使用真实新采集时间和凭据");
        var windowTarget = new ViewTarget(10, 33, "联调");
        var queued = LiveFrames.DecodeSample(same with
        {
            BufferedMs = 74
        }, windowTarget, prior, System.Diagnostics.Stopwatch.GetTimestamp());
        Check(queued.InitialAge == queued.Latency + 74 && PreviewTiming.Age(queued.Arrived, queued.InitialAge, queued.Arrived + 105) == queued.Latency + 179,
            "已缓存画面的新鲜度同时计入系统缓冲、局域网取帧和本机等待时间");
        Check(Denied(() => LiveFrames.DecodeSample(same with { BufferedMs = -1 }, windowTarget, prior, System.Diagnostics.Stopwatch.GetTimestamp())) &&
            Denied(() => LiveFrames.DecodeSample(same with { BufferedMs = 5000 }, windowTarget, prior, System.Diagnostics.Stopwatch.GetTimestamp())),
            "错误的缓存时长不能让画面继续标为实时");
        Check(!LiveFrames.Reusable(same, null) && !LiveFrames.Reusable(same, prior with
        {
            Height = 999
        }) &&
            !LiveFrames.Reusable(same, prior with
            {
                Digest = Hash([3])
            }), "无本帧缓存或尺寸、内容不匹配时拒绝复用");
        Check(original.ForReader("") == original && original.ForReader(Hash([1])) == original, "内容变化和旧客户端收到完整图像");
        var area = new DisplayStamp(new(-1920, 0, 5760, 2160));
        Check(Denied(() => proof.Consume("", area)), "从未收到桌面帧时拒绝接管");
        string first = proof.Mint(area);
        Check(Denied(() => new DesktopProof(() => time).Consume(first, area)), "不得跨 TLS 连接沿用预览凭据");
        Check(Denied(() => proof.Consume(first, new(new(0, 0, 1920, 1080)))), "显示器重排后需要新画面");
        time += 3600;
        Check(Denied(() => proof.Consume(first, area)), "过期画面不能接管");
        string second = proof.Mint(area);
        proof.Consume(second, area);
        Check(Denied(() => proof.Consume(second, area)), "整机预览凭据仅能使用一次");
        Check(proof.Current(area) && !proof.Current(new(new(0, 0, 1280, 720))) && !proof.Current(area), "接管中的显示器布局必须持续匹配，恢复旧尺寸不恢复控制");
        proof.Consume(proof.Mint(area), area);
        time += 3000;
        proof.Mint(area);
        time += 600;
        Check(proof.Current(area), "持续收到同一桌面实时画面时更新证据");
        time += 3000;
        Check(!proof.Current(area), "停止收到整机画面后无法仅凭输入心跳继续操作");
        proof.Mint(area);
        Check(!proof.Current(area), "过期后新画面只能恢复只读");
        proof.Consume(proof.Mint(area), area);
        Check(proof.Current(area), "新画面生成新凭据并重新接管后可操作");
        var beforePrivacy = proof.Mint(area);
        proof.Reset();
        Check(!proof.Current(area) && Denied(() => proof.Consume(beforePrivacy, area)), "停止共享后旧接管与所有待用凭据立即失效");
        Check(Coordinate.TryMap(800, 500, 1600, 1000, 3840, 2160, false, out int x, out int y) && x == 32768 && y == 32768, "4K 桌面等比缩放后中心映射");
        Check(!Coordinate.TryMap(800, 49, 1600, 1000, 3840, 2160, false, out _, out _), "不转发落在上下黑边的点击");
        Check(!Coordinate.TryMap(330, 500, 1600, 1000, 900, 1600, false, out _, out _), "不转发落在竖屏两侧黑边的点击");
        Check(Coordinate.TryMap(1600, 950, 1600, 1000, 3840, 2160, false, out x, out y) && x == 65535 && y == 65535, "底部边缘坐标不溢出");
        Check(Coordinate.TryMap(-20, 1100, 1600, 1000, 3840, 2160, true, out x, out y) && x == 0 && y == 65535, "拖放出界时仅钳制在远端桌面内");
        Check(!Coordinate.TryMap(double.NaN, 0, 15, 100, 20, 20, true, out _, out _), "忽略无效鼠标坐标");
        var job = new Job("id", "owner", new("key1", "lab", "任务", "目标"), "running", "", 2, 2, "thread");
        var later = job with
        {
            Id = "2",
            State = "queued",
            Created = 3
        };
        var past = job with
        {
            Id = "3",
            State = "done",
            Created = 1
        };
        Check(Dashboard.VisibleThreads([later, past, job]).Single() == job, "排队追问不会掩盖执行中的原回合");
        Check(Dashboard.VisibleThreads([later, past]).Single() == later, "线程空闲时优先显示续作队列");
        Check(Dashboard.VisibleThreads([later, past with { Request = past.Request with { Client = "antigravity" } }]).Length == 2, "跨客户端会话不合并");
        var other = past with
        {
            Id = "other",
            Owner = "else"
        };
        var elsewhere = past with
        {
            Id = "another",
            Root = "another"
        };
        var eastStation = new Friend("1", "同名", "", new(), "one");
        var westStation = eastStation with
        {
            Id = "2"
        };
        (Friend? Peer, Job Job)[] collection = [(eastStation, job), (eastStation, later), (eastStation, past with { Started = 1, Turn = "turn-a" }), (westStation, past), (eastStation, other), (null, job)];
        var sets = HistorySet.Collect(collection, true);
        Check(sets.Length == 4 && sets[0].Jobs.Length == 3 && sets[0].Summary(true).Contains("工作中 1") &&
            sets[0].Summary(true).Contains("排队 1") && sets[0].Summary(false).Contains("需处理 2") &&
            HistorySet.Collect(collection, false).Length == 6, "按执行机和发起方合并，汇总匹配的执行、离线和排队状态");
        Check(Dashboard.VisibleThreads([job with { Owner = "" }, past with { Owner = "" }]).Length == 2 &&
            Dashboard.VisibleThreads([job, past with { NativeProject = "another" }]).Length == 2 &&
            Dashboard.VisibleThreads([job with { Thread = "" }, past with { Thread = job.Id }]).Length == 2,
            "隐藏发起方、原生项目变化和线程编号巧合相同时均单独显示");
        var rounds = WorkHistory.Rounds(job, [later, past, other, elsewhere, past]);
        Check(rounds.SequenceEqual([past, job, later]), "同一线程跨轮查阅去重，排除其他发起方和目录");
        Check(WorkHistory.Rounds(job with
        {
            Thread = ""
        }, [past, later]).Length == 1, "未获得线程编号的目标独立呈现");
        Check(WorkHistory.InFilter(job with
        {
            State = "unknown"
        }, 3) && WorkHistory.InFilter(job with
        {
            State = "pausing"
        }, 1), "回执待核对和暂停中有明确分组");
        Check(Dashboard.VisibleThreads([past, other, elsewhere]).Length == 3, "不同目录和发起方不会折叠到同一会话");
        Check(Dashboard.VisibleThreads([other, past with { Updated = 100 }])[0].Id == past.Id, "已结束的不同会话按最近事件排序");
    }
}
