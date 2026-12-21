using BotHead;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using static BotHead.Util;
using Pixel = System.Drawing.Point;

internal static partial class Tests
{
    static void PreviewCoverCases(string folder)
    {
        int hits = 0;
        nint Hit(int x, int y) { hits++; return 2; }
        nint Probe(Func<int, int, nint> hit) => PreviewCover.SingleCover(1, new(-2600, 20), new(-1740, 670), hit);
        Check(Probe(Hit) == 2 && hits == 9 && Probe((x, y) => x < -2530 && y > 605 ? 1 : 2) == 0 &&
            Probe((x, y) => x > -1999 ? 3 : 2) == 0, "副屏负坐标下九点须同属另一窗口，仍露边角或不同窗口覆盖都保留取帧");
        hits = 0;
        Check(Probe((x, y) => { hits++; return 1; }) == 0 && hits == 1 && Probe((_, _) => 0) == 0 &&
            PreviewCover.SingleCover(1, new Pixel(11, 1), new Pixel(25, 13), Hit) == 0 && hits == 1,
            "自身命中只检测中心，未命中或可见区域过小不判遮挡");
        Check(PreviewCover.Unambiguous(0, 0) && PreviewCover.Unambiguous(0x80, 2) &&
            !PreviewCover.Unambiguous(0x20, 2) && !PreviewCover.Unambiguous(0x80000, 2) &&
            !PreviewCover.Unambiguous(0x200000, 0) && !PreviewCover.Unambiguous(0, 3),
            "透明、分层、特殊合成与非矩形窗口不作为遮挡依据");
        var cover = new PreviewCover();
        cover.Observe(0, 2);
        for (int t = 1; t <= 2300; t++)
            cover.Observe(t, 2);
        Check(!cover.Suspended && !cover.Due(2350), "短暂遮挡保持原速，高频触发也不会过早停流");
        cover.Observe(2550, 2);
        Check(cover.Suspended, "只有持续遮挡并完成多次确认后才暂停");
        cover.Observe(3030, 0);
        Check(!cover.Suspended, "任何一处露出即解除遮挡暂停");
        for (int t = 3500; t <= 8200; t += 470)
            cover.Observe(t, t < 5900 ? 2 : 3);
        Check(!cover.Suspended, "遮挡窗口变化重新计时");
        cover.Observe(19100, 3);
        cover.Observe(20600, 3);
        cover.Observe(21800, 3);
        Check(!cover.Suspended, "桌面休眠或检查间隔过长不能据此判断一直遮挡");
        cover.Clear();
        Check(cover.Due(0) && !cover.Suspended, "停用再显示时清除旧遮挡判断");
        var root = Path.Combine(folder, "cover");
        var store = new Store(root);
        Check(store.Read(s => s.PauseCovered), "默认开启被遮挡的小画面节流");
        store.Change(s => s.PauseCovered = false);
        store.Change(s => s.Sound = false);
        Check(!new Store(root).Read(s => s.PauseCovered), "关闭遮挡节流后，改动其他偏好和重启均保持原决定");
    }

