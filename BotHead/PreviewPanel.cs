using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using static BotHead.Ui;

namespace BotHead;

// On-demand controls for a single thumbnail or viewer. There is no timer
// here, and opening the panel neither fetches a frame nor changes pace.
internal sealed class PreviewPanel
{
    internal sealed record Choice(string Name, string Hint, bool Selected, Action Pick);
    internal readonly Border Root;
    internal readonly Button Close;
    internal readonly Button First;
    internal readonly List<Button> Actions = [];
    readonly TextBlock resolution = Text("", 12, "Sub");
    readonly TextBlock interval = Text("", 15, "Ink", true);
    readonly TextBlock p95 = Text("", 15, "Ink", true);
    readonly TextBlock reused = Text("", 15, "Ink", true);
    readonly TextBlock period = Text("", 12, "Sub");
    readonly TextBlock maximum = Text("", 12, "Sub");
    readonly TextBlock tip = Text("", 12, "Sub", false, true);
    readonly UniformGrid graph = new() { Rows = 1, Columns = PreviewTrend.Limit - 1, Height = 33 };
    readonly bool large;
    internal PreviewPanel(bool viewer, bool window, Choice[] levels, Action close, Action<Action> choose,
        Choice[]? extra = null, Action? pauseAll = null)
    {
        large = viewer;
        Close = Btn("", close, "Quiet");
        Close.Padding = new(7, 6, 7, 6);
        Close.Content = Icon("\uE8BB", 12);
        Close.ToolTip = "收起    Esc";
        AutomationProperties.SetName(Close, "收起画面设置");
        var heading = Text((viewer ? "画面质量" : "预览速度") + (window ? "    ·    单窗" : "    ·    整机"), 15, "Ink", true);
        var head = Docked(Close.DockAt(Dock.Right), heading);
        var metrics = new UniformGrid { Rows = 1, Columns = 3 };
        void Metric(string label, TextBlock value, string help)
        {
            var box = Stack(Text(label, 12, "Sub"), value.Space(0, 1));
            box.ToolTip = help;
            metrics.Children.Add(box);
        }
        Metric("间隔中位数", interval, "最近相邻两次画面更新的间隔，包含等待下一次取帧的时间。");
        Metric("取帧 P95", p95, "约 95% 的取帧与解码耗时不超过此值，包含采集、传输和解码。");
        Metric("画面未变", reused, "在这些更新中，因内容相同而省去重复传图的次数。");
        for (int i = 0; i < graph.Columns; i++)
            graph.Children.Add(new Border { Margin = new(1, 0, 1, 0), CornerRadius = new(1.5),
                VerticalAlignment = VerticalAlignment.Bottom, Height = 2, Background = Brush("BorderLine") });
        tip.MinHeight = 20;
        var rows = Stack(head, resolution.Space(0, 1), Rule().Space(0, 11, 0, 10), metrics,
            graph.Space(0, 9), Docked(maximum.DockAt(Dock.Right), period).Space(0, 3),
            tip.Space(0, 7, 0, 11));
        Button? current = null;
        UniformGrid Choices(Choice[] choices, bool primary)
        {
            var grid = new UniformGrid { Rows = 1, Columns = choices.Length };
            foreach (var item in choices)
            {
                var b = Btn(item.Name, () => choose(item.Pick), item.Selected ? "Secondary" : null);
                b.Padding = new(3, 6, 3, 6);
                b.FontSize = 13;
                b.ToolTip = item.Hint;
                AutomationProperties.SetName(b, item.Name + (item.Selected ? " · 已选" : ""));
                AutomationProperties.SetHelpText(b, item.Hint);
                grid.Children.Add(b.Space(2, 0, 2));
                Actions.Add(b);
                if (primary && item.Selected)
                    current = b;
            }
            return grid;
        }
        rows.Children.Add(Choices(levels, true));
        First = current ?? Actions[0];
        if (extra != null)
            rows.Children.Add(Choices(extra, false).Space(0, 6));
        if (pauseAll != null)
        {
            var pause = Btn("暂停全部预览并交还键鼠", () => choose(pauseAll), "Quiet");
            pause.FontSize = 12;
            pause.Padding = new(3, 5, 3, 5);
            pause.ToolTip = "暂停本机所有画面，保留工作和连接状态。    Ctrl+Shift+H";
            AutomationProperties.SetAcceleratorKey(pause, "Ctrl+Shift+H");
            rows.Children.Add(pause.Space(0, 7));
            Actions.Add(pause);
        }
        Root = Box(rows, 14);
        Root.Width = 336;
        Root.SnapsToDevicePixels = true;
        Root.UseLayoutRounding = true;
        AutomationProperties.SetName(Root, "画面更新情况");
        Root.PreviewKeyDown += (_, e) =>
        {
            if (Keyboard.Modifiers != ModifierKeys.None)
                return;
            if (e.Key == Key.Escape)
            {
                e.Handled = true;
                if (!e.IsRepeat)
                    close();
                return;
            }
            int active = Actions.FindIndex(b => b.IsKeyboardFocusWithin);
            int next = Jump(e.Key, active, Actions.Count);
            if (next < 0)
                return;
            e.Handled = true;
            Actions[next].Focus();
        };
    }

