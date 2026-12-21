using BotHead;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using G = System.Drawing;
using static BotHead.Util;

internal static partial class Tests
{
    // These two rectangles are within a single, clearly labelled synthetic
    // desktop. The gap relocates without changing the total image size.
    static BotHead.Frame DisplayPattern(int layout, int n, int width)
    {
        DisplayPart[] parts = [new(0, 0, 640, 640), new(640, layout == 1 ? 100 : 0, 960, 540, true)];
        using var canvas = new G.Bitmap(1600, 640);
        using var g = G.Graphics.FromImage(canvas);
        g.Clear(G.Color.Black);
        using var big = new G.Font("Microsoft YaHei UI", 34, G.FontStyle.Bold, G.GraphicsUnit.Pixel);
        using var small = new G.Font("Microsoft YaHei UI", 23, G.FontStyle.Regular, G.GraphicsUnit.Pixel);
        using var white = new G.SolidBrush(G.Color.White);
        using var green = new G.SolidBrush(G.Color.FromArgb(130, 234, 205));
        using var blue = new G.SolidBrush(G.Color.FromArgb(164, 206, 255));
        foreach (var p in parts)
        {
            var accent = p.Primary ? green : blue;
            using var brush = new G.Drawing2D.LinearGradientBrush(p.Bounds,
                p.Primary ? G.Color.FromArgb(20, 76, 71) : G.Color.FromArgb(45, 61, 101), G.Color.FromArgb(14, 24, 38), 70f);
            g.FillRectangle(brush, p.Bounds);
            g.DrawString(p.Primary ? "主屏  /  合成桌面" : "副屏  /  合成桌面", big, white, p.X + 56, p.Y + 61);
            g.DrawString($"本机回环    ·    {p.W} × {p.H}    ·    帧 {n:D3}", small, accent, p.X + 56, p.Y + 122);
            for (int i = 0; i < 12; i++)
                g.FillRectangle(n % 12 == i ? white : accent, p.X + 59 + i * 38, p.Y + 220, 28, n % 12 == i ? 80 : 54);
        }
        return Screen.Encode(canvas, width, 0, 0) with { Displays = parts };
    }

    // Opt-in visible exercise for a user-initiated drag. Two named markers
    // label the points on the generated pattern, with no input injection.
    static async Task InspectUi(Studio studio, PatternPeer peer)
    {
        var window = new Viewer(studio, studio.Store.Find(peer.Key)!)
        {
            Title = "BotHead · 框选放大联调",
            WindowStartupLocation = WindowStartupLocation.CenterScreen,
            Width = Math.Min(958, SystemParameters.WorkArea.Width - 50),
            Height = Math.Min(634, SystemParameters.WorkArea.Height - 50)
        };
        var feed = window.Preview;
        var labels = new Canvas { IsHitTestVisible = true };
        void Marker(string message, double x, double y)
        {
            var label = Ui.Text(message, 15, "Ink", true);
            label.Padding = new(10, 6, 10, 6);
            label.Background = Ui.Brush("#37435B");
            System.Windows.Automation.AutomationProperties.SetName(label, message);
            labels.Children.Add(label);
            labels.SizeChanged += (_, _) =>
            {
                Canvas.SetLeft(label, labels.ActualWidth * x - label.ActualWidth / 2);
                Canvas.SetTop(label, labels.ActualHeight * y - label.ActualHeight / 2);
            };
        }
        Marker("从这里拖", .26, .28);
        Marker("拖到这里", .68, .69);
        feed.View.Children.Add(labels);
        bool armed = false, captured = false, selectionEnded = false;
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        feed.SelectionChanged += () =>
        {
            if (feed.Selecting)
                armed = true;
            else if (armed && captured)
                selectionEnded = true;
        };
        feed.View.GotMouseCapture += (_, _) => captured |= armed && feed.Selecting && feed.View.IsMouseCaptured;
        feed.ZoomChanged += () =>
        {
            if (feed.Zoom is > 1.3 and <= 4 && selectionEnded)
            {
                labels.Visibility = Visibility.Collapsed;
                done.TrySetResult();
            }
        };
        window.Closed += (_, _) => closed.TrySetResult();
        window.Show();
        await Task.WhenAny(done.Task, closed.Task, Task.Delay(150000));
        if (done.Task.IsCompleted)
            await Task.WhenAny(closed.Task, Task.Delay(3200));
        if (window.IsVisible)
            window.Close();
        Console.WriteLine($"Armed {armed}, captured {captured}, ended {selectionEnded}, zoom {feed.Zoom:0.000}, frames {peer.Count}, unexpected {peer.Unexpected}");
        Check(done.Task.IsCompleted && peer.Unexpected == 0 && !feed.Controlling && feed.Target.Hwnd == 0,
            "合成大图通过窗口指针事件完成拖框，从未取得控制或发出远程输入");
    }