    // Two local TLS test patterns and a third plain WPF surface. All
    // windows are ours. The test never sends input or reads screen pixels.
    static async Task CoverExercise(string folder)
    {
        Directory.CreateDirectory(folder);
        string root = Path.Combine(folder, "isolated-" + Id());
        using var host = new Studio(Path.Combine(root, "source"), Free(), new FakeDesktop());
        host.Network.Confirm = _ => Task.FromResult<Access?>(new(true, true, true));
        using var a = new PatternPeer(Path.Combine(root, "a"), true);
        using var b = new PatternPeer(Path.Combine(root, "b"), false);
        await a.Join(host);
        await b.Join(host);
        await Until(() => host.IsFresh(a.Key) && host.IsFresh(b.Key), 8100);
        using var left = new MonitorFeed(host, a.Key, false) { Overview = true };
        using var right = new MonitorFeed(host, b.Key, false);
        left.SetPace(PreviewPace.Smooth);
        left.Begin();
        right.Begin();
        var area = SystemParameters.WorkArea;
        var pane = new Grid { Background = Ui.Brush("Back") };
        pane.ColumnDefinitions.Add(new());
        pane.ColumnDefinitions.Add(new());
        pane.Children.Add(left.View);
        Grid.SetColumn(right.View, 1);
        right.View.Margin = new Thickness(16, 0, 0, 0);
        pane.Children.Add(right.View);
        Window TestWindow(string title, UIElement child, double x, double y, double width, double height) => new()
        {
            Title = "BotHead · " + title, Topmost = true, ShowActivated = false, ShowInTaskbar = false,
            WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, WindowStartupLocation = WindowStartupLocation.Manual,
            Background = Ui.Brush("Back"), Left = x, Top = y, Width = width, Height = height, Content = child
        };
        double w = Math.Min(area.Width - 64, 814), h = Math.Min(area.Height - 80, 275);
        double x = area.Left + (area.Width - w) / 2, y = area.Top + 40;
        var app = TestWindow("双路预览演练", new Border { Padding = new Thickness(12), Child = pane }, x, y, w, h);
        var block = TestWindow("遮挡演练",
            new Border
            {
                Background = Ui.Brush("Tile"), Padding = new Thickness(18),
                Child = Ui.Stack(Ui.Text("BotHead   /   遮挡测试", 20, "Ink", true),
                    Ui.Text("只用合成图案，未接入桌面键鼠", 13, "Green"))
            }, x - w / 4, y - 6, w / 2 + 7, h + 12);
        try
        {
            app.Show();
            await Until(() => left.Fresh && right.Fresh && a.Count >= 3 && b.Count >= 2, 7200);
            block.Owner = app;
            block.Show();
            await Task.Delay(3700);
            Check(!left.Covered && !right.Covered && left.Fresh && right.Fresh && PreviewCover.Probe(left.View) == 0 &&
                a.Count >= 9 && !app.IsActive && !block.IsActive, "实际 WPF 遮住左半幅仍保持双路，两个窗口均未抢焦点");
            long start = Environment.TickCount64;
            block.Left = x;
            var hw = new WindowInteropHelper(block).Handle;
            await Until(() => left.Covered && !left.Fresh, 7200);
            long held = Environment.TickCount64 - start;
            Check(held >= PreviewCover.Delay && PreviewCover.Probe(left.View) == hw && left.Proof == "" &&
                left.LastLink == null && Elements(left.View).OfType<Image>().All(i => i.Source == null),
                "单独覆盖整路后清除图像和接管凭据，核对遮挡窗口属于演练");
            await Task.Delay(850);
            int frozen = a.Count, moving = b.Count;
            await Task.Delay(2400);
            Ui.Snapshot(pane, Path.Combine(folder, "covered.png"));
            Check(a.Count == frozen && b.Count > moving && right.Fresh && !right.Covered &&
                host.IsFresh(a.Key) && host.IsFresh(b.Key), "被挡预览停止取帧，邻窗和两侧连接仍在刷新");
            long reveal = Environment.TickCount64;
            block.Left = x - w / 4;
            await Until(() => left.Fresh && !left.Covered, 3600);
            long elapsed = Environment.TickCount64 - reveal;
            Check(a.Count > frozen && left.Proof == "" && !left.Controlling, "移开遮挡后等新帧才恢复，仍仅观看");
            Console.WriteLine($"Cover delay {held} ms, fresh after uncover {elapsed} ms");
            left.SetTarget(new(43, 33, a.WindowTitle, "Codex"));
            await Until(() => left.Fresh);
            block.Left = x;
            await Until(() => left.Covered, 7100);
            host.Store.Change(s => s.PauseCovered = false);
            await Until(() => left.Fresh && !left.Covered, 4400);
            int reading = a.Count;
            await Task.Delay(2900);
            Check(left.Fresh && !left.Covered && a.Count > reading, "保持完全遮挡，关闭节流选项后按用户选择更新");
            host.Store.Change(s => s.PauseCovered = true);
            await Until(() => left.Covered, 7200);
            await Task.Delay(600);
            frozen = a.Count;
            int before = a.Lookups;
            a.WindowTitle = "文档已切换 · 禁止沿用";
            block.Close();
            await Until(() => left.NeedsWindow && !left.Covered, 4800);
            await Task.Delay(700);
            Check(left.Target.Hwnd == 43 && left.Proof == "" && a.Lookups > before && a.Count == frozen &&
                !left.Fresh && right.Fresh, "被挡期间原单窗切换文档，露出后只复核窗口列表，保持清屏，不扩大到桌面");
            left.SetTarget(new(43, 33, a.WindowTitle, "Codex"));
            await Until(() => left.Fresh);
            Check(a.Count > frozen && right.Fresh && !app.IsActive && a.Unexpected + b.Unexpected == 0 &&
                !host.Control.Busy, "重新选择后原设备继续单窗，两路都没有接管或其他控制请求");
            Console.WriteLine("Cover exercise completed");
        }
        finally
        {
            if (block.IsVisible)
                block.Close();
            if (app.IsVisible)
                app.Close();
        }
    }
}