    internal static int Jump(Key key, int active, int total) => key switch
    {
        Key.Home when total > 0 => 0,
        Key.End when total > 0 => total - 1,
        Key.Left or Key.Up when total > 0 => active <= 0 ? total - 1 : active - 1,
        Key.Right or Key.Down when total > 0 => (active + 1) % total,
        _ => -1
    };

    static string Time(int? ms) => ms switch
    {
        null => "—",
        < 1000 => ms + " ms",
        < 60000 => $"{ms / 1000d:0.00} 秒",
        _ => "> 1 分钟"
    };
    internal void Draw(PreviewTrend.Summary s, int width, int height, int sampleWidth, int sampleHeight)
    {
        resolution.Text = $"原始 {width} × {height}    ·    预览 {sampleWidth} × {sampleHeight}";
        interval.Text = Time(s.IntervalMedian);
        p95.Text = Time(s.RequestP95);
        reused.Text = $"{s.Unchanged} / {s.Count}";
        period.Text = $"最近 {s.Count} 次更新";
        maximum.Text = s.IntervalMax is int peak ? "最长间隔 " + Time(peak) : "等待下一帧";
        int size = Math.Max(1, s.IntervalMax ?? 0);
        for (int i = 0; i < graph.Columns; i++)
        {
            var bar = (Border)graph.Children[i];
            int n = i + s.Intervals.Length - graph.Columns;
            if (n < 0)
            {
                bar.Height = 2;
                bar.Background = Brush("BorderLine");
                bar.ToolTip = null;
                continue;
            }
            var value = s.Intervals[n];
            bar.Height = Math.Clamp(32d * value.Ms / size, 3, 32);
            bar.Background = Brush(value.Expired ? "Amber" : n == s.Intervals.Length - 1 ? "Green" : "#459C8A");
            bar.ToolTip = "第 " + (n + 2) + " 次更新    ·    间隔 " + Time(value.Ms);
        }
        bool delay = s.Intervals.Any(i => i.Expired);
        string text = delay ? "橙色表示前一帧曾过期。请留意更新时间。" :
            s.Count == 1 ? "这里仅统计当前画面的更新。" :
            s.RequestP95 >= 300 ? (large ? "取帧较慢。可选节流，减少传输量。" : "取帧较慢。可选低频，减少传输量。") :
            s.Unchanged * 2 >= s.Count ? "画面变化少，已省去重复传图。" :
            large ? "自动模式按取帧耗时调整清晰度。" : "流畅模式在画面静止时会降频。";
        tip.Text = text;
        tip.Foreground = Brush(delay ? "Amber" : "Sub");
        AutomationProperties.SetName(graph, period.Text + "，" + maximum.Text + "。" + text);
    }
}
