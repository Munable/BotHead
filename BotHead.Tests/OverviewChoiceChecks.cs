using System.IO;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Automation;
using BotHead;
using static BotHead.Util;

internal static partial class Tests
{
    static async Task OverviewChoiceChecks(string root, string folder)
    {
        var local = Path.Combine(root, "watch-local");
        using var a = new PatternPeer(Path.Combine(root, "watch-first"), true);
        using var b = new PatternPeer(Path.Combine(root, "watch-second"), false);
        var win = new ViewTarget(43, 33, a.WindowTitle, "Codex");
        var saved = new OverviewPreference(PreviewPace.Smooth, false, true, true);
        var paused = new OverviewPreference(PreviewPace.Low, true);
        using (var first = new Studio(local, Free()))
        {
            first.Network.Confirm = _ => Task.FromResult<Access?>(new(true, true, true));
            await Task.Delay(140);
            await a.Join(first);
            await b.Join(first);
            await Until(() => first.IsFresh(a.Key) && first.IsFresh(b.Key));
            var start = new Dashboard(first, () => true, () => { });
            using var prime = new TestSurface(start, 826, 529);
            start.ShowPage(0);
            await Until(() => start.Previews.Count == 2 && start.Previews.All(p => p.Fresh));
            var left = start.Previews[0];
            var right = start.Previews[1];
            left.SetTarget(win);
            left.PinBadge(true);
            left.SetPace(PreviewPace.Smooth);
            right.SetPace(PreviewPace.Low);
            right.SetPace(PreviewPace.Paused);
            await Until(() => left.Fresh);
            Check(OverviewPreference.Read(first.Store, a.Key) == saved && OverviewPreference.Read(first.Store, b.Key) == paused,
                "总览按设备保存上次单窗、速度、时间条和仅状态");
            start.ShowPage(1);
            start.ShowPage(0);
            await Until(() => start.Previews.First().Fresh);
            Check(start.Previews.First().Target == win && start.Previews.Last().Paused, "切页仍核对同一单窗，另一路保留暂停前的速度");
            var ledger = JsonNode.Parse(File.ReadAllBytes(Path.Combine(local, "studio.json")))!.AsObject();
            var choices = ledger["watchSettings"]!.AsObject();
            Check(!File.ReadAllText(Path.Combine(local, "studio.json")).Contains(a.WindowTitle) &&
                choices.Count == 2 && choices.All(row => row.Value!.AsObject().Count == 4 &&
                    row.Value.AsObject().All(p => p.Key is "pace" or "paused" or "windowOnly" or "showTime" &&
                        p.Value is JsonValue value && (value.TryGetValue<bool>(out _) || value.TryGetValue<int>(out _)))) &&
                !Obj(first.Status()).ContainsKey("watchSettings"),
                "观看偏好只写四个选项，无标题、进程、凭据或图像，也不传给另一台");
            start.ShowPage(1);
            a.Disconnect();
            b.Disconnect();
            await Until(() => !first.IsFresh(a.Key) && !first.IsFresh(b.Key));
        }
        await Task.Delay(220);
        using var next = new Studio(local, Free());
        await a.Reconnect(next);
        await b.Reconnect(next);
        await Until(() => next.IsFresh(a.Key) && next.IsFresh(b.Key));
        int framesA = a.Count, framesB = b.Count, lists = a.Lookups + b.Lookups;
        var home = new Dashboard(next, () => true, () => { });
        using var desk = new TestSurface(home, 826, 529);
        home.ShowPage(0);
        await Task.Delay(1400);
        home.Refresh();
        var feed = home.Previews.First();
        var other = home.Previews.Last();
        Check(feed.MissingSelection && feed.NeedsWindow && !feed.Fresh && feed.Preference == saved && other.Paused &&
            other.Preference == paused && a.Count == framesA && b.Count == framesB && a.Lookups + b.Lookups == lists &&
            desk.Frames.All(i => i.Source == null),
            "读取原偏好后，单窗和仅状态不取帧、不取列表，不默认整机");
        Check(Elements(feed.View).OfType<Button>().Any(u => u.IsVisible && AutomationProperties.GetName(u) == "重新选窗") &&
            Elements(desk.Content).OfType<Button>().Where(button => button.Content is "放大" || TakeAction(button)).All(button => !button.IsEnabled),
            "总览重选窗口前禁用放大和控制，直接提供选择入口");
        Check(Elements(feed.View).OfType<TextBlock>().Any(t => t.Text == "待选窗" && t.IsVisible) &&
            Elements(feed.View).OfType<Button>().Any(u => AutomationProperties.GetHelpText(u)?.Contains("未取帧") == true),
            "已在线的单窗标记待选窗，辅助说明明确尚未请求画面");
        desk.Save(folder, "watch-after-start");
        var pending = new ViewerRoute().Others(next, "");
        Check(pending.Length == 2 && pending.All(p => p.Last?.ChooseFirst == true && p.Label == "先选择观看范围"),
            "大图从其他电脑切换到未重选或暂停的电脑时先选范围");
        var popup = new ViewerPicker("回环联调", () => pending, _ => Task.FromResult<ViewTarget[]>([win]),
            (_, _) => throw new InvalidOperationException("尚未选择窗口"), () => { });
        using (var scene = new TestSurface(new Window { Content = popup.Panel }, 428, 460))
        {
            await popup.Open(pending[0], false);
            scene.Content.UpdateLayout();
            Check(Elements(popup.Panel).OfType<TextBox>().Any(t => t.IsVisible) && framesA == a.Count && framesB == b.Count,
                "点击电脑名仍先显示范围列表，不切成全桌面");
            popup.Dismiss();
        }
        feed.SetPace(PreviewPace.Low);
        home.ShowPage(1);
        home.ShowPage(0);
        feed = home.Previews.First();
        other = home.Previews.Last();
        await Task.Delay(440);
        Check(feed.NeedsWindow && feed.Preference.WindowOnly && a.Count == framesA,
            "重选前更改速度和切页不恢复整机观看");
        feed.SetTarget(win);
        await Until(() => feed.Fresh);
        var link = next.Network.Get(a.Key)!;
        Check(!feed.NeedsWindow && feed.Target == win && link.Windows.Read().Present && !link.Desktops.Read().Present &&
            b.Count == framesB && feed.Proof == "", "重选后只取单窗和只读画面，另一台继续停帧");
        var resume = Elements(other.View).OfType<Button>().Single(button => AutomationProperties.GetName(button) == "恢复观看");
        resume.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await Until(() => other.Fresh);
        Check(other.Pace == PreviewPace.Low && b.Count > framesB && !OverviewPreference.Read(next.Store, b.Key).Paused,
            "重新打开程序后恢复观看使用暂停前的速度");
        feed.SetTarget(ViewerRoute.Desk);
        feed.SetPace(PreviewPace.Follow);
        feed.PinBadge(false);
        await Until(() => feed.Fresh);
        Check(link.Desktops.Read().Present && next.Store.Read(s => !s.WatchSettings.ContainsKey(a.Key)) && a.Unexpected + b.Unexpected == 0,
            "手动选回整机并还原默认选项时清理设置，没有接管或切换应用");
        home.ShowPage(1);
        next.Network.Forget(b.Key);
        Check(!next.Store.Read(s => s.WatchSettings.ContainsKey(b.Key)) && OverviewPreference.Read(new Store(local), b.Key) == OverviewPreference.Default,
            "解除配对后同一设备不再保留观看偏好");
    }
}
