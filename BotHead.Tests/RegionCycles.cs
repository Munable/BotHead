using BotHead;
using System.Windows;
using System.Windows.Input;
using static BotHead.Util;

internal static partial class Tests
{
    // Only hidden WPF surfaces, known in-memory test patterns and loopback
    // peers with no input handler. Repeat local selection while real frame
    // updates are arriving. The surrounding cycle pauses and reconnects.
    static async Task ExerciseRegions(PatternPeer peer, MonitorFeed small, MonitorFeed large,
        TestSurface pin, TestSurface zoom, int round)
    {
        static Point At(MonitorFeed m, double x, double y)
        {
            var area = m.View.RenderSize;
            return new(area.Width * x, area.Height * y);
        }
        static void Drag(MonitorFeed feed, bool finish, bool reverse)
        {
            var a = At(feed, .29, .42);
            var b = At(feed, .62, .62);
            if (reverse)
                (a, b) = (b, a);
            Require(feed.StartSelection(a), "未能开始拖框");
            feed.DragSelection(b);
            Require(feed.Selecting && !feed.Controlling, "拖框时误接管");
            if (!finish)
                return;
            feed.FinishSelection(b);
            Require(!feed.Selecting && feed.Zoom > 1 && !feed.PointAt(b, out _, out _), "框选放大后仍可转发输入");
        }
        await Until(() => small.CanInspect && small.MultiDisplay && large.CanInspect && large.Target.Hwnd == 42, 7100);
        pin.Content.UpdateLayout();
        zoom.Content.UpdateLayout();
        var window = large.Target;
        Require(!large.MultiDisplay && !large.FocusDisplay(0), "单窗错误沿用整机屏幕信息");
        Drag(large, true, round % 2 == 0);
        Drag(small, true, round % 2 != 0);
        Require(pin.Frames.Count(i => i.Source != null) == 2 && zoom.Frames.Count(i => i.Source != null) == 2,
            "大小屏放大后缺少定位图");
        double prior = large.Zoom;
        large.ArmSelection();
        Require(large.ZoomKey(Key.Escape, ModifierKeys.None) && !large.Selecting && large.Zoom == prior,
            "取消选区改变上一次放大的位置");
        small.Magnify(0);
        large.Magnify(0);
        Drag(large, false, false);
        zoom.Resize(round % 2 == 0 ? 710 : 712, 402);
        Require(!large.Selecting && large.Zoom == 1, "调整窗口大小后遗留上一次选框");
        Drag(small, false, true);
        peer.Screens = 2;
        await Until(() => small.Fresh && small.MultiDisplay && !small.Selecting &&
            small.OrderedDisplays() is [{ Primary: true, Y: 0 }, _], 6500);
        Require(small.Zoom == 1 && small.FocusDisplay(round % 2) && small.Zoom > 1, "屏幕位置变化后仍采用旧选框或无法定位");
        large.SetTarget(ViewerRoute.Desk);
        await Until(() => large.CanInspect && large.MultiDisplay && large.OrderedDisplays()[0].Y == 0, 7000);
        Require(large.FocusDisplay((round + 1) % 2) && large.Zoom > 1, "切回整机后缺少定位屏幕入口");
        large.ArmSelection();
        large.SetTarget(window);
        Require(!large.Selecting && !large.MultiDisplay && large.Zoom == 1 && !large.Fresh &&
            zoom.Frames.All(i => i.Source == null), "切回单窗后仍有整机画面或选框");
        await Until(() => large.CanInspect && large.Target == window && small.CanInspect, 7200);
        small.ArmSelection();
        large.ArmSelection();
        Require(large.Selecting && small.Selecting && !large.Controlling && !small.Controlling && peer.Unexpected == 0,
            "总暂停前需要两路独立的只读选框");
    }
}
