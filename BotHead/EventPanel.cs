using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using static BotHead.Ui;
namespace BotHead;

internal sealed class EventPanel
{
    readonly Studio host;
    public readonly StackPanel Body = Stack();
    readonly List<Action> refresh = [];
    readonly StackPanel lines = Stack();
    readonly TextBlock hint = Text("", 12, "Sub");
    readonly List<Button> filters = [];
    readonly string path;
    static readonly string[] categories = ["全部", "连接", "工作", "控制", "需留意"];
    long stamp = -1;
    int current, count = 20;
    string[] cache = [];
    string keyword = "";
    public EventPanel(Studio host)
    {
        this.host = host;
        path = Path.Combine(host.Store.Root, "events.log");
        var friends = host.Store.Read(s => s.Friends.Values.ToArray());
        var copy = Btn("复制诊断摘要", () => { }, "Secondary").WithIcon("\uE8C8");
        copy.ToolTip = "仅复制版本、运行状态和计数，不含名称、地址、项目及原始日志";
        copy.Click += async (_, _) =>
        {
            try
            {
                Clipboard.SetText(ConnectionTrace.Snapshot(host));
                SetIconText(copy, "\uE73E", "已复制", "Green");
                await Task.Delay(1600);
                SetIconText(copy, "\uE8C8", "复制诊断摘要");
            }
            catch (Exception ex) { Report(ex); }
        };
        var intro = Text("连接状况", 17, "Ink", true);
        var status = Stack(Docked(copy.DockAt(Dock.Right), intro));
        var ports = Text("", 13, "Sub", false, true);
        var action = Text("", 13, "Sub", false, true);
        ports.ToolTip = "本机端口状态。对方能否连入，请以对应设备的实际连接记录为准。";
        refresh.Add(() =>
        {
            ports.Text = host.Network.Endpoints;
            ports.Foreground = Brush(host.Network.RetryPending ? "Amber" : "Sub");
            ports.Visibility = ports.Text == "" ? Visibility.Collapsed : Visibility.Visible;
            action.Text = host.Network.Remedy;
            action.Visibility = action.Text == "" ? Visibility.Collapsed : Visibility.Visible;
        });
        status.Children.Add(ports.Space(0, 8));
        status.Children.Add(action.Space(0, 4));
        if (friends.Length == 0)
            status.Children.Add(Text("添加电脑后，可在这里检查设备连接。", 13, "Sub", false, true).Space(0, 10));
        else
        {
            status.Children.Add(Text("从左至右为最近的状态请求与断线记录。响应时间包含对方处理用时。", 13, "Sub", false, true).Space(0, 3));
            foreach (var f in friends)
                status.Children.Add(Track(f).Space(0, 16));
        }
        Body.Children.Add(Box(status));
        var open = Btn("数据目录", () => Reveal(host.Store.Root), "Quiet").WithIcon("\uE8B7", "Sub");
        Body.Children.Add(Docked(open.DockAt(Dock.Right), Text("最近活动", 17, "Ink", true)).Space(2, 18, 0, 6));
        var tabs = new WrapPanel();
        for (int i = 0; i < categories.Length; i++)
        {
            int k = i;
            var tab = Btn(categories[i], () => { current = k; count = 20; Draw(); });
            tab.Padding = new(11, 7, 11, 7);
            tab.FontSize = 13;
            tabs.Children.Add(tab.Space(0, 0, 6, 4));
            filters.Add(tab);
        }
        var search = new TextBox { Width = 189, MaxLength = 160, VerticalContentAlignment = VerticalAlignment.Center };
        System.Windows.Automation.AutomationProperties.SetName(search, "搜索活动");
        var placeholder = Text("搜索活动或任务号", 13, "Sub");
        placeholder.IsHitTestVisible = false;
        var field = new Grid();
        field.Children.Add(search);
        field.Children.Add(placeholder.Space(12));
        field.VerticalAlignment = VerticalAlignment.Top;
        search.TextChanged += (_, _) =>
        {
            placeholder.Visibility = search.Text == "" ? Visibility.Visible : Visibility.Collapsed;
            keyword = search.Text.Trim();
            count = 20;
            Draw();
        };
        Body.Children.Add(Docked(field.DockAt(Dock.Right), tabs));
        Body.Children.Add(hint.Space(2, 6, 0, 8));
        Body.Children.Add(Box(lines, 16));
    }

