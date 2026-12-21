using System.Windows;
using System.Windows.Controls;
using System.Windows.Automation;
using BotHead;
using static BotHead.Util;

internal static partial class Tests
{
    static async Task RouteChecks(string folder)
    {
        var selected = new ViewTarget(32, 436, "晨雾海岸 · 二号机位", "UnrealEditor");
        var edited = selected with
        {
            Title = "夜间试拍 · 镜头一"
        };
        var targets = new Dictionary<string, ViewTarget> { { "art", selected } };
        var route = new ViewerRoute(targets);
        targets.Clear();
        route.Remember("play", ViewerRoute.Desk, "节流");
        Check(route.For("art").Scope == selected && route.For("play").Scope == ViewerRoute.Desk &&
            route.For("play").Quality == "节流" && route.For("art").Quality == "自动" && new ViewerRoute().For("art").Scope.Hwnd == 0,
            "放大窗口单独记住不同电脑的范围和画质，关闭后新窗口不会复用");
        Check(ViewerRoute.Recheck(selected, [edited]) == null && ViewerRoute.Recheck(selected, [selected with { Process = 441 }]) == null &&
            ViewerRoute.Recheck(selected, [selected with { Hwnd = 35 }]) == null && ViewerRoute.Recheck(selected, [selected with { App = "Blender" }]) == null &&
            ViewerRoute.Recheck(selected, [selected with { Foreground = true }])?.Foreground == true,
            "重新读取同一窗口须匹配进程、应用与标题，前后台切换无需抢焦点");
        var a = new Destination("art", "美术机", "", "占用", "A", 1, route.For("art"));
        var b = new Destination("play", "玩法机", "", "空闲", "B", 2, route.For("play"));
        var c = new Destination("sound", "音频工作站", "对方已暂停共享", "对方已暂停共享", "C", 3, null);
        var d = new Destination("design", "策划机", "离线", "离线", "", 0, null);
        var peers = new[] { a, b, c, d };
        bool closed = false;
        var commands = new List<(string Key, ViewTarget Scope)>();
        int calls = 0;
        Func<Task<ViewTarget[]>> update = () => Task.FromResult(new[] { selected });
        Task<ViewTarget[]> Windows(Destination item)
        {
            calls++;
            return update();
        }
        ViewerPicker Pane() => new("办公室", () => peers.ToArray(), Windows, (dest, scope) => commands.Add((dest.Id, scope)), () => closed = true);
        static bool Has(ViewerPicker p, string text) => Elements(p.Panel).OfType<TextBlock>().Any(b => b.Text.Contains(text));
        var menu = Pane();
        using (var window = new TestSurface(new Window { Content = menu.Panel }, 428, 445))
        {
            window.Save(folder, "viewer-peers");
            Check(menu.First.IsEnabled && AutomationProperties.GetName(menu.First).StartsWith("美术机") &&
                Has(menu, "对方已暂停共享") && Has(menu, "离线") && calls == 0 && commands.Count == 0 && !closed,
                "菜单在只读窗口列出已配对电脑，无需访问其他电脑的窗口或桌面");
            await menu.Open(c, false);
            await menu.Open(d, true);
            Check(calls == 0 && commands.Count == 0, "已暂停和离线项不能使用上一次画面或发出查询");
            await menu.Open(a, false);
            Check(calls == 1 && commands.SequenceEqual(new[] { (a.Id, selected) }), "回到先前单窗只选择列表复核过的同一窗口");
        }
        commands.Clear();
        menu = Pane();
        await menu.Open(b, false);
        Check(calls == 1 && commands.SequenceEqual(new[] { ("play", ViewerRoute.Desk) }), "只在点选已标明整机的电脑后进入完整桌面");
        commands.Clear();
        menu = Pane();
        update = () => Task.FromResult(new[] { edited, new ViewTarget(56, 555, "交班卡", "BotHead") });
        using (var window = new TestSurface(new Window { Content = menu.Panel }, 420, 557))
        {
            await menu.Open(a, false);
            menu.Panel.UpdateLayout();
            window.Save(folder, "viewer-reselect");
            Check(calls == 2 && commands.Count == 0 && Has(menu, "原单窗已变化") && Has(menu, "夜间试拍"),
                "原单窗被改名时展示候选，不会退回整个桌面");
            var candidate = Elements(menu.Panel).OfType<Button>().Single(x => AutomationProperties.GetName(x).StartsWith("交班卡"));
            candidate.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(commands.SequenceEqual(new[] { (a.Id, new ViewTarget(56, 555, "交班卡", "BotHead")) }),
                "明确选择其他单窗后才切换范围");
        }
        commands.Clear();
        menu = Pane();
        using (var window = new TestSurface(new Window { Content = menu.Panel }, 420, 557))
        {
            await menu.Open(b, true);
            menu.Panel.UpdateLayout();
            window.Save(folder, "viewer-choose-first");
            Check(calls == 3 && commands.Count == 0 && Has(menu, "选择后才开始观看") &&
                !Has(menu, "已选"), "在去另一台之前可先选单窗，不会预先请求整机");
            var previous = Elements(menu.Panel).OfType<Button>().Single(x => AutomationProperties.GetName(x).StartsWith("交班卡"));
            peers[1] = b with
            {
                Revision = 33
            };
            menu.Refresh();
            menu.Panel.UpdateLayout();
            previous.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(commands.Count == 0 && Has(menu, "状态或连接已变更") && !Has(menu, "交班卡"),
                "设备变更观看权限后撤下窗口列表，旧回调不能切换画面");
        }
        peers[1] = b;
        foreach (var replacement in new[] { a with { Session = "new" }, a with { Name = "被重新命名" }, a with { Revision = 2 }, c, d })
        {
            menu = Pane();
            var wait = new TaskCompletionSource<ViewTarget[]>(TaskCreationOptions.RunContinuationsAsynchronously);
            update = () => wait.Task;
            var opening = menu.Open(a, false);
            peers[0] = replacement;
            wait.SetResult([selected]);
            await opening;
            Check(commands.Count == 0, "窗口列表返回期间会话、名称、授权或在线状态变化，保持原画面");
            peers[0] = a;
        }
        var slow = new TaskCompletionSource<ViewTarget[]>(TaskCreationOptions.RunContinuationsAsynchronously);
        update = () => slow.Task;
        menu = Pane();
        var pending = menu.Open(a, false);
        int requested = calls;
        await menu.Open(b, true);
        menu.Dismiss();
        slow.SetResult([selected]);
        await pending;
        Check(calls == requested && commands.Count == 0, "读取时不可重复选择，关闭菜单后不应用迟到的列表");
        menu = Pane();
        update = () => Task.FromException<ViewTarget[]>(new IOException("test"));
        using (var window = new TestSurface(new Window { Content = menu.Panel }, 428, 458))
        {
            await menu.Open(a, false);
            menu.Panel.UpdateLayout();
            Check(Has(menu, "无法读取对方窗口") && commands.Count == 0 && !closed, "窗口列表失败后保留当前画面，可重新选择");
        }
    }
}
