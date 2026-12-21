using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using BotHead;

internal static partial class Tests
{
    static void TrendCases(string? folder)
    {
        var trend = new PreviewTrend();
        trend.Add(-1, 0, 0, false);
        trend.Add(1, -1, 0, false);
        trend.Add(1, 1, 0, false);
        trend.Add(1, 40, PreviewTiming.FreshMs, false);
        Check(trend.Count == 0 && trend.Read() == null, "画面更新统计略过时钟异常和已经过期的样本");
        trend.Add(100, 65, 65, false);
        Check(trend.Read() is { IntervalMedian: null, IntervalMax: null, RequestP95: 65, Count: 1 },
            "第一帧不显示虚构的更新间隔");
        trend.Add(3307, 71, 71, true);
        var pair = trend.Read()!;
        Check(pair.Intervals.Single().Expired && pair.IntervalMedian == 3207 && pair.RequestP95 == 71 && pair.Unchanged == 1,
            "3207 毫秒更新间隔和 71 毫秒取帧独立计算，计入上一帧初始年龄");
        trend.Add(1, 30, 1100, false);
        trend.Add(2100, 10, 1200, false);
        trend.Add(4100, 60, 90, false);
        Check(trend.Read()!.Intervals is [{ Expired: false }, { Expired: true }],
            "计时倒退后重新计算，复用帧初始年龄恰好达到上限时标记间隔");
        trend.Clear();
        long t = 0;
        for (int i = 1; i <= 100; i++)
        {
            t += 1170 + i % 5 * 12;
            trend.Add(t, i, i, i % 2 == 0);
        }
        Check(trend.Read() is { Count: 25, Unchanged: 13, RequestP95: 99, IntervalMax: 1218, IntervalMedian: 1194,
            Intervals.Length: 24 }, "本处仅使用最近 25 次更新，95 分位按向上取整计算");
        Check(PreviewPanel.Jump(Key.Left, 0, 7) == 6 && PreviewPanel.Jump(Key.Up, 1, 7) == 0 &&
            PreviewPanel.Jump(Key.Right, 6, 7) == 0 && PreviewPanel.Jump(Key.Home, 6, 7) == 0 &&
            PreviewPanel.Jump(Key.End, 0, 7) == 6 && PreviewPanel.Jump(Key.Enter, 1, 7) == -1 &&
            PreviewPanel.Jump(Key.Down, -1, 7) == 0, "画面面板保留键盘方向键与首尾导航");
        int picked = 0;
        PreviewPanel.Choice Opt(string text, int i) => new(text, text, i == 1, () => picked = i);
        var mini = new PreviewPanel(false, false, [Opt("跟随", 0), Opt("常速", 1), Opt("流畅", 2), Opt("低频", 3)],
            () => { }, f => f(), [Opt("只看状态", 4), Opt("常显时间和速度", 5)], () => picked = 6);
        var viewer = new PreviewPanel(true, true, [Opt("自动", 1), Opt("高清", 2), Opt("节流", 3)], () => { }, f => f());
        void Render(PreviewPanel panel, PreviewTrend.Summary set, string file, int w = 3840, int h = 2160)
        {
            var box = panel.Root;
            panel.Draw(set, w, h, panel == mini ? 800 : 1600, panel == mini ? 450 : 900);
            box.Measure(new Size(336, double.PositiveInfinity));
            box.Arrange(new Rect(0, 0, 336, box.DesiredSize.Height));
            box.UpdateLayout();
            var words = Elements(box).OfType<TextBlock>().Where(b => b.Text.Length > 0);
            Check(box.ActualHeight <= (panel == mini ? 390 : 314) &&
                words.All(b => b.TranslatePoint(new(), box).X >= 0 && b.TranslatePoint(new(), box).X + b.ActualWidth <= box.ActualWidth &&
                    b.ActualWidth >= b.DesiredSize.Width - 1) &&
                panel.Actions.All(b => b.ActualWidth > 65 && b.ActualHeight >= 24 &&
                    b.TranslatePoint(new(), box).Y + b.ActualHeight < box.ActualHeight),
                "画面设置、尺寸和更新间隔在 336 宽度内可读 · " + file);
            if (folder != null)
                Ui.Snapshot(box, Path.Combine(folder, file + ".png"));
        }
        Render(mini, trend.Read()!, "pace-summary");
        double initial = mini.Root.ActualHeight;
        trend.Add(t + 3207, 71, 71, true);
        Render(mini, trend.Read()!, "pace-gap", 16384, 12345);
        Check(Math.Abs(initial - mini.Root.ActualHeight) < 1 && mini.First == mini.Actions[1] &&
            Elements(mini.Root).OfType<TextBlock>().Any(v => v.Text.Contains("橙色")) &&
            Elements(mini.Root).OfType<TextBlock>().Any(v => v.Text == "最长间隔 3.21 秒"),
            "更新超时有文字提示，按钮不会在按住时移位");
        trend.Clear();
        for (int i = 0; i < 25; i++)
        {
            t += 260 + i % 7 * 18;
            trend.Add(t, i % 4 == 0 ? 165 : 74, 185, i % 4 == 1);
        }
        Render(viewer, trend.Read()!, "quality-summary", 1920, 1080);
        mini.Actions[2].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(picked == 2 && viewer.Actions.Count == 3 && viewer.First == viewer.Actions[0] &&
            AutomationProperties.GetName(viewer.First) == "自动 · 已选",
            "小屏与大图各自保留自己的速度和质量选项");
    }
}
