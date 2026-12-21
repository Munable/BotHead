using BotHead;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using static BotHead.Util;

internal static partial class Tests
{
    static bool TakeAction(Button b) => AutomationProperties.GetAutomationId(b) == "BotHead.Takeover";
    // Hidden loopback surfaces only. Inject clicks into the button's WPF
    // handler and count the test callback. There is no system input route.
    static async Task ControlEntries(Studio host, Friend peer, Viewer big, PatternPeer pattern, TestSurface v, TestSurface m, string folder)
    {
        Button large = Elements(v.Content).OfType<Button>().Single(TakeAction);
        Button little = Elements(m.Content).OfType<Button>().Single(TakeAction);
        var feed = big.Preview;
        await Until(() => large.IsEnabled && little.IsEnabled && feed.Fresh);
        var original = ControlIntent.Read(host, peer.Id, feed)!;
        Check(original.Current(host, peer.Id) && !(original with { Id = "other" }).Current(host, peer.Id) &&
            !(original with { Alias = "改名" }).Current(host, peer.Id) && !(original with { Session = "old" }).Current(host, peer.Id),
            "接管意图绑定电脑、可辨名称和当前连接");
        var calls = 0;
        var pending = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        bool returning = false;
        var entry = new ControlEntry(host, peer, feed, true, async intent =>
        {
            Require(intent != null, "需要有效的接管意图");
            calls++;
            await pending.Task;
        }, release: () => returning);
        void Press() => entry.Button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        string name(Button b) => AutomationProperties.GetName(b);
        Check(entry.Button.IsEnabled && name(large) == "接管整机" && little.Content is "接管", "三处授权入口都可用");
        pattern.ChangeSharing();
        await Until(() => host.Observation(peer.Id).Last?.ViewRevision != original.Sharing && feed.Fresh);
        Press();
        Check(!original.Current(host, peer.Id) && calls == 0 && entry.Button.IsEnabled, "共享版本更新后拒绝上一版按钮的点击，重读状态");
        returning = true;
        entry.Refresh();
        Require(entry.BeginPress(false), "交还按下");
        returning = false;
        entry.Refresh();
        Press();
        Check(calls == 0 && entry.Button.IsEnabled, "按下交还时已经停控，松手不重新请求接管");
        var beforeChange = host.Observation(peer.Id).Last!.ViewRevision;
        Require(entry.BeginPress(false), "接管按下");
        pattern.ChangeSharing();
        await Until(() => host.Observation(peer.Id).Last?.ViewRevision != beforeChange && feed.Fresh);
        entry.Refresh();
        Press();
        Check(calls == 0 && !entry.BeginPress(true), "按住期间变更共享后即使按钮表面已刷新，松手或连按也不能接管");
        var next = ControlIntent.Read(host, peer.Id, feed)!;
        host.Previews.Pause(true);
        host.Previews.Pause(false);
        await Until(() => feed.Fresh);
        Press();
        Check(calls == 0 && !next.Current(host, peer.Id) && entry.Button.IsEnabled, "恢复预览不继承此前的操作意图");
        Press();
        entry.Refresh();
        Press();
        Check(calls == 1 && !entry.Button.IsEnabled, "同一按钮等待首次请求时，刷新和双击不能重复发起");
        foreach (var (state, shortLabel, message, reason) in new[] {
            ("deny", "只读", "仅可观看", "未授权"),
            ("reserved", "自用", "对方自用", "留给自己"),
            ("other", "占用", "正在操作", "另一台测试机"),
            ("service", "维护", "正在维护", "维护") })
        {
            pattern.ControlState = state;
            await Until(() => !large.IsEnabled && !little.IsEnabled && little.Content as string == shortLabel &&
                name(large) == "接管不可用，" + message, 8300);
            entry.Refresh();
            if (state == "deny")
            {
                pending.SetResult();
                await Task.Delay(180);
                v.Save(folder, "viewer-readonly");
                m.Save(folder, "mini-readonly");
            }
            Press();
            Check(!entry.Button.IsEnabled && calls == 1 && ControlIntent.Read(host, peer.Id, feed) == null &&
                new[] { large, little, entry.Button }.All(b => AutomationProperties.GetHelpText(b).Contains(reason) &&
                    ToolTipService.GetShowOnDisabled(b)) && feed.Fresh && pattern.Unexpected == 0,
                "只读画面保留，三个接管入口均说明原因并阻止请求 · " + message);
        }
        pattern.ControlState = "";
        await Until(() => large.IsEnabled && little.IsEnabled && feed.Fresh, 8000);
        var online = ControlIntent.Read(host, peer.Id, feed)!;
        entry.Refresh();
        pattern.Disconnect();
        await Until(() => !feed.Fresh && !large.IsEnabled && !little.IsEnabled, 8000);
        await pattern.Reconnect(host);
        await Until(() => large.IsEnabled && little.IsEnabled && feed.Fresh, 9500);
        Press();
        Check(calls == 1 && entry.Button.IsEnabled && !online.Current(host, peer.Id) &&
            !feed.Controlling && pattern.Unexpected == 0, "重连后旧控件先更新，不沿用原连接发起接管");
    }
}
