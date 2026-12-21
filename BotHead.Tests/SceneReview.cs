using BotHead;
using System.IO;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using static BotHead.Util;
using G = System.Drawing;

internal static partial class Tests
{
    // Optional visual checks on a Windows box. The source is a local sample
    // wallpaper (never a user capture). No sample pixels go into a release.
    static async Task SceneReview(string folder)
    {
        Directory.CreateDirectory(folder);
        GuideCases(folder);
        var root = Path.Combine(folder, "scratch-" + Id());
        using var studio = new Studio(Path.Combine(root, "local"), Free());
        studio.Store.Change(s => s.Alias = "笔记本");
        studio.Network.Confirm = _ => Task.FromResult<Access?>(new(true, true, true));
        var sample = DocumentSample();
        var source = new ViewTarget(42, 32, "销售周报", "报表", true);
        long start = Now - 780000;
        using var alpha = new PatternPeer(Path.Combine(root, "a"), true) { VerifiedReceipt = true, WindowSample = source };
        using var beta = new PatternPeer(Path.Combine(root, "b"), false);
        using var gamma = new PatternPeer(Path.Combine(root, "c"), true, "C");
        using var delta = new PatternPeer(Path.Combine(root, "d"), true, "D");
        bool idle = false, blocked = false;
        void Sample(PatternPeer peer, string file, string alias, string task, string extra, string client)
        {
            string path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Web", "Wallpaper", file);
            if (File.Exists(path))
            {
                var pictures = new System.Collections.Concurrent.ConcurrentDictionary<(int w, long h, int p), BotHead.Frame>();
                peer.Render = (w, h, p) => pictures.GetOrAdd((w, h, p), key =>
                {
                    using var desktop = new G.Bitmap(path);
                    return BotHead.Screen.Encode(desktop, key.w, key.h, key.p);
                }) with { Captured = Now };
            }
            peer.Customize = d =>
            {
                if (peer == alpha && Volatile.Read(ref blocked))
                    d = d with { Allowed = d.Allowed with { View = false, Control = false } };
                bool empty = task == "" || peer == alpha && Volatile.Read(ref idle);
                Job first = d.Jobs[0] with { Request = d.Jobs[0].Request with { Title = task, Client = client, Project = "工作文档" },
                    Started = start, Model = "", InitialModel = "" };
                var more = d.Jobs[^1] with { Request = d.Jobs[^1].Request with { Title = extra }, Reason = "等待当前工作完成" };
                return d with { Name = alias, MachineName = alias, Jobs = empty ? [] : extra == "" ? [first] : [first, more],
                    Codex = d.Codex with { External = [] }, State = empty ? "空闲" : "占用",
                    Agy = client == "antigravity", AgyWindow = client == "antigravity" };
            };
        }
        Sample(alpha, @"Windows\img0.jpg", "办公室", "核对本周的销售报表", "合并各地区的反馈", "codex");
        var original = alpha.Render;
        alpha.Render = (w, h, p) => h == source.Hwnd
            ? new BotHead.Frame(sample, 1184, 704, Now, h, p, Caption: source.Title)
            : original?.Invoke(w, h, p) ?? PatternPeer.DrawPattern(true, 1, w, h, p);
        Sample(beta, @"ThemeD\img32.jpg", "书房", "", "", "codex");
        Sample(gamma, @"ThemeB\img24.jpg", "设计工作站", "整理客户评审稿", "", "antigravity");
        Sample(delta, @"ThemeC\img29.jpg", "第二台笔记本", "检查构建结果", "", "codex");
        async Task<Friend> Join(PatternPeer pc, string name)
        {
            await pc.Join(studio);
            await Until(() => studio.IsFresh(pc.Key), 5500);
            var peer = studio.Store.Find(pc.Key)! with { Name = name };
            studio.Store.Change(s => s.Friends[peer.Id] = peer);
            return peer;
        }
        await Task.Delay(130);
        var friend = await Join(alpha, "办公室");
        var job = studio.Remote[friend.Id].Jobs[0];
        studio.Store.Change(s => s.Sent[job.Id] = new(friend.Id, job.Id, job.Digest, job.State, job.Request.Title, Now, job));
        var board = new Dashboard(studio, () => true, () => { }) { Addresses = () => "192.0.2.22" };
        using var desk = new TestSurface(board, 1250, 790);
        board.ShowPage(0);
        async Task Update(int count)
        {
            board.Refresh();
            desk.Content.UpdateLayout();
            await Until(() => board.Previews.Count == count && board.Previews.All(f => f.Fresh), 7000);
            board.Refresh();
            await Task.Delay(130);
        }
        await Update(1);
        var panel = new Mini(studio, friend, new(0, 0, "整个桌面"));
        using var pin = new TestSurface(panel, (int)panel.Width, (int)panel.Height);
        var big = new Viewer(studio, friend, source);
        using var viewer = new TestSurface(big, 975, 630);
        await Until(() => panel.Preview.Fresh && big.Preview.Fresh, 6500);
        await Until(() => Elements(viewer.Content).OfType<Button>().Single(TakeAction).IsEnabled, 2600);
        pin.Resize((int)panel.Width, (int)Mini.FrameHeight(panel.Width, panel.Preview.SourceRatio, 1000));
        double ScopeX() => Elements(pin.Content).OfType<Button>()
            .Single(b => AutomationProperties.GetName(b) == "切换小屏观看范围").TranslatePoint(new(), pin.Content).X;
        pin.Save(folder, "tools");
        double pickerX = ScopeX();
        await Until(() => Elements(pin.Content).OfType<Button>().Single(TakeAction).Opacity == 0, 6500);
        viewer.Save(folder, "viewer");
        desk.Save(folder, "one");
        pin.Save(folder, "pin");
        Check(Math.Abs(ScopeX() - pickerX) < 1, "小屏显隐操作按钮后，范围选择器保持原位");
        var route = panel.Preview.Target;
        var brush = (SolidColorBrush)Ui.Brush("Pane");
        var day = brush.Color;
        Appearance.Shared.Apply("dark");
        await Task.Delay(110);
        Check(brush.Color != day && panel.Preview.Fresh && panel.Preview.Target == route && board.Previews.Count == 1, "切换外观不更换画面或观看范围");
        desk.Save(folder, "one-dark");
        pin.Save(folder, "pin-dark");
        Appearance.Shared.Apply("light");
        await Task.Delay(110);
        Check(brush.Color == day, "明暗切换后还原浅色");
        desk.Resize(826, 529);
        board.Refresh();
        desk.Save(folder, "small");
        desk.Resize(1250, 790);
        studio.Store.Change(s => s.Sent.Remove(job.Id));
        Volatile.Write(ref idle, true);
        await Until(() => studio.Remote[friend.Id].Jobs.Length == 0, 6500);
        board.Refresh();
        desk.Save(folder, "idle");
        await Task.Delay(720);
        pin.Save(folder, "pin-idle");
        panel.Preview.SetTarget(source);
        await Until(() => panel.Preview.Fresh && panel.Preview.Target == source, 4500);
        await Task.Delay(220);
        pin.Resize(448, (int)Mini.FrameHeight(448, panel.Preview.SourceRatio, 1000));
        pin.Save(folder, "document-pin");
        var speed = Elements(pin.Content).OfType<Button>().Single(b => AutomationProperties.GetName(b).StartsWith("预览速度"));
        Check(speed.TranslatePoint(new(), pin.Content).Y >= panel.Preview.View.ActualHeight && speed.IsVisible &&
            speed.ActualWidth > 15, "正常小屏的速度入口位于画面下方，不遮挡文档末行");
        panel.Preview.PinBadge(true);
        pin.Content.UpdateLayout();
        Check(speed.Parent == panel.Preview.View && speed.IsHitTestVisible, "常显时恢复完整时间条");
        panel.Preview.PinBadge(false);
        var fold = Elements(pin.Content).OfType<Button>().Single(b => b.Content is "精简");
        void FoldPin()
        {
            fold.RaiseEvent(new System.Windows.RoutedEventArgs(Button.ClickEvent));
            pin.Resize((int)panel.Width, (int)panel.Height);
            pin.Content.UpdateLayout();
        }
        FoldPin();
        pin.Save(folder, "compact");
        Check(panel.Compact && speed.Parent == panel.Preview.View && panel.Preview.Target == source, "精简后仍能检查时间和预览速度");
        FoldPin();
        Check(!panel.Compact && speed.Parent != panel.Preview.View && panel.Preview.Target == source, "展开后速度入口回到底栏，窗口不变");
        Volatile.Write(ref blocked, true);
        alpha.ChangeSharing();
        await Until(() => !studio.Remote[friend.Id].Allowed.View && !panel.Preview.Fresh && !big.Preview.Fresh, 6500);
        board.Refresh();
        await Until(() => Elements(desk.Content).OfType<TextBlock>().Any(t => t.IsVisible && t.Text.Contains("修改权限")), 3000);
        desk.Resize(826, 529);
        desk.Save(folder, "permission");
        Check(board.Previews.All(f => !f.CanWatch) && !Elements(desk.Content).OfType<Button>().Single(TakeAction).IsEnabled,
            "未获观看授权时显示操作位置，不提供接管");
        desk.Resize(1250, 790);
        Volatile.Write(ref blocked, false);
        alpha.ChangeSharing();
        await Update(1);
        Check(!Elements(desk.Content).OfType<TextBlock>().Any(t => t.IsVisible && t.Text.Contains("修改权限")),
            "授权恢复后撤掉观看提示");
        Volatile.Write(ref idle, false);
        await Join(beta, "书房");
        await Until(() => studio.Remote[friend.Id].Jobs.Length > 0, 6000);
        await Update(2);
        desk.Save(folder, "two");
        await Join(gamma, "设计工作站");
        await Join(delta, "第二台笔记本");
        await Update(4);
        desk.Save(folder, "four");
        desk.Resize(826, 529);
        board.Refresh();
        desk.Save(folder, "four-small");
        board.SetWatch(true);
        desk.Save(folder, "focus");
        Check(new[] { alpha, beta, gamma, delta }.All(p => p.Unexpected == 0), "四路演示仅取帧和状态，没有发出派活和控制操作");
    }
}
