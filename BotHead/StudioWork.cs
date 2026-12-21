using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using static BotHead.Ui;

namespace BotHead;

internal sealed partial class Dashboard
{
    readonly HashSet<string> historyShown = [];
    // Show local records without pretending an offline device is still executing.
    FrameworkElement OfflineHistory(Friend peer, Device snapshot)
    {
        var all = Btn("全部工作记录", () => ShowRecords(peer.Id), "Quiet").WithIcon("\uE76C", "Accent", 12);
        var toggle = Btn("", () => { }, "Quiet");
        toggle.HorizontalAlignment = HorizontalAlignment.Left;
        toggle.Padding = new(8, 8, 9, 8);
        var list = Stack();
        void Expand(bool value)
        {
            if (value)
                historyShown.Add(peer.Id);
            else
                historyShown.Remove(peer.Id);
            list.Visibility = value ? Visibility.Visible : Visibility.Collapsed;
            SetIconText(toggle, value ? "\uE70E" : "\uE70D", value ? "收起上次记录" : "查看上次记录", "Sub", 13);
        }
        Expand(historyShown.Contains(peer.Id));
        toggle.Click += (_, _) => Expand(list.Visibility != Visibility.Visible);
        var actions = Docked(all.DockAt(Dock.Right), toggle);
        actions.Space(1, 6);
        list.Children.Add(Text("离线期间状态可能已经变化", 12, "Sub").Space(7, 3, 0, 8));
        var native = snapshot.Codex.External;
        foreach (var old in native.OrderByDescending(t => t.Since).Take(1))
            list.Children.Add(NativeTile(peer, old, false, true).Space(2, 0, 2, 7));
        var jobs = VisibleThreads(snapshot.Jobs.Where(j => !Activity.Listed(j, native, hidePast: true)));
        foreach (var j in jobs.OrderByDescending(j => j.Updated).Take(CardRows))
        {
            string title = WorkSignal.Join(j.Request.Title.ReplaceLineEndings(" "));
            string when = When(j.Updated, true);
            string last = WorkHistory.Badge(j, false);
            string caption = WorkSignal.Join(AppName(j.Request.Client), j.Request.Project);
            var details = Btn("", () => Dialogs.JobInfo(this, host, j, peer), "Quiet");
            details.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            details.Padding = new(5, 9, 5, 9);
            var time = Text(when, 13, "Sub");
            time.Width = 115;
            var state = Text(last, 13, "Sub");
            state.Width = 123;
            state.ToolTip = last;
            details.Content = Docked(Icon("\uE76C", 11).Space(10).DockAt(Dock.Right),
                state.DockAt(Dock.Right), time.DockAt(Dock.Right), Stack(Text(title, 14, "Ink", true), Text(caption, 12, "Sub").Space(0, 2)));
            details.ToolTip = title + "\n" + caption + "\n" + when + "    " + last;
            AutomationProperties.SetName(details, title + "，" + last + "，查看上次记录");
            list.Children.Add(Rule());
            list.Children.Add(details);
        }
        return Stack(Rule(), actions, list);
    }

