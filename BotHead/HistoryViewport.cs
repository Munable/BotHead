using System.Windows;
using System.Windows.Controls;
using System.Windows.Automation;
using static BotHead.Ui;

namespace BotHead;

// Give the toolbar a fixed place in the dashboard. Pin only when the reader
// has actually scrolled. At the top, new work should appear immediately.
internal sealed class HistoryViewport
{
    readonly record struct Key(string Peer, string Thread, HistoryKey? Job);
    readonly List<(Key Key, FrameworkElement Item)> entries = new();
    readonly StackPanel list = Stack();
    readonly ScrollViewer area;
    public ScrollViewer Results => area;
    public Button Top
    {
        get;
    }
    readonly List<(Key Key, double Y)> visible = new();
    readonly record struct Match(string Source, string Peer, string Id, string Revision);
    HashSet<Match> matches = [];
    HashSet<Match> atTop = [];
    long change;
    public HistoryViewport(Button more)
    {
        area = Scroll(Stack(list, more).Space(0, 0, 10, 0));
        AutomationProperties.SetName(area, "工作记录列表");
        Top = Btn("回到顶部", () => area.ScrollToTop(), "Quiet");
        Top.FontSize = 13;
        Top.Padding = new(10, 5, 10, 5);
        Top.ToolTip = "回到当前筛选结果的第一条";
        Top.Visibility = Visibility.Collapsed;
        area.ScrollChanged += (_, e) =>
        {
            if (e.OriginalSource != area)
                return;
            Top.Visibility = e.VerticalOffset > 1 ? Visibility.Visible : Visibility.Collapsed;
            if (e.VerticalOffset <= 1)
            {
                atTop = matches;
                NewRows(0);
            }
        };
    }

    // A running job can enter the notification list on completion. Compare
    // the actual filtered set with the last one seen at the top, independent
    // of pagination and folding. Do not count heartbeats or vanished rows.
    internal void Observe(IEnumerable<(Friend? Peer, Job Job)> work,
        IEnumerable<(Friend? Peer, NativeThread Thread)> active, IEnumerable<LocalResult> local,
        bool notices, bool reset)
    {
        var now = new HashSet<Match>();
        foreach (var (peer, j) in work)
            now.Add(new("job", peer?.Id ?? "", j.Id, notices ? j.State : ""));
        foreach (var (peer, t) in active)
            if (t.Id != "")
                now.Add(new("active", peer?.Id ?? "", t.Id, ""));
        foreach (var entry in local)
            now.Add(new("result", "", entry.Run.Thread, entry.Run.Turn));
        matches = now;
        if (reset || area.VerticalOffset <= 1)
            atTop = now;
        NewRows(ReferenceEquals(now, atTop) ? 0 : now.Count(row => !atTop.Contains(row)));
    }
    void NewRows(int added)
    {
        string message = added == 0 ? "回到顶部" : $"↑  新增 {added} 条";
        Top.Content = message;
        Top.ToolTip = added == 0 ? "回到当前筛选结果的第一条" : "有新的匹配记录。点击回到列表顶部";
        Top.Foreground = Brush(added == 0 ? "Sub" : "Green");
        AutomationProperties.SetName(Top, added == 0 ? message : $"新增 {added} 条匹配记录，回到顶部");
    }

    public void Begin(bool reset)
    {
        change++;
        visible.Clear();
        if (reset)
        {
            area.ScrollToTop();
        }
        else if (area.VerticalOffset > 1 && list.IsArrangeValid)
        {
            foreach (var (key, item) in entries)
            {
                if (!item.IsArrangeValid)
                    continue;
                double y = item.TranslatePoint(new(), list).Y - area.VerticalOffset;
                if (y > area.ViewportHeight)
                    break;
                if (y + item.ActualHeight >= 1)
                    visible.Add((key, y));
            }
        }
        list.Children.Clear();
        entries.Clear();
    }
    public void Add(HistorySet group, FrameworkElement item) => Add(new Key("", "", group.Key), item);
    public void Add(Friend? peer, NativeThread thread, FrameworkElement item) => Add(new Key(peer?.Id ?? "", thread.Id, null), item);
    public void Add(LocalResult local, bool fold, FrameworkElement item) =>
        Add(new Key("", fold ? local.Run.Thread : local.Run.Thread + "/" + local.Run.Turn, null), item);
    public void Empty(FrameworkElement item) => list.Children.Add(item);
    void Add(Key key, FrameworkElement item)
    {
        entries.Add((key, item));
        list.Children.Add(item);
    }
    public void End()
    {
        // Use the first surviving visible row. Bounds are valid only after
        // WPF has arranged the replacement rows, including any folded groups.
        foreach (var (key, y) in visible)
        {
            var item = entries.FirstOrDefault(e => e.Key == key).Item;
            if (item == null)
                continue;
            var token = change;
            double before = area.VerticalOffset;
            void Restore(object? sender, EventArgs args)
            {
                list.LayoutUpdated -= Restore;
                if (token != change || !item.IsArrangeValid || !list.IsAncestorOf(item))
                    return;
                if (Math.Abs(area.VerticalOffset - before) > 1 && area.VerticalOffset < area.ScrollableHeight - 1)
                    return;
                double target = item.TranslatePoint(new(), list).Y - y;
                if (Math.Abs(target - area.VerticalOffset) > 1)
                    area.ScrollToVerticalOffset(Math.Max(0, target));
            }
            list.LayoutUpdated += Restore;
            break;
        }
        visible.Clear();
    }
}
