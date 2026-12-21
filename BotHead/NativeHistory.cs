using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using static BotHead.Ui;

namespace BotHead;

internal sealed record LocalHistory(LocalResult[][] Groups, Dictionary<(string Thread, string Project), LocalResult[]> Active)
{
    public static LocalHistory Collect(LocalResult[] completed, IEnumerable<NativeThread> local, bool fold)
    {
        if (!fold)
            return new(completed.Select(x => new[] { x }).ToArray(), new());
        // Only match observed local sessions. A delegated receipt in this same
        // thread has a separate sender and must keep its own action controls.
        var open = local.Select(t => (t.Id, t.Project)).ToHashSet();
        var active = new Dictionary<(string, string), LocalResult[]>();
        var groups = new List<LocalResult[]>();
        foreach (var group in completed.GroupBy(x => (x.Run.Thread, x.Project)))
        {
            if (!Guid.TryParseExact(group.Key.Thread, "D", out _))
            {
                foreach (var item in group)
                    groups.Add([item]);
                continue;
            }
            var items = group.OrderByDescending(x => x.Run.Ended).ThenByDescending(x => x.Run.Received).ToArray();
            if (open.Contains(group.Key))
                active[group.Key] = items;
            else
                groups.Add(items);
        }
        return new(groups.ToArray(), active);
    }
}
internal sealed record HistoryEntry(HistorySet? Set, LocalResult[]? Local, long Order, int Priority)
{
    internal static bool Matches(LocalResult item, int filter) => filter == 0 || filter == WorkNotice.Filter ||
        filter == (item.Run.Result == "completed" ? 4 : 3);
    internal static HistoryEntry[] Merge(HistorySet[] sets, LocalResult[][] local,
        bool notices, Func<Friend?, Job, long> receipt)
    {
        var jobs = sets.Select(set =>
        {
            var j = set.Jobs[0];
            int priority = notices || j.Terminal ? 2 : j.Busy ? 0 : 1;
            long time = notices ? receipt(set.Peer, j) : j.Terminal ? j.Updated : j.Created;
            return new HistoryEntry(set, null, time, priority);
        });
        return jobs.Concat(local.Select(r => new HistoryEntry(null, r, notices ? r[0].Run.Received : r[0].Run.Ended, 2)))
            .OrderBy(x => x.Priority).ThenByDescending(x => x.Order).ToArray();
    }
}
internal sealed partial class Dashboard
{
    readonly Dictionary<(string Thread, string Project), int> expandedLocal = new();
    FrameworkElement PriorRounds(FrameworkElement lead, LocalResult[] earlier)
    {
        if (earlier.Length == 0)
            return lead;
        var key = (earlier[0].Run.Thread, earlier[0].Project);
        var more = Stack();
        int count = expandedLocal.GetValueOrDefault(key);
        int attention = earlier.Count(x => x.Run.Result != "completed");
        var summary = Text(attention == 0 ? "均已结束" : $"有 {attention} 轮失败或中断", 12, attention == 0 ? "Sub" : "Amber");
        var toggle = Btn("", () => { }, "Secondary");
        toggle.FontSize = 13;
        toggle.Padding = new(10, 5, 10, 5);
        toggle.ToolTip = "只展示本机直接发起且符合当前筛选的回合。各轮通知仍分别保留。";
        void Populate()
        {
            more.Children.Clear();
            toggle.Content = (count > 0 ? "收起" : "展开") + "此前 " + earlier.Length + " 轮  " + (count > 0 ? "▴" : "▾");
            AutomationProperties.SetName(toggle, (count > 0 ? "收起" : "展开") + "本机原线程此前 " + earlier.Length + " 轮");
            if (count <= 0)
            {
                expandedLocal.Remove(key);
                return;
            }
            expandedLocal[key] = count;
            foreach (var r in earlier.Take(count))
            {
                var run = r.Run;
                var state = Text(run.Label, 12, run.Result == "completed" ? "Green" : "Amber", true);
                var line = Text(When(run.Started, true) + "  –  " + When(run.Ended, true) + "    ·    " + SpanLabel(run.Ended - run.Started), 13, "Sub", false, true);
                var row = Docked(state.Space(10).DockAt(Dock.Right), line);
                row.ToolTip = "原生回合  " + run.Turn;
                more.Children.Add(row.Space(0, 8));
            }
            if (count < earlier.Length)
                more.Children.Add(Btn("显示更早回合", () => { count += 12; Populate(); }, "Quiet").Space(0, 8));
        }
        toggle.Click += (_, _) => { count = count > 0 ? 0 : 12; Populate(); };
        Populate();
        return Stack(lead, Rule().Space(0, 12, 0, 10), Row(toggle, summary.Space(12)), more);
    }
    FrameworkElement EndedHere(LocalResult[] records, bool notices)
    {
        var local = records[0];
        var run = local.Run;
        string message = notices ? When(run.Received, true) + "  本机记录    ·    " : "";
        var info = Text(message + "本机  /  Codex 原生对话" + (local.Project == "" ? "" : "  /  " + local.Project), 12, "Sub");
        var status = Text(run.Label, 12, run.Result == "completed" ? "Green" : "Amber", true);
        var name = Text(local.Title, 15, "Ink", true);
        var detail = Text("开始 " + When(run.Started, true) + "    ·    结束 " + When(run.Ended, true) +
            "    ·    原生回合 " + SpanLabel(run.Ended - run.Started), 13, "Sub");
        string hint = local.Title + "\n" + detail.Text + "\n原生线程  " + run.Thread + "\n原生回合  " + run.Turn;
        detail.ToolTip = name.ToolTip = hint;
        var open = Btn("打开原线程", () => Clients.Open("codex", run.Thread));
        open.ToolTip = "在本机 Codex 查看原始对话，不发送新要求";
        AutomationProperties.SetName(open, "打开本机 Codex 原线程 · " + local.Title);
        var lead = Docked(open.Space(14).DockAt(Dock.Right),
            Stack(Docked(status.Space(10).DockAt(Dock.Right), info), name.Space(0, 6), detail.Space(0, 5)));
        return Box(PriorRounds(lead, records[1..]), 16).Space(0, 0, 0, 10);
    }
    FrameworkElement NativePending(NativeThread thread, StackPanel body, LocalResult[] earlier)
    {
        var controls = Stack();
        if (Guid.TryParseExact(thread.Id, "D", out _))
            controls.Children.Add(Btn("打开原线程", () => Clients.Open("codex", thread.Id)));
        if (thread.Review is { } review)
        {
            var check = Btn("确认已停止", () =>
            {
                Require(!Codex.WriterHeld(review.Thread), "原生线程仍在使用，请回到 Codex 核对");
                if (MessageBox.Show(this,
                    $"本机无法取得 {When(review.Started, true)} 开始的 Codex 回合的结束时间。请先在本机确认工作已停止。\n\n确认后将解除这一次的待核对占用，排队任务可能立即开始。不会结束原生应用，也不会记作完成。", "核对本机原生工作", MessageBoxButton.OKCancel, MessageBoxImage.Warning, MessageBoxResult.Cancel) != MessageBoxResult.OK)
                    return;
                host.Codex.Journal.Release(review, Codex.WriterHeld);
            }, "Quiet");
            check.ToolTip = "只在本机确认该工作已停止后解除占用。此操作不向客户端发送命令。";
            controls.Children.Add(check.Space(0, 5));
        }
        FrameworkElement lead = controls.Children.Count == 0 ? body : Docked(controls.Space(14).DockAt(Dock.Right), body);
        return Box(PriorRounds(lead, earlier), 16).Space(0, 0, 0, 10);
    }
}
