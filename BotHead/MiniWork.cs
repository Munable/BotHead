using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using static BotHead.Ui;

namespace BotHead;

// Labels and numbers must move together when an unusually large count
// reaches the edge of the mini, with no change on a heartbeat-only update.
internal sealed class ActivityCounts : WrapPanel
{
    (Activity? state, bool online)? shown;
    internal void Update(Activity? state, bool online)
    {
        if (shown == (state, online))
            return;
        shown = (state, online);
        Children.Clear();
        void Add(string label, string tone = "Sub")
        {
            var item = Text(label, 12, online ? tone : "Sub", tone != "Sub");
            item.TextWrapping = TextWrapping.NoWrap;
            Children.Add(item.Space(0, 1, 13, 2));
        }
        if (state is not { } activity)
        {
            Add("连接后可查看工作与排队情况");
            return;
        }
        if (!online)
            Add("上次");
        if (activity.Occupied == 0)
            Add("活跃线程  0");
        if (activity.Waiting > 0)
            Add("待处理 " + activity.Waiting, "Amber");
        if (activity.Running > 0)
            Add("运行 " + activity.Running, "Blue");
        if (activity.Paused > 0)
            Add("已暂停 " + activity.Paused);
        if (activity.Unconfirmed > 0)
            Add("待核对 " + activity.Unconfirmed, "Amber");
        Add("排队 " + activity.Queued, activity.Queued == 0 ? "Sub" : "Ink");
    }
}

