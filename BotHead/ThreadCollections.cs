using System.Windows;
using System.Windows.Controls;
using System.Windows.Automation;
using static BotHead.Ui;

namespace BotHead;

// A thread identifier alone is not a global key. Redacted records have
// no owner, so display them separately. Never infer a chain from a title.
internal readonly record struct HistoryKey(string Device, string Owner, string Client, string Project, string Root,
    string NativeProject, string Thread, string Separate)
{
    internal static HistoryKey Of(Friend? peer, Job j, bool combine = true) => new(peer?.Id ?? "", j.Owner, j.Request.Client,
        j.Request.Project, j.Root, j.NativeProject, j.Thread,
        !combine || string.IsNullOrWhiteSpace(j.Thread) || string.IsNullOrWhiteSpace(j.Owner) ? j.Id : "");
}

internal sealed record HistorySet(HistoryKey Key, Friend? Peer, Job[] Jobs)
{
    internal static HistorySet[] Collect(IEnumerable<(Friend? Peer, Job Job)> visible, bool combine) =>
        visible.GroupBy(row => HistoryKey.Of(row.Peer, row.Job, combine))
            .Select(g => new HistorySet(g.Key, g.First().Peer, g.Select(x => x.Job).ToArray())).ToArray();
    internal string Summary(bool online)
    {
        string[] names = ["", "工作中", "排队", "需处理", "已结束"];
        return string.Join("    ·    ", Enumerable.Range(1, 4).Select(i => (Name: names[i], Count: Jobs.Count(j => WorkHistory.InFilter(j, i, online))))
            .Where(p => p.Count > 0).Select(p => p.Name + " " + p.Count));
    }
}

internal sealed partial class Dashboard
{
    bool combineHistory;
    readonly Dictionary<HistoryKey, int> expandedHistory = new();
    FrameworkElement HistoryRows(HistorySet set, Device me, List<Action> timers, long receipt = 0)
    {
        var peer = set.Peer;
        bool online = peer == null || host.IsFresh(peer.Id);
        string where = HistoryScope.Route(host.Store, me.Id, peer, set.Jobs[0].Owner) + (online ? "" : "  ·  离线快照");
        Button Entry(Job job, bool inGroup)
        {
            var button = JobButton(job, peer, false, refreshers: timers);
            var display = (StackPanel)button.Content;
            string role = WorkHistory.Kind(job);
            string mode = job.Request.Exclusive ? "独占" : "后台";
            string context = inGroup ? role + "  /  " + mode : where + (job.Request.Parent != "" ? "  /  " + role : "") + "  /  " + mode;
            if (receipt > 0)
                context = When(receipt, true) + (peer == null ? "  本机记录" : "  收到回执") + "    ·    " + context;
            var line = Text(context, 12, online ? "Sub" : "Amber");
            line.TextTrimming = TextTrimming.CharacterEllipsis;
            line.ToolTip = context;
            display.Children.Insert(0, line.Space(0, 0, 0, 4));
            return button;
        }
        if (set.Jobs.Length == 1)
            return Entry(set.Jobs[0], false).Space(0, 0, 0, 9);
        var name = Text(where, 13, "Ink", true);
        name.ToolTip = where;
        name.TextTrimming = TextTrimming.CharacterEllipsis;
        var status = Text(set.Summary(online), 12, set.Jobs.Any(j => WorkHistory.InFilter(j, 3, online)) ? "Amber" : "Sub", false, true);
        var toggle = Btn("", () => { }, "Secondary");
        toggle.Padding = new(10, 5, 10, 5);
        toggle.FontSize = 13;
        var lead = Entry(set.Jobs[0], true);
        var rest = Stack();
        const int page = 12;
        int count = expandedHistory.GetValueOrDefault(set.Key);
        var header = Docked(toggle.Space(8).DockAt(Dock.Right), Stack(name, status.Space(0, 2)));
        var childTimers = new List<Action>();
        void Show()
        {
            rest.Children.Clear();
            foreach (var timer in childTimers)
                timers.Remove(timer);
            childTimers.Clear();
            string action = count > 0 ? "收起" : "展开";
            toggle.Content = action + " " + set.Jobs.Length + " 条  " + (count > 0 ? "▴" : "▾");
            toggle.ToolTip = "此组只显示符合当前筛选条件的记录。打开任一项可查本线程其他轮次。";
            AutomationProperties.SetName(toggle, action + "本线程 " + set.Jobs.Length + " 条记录");
            if (count <= 0)
            {
                expandedHistory.Remove(set.Key);
                return;
            }
            expandedHistory[set.Key] = count;
            int at = timers.Count;
            foreach (var job in set.Jobs.Skip(1).Take(count))
                rest.Children.Add(Entry(job, true).Space(0, 7));
            childTimers.AddRange(timers.Skip(at));
            if (set.Jobs.Length - 1 > count)
                rest.Children.Add(Btn("显示更早记录", () => { count += page; Show(); }, "Quiet").Space(0, 6));
        }
        toggle.Click += (_, _) => { count = count > 0 ? 0 : page; Show(); };
        Show();
        return Box(Stack(header.Space(2, 0, 1, 10), lead, rest), 12).Space(0, 0, 0, 10);
    }
}