    // The selected work shares one title with its timing, project and thread.
    FrameworkElement FocusRow(Friend peer, Job job, Device device, bool wide, List<Action> clocks, ViewerReceipt? match)
    {
        var lead = Text(AppName(job.Request.Client), 14, "Ink", true);
        var span = Text("", 12, "Sub");
        var note = Text("", 12, "Sub", false, true);
        var facts = Stack();
        void Time()
        {
            span.Text = job.State == "running"
                ? WorkHistory.Elapsed(job, true, host.Remote.GetValueOrDefault(peer.Id)?.At ?? device.At)
                : job.State == "queued" ? "排队中" : job.Label;
            span.ToolTip = span.Text;
        }
        Time();
        if (job.State == "running")
            clocks.Add(Time);

        string channel = WorkSignal.Join(job.Request.Project, job.Model, job.Request.Exclusive ? "整机独占" : "后台");
        var sub = Text(channel, 12, "Sub");
        sub.ToolTip = channel;
        if (wide)
        {
            facts.Children.Add(Docked(span.DockAt(Dock.Right), lead.Space(0, 0, 6)));
            facts.Children.Add(sub.Space(0, 5));
        }
        else
        {
            facts.Children.Add(Docked(span.DockAt(Dock.Right), lead.Space(0, 0, 6)));
            if (job.State == "running")
                facts.Children.Add(sub.Space(0, 2));
        }
        if (job.State != "running" || job.Interaction != "" || job.InitialModel != "")
        {
            var reason = Text(job.Reason, 12, "Amber", false, true);
            reason.MaxHeight = reason.LineHeight * 2;
            reason.ToolTip = job.Reason;
            facts.Children.Add(reason.Space(0, 6));
        }
        int queued = device.Jobs.Count(o => o.State == "queued" && HistoryKey.Of(peer, o) == HistoryKey.Of(peer, job));
        if (job.Busy && queued != 0)
            facts.Children.Add(Text("同一线程还有 " + queued + " 项排队", 12, "Amber").Space(0, 5));

        void Details() => Dialogs.JobInfo(this, host, job, peer);
        var details = Btn("", Details, "Quiet");
        details.Content = Docked(Icon("\uE76C", 11).Space(8).DockAt(Dock.Right), facts);
        details.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        details.Padding = wide ? new(4, 4, 4, 6) : new(9, 6, 9, 6);
        details.ToolTip = job.Request.Title + "\n" + job.Reason + "\n查看工作详情";
        AutomationProperties.SetName(details, "工作详情 · " + job.Request.Title);
        var pane = Stack(details);
        if (wide)
        {
            // Only a verified sender's receipt may offer a direct shortcut.
            // It requests the same focus operation as the details dialog.
            if (match != null && CanOpen(device, job))
            {
                Button open = null!;
                open = AsyncBtn("在对方打开原线程", async () =>
                {
                    if (!open.IsVisible)
                        return;
                    note.Visibility = Visibility.Visible;
                    if (match.Read(host, peer.Id) is not { } current || current.Peer.Name != peer.Name ||
                        !CanOpen(host.Remote.GetValueOrDefault(peer.Id), current.Job))
                    {
                        note.Text = "工作或授权已变化，请重新选择。";
                        note.Foreground = Brush("Amber");
                        return;
                    }
                    var link = host.Select(peer.Id);
                    note.Foreground = Brush("Sub");
                    note.Text = "正在核对原线程…";
                    try
                    {
                        var report = (await link.Call("focus", new { id = current.Job.Id }, 35)).As<ThreadOpening>().For(current.Job);
                        if (host.Network.Get(peer.Id) != link)
                        {
                            note.Text = "连接已变更，请核对对方窗口。";
                            note.Foreground = Brush("Amber");
                            return;
                        }
                        note.Text = report.ThreadSeen ? "已确认对方显示了原线程。" :
                            report.WindowSeen ? "已请求打开，请在对方应用中核对线程。" : "已请求打开，尚未看到对方窗口。";
                        note.ToolTip = report.Display;
                        note.Foreground = Brush(report.ThreadSeen ? "Green" : "Amber");
                    }
                    catch (Exception ex)
                    {
                        note.Foreground = Brush("Amber");
                        note.Text = "未能确认打开。" + Short(ex.Message, 56);
                    }
                }, "Secondary");
                open.FontSize = 13;
                open.Padding = new(9, 6, 9, 6);
                open.ToolTip = "切换对方的原生窗口。不会更换观看范围、发送消息或接管键鼠。";
                open.HorizontalAlignment = HorizontalAlignment.Left;
                pane.Children.Add(open.Space(4, 5, 4, 1));
            }
            note.Visibility = Visibility.Collapsed;
            AutomationProperties.SetLiveSetting(note, AutomationLiveSetting.Polite);
            pane.Children.Add(note.Space(12, 0, 12, 10));
        }
        var shell = Box(pane, 0, "Pane");
        shell.BorderThickness = new(0);
        return shell;

        bool CanOpen(Device? d, Job j) => j.Owner == host.Identity.Key && j.Thread != "" && j.Thread == job.Thread &&
            j.Turn == job.Turn && j.Request.Project == job.Request.Project && j.Request.Client == job.Request.Client &&
            d is { Reserved: false, SharingPaused: false, Controller: "", Allowed: { Jobs: true, View: true, Control: true } } &&
            d.Id == peer.Id && host.IsFresh(peer.Id) && host.Previews.Allowed &&
            d.Jobs.Any(t => t.Id == job.Id && t.Thread == j.Thread && t.Turn == j.Turn && t.Owner == j.Owner &&
                t.Digest == j.Digest && !t.Terminal);
    }
}
