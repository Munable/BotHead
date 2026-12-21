using BotHead;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using static BotHead.Util;

internal static partial class Tests
{
    static async Task ScreenWallChecks(string folder, string parent)
    {
        string root = Path.Combine(parent, "wall");
        using var host = new Studio(Path.Combine(root, "viewer"), Free());
        host.Store.Change(s => s.Alias = "屏幕布局联调");
        host.Network.Confirm = _ => Task.FromResult<Access?>(new(true, true, true));
        using var a = new PatternPeer(Path.Combine(root, "one"), true);
        using var b = new PatternPeer(Path.Combine(root, "two"), false);
        using var c = new PatternPeer(Path.Combine(root, "three"), true, "C");
        using var d = new PatternPeer(Path.Combine(root, "four"), false, "D");
        var peers = new[] { a, b, c, d };
        foreach (var p in peers)
            await p.Join(host);
        await Until(() => peers.All(p => host.IsFresh(p.Key)), 7500);
        var dashboard = new Dashboard(host, () => true, () => { });
        using var pane = new TestSurface(dashboard, 1295, 796);
        dashboard.ShowPage(0);
        dashboard.SetWatch(true);
        pane.Content.UpdateLayout();
        await Until(() => dashboard.Previews.Count == 4 && dashboard.Previews.All(f => f.Fresh), 8200);
        dashboard.Refresh();
        var set = dashboard.Previews.ToArray();
        bool Inside()
        {
            var take = Elements(pane.Content).OfType<Button>().Where(t => TakeAction(t) && t.IsVisible).ToArray();
            bool Fits(FrameworkElement x)
            {
                var r = x.TransformToAncestor(pane.Content).TransformBounds(new Rect(x.RenderSize));
                return r.X >= 0 && r.Y >= 0 && r.Right <= pane.Content.ActualWidth && r.Bottom <= pane.Content.ActualHeight - 1;
            }
            return take.Length == 4 && take.Count(t => t.IsEnabled) == 2 && take.All(Fits) && set.All(f => Fits(f.View));
        }
        pane.Save(folder, "watch-four-wide");
        Check(Inside() && pane.Frames.Count(i => i.Source != null) == 4, "四条回环连接的画面和操作入口全部在可视区域内，只有授权的两侧允许发起接管");
        foreach (var (w, h) in new[] { (1110, 714), (1246, 750), (1376, 818), (1776, 924), (2040, 1100) })
        {
            pane.Content.Width = w;
            pane.Content.Height = h;
            pane.Content.UpdateLayout();
            dashboard.Refresh();
            await Task.Delay(145);
            pane.Content.UpdateLayout();
            Console.WriteLine($"专注四屏 {w} × {h}  首路 {set[0].View.ActualWidth:F0} × {set[0].View.ActualHeight:F0}");
            Check(Inside() && dashboard.Previews.SequenceEqual(set), "四路缩放连续，画面和命令可见 · " + w);
        }
        pane.Content.Width = 1295;
        pane.Content.Height = 796;
        pane.Content.UpdateLayout();
        await Task.Delay(160);
        set[0].SetPace(PreviewPace.Smooth);
        set[1].SetPace(PreviewPace.Paused);
        Button[] Switches(string label) => Elements(pane.Content).OfType<Button>().Where(b =>
            b.IsVisible && b.IsEnabled && System.Windows.Automation.AutomationProperties.GetName(b) == label).ToArray();
        void ToggleAll(string label) => Switches(label).Single().RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        ToggleAll("暂停全部预览");
        Check(set.All(f => !f.Fresh && !f.CanWatch && f.Proof == "" && f.LastLink == null) &&
            pane.Frames.All(i => i.Source == null), "本机总暂停同步清除四屏、来源链接及控制凭据");
        await Task.Delay(720);
        var stopped = peers.Select(x => x.Count).ToArray();
        dashboard.Refresh();
        pane.Save(folder, "watch-four-paused");
        int VisibleLabels(string label) => Elements(pane.Content).OfType<TextBlock>().Count(t => t.IsVisible && t.Text.StartsWith(label));
        Check(set.All(f => !f.View.IsVisible && !f.ClockActive) && VisibleLabels("最后画面") == 4 &&
            VisibleLabels("保持只看状态") == 1 && VisibleLabels("整机  ·  流畅") == 1 &&
            VisibleLabels("灯塔") == 1 && VisibleLabels("日照") == 1 && VisibleLabels("场景切换") == 1 &&
            VisibleLabels("对白") == 1, "暂停看屏直接展示各机工作、原范围、速度和最后时间，四路画面计时器停止");
        await Task.Delay(1800);
        Check(peers.Select(p => p.Count).SequenceEqual(stopped) && peers.All(p => host.IsFresh(p.Key)) &&
            set.All(f => f.DeniedReason == "已暂停全部预览") && peers.All(p => p.Unexpected == 0),
            "每路已停止取帧，保留四台的设备状态，迟到画面不能重新出现");
        host.Previews.SetDesktop(false);
        host.Previews.SetDesktop(true);
        Check(set.All(f => !f.CanWatch) && pane.Frames.All(i => i.Source == null),
            "本机切回桌面后保留手动总暂停");
        Check(Switches("恢复全部预览") is [var restore] && restore.ActualWidth > 80 &&
            Switches("暂停全部预览").Length == 0 && !Elements(pane.Content).OfType<Button>().Any(t => TakeAction(t) && t.IsVisible),
            "专注看屏只显示一个清晰的总恢复入口，接管入口不可用");
        dashboard.SetWatch(false);
        pane.Content.UpdateLayout();
        pane.Save(folder, "overview-paused");
        Check(WatchLayout.Status(1024, 4).Columns == 2 && WatchLayout.Status(1320, 4).Columns == 4 &&
            VisibleLabels("最后画面") == 4 && set.All(f => !f.View.IsVisible) && VisibleLabels("运行") >= 4,
            "暂停时总览按行数均分列，保留四台各自的工作状态");
        Check(Switches("恢复全部预览") is [var resume] && resume.ActualWidth > 80 &&
            System.Windows.Automation.AutomationProperties.GetAcceleratorKey(resume) == "Ctrl+Shift+H",
            "总览和专注看屏共用暂停状态并显示快捷键");
        d.Disconnect();
        await Until(() => host.Network.Get(d.Key) == null, 5500);
        dashboard.Refresh();
        pane.Content.UpdateLayout();
        pane.Save(folder, "paused-offline");
        Check(Switches("恢复连接").Length == 1 && VisibleLabels("最后画面") == 4 &&
            !set[3].CanWatch && set.All(f => !f.ClockActive), "暂停期间离线的电脑保留原来的重连按钮和最后时间，仍不取帧");
        await d.Reconnect(host);
        await Until(() => host.IsFresh(d.Key), 9000);
        dashboard.Refresh();
        pane.Content.UpdateLayout();
        Check(Switches("恢复连接").Length == 0 && peers.Select(p => p.Count).SequenceEqual(stopped) &&
            set.All(f => !f.Fresh && !f.ClockActive), "重连成功也不解除总暂停，不能沿用旧流");
        ToggleAll("恢复全部预览");
        dashboard.SetWatch(true);
        pane.Content.UpdateLayout();
        await Until(() => set.Where((_, i) => i != 1).All(f => f.Fresh), 7000);
        Check(set[0].Pace == PreviewPace.Smooth && set[1].Paused && !set[1].Fresh && b.Count == stopped[1] &&
            pane.Frames.Count(i => i.Source != null) == 3, "恢复后沿用流畅设置，不得恢复用户单独关掉的第二路");
        set[0].SetPace(PreviewPace.Follow);
        set[1].SetPace(PreviewPace.Follow);
        await Until(() => set.All(f => f.Fresh), 7600);
        host.Previews.SetDesktop(false);
        Check(set.All(f => !f.CanWatch && f.Proof == "" && f.LastLink == null) &&
            pane.Frames.All(i => i.Source == null), "本机桌面不可用时同步清屏，避免使用任何旧凭据");
        host.Previews.SetDesktop(true);
        await Until(() => set.All(f => f.Fresh), 7400);
        Check(set.SequenceEqual(dashboard.Previews) && !host.Previews.Paused && pane.Frames.Count(i => i.Source != null) == 4,
            "未手动暂停时，桌面恢复只重新获取四路只读画面");
        var others = new[] { a, b, d };
        var counters = others.Select(p => p.Count).ToArray();
        await c.Pause();
        await Until(() => !set[2].Fresh && set.Where((_, i) => i != 2).All(f => f.Fresh) && others.Select((p, i) => p.Count > counters[i]).All(v => v), 8000);
        dashboard.Refresh();
        pane.Save(folder, "watch-four-hold");
        Check(pane.Frames.Count(i => i.Source != null) == 3 && !set[2].Fresh && set[2].Proof == "" && peers.All(x => x.Unexpected == 0),
            "四路中一侧暂停共享，清除本路缓存和控制凭据，另三路独立更新");
    }
}