// An on-demand view of local or already received metadata. No frame or
// native read, foreground change or control request is involved here.
internal sealed class MiniWork
{
    readonly Studio studio;
    readonly Friend? peer;
    readonly Func<Device>? local;
    readonly Action<string>? native;
    readonly Action<Job> inspect;
    readonly ActivityCounts summary = new();
    readonly TextBlock name = Text("", 15, "Ink", true);
    readonly TextBlock stamp = Text("", 12, "Sub");
    readonly StackPanel list = Stack();
    readonly List<Action<Device>> clocks = [];
    bool wasOnline, wasOther;
    NativeThread[]? lastNative;
    object[]? lastJobs;
    internal readonly Border Panel;
    internal readonly Button Dismiss;
    internal MiniWork(Studio host, Friend? target, Action close, Action<Job> open, Action? all,
        Func<Device>? here = null, Action<string>? find = null)
    {
        studio = host;
        peer = target;
        local = here;
        native = find;
        inspect = open;
        var dismiss = Dismiss = Btn("关闭", close, "Quiet");
        dismiss.Content = Icon("\uE8BB", 12);
        dismiss.Padding = new(7, 6, 7, 6);
        AutomationProperties.SetName(dismiss, here != null ? "收起工作列表" : "收起小屏工作列表");
        dismiss.ToolTip = "收起工作列表";
        var head = Docked(dismiss.DockAt(Dock.Right), name.Space(2, 0, 6));
        var rows = Scroll(list);
        rows.MaxHeight = Math.Clamp(SystemParameters.WorkArea.Height - 240, 126, 366);
        var content = Stack(head, stamp.Space(2, 2), Rule().Space(0, 11, 0, 9), summary.Space(2, 0, 0, 4), rows);
        if (all != null)
        {
            var history = Btn("查看全部记录", all, "Secondary").WithIcon("\uE81C", "Green", 13);
            history.Padding = new(9, 6, 9, 6);
            content.Children.Add(history.Space(0, 10));
        }
        Panel = Box(content, 13);
        Panel.Width = 336;
        Panel.SnapsToDevicePixels = true;
        Panel.UseLayoutRounding = true;
        AutomationProperties.SetName(Panel, "小屏工作列表");
        Refresh();
    }
    internal void Refresh()
    {
        var current = peer == null ? default : studio.Observation(peer.Id);
        bool online = peer == null || current.Fresh(Now);
        var d = peer == null ? local?.Invoke() ?? studio.Status() : current.Last;
        name.Text = peer == null ? "本机    ·    " + d!.Name : PeerNames.Label(studio.Store, peer);
        name.ToolTip = peer == null ? name.Text : PeerNames.Description(peer, name.Text);
        stamp.Foreground = Brush(online ? "Sub" : "Amber");
        long seen = peer == null ? d!.At : current.Confirmed;
        stamp.Text = online && d != null ? Activity.Status(d) + "    ·    " + Confirmed(seen) :
            seen > 0 ? "离线快照    ·    最后确认 " + When(seen) : "未连接";
        if (d == null)
        {
            lastNative = null;
            lastJobs = null;
            list.Children.Clear();
            clocks.Clear();
            summary.Update(null, false);
            return;
        }
        var activity = Activity.Read(d);
        summary.Update(activity, online);
        var code = d.Codex.External;
        // Keep the rows steady under the pointer and update just the times.
        bool other = d.AntigravityInfo?.OtherWork == true;
        // Compare individual fields. Ignore heartbeat-only changes in a
        // running job so a Tab or mouse click keeps its original target.
        object[] view = d.Jobs.Select(j => (object)new
        {
            j.Id,
            j.State,
            j.Owner,
            j.BlockedBy,
            j.Started,
            j.Interaction,
            ToolReview = ToolIssue.NeedsReview(j),
            j.InitialModel,
            j.Model,
            j.Request.Client,
            j.Request.Project,
            j.Request.Title,
            j.NativeElapsedMs,
            j.Turn,
            j.Thread,
            j.Created,
            j.NativeMode,
            At = j.State == "running" ? 0 : j.Updated,
            Note = j.State == "running" ? "" : j.Reason
        }).ToArray();
        if (wasOnline == online && wasOther == other && lastNative != null && lastJobs != null &&
            lastNative.SequenceEqual(code) && lastJobs.SequenceEqual(view))
        {
            foreach (var update in clocks)
                update(d);
            return;
        }
        wasOnline = online;
        wasOther = other;
        lastNative = code;
        lastJobs = view;
        list.Children.Clear();
        clocks.Clear();
        foreach (var t in code.OrderByDescending(NativeAttention.Waiting))
        {
            var title = Text(t.Title, 13, "Ink", true);
            title.TextTrimming = TextTrimming.CharacterEllipsis;
            title.ToolTip = t.Title;
            var state = Text((online ? "" : "上次 · ") + t.State, 12, online && t.State == "工作中" ? "Blue" : "Amber");
            var note = Text("", 12, "Sub");
            void Tick(Device device)
            {
                var elapsed = t.Review != null ? "结束时间未知" : t.Since > 0 && device.At > 0 ? Duration(t.Since, device.At) : "";
                note.Text = "Codex  ·  " + t.Project + (elapsed == "" ? "" : "  ·  " + elapsed);
                note.ToolTip = note.Text + "  ·  " + t.Model + "  ·  " + NativeAttention.Effort(t) +
                    (online && NativeAttention.Tip(t) != "" ? "\n" + NativeAttention.Tip(t) : "");
            }
            Tick(d);
            clocks.Add(Tick);
            note.TextTrimming = TextTrimming.CharacterEllipsis;
            var info = Stack(title, state.Space(0, 3), note.Space(0, 2));
            FrameworkElement item;
            if (native != null && ThreadFocus.ForCodex(peer?.Id ?? studio.Identity.Key, t.Id) != null)
            {
                var meta = Text((string.IsNullOrWhiteSpace(t.Model) ? "模型待确认" : t.Model) + "  ·  " +
                    NativeAttention.Effort(t), 12, "Sub");
                meta.ToolTip = meta.Text;
                meta.TextTrimming = TextTrimming.CharacterEllipsis;
                info.Children.Add(meta.Space(0, 2));
                var row = Btn("", () => native(t.Id));
                row.Content = Docked(Icon("\uE76C", 12).Space(6).DockAt(Dock.Right), info);
                row.HorizontalContentAlignment = HorizontalAlignment.Stretch;
                row.Padding = new(10, 8, 10, 8);
                row.ToolTip = "只查看这个原生线程的记录";
                AutomationProperties.SetName(row, "查看原生线程记录 · " + t.Title);
                item = row;
            }
            else
                item = Box(info, 10, "Tile");
            // The live native state and the dispatch receipt have separate
            // sources and actions. Don't suggest the two are the same turn.
            var receipts = d.Jobs.Where(j => j.Busy && Activity.SameThread(j, t)).ToArray();
            if (receipts.Length != 0)
            {
                var block = Stack(item);
                foreach (var job in receipts)
                {
                    var receipt = Btn("", () => inspect(job), "Quiet");
                    var text = Text("关联派活    " + job.Request.Title, 12, "Blue");
                    text.TextTrimming = TextTrimming.CharacterEllipsis;
                    receipt.Content = Docked(Icon("\uE76C", 10, "Sub").Space(8).DockAt(Dock.Right), text);
                    receipt.HorizontalContentAlignment = HorizontalAlignment.Stretch;
                    receipt.Padding = new(10, 5, 10, 6);
                    receipt.ToolTip = "查看同一线程的派活详情，当前原生回合可能已经变化。\n" +
                        job.Request.Title + "  ·  " + WorkHistory.Badge(job, online) + "\n" + job.Reason;
                    AutomationProperties.SetName(receipt, "工作详情 · " + job.Request.Title);
                    block.Children.Add(receipt);
                }
                item = Box(block, 1, "Tile");
            }
            list.Children.Add(item.Space(0, 5, 3));
        }
        if (d.AntigravityInfo?.OtherWork == true)
            list.Children.Add(Text("Antigravity    ·    本机工作待核对", 12, "Amber").Space(2, 6, 2, 5));
        var jobs = d.Jobs.OrderByDescending(j => j.Busy).ThenBy(j => j.Terminal)
            .ThenBy(j => j.State == "queued" ? j.Created : -j.Updated).ToArray();
        foreach (var j in jobs.Where(j => !j.Terminal && !Activity.Listed(j, code)))
            RowFor(j, d, online);
        var recent = jobs.Where(j => j.Terminal).Take(activity.Occupied + activity.Queued == 0 ? 3 : 1).ToArray();
        if (recent.Length > 0)
        {
            list.Children.Add(Text("最近记录", 12, "Sub").Space(2, 12, 0, 1));
            foreach (var j in recent)
                RowFor(j, d, online);
        }
        if (list.Children.Count == 0)
            list.Children.Add(Text(online ? "这台电脑还没有工作记录" : "上次没有收到工作记录", 13, "Sub").Space(2, 10, 0, 8));
    }
    void RowFor(Job j, Device device, bool online)
    {
        var title = Text(j.Request.Title, 13, "Ink", true);
        title.TextTrimming = TextTrimming.CharacterEllipsis;
        var state = Text(WorkHistory.Badge(j, online), 12, !online && !j.Terminal ? "Amber" : Tone(j), true);
        var note = Text("", 12, "Sub");
        note.TextTrimming = TextTrimming.CharacterEllipsis;
        var body = Stack(Docked(state.Space(8).DockAt(Dock.Right), title), note.Space(0, 3));
        void Tick(Device d)
        {
            string time = j.Started > 0 ? WorkHistory.Elapsed(j, online, d.At) : When(j.Created);
            note.Text = AppName(j.Request.Client) + "  ·  " + j.Request.Project + "  ·  " + time;
            note.ToolTip = note.Text;
        }
        Tick(device);
        if (j.State == "running" && online)
            clocks.Add(Tick);
        if (j.State is "queued" or "hold" or "paused" or "waiting" || JobEvidence.CheckOutcome(j))
            body.Children.Add(Text(j.Reason, 12, "Amber", false, true).Space(0, 3));
        if (WorkHistory.WaitingFor(j, device.Jobs) is Job other)
            body.Children.Add(Text("等待  ·  " + other.Request.Title, 12, "Sub", false, true).Space(0, 2));
        var button = Btn("", () => inspect(j));
        button.Padding = new(11, 9, 11, 9);
        button.Background = Brush(online && j.State == "running" ? "AccentSoft" : "Tile");
        button.Content = body;
        button.ToolTip = j.Request.Title + "\n" + j.Reason + "\n查看工作详情";
        button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        AutomationProperties.SetName(button, "工作详情 · " + j.Request.Title);
        list.Children.Add(button.Space(0, 5, 3));
    }
}