    static async Task ZoomExercise(string folder, string root)
    {
        using var studio = new Studio(System.IO.Path.Combine(root, "display-client"), Free());
        using var source = new PatternPeer(System.IO.Path.Combine(root, "display-source"), true) { Screens = 1 };
        studio.Network.Confirm = _ => Task.FromResult<Access?>(new(true, true));
        await Task.Delay(140);
        await source.Join(studio);
        await Until(() => studio.IsFresh(source.Key));
        var friend = studio.Store.Find(source.Key)!;
        var request = new Ticket("region-origin", "lab", "检查灯塔位置", "仅回环测试");
        var id = WorkQueue.RequestId(studio.Identity.Key, request.Key);
        var job = new Job(id, studio.Identity.Key, request, "done", "已完成", Now - 2000, Now,
            Thread: Id(), Turn: Id(), Digest: WorkQueue.Digest(request));
        studio.Store.Change(s => s.Sent[id] = new(friend.Id, id, job.Digest, job.State, request.Title, Now, job));
        var big = new Viewer(studio, friend, route: new() { Receipt = ViewerReceipt.From(studio, friend, job) });
        using var v = new TestSurface(big, 862, 557);
        var small = new Mini(studio, friend, new(0, 0, "整个桌面"));
        using var m = new TestSurface(small, 340, 244);
        var feed = big.Preview;
        var mini = small.Preview;
        Button? Find(string name) => Elements(v.Content).OfType<Button>().FirstOrDefault(b => b.IsVisible && b.IsEnabled && b.Content as string == name);
        await Until(() => feed.Fresh && mini.Fresh && feed.MultiDisplay && mini.MultiDisplay && Find("定位画面  ▾") != null);
        await Until(() => Find("返回详情") != null);
        v.Save(folder, "viewer-displays");
        Size view = feed.View.RenderSize;
        var full = ZoomSelection.At(view, ZoomBox.Fit(view, new(1600, 640), 1, new()));
        Point At(double x, double y) => new(full.Image.X + x * full.Image.Width, full.Image.Y + y * full.Image.Height);
        Check(!feed.PointAt(At(.52, .05), out _, out _) && feed.PointAt(At(.52, .28), out _, out _) &&
            feed.PointAt(At(.26, .05), out _, out _) && !feed.StartSelection(new(3, 3)),
            "含两块屏幕的一路回环画面，拒绝屏幕之间的空白和黑边");
        Check(!feed.FocusDisplay(2) && feed.ZoomKey(Key.D1, ModifierKeys.Control) && feed.Zoom > 1 &&
            !feed.PointAt(At(.75, .4), out _, out _) && mini.Zoom == 1, "按 Ctrl+1 定位主屏，仅放大当前视图");
        v.Save(folder, "viewer-primary");
        Check(mini.ZoomKey(Key.NumPad2, ModifierKeys.Control) && mini.Zoom > 1 && feed.Zoom != mini.Zoom,
            "小屏与大图分别定位副屏和主屏");
        m.Save(folder, "mini-secondary");
        feed.Magnify(0);
        mini.Magnify(0);
        Check(feed.StartSelection(At(.43, .22)), "可从整机只读画面开始框选");
        feed.DragSelection(At(.78, .48));
        v.Save(folder, "viewer-region");
        Check(feed.Selecting && Find("取消框选") != null && feed.Zoom == 1, "拖框时只在本机显示边界，未提交本机缩放");
        feed.FinishSelection(At(.78, .48));
        v.Save(folder, "viewer-region-fit");
        Check(feed.Zoom is > 2.7 and < 3 && !feed.Selecting && v.Frames.Count(i => i.Source != null) == 2 &&
            mini.Zoom == 1 && feed.Target.Hwnd == 0 && source.Unexpected == 0, "框选结束后在原始取景上放大并显示定位图，不改变范围或发出输入");
        var prior = feed.Zoom;
        Check(feed.StartSelection(new(380, 240)), "已缩放的画面也能再次框选");
        feed.FinishSelection(new(382, 243));
        Check(!feed.Selecting && feed.Zoom == prior, "按下后轻微移动不改变当前取景");
        feed.ArmSelection();
        Check(feed.ZoomKey(Key.Escape, ModifierKeys.None) && !feed.Selecting && feed.Zoom == prior,
            "Esc 先取消框选，保留原有取景");
        feed.Magnify(0);
        feed.StartSelection(At(.18, .12));
        feed.DragSelection(At(.35, .34));
        source.Screens = 2;
        await Until(() => feed.Fresh && !feed.Selecting && feed.PointAt(At(.52, .05), out _, out _));
        Check(feed.Zoom == 1 && !feed.PointAt(At(.52, .96), out _, out _), "屏幕位置变更立即取消选框，使用新帧边界");
        feed.ArmSelection();
        studio.Previews.Pause(true);
        Check(!feed.Selecting && !feed.MultiDisplay && !feed.FocusDisplay(0) && !feed.Fresh &&
            v.Frames.All(i => i.Source == null), "总暂停后清除选择、显示器信息和底图");
        source.Screens = 0;
        studio.Previews.Pause(false);
        await Until(() => feed.Fresh && !feed.MultiDisplay && Find("框选放大") != null);
        Find("框选放大")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(feed.Selecting && !feed.ZoomKey(Key.D1, ModifierKeys.Control), "单屏按钮直接进入框选，数字不匹配屏幕时不拦截");
        v.Resize(724, 451);
        v.Content.UpdateLayout();
        Check(!feed.Selecting && source.Unexpected == 0, "窗口尺寸改变作废选框，全程只走模拟画面与状态通道");
        var back = Find("返回详情");
        Check(back != null && back.ActualWidth >= 60 && back.ActualHeight >= 22, "最窄大图保留原工作详情入口");
        v.Save(folder, "viewer-receipt");
        studio.Store.Change(s => s.Sent.Remove(id));
        await Until(() => Find("返回详情") == null);
        Check(Find("查看工作  ▾") != null && !big.ReturnToReceipt() && feed.Fresh && !feed.Controlling && source.Unexpected == 0,
            "派出记录消失时自动移除入口，仍可只读观看");
        await ControlEntries(studio, friend, big, source, v, m, folder);
    }
}
