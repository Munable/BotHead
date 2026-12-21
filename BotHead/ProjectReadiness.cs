using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using static BotHead.Ui;
namespace BotHead;

// Read-only view of the same criteria the native MCP status query uses.
// One control per device is retained across polls, in its original position.
internal sealed class ProjectReadiness
{
    readonly Func<MatchSpec, TargetMatch[]> inspect;
    readonly MatchSpec[] modes;
    readonly Button[] tabs;
    readonly Button copy;
    readonly TextBlock total = Text("", 15, "Ink", true, true);
    readonly TextBlock detail = Text("", 12, "Sub", false, true);
    readonly StackPanel rows = Stack();
    readonly Dictionary<string, Station> visible = new();
    readonly ScrollViewer scroll;
    readonly FrameworkElement empty;
    int selected;
    public DockPanel Body
    {
        get;
    }

    sealed class Station
    {
        readonly TextBlock name = Text("", 16, "Ink", true);
        readonly TextBlock state = Text("", 12, "Sub", true);
        readonly TextBlock meta = Text("", 12, "Sub", false, true);
        readonly TextBlock project = Text("", 13, "Ink", false, true);
        readonly TextBlock why = Text("", 13, "Amber", false, true);
        readonly Border status;
        public Border Card
        {
            get;
        }
        public Station()
        {
            name.TextTrimming = TextTrimming.CharacterEllipsis;
            status = new Border { Child = state, CornerRadius = new(6), Padding = new(9, 3, 9, 3), VerticalAlignment = VerticalAlignment.Center };
            Card = Box(Stack(Docked(status.Space(8).DockAt(Dock.Right), name),
                meta.Space(0, 4), project.Space(0, 7), why.Space(0, 4)), 14).Space(0, 0, 4, 9);
        }
        public void Update(TargetMatch item, bool first, bool duplicate)
        {
            name.Text = item.Name;
            name.ToolTip = item.Name + "    ·    " + Short(item.Id, 12);
            state.Text = first ? "优先选择" : item.Eligible ? "可自动选择" : item.CanQueue ? "可指定排队" : item.Online ? "暂不自动选择" : "离线";
            state.Foreground = Brush(item.Eligible ? "Green" : item.Online ? "Amber" : "Sub");
            status.Background = Brush(item.Eligible ? "AccentSoft" : item.Online ? "CautionSoft" : "Tile");
            string clock = item.Confirmed <= 0 ? "从未确认" : (item.Online ? "确认于 " : "上次确认 ") + When(item.Confirmed);
            string id = duplicate ? Short(item.Id, 8) : "";
            meta.Text = string.Join("    ·    ", new[] { id, item.Online ? item.State : "", item.Model, clock }.Where(x => x != ""));
            bool blocked = item.Reasons.Contains(item.ProjectDetail);
            project.Text = item.ProjectDetail;
            project.Visibility = blocked ? Visibility.Collapsed : Visibility.Visible;
            why.Text = item.CanQueue ? "仅在已确定要执行时指定这台电脑。条件满足就会开始。" : string.Join("。", item.Reasons);
            why.Visibility = item.Online && item.Reasons.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    internal static string Example(MatchSpec spec)
    {
        if (!Regex.IsMatch(spec.Project, @"\A[\p{L}\p{N} _.-]{1,60}\z") || string.IsNullOrWhiteSpace(spec.Project))
            return "";
        string app = AppName(spec.Client) + " " + ModeName(spec.Mode) + "模式";
        return $"请用 BotHead 只查状态。项目「{spec.Project}」用 {app}，哪些电脑能接活、哪些可以排队？其余的请说明原因。先不要派活或启动应用。";
    }
    public ProjectReadiness(string key, Func<MatchSpec, TargetMatch[]> inspect, Action close)
    {
        this.inspect = inspect;
        modes = [new(key), new(key, "codex", "persistent"), new(key, "antigravity"), new(key, "antigravity", "swarm")];
        var title = Text(key, 20, "Ink", true);
        title.ToolTip = key;
        title.TextTrimming = TextTrimming.CharacterEllipsis;
        var group = new WrapPanel();
        tabs = modes.Select((m, i) =>
        {
            string label = AppName(m.Client) + " " + ModeName(m.Mode);
            var b = Btn(label, () => Pick(i), "Quiet");
            b.FontSize = 13;
            b.Padding = new(10, 6, 10, 6);
            group.Children.Add(b.Space(0, 0, 5, 5));
            return b;
        }).ToArray();
        copy = Btn("复制查询句", () =>
        {
            string s = Example(modes[selected]);
            if (s == "")
                return;
            Clipboard.SetText(s);
            copy!.Content = "已复制查询句";
        }, "Secondary");
        copy.IsEnabled = Example(modes[0]) != "";
        var dismiss = Btn("关闭", close);
        empty = Box(Stack(Text("还没有配对的电脑", 16, "Ink", true),
            Text("在「项目与连接」中先配对另一台电脑，再用相同的项目键关联各自目录。", 13, "Sub", false, true).Space(0, 6)), 18).Space(0, 0, 4);
        scroll = Scroll(Stack(empty, rows));
        var lead = Stack(Docked(Tag("只查状态", "Blue", "AccentSoft").Space(8).DockAt(Dock.Right), title), group.Space(0, 16),
            total.Space(0, 12), detail.Space(0, 4));
        var bottom = Stack(Rule().Space(0, 8, 0, 12), Docked(dismiss.DockAt(Dock.Right), Row(copy)));
        Body = Docked(lead.Space(20, 18, 20, 15).DockAt(Dock.Top), bottom.Space(20, 0, 20, 16).DockAt(Dock.Bottom),
            scroll.Space(20, 0, 13, 0));
        Pick(0);
    }
    void Pick(int i)
    {
        selected = i;
        copy.Content = "复制查询句";
        copy.ToolTip = Example(modes[i]);
        for (int k = 0; k < tabs.Length; k++)
        {
            tabs[k].Foreground = Brush(k == i ? "Accent" : "Sub");
            tabs[k].Background = Brush(k == i ? "AccentSoft" : "Tile");
            AutomationProperties.SetName(tabs[k], tabs[k].Content + (k == i ? "，已选择" : ""));
        }
        detail.Text = i == 3 ? "只核对项目和客户端。Swarm 成员须在执行后另行确认。" :
            "只检查配对电脑的当前状态。项目、模式和工具以实际启动结果为准。";
        Update();
        scroll.ScrollToTop();
    }
    public void Update()
    {
        var items = inspect(modes[selected]);
        string first = items.FirstOrDefault(t => t.Eligible)?.Id ?? "";
        int ok = items.Count(x => x.Eligible);
        int queue = items.Count(x => x.CanQueue);
        total.Text = items.Length == 0 ? "执行机" : ok + queue == 0 ? $"暂无匹配电脑    ·    已配对 {items.Length} 台" :
            $"{ok} / {items.Length} 台可自动选择" + (queue > 0 ? $"    ·    {queue} 台可指定排队" : "");
        total.Foreground = Brush(ok > 0 ? "Green" : "Ink");
        empty.Visibility = items.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        var ids = items.Select(m => m.Id).ToHashSet();
        foreach (var id in visible.Keys.Where(k => !ids.Contains(k)).ToArray())
        {
            rows.Children.Remove(visible[id].Card);
            visible.Remove(id);
        }
        var duplicates = items.GroupBy(x => x.Name, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1)
            .Select(g => g.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var item in items)
        {
            if (!visible.TryGetValue(item.Id, out var tile))
            {
                visible[item.Id] = tile = new();
                rows.Children.Add(tile.Card);
            }
            tile.Update(item, item.Id == first, duplicates.Contains(item.Name));
        }
    }
    public static void Show(Window owner, Studio host, string key)
    {
        var w = Dialog("哪些电脑可接活", owner, 636);
        w.SizeToContent = SizeToContent.Manual;
        w.ResizeMode = ResizeMode.CanResize;
        w.MinWidth = 430;
        w.MinHeight = 425;
        w.Height = Math.Min(648, w.MaxHeight);
        var pane = new ProjectReadiness(key, request => host.Candidates(request), w.Close);
        w.Content = pane.Body;
        w.PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) { e.Handled = true; w.Close(); } };
        var poll = Timer(1500, pane.Update);
        w.Closed += (_, _) => poll.Stop();
        w.IsVisibleChanged += (_, _) => { if (w.IsVisible) { pane.Update(); poll.Start(); } else poll.Stop(); };
        try
        {
            w.Show();
        }
        catch { poll.Stop(); throw; }
    }
}