    StackPanel Track(Friend peer)
    {
        var name = Text(peer.Name, 14, "Ink", true);
        name.ToolTip = peer.Name;
        var meta = Text("", 12, "Sub");
        var summary = Text("", 12, "Sub");
        var restored = Text("", 12, "Blue", false, true).Space(0, 5);
        var traffic = Text("", 12, "Sub", false, true).Space(0, 5);
        traffic.ToolTip = ProtocolTraffic.Hint;
        var desktop = Text("", 12, "Sub", false, true).Space(0, 5);
        var windows = Text("", 12, "Sub", false, true).Space(0, 4);
        void Preview(TextBlock line, PreviewCount? counters, string name)
        {
            line.Visibility = counters?.Present == true ? Visibility.Visible : Visibility.Collapsed;
            line.Text = counters?.Describe(name) ?? "";
            line.ToolTip = counters?.Hint;
        }
        var items = Enumerable.Range(0, ConnectionTrace.Limit).Select(_ => new Border
        {
            Height = 9,
            CornerRadius = new(3),
            Margin = new(1, 0, 1, 0),
            Background = Brush("Tile")
        }).ToArray();
        var bar = new UniformGrid { Rows = 1, Columns = items.Length };
        foreach (var b in items)
            bar.Children.Add(b);
        long last = -1;
        bool? active = null;
        refresh.Add(() =>
        {
            var link = host.Network.Get(peer.Id);
            traffic.Visibility = link == null ? Visibility.Collapsed : Visibility.Visible;
            traffic.Text = link == null ? "" : ProtocolTraffic.Read(link).Line;
            Preview(desktop, link?.Desktops.Read(), "整机");
            Preview(windows, link?.Windows.Read(), "单窗");
            var samples = host.Trace.Read(peer.Id);
            var end = samples.LastOrDefault();
            bool live = host.IsFresh(peer.Id);
            string label = !live ? (host.Network.Get(peer.Id) == null ? "离线" : "核对中") :
                samples.Length == 0 ? "在线" : !end.Ok ? "等待下一次响应" : "在线   ·   " + end.ResponseMs + " ms";
            meta.Text = label + "   ·   " + Confirmed(host.Seen.GetValueOrDefault(peer.Id));
            meta.Foreground = Brush(live && (samples.Length == 0 || end.Ok) ? "Green" : "Amber");
            if (last == end.At && active == live)
                return;
            var recovery = host.Trace.Recovery(peer.Id);
            restored.Visibility = recovery == null ? Visibility.Collapsed : Visibility.Visible;
            restored.Text = recovery?.Summary ?? "";
            restored.ToolTip = recovery?.Info;
            int missing = samples.Count(s => !s.Ok);
            summary.Text = samples.Length == 0 ? "本次启动后还没有连接记录" :
                $"已确认 {samples.Length - missing} 次" + (missing > 0 ? $"    ·    未确认 {missing} 次" : "    ·    最近采样都已确认");
            summary.Foreground = Brush(missing > 0 ? "Amber" : "Sub");
            last = end.At;
            active = live;
            for (int i = 0; i < items.Length; i++)
            {
                var box = items[i];
                int pos = i + samples.Length - items.Length;
                if (pos < 0)
                {
                    box.Background = Brush("Tile");
                    box.ToolTip = null;
                    continue;
                }
                var s = samples[pos];
                box.Background = Brush(!s.Ok ? "Amber" : i == items.Length - 1 && live ? "Green" : "#348976");
                box.ToolTip = When(s.At, true) + (s.Ok ? "   ·   状态响应 " + s.ResponseMs + " ms" : "   ·   连接中断或状态未确认");
            }
        });
        return Stack(Docked(meta.Space(12).DockAt(Dock.Right), name), bar.Space(0, 8), summary.Space(0, 5), restored, traffic, desktop, windows);
    }

    internal static int Category(string msg)
    {
        if (new[] { "失败", "中断", "未能", "拒绝", "不可用", "异常", "待核对", "断开", "未授权", "不匹配", "未发送", "出错" }.Any(msg.Contains))
            return 4;
        if (new[] { "接管", "交还", "画面共享", "留给自己", "恢复接单", "控制权" }.Any(msg.Contains))
            return 3;
        if (new[] { "连接", "局域网", "配对", "MCP", "启动", "BotHead ", "本机挂起", "本机恢复", "保持唤醒" }.Any(msg.Contains))
            return 1;
        return 2;
    }

    public void Refresh()
    {
        foreach (var action in refresh)
            action();
        try
        {
            var file = new FileInfo(path);
            long next = file.Exists ? file.LastWriteTimeUtc.Ticks : 0;
            if (stamp == next)
                return;
            if (!file.Exists)
                cache = [];
            else
            {
                using var log = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                bool skip = log.Length > 262144;
                if (skip)
                    log.Seek(-262144, SeekOrigin.End);
                using var r = new StreamReader(log);
                if (skip)
                    r.ReadLine();
                cache = r.ReadToEnd().Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries).TakeLast(150).Reverse().ToArray();
            }
            stamp = next;
            Draw();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { hint.Text = "正在等待日志可读，保留上次记录"; }
    }

    void Draw()
    {
        for (int i = 0; i < filters.Count; i++)
        {
            filters[i].Background = Brush(i == current ? "AccentSoft" : "Tile");
            filters[i].Foreground = Brush(i == current ? "Accent" : "Sub");
        }
        lines.Children.Clear();
        int found = 0;
        foreach (var row in cache)
        {
            if (keyword != "" && !row.Contains(keyword, StringComparison.OrdinalIgnoreCase))
                continue;
            bool date = row.Length > 21 && row[4] == '-' && row[7] == '-' && row[19] == ' ';
            string msg = date ? row[21..] : row;
            int type = Category(msg);
            if (current != 0 && current != type)
                continue;
            if (++found > count)
                continue;
            var time = Text(date ? row.Substring(5, 5) + "  " + row.Substring(11, 8) : "时间未知", 12, "Sub");
            time.Width = 114;
            time.VerticalAlignment = VerticalAlignment.Top;
            var tag = Text(categories[type], 12, type switch
            {
                4 => "Amber",
                3 => "Blue",
                1 => "Green",
                _ => "Sub"
            }, true);
            tag.Width = 55;
            tag.VerticalAlignment = VerticalAlignment.Top;
            var line = Text(msg, 13, "Ink", false, true);
            line.ToolTip = row;
            if (found > 1)
                lines.Children.Add(Rule().Space(0, 10, 0, 10));
            lines.Children.Add(Docked(time.DockAt(Dock.Left), tag.DockAt(Dock.Left), line));
        }
        hint.Text = "最近 " + cache.Length + " 条中匹配 " + found + " 条";
        if (found == 0)
            lines.Children.Add(Text(cache.Length == 0 ? "尚无活动记录" : "没有匹配的记录", 14, "Sub"));
        if (found > count)
            lines.Children.Add(Btn("再显示 " + Math.Min(found - count, 20) + " 条", () => { count += 20; Draw(); }, "Quiet").Space(0, 12));
    }
}
