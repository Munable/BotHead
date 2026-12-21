using BotHead;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using static BotHead.Util;

internal static partial class Tests
{
    // Render real controls in an invisible WPF surface. This peer supplies
    // only test patterns and synthetic job statuses. No desktop input.
    static async Task StudioReview(string folder)
    {
        Directory.CreateDirectory(folder);
        var root = Path.Combine(folder, "scratch-" + Id());
        using var studio = new Studio(Path.Combine(root, "studio"), Free());
        studio.Store.Change(s => s.Alias = "剪辑台");
        studio.Network.Confirm = _ => Task.FromResult<Access?>(new(true, true, true));
        using var peer = new PatternPeer(Path.Combine(root, "source"), true) { VerifiedReceipt = true };
        await Task.Delay(120);
        await peer.Join(studio);
        await Until(() => studio.IsFresh(peer.Key), 5000);
        var d = studio.Remote[peer.Key];
        var friend = studio.Store.Find(peer.Key)!;
        var active = d.Jobs[0];
        var queue = d.Jobs[1];
        studio.Store.Change(s => s.Sent[active.Id] = new(friend.Id, active.Id, active.Digest, active.State, active.Request.Title, Now, active));
        var native = new NativeThread(Guid.NewGuid().ToString(), "道具 · 贴图尺寸", "模型 B", "默认",
            NativeAttention.Permission, "lab", Now - 50000);
        WorkSignal Read(params Job[] jobs) => WorkSignal.Read(d with { Jobs = jobs }, true, true);
        var live = Read(queue, active);
        Check(live.Assignment == active && live.Title == active.Request.Title && live.Context.Contains("排队 1"),
            "小屏和工作室共用工作标题，不用窗口标题或队首替代当前工作");
        Check(Read(active, queue with { State = "paused" }).State == "工作暂停" &&
            Read(active, queue with { State = "waiting" }).Attention &&
            Read(queue).State == "排队中" && !Read().HasWork, "需要人的工作优先，区分暂停、排队和没有任务");
        var overlapping = d with { Jobs = [active with { Thread = native.Id }], Codex = d.Codex with { External = [native] } };
        var signal = WorkSignal.Read(overlapping, true, true);
        Check(signal.Writer == native && signal.Assignment == null && signal.Attention && !signal.Context.Contains("另 "),
            "原生等待授权优先，同一线程不重复计入");
        Check(!WorkSignal.Read(overlapping, false, false).HasWork &&
            !WorkSignal.Read(overlapping, false, true).Title.Contains("道具"), "离线与待核实时不把旧标题当作当前工作");
        Check(MonitorFeed.WithinTap(new(25, 100), new(25, 100)) && !MonitorFeed.WithinTap(new(25, 100), new(49, 100)),
            "按下和松开在同一位置才能点开大图");
        var dashboard = new Dashboard(studio, () => true, () => { }) { Addresses = () => "192.0.2.5" };
        using var desk = new TestSurface(dashboard, 1295, 796);
        dashboard.ShowPage(0);
        var mini = new Mini(studio, friend, new(0, 0, "整个桌面"));
        using var small = new TestSurface(mini, 448, 306);
        var window = new Viewer(studio, friend, new(42, 32, "灯塔海岸 · 关卡预览", "UnrealEditor", true));
        using var viewer = new TestSurface(window, 1030, 650);
        await Until(() => mini.Preview.Fresh && dashboard.Previews.Single().Fresh && window.Preview.Fresh, 7000);
        dashboard.Refresh();
        await Task.Delay(395);
        string Field(TestSurface view, string id) => Elements(view.Content).OfType<TextBlock>().Single(t =>
            AutomationProperties.GetAutomationId(t) == id).Text;
        Check(Field(desk, "BotHead.WorkHeadline") == active.Request.Title &&
            Field(small, "BotHead.Mini.Headline") == active.Request.Title &&
            Field(viewer, "BotHead.Viewer.Work").Contains(active.Request.Title),
            "三个观看尺寸用同一标题，单窗预览仍指向所选窗口");
        Button? ThreadAction() => Elements(desk.Content).OfType<Button>().SingleOrDefault(b => b.Content is "在对方打开原线程");
        Check(ThreadAction() is { IsEnabled: true }, "核对派出回执后提供打开原线程的快捷入口");
        desk.Save(folder, "studio");
        small.Save(folder, "mini");
        viewer.Save(folder, "viewer");
        desk.Resize(826, 529);
        dashboard.Refresh();
        desk.Save(folder, "narrow");
        studio.Store.Change(s => s.Sent.Remove(active.Id));
        dashboard.Refresh();
        Check(ThreadAction() == null, "派出回执失效后撤下打开原线程的快捷入口");
        viewer.Resize(708, 420);
        viewer.Save(folder, "viewer-narrow");
        small.Resize(330, 234);
        small.Save(folder, "mini-narrow");
        Check(Elements(small.Content).OfType<Button>().Single(TakeAction).ActualWidth > 38 &&
            Elements(small.Content).OfType<Button>().Single(TakeAction).IsEnabled, "窄小屏在首帧开放合规操作");
        var dialog = ControlReview.Create(null, "办公室",
            "将中断 Codex 的当前回合「核对本周的销售报表」。已保存的改动保留，正在执行的操作可能未完成。交还后可在同一条会话中继续。", true);
        var review = (FrameworkElement)dialog.Content;
        review.Measure(new(480, 680));
        review.Arrange(new Rect(new Point(), review.DesiredSize));
        review.UpdateLayout();
        Check(Elements(review).OfType<Button>().Any(b => b.IsCancel && b.Content is "保持只读") &&
            !Elements(review).OfType<Button>().Any(b => b.IsDefault), "中断确认不会默认选中接管");
        var panel = new Border { Background = Ui.Brush("Back") };
        dialog.Content = null;
        panel.Child = review;
        panel.Measure(new(480, 680));
        panel.Arrange(new Rect(new Point(), panel.DesiredSize));
        panel.UpdateLayout();
        Ui.Snapshot(panel, Path.Combine(folder, "review.png"));
        dialog.Close();
        HandoffCases(folder);
        small.Resize(448, 306);
        await Until(() => Elements(small.Content).OfType<Button>().Single(TakeAction).Opacity == 0, 5200);
        small.Save(folder, "mini-calm");
        Check(!Elements(small.Content).OfType<Button>().Single(TakeAction).IsHitTestVisible &&
            Field(small, "BotHead.Mini.Headline") == active.Request.Title && mini.Preview.Fresh,
            "闲置时接管不拦截点击，工作标题和画面仍在");
        Check(peer.Unexpected == 0, "截图和读取工作标题没有发出控制或派活请求");
    }
}
