using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using static BotHead.Ui;

namespace BotHead;

// Leaves viewing, controls and the native application usable while reading.
internal sealed class DispatchGuide
{
    static readonly (string Client, string Mode)[] modes =
        [("codex", "default"), ("codex", "persistent"), ("antigravity", "default"), ("antigravity", "swarm")];
    readonly Func<MatchSpec, DispatchHints> read;
    readonly Action<string> write;
    readonly TextBlock note = Text("", 13, "Sub", false, true);
    readonly TextBlock sentence = Text("", 16, "Ink", false, true);
    readonly TextBlock count = Text("", 13, "Green", true, true);
    readonly TextBlock detail = Text("", 12, "Sub", false, true);
    readonly TextBlock recent = Text("", 12, "Sub", false, true);
    readonly Button[] tabs;
    readonly Button choose, app, target, copy, check, filter;
    bool filters;
    readonly Border panel, preview;
    readonly CheckBox queue = new() { Content = "确定执行，条件满足就开始，冲突时排队", FontSize = 13 };
    DispatchHints.QueueOption? offer;
    readonly ScrollViewer scroll;
    readonly TextBlock heading = Text("", 13, "Green", true);
    int picked, mode;
    string project = "", machine = "";
    long copiedUntil;
    internal DockPanel Body
    {
        get;
    }
    internal MatchSpec Spec => new(picked == 0 && !filters ? "" : project, modes[mode].Client, modes[mode].Mode);

    internal DispatchGuide(Func<MatchSpec, DispatchHints> source, Action<string> clipboard,
        Action entries, Action<string> readiness, Action close)
    {
        read = source;
        write = clipboard;
        var initial = read(Spec);
        if (initial.Projects is ["lab"])
            project = "lab";
        var title = Stack(Text("在对话里派活", 21, "Ink", true),
            Text("复制例句，回到 Codex 或 Antigravity 对话中发送。", 13, "Sub", false, true).Space(0, 5));
        tabs = new[] { "先查状态", "交给电脑", "找回工作" }.Select((s, i) => Btn(s, () => Tab(i), "Quiet")).ToArray();
        for (int i = 0; i < tabs.Length; i++)
        {
            var b = tabs[i];
            b.Padding = new(14, 8, 14, 8);
            b.ToolTip = b.Content + "    Ctrl+" + (i + 1);
            AutomationProperties.SetAcceleratorKey(b, "Ctrl+" + (i + 1));
        }
        var options = Row(tabs[0], tabs[1].Space(5), tabs[2].Space(5));
        choose = Btn("", Choose);
        app = Btn("", ApplicationChoice);
        target = Btn("", Machine);
        var settings = new WrapPanel();
        foreach (var action in new[] { choose, app, target })
        {
            action.FontSize = 13;
            action.Padding = new(8, 6, 8, 6);
            settings.Children.Add(action.Space(0, 0, 6, 6));
        }
        check = Btn("项目预检", () => readiness(project), "Quiet");
        check.FontSize = 13;
        check.Padding = new(8, 5, 8, 5);
        var status = Docked(check.Space(5).DockAt(Dock.Right), Stack(count, detail.Space(0, 3)));
        queue.Click += (_, _) => QueueChanged();
        queue.Margin = new(0, 11, 0, 1);
        panel = Box(Stack(settings, status.Space(0, 6), queue), 13);
        preview = Box(Stack(heading, sentence.Space(0, 7), note.Space(0, 8)), 14, "AccentSoft");
        var setup = Btn("配置对话入口", entries, "Quiet");
        setup.FontSize = 13;
        setup.Padding = new(7, 6, 7, 6);
        var observed = Docked(setup.Space(6).DockAt(Dock.Right), recent);
        filter = Btn("按项目查询", () =>
        {
            filters = !filters;
            copiedUntil = 0;
            Update();
        }, "Quiet");
        filter.Padding = new(7, 6, 7, 6);
        filter.HorizontalAlignment = HorizontalAlignment.Left;
        filter.FontSize = 13;
        var hints = Stack(panel.Space(0, 0, 0, 12), preview, filter.Space(0, 6), observed.Space(0, 8));
        scroll = Scroll(hints.Space(0, 0, 5));
        copy = Btn("复制这句话", Copy, "Positive");
        var exit = Btn("关闭", close, "Quiet");
        var footer = Docked(Row(exit, copy.Space(6)).DockAt(Dock.Right),
            Text("这里只复制，不会发送。", 12, "Sub", false, true).Space(0, 0, 5));
        Body = Docked(Stack(title, options.Space(0, 15)).Space(21, 19, 21, 13).DockAt(Dock.Top),
            Stack(Rule(), footer.Space(0, 13)).Space(21, 12, 21, 16).DockAt(Dock.Bottom), scroll.Space(21, 0, 13));
        // DockPanel has to lay out the footer before the center. Keyboard
        // navigation should instead follow the visible order of the choices.
        scroll.IsTabStop = false;
        System.Windows.Controls.Control[] order = [.. tabs, choose, app, target, check, queue, copy, setup, exit];
        for (int i = 0; i < order.Length; i++)
            order[i].TabIndex = i;
        filter.TabIndex = 3;
        filter.ToolTip = "筛选可处理某个项目的电脑";
        Tab(0);
    }
    internal void Attach(Window w)
    {
        w.Content = Body;
        w.ContentRendered += (_, _) => { if (w.IsActive) tabs[picked].Focus(); };
        w.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape && Keyboard.Modifiers == ModifierKeys.None)
            {
                e.Handled = true;
                w.Close();
                return;
            }
            int next = -1;
            if (Keyboard.Modifiers == ModifierKeys.Control && e.Key is >= Key.D1 and <= Key.D3)
                next = e.Key - Key.D1;
            if (Keyboard.Modifiers == ModifierKeys.None && tabs.Any(t => t.IsKeyboardFocused))
            {
                int at = Array.FindIndex(tabs, t => t.IsKeyboardFocused);
                next = e.Key switch
                {
                    Key.Left => (at + tabs.Length - 1) % tabs.Length,
                    Key.Right => (at + 1) % tabs.Length,
                    Key.Home => 0,
                    Key.End => tabs.Length - 1,
                    _ => -1
                };
            }
            if (next < 0)
                return;
            e.Handled = true;
            Tab(next);
            tabs[next].Focus();
        };
        var poll = Timer(1500, Update);
        poll.Stop();
        w.IsVisibleChanged += (_, _) => { if (w.IsVisible) { Update(); poll.Start(); } else poll.Stop(); };
        w.Closed += (_, _) => poll.Stop();
    }
    void Tab(int index)
    {
        queue.IsChecked = false;
        picked = index;
        for (int i = 0; i < tabs.Length; i++)
        {
            bool on = i == picked;
            tabs[i].Foreground = Brush(on ? "Accent" : "Sub");
            tabs[i].Background = Brush(on ? "AccentSoft" : "Back");
            AutomationProperties.SetName(tabs[i], tabs[i].Content + (on ? "，已选择" : ""));
        }
        filter.Visibility = index == 0 ? Visibility.Visible : Visibility.Collapsed;
        target.Visibility = index == 1 ? Visibility.Visible : Visibility.Collapsed;
        copiedUntil = 0;
        Update();
        scroll.ScrollToTop();
    }
    internal void SetProject(string key)
    {
        queue.IsChecked = false;
        project = key;
        if (picked == 0) filters = true;
        copiedUntil = 0;
        Update();
    }
    internal void SetMode(int i)
    {
        queue.IsChecked = false;
        mode = i;
        copiedUntil = 0;
        Update();
    }
    internal void SetTarget(string id)
    {
        queue.IsChecked = false;
        machine = id;
        copiedUntil = 0;
        Update();
    }
    void Choose()
    {
        var menu = read(Spec).Projects.Select(k => (k, project == k, (Action)(() => SetProject(k)))).ToList();
        if (picked == 0)
            menu.Insert(0, ("所有项目", project == "", () => SetProject("")));
        if (menu.Count != 0)
            Popup(choose, menu);
    }
    static string Mode(int i) => AppName(modes[i].Client) + " " + ModeName(modes[i].Mode);
    void ApplicationChoice() => Popup(app, modes.Select((m, i) => (Mode(i), mode == i, (Action)(() => SetMode(i)))));
    void Machine()
    {
        var info = read(Spec);
        var menu = info.Peers.Select(f =>
        {
            var item = info.Matches.FirstOrDefault(x => x.Id == f.Id);
            return (info.Display(f) + "   ·   " + (item == null || !item.Online ? "离线" : item.CanQueue ? item.State + " · 可排队" : item.State), machine == f.Id, (Action)(() => SetTarget(f.Id)));
        }).ToList();
        menu.Insert(0, ("自动选空闲电脑", machine == "", () => SetTarget("")));
        Popup(target, menu);
    }
    void QueueChanged()
    {
        copiedUntil = 0;
        Update();
        if (queue.IsChecked != true || !copy.IsEnabled)
            return;
        // Only scroll after a deliberate opt-in. Heartbeats and layout
        // refreshes should not pull the user away from the current reading.
        scroll.UpdateLayout();
        if (preview.TranslatePoint(new(0, preview.ActualHeight), scroll).Y > scroll.ViewportHeight)
        {
            double top = preview.TranslatePoint(new(), scroll).Y;
            if (top > 0)
                scroll.ScrollToVerticalOffset(scroll.VerticalOffset + Math.Min(top, top + preview.ActualHeight - scroll.ViewportHeight));
        }
    }
    void Copy()
    {
        string seen = sentence.Text;
        Update();
        if (!copy.IsEnabled || sentence.Text != seen)
            return;
        write(seen);
        copiedUntil = Now + 2100;
        copy.Content = "已复制";
    }
    static void ShowLabel(Button b, string title, string value, int width)
    {
        string full = title + value;
        string display = title + PeerNames.ShortName(value, width) + "  ▾";
        if (!Equals(b.Content, display))
            b.Content = display;
        b.ToolTip = full;
        AutomationProperties.SetName(b, full);
    }
    public void Update()
    {
        panel.Visibility = picked == 1 || picked == 0 && filters ? Visibility.Visible : Visibility.Collapsed;
        filter.Content = filters ? "查询全部电脑" : "按项目查询";
        var spec = Spec;
        var info = read(spec);
        var next = info.QueueFor(picked, spec, machine);
        if (offer != next)
            queue.IsChecked = false;
        offer = next;
        queue.Visibility = offer != null ? Visibility.Visible : Visibility.Collapsed;
        var text = info.Compose(picked, spec, machine, queue.IsChecked == true ? offer : null);
        bool linked = spec.Project != "" && info.Projects.Contains(spec.Project);
        bool all = spec.Project == "" && picked == 0;
        var chosen = info.Peers.FirstOrDefault(f => f.Id == machine);
        bool named = picked == 1 && machine != "";
        var matches = info.Matches;
        var focus = named ? matches.FirstOrDefault(m => m.Id == machine) : matches.FirstOrDefault();
        int available = matches.Count(m => m.Eligible);
        int busy = matches.Count(m => m.CanQueue);
        choose.IsEnabled = info.Projects.Length != 0 || picked == 0;
        ShowLabel(choose, "项目   ", project != "" ? project : picked == 0 ? "全部" : "请选择", 12);
        app.Visibility = linked ? Visibility.Visible : Visibility.Collapsed;
        ShowLabel(app, "", Mode(mode), 22);
        ShowLabel(target, "", machine == "" ? "自动选空闲电脑" : chosen == null ? "已移除配对" : info.Display(chosen), 14);
        check.Visibility = linked ? Visibility.Visible : Visibility.Collapsed;
        count.Text = matches.Length == 0 ? "还没有配对的电脑" : !linked ? project != "" ? "所选项目已不可用" : all ? $"已连接 {matches.Count(m => m.Online)} / {matches.Length} 台" : "请选择目标项目" :
            named ? (focus?.Eligible == true ? "这台电脑可以接活" : offer != null ? offer.State + "    ·    可指定排队" : "所选电脑暂不可用") : $"{available} / {matches.Length} 台符合条件";
        bool ok = linked && (named ? focus?.Eligible == true : available > 0);
        count.Foreground = Brush(ok ? "Green" : named || picked == 1 ? "Amber" : "Sub");
        detail.Visibility = offer != null ? Visibility.Collapsed : Visibility.Visible;
        string reason = focus == null ? "请重新选择电脑。" : !focus.Online ? "离线，重新连接后核对。" :
            focus.Reasons.FirstOrDefault() ?? focus.ProjectDetail;
        detail.Text = matches.Length == 0 ? "先在工作室中添加另一台电脑。" :
            !linked ? info.Projects.Length == 0 ? "可先查状态，确认项目目录和配对权限。" : "选择项目可进一步核对执行端的应用和模式。" :
            named ? reason : available == 0 ? busy > 0 ? $"有 {busy} 台已在工作，指定电脑后可排队。" : "查看项目预检，可按电脑查明原因。" :
            "当前优先    " + PeerNames.ShortName(focus!.Name, 24) + (spec.Mode == "swarm" ? "    ·    Swarm 成员需执行后核对" : "");
        heading.Text = picked == 2 ? "查最近派出的工作" : picked == 0 ? "先问一句" : offer != null ? text.Ready ? "只交给所选电脑" : "确定要做，再排队" : !text.Ready ? "暂不能生成派活示例" :
            spec.Project == "lab" ? "试一次联调" : "沿用已聊清的目标";
        heading.Foreground = Brush(text.Ready ? "Green" : "Amber");
        if (sentence.Text != text.Sentence)
        {
            sentence.Text = text.Sentence;
            copiedUntil = 0;
        }
        sentence.Visibility = text.Ready ? Visibility.Visible : Visibility.Collapsed;
        note.Text = text.Note;
        AutomationProperties.SetHelpText(copy, text.Note);
        copy.IsEnabled = text.Ready;
        copy.Content = copiedUntil > Now ? "已复制" : "复制这句话";
        var last = info.Entry;
        recent.Text = last == null ? (info.Setup == "" ? "等待第一次对话查询。" : info.Setup) :
            "最近调用    " + AppName(info.Source) + "   ·   " + last.Action + (last.Returned ? "已响应" : "未成功") + "   ·   " + When(last.At)
            + (!last.Current ? "\n" + last.Hint : "");
        recent.Foreground = Brush(last is { Current: false } or { Returned: false } ? "Amber" : "Sub");
        recent.ToolTip = "按客户端自报的名称显示，无法判断当前对话是否已获授权。";
    }
}

internal sealed partial class Dashboard
{
    Window? guide;
    readonly Button howTo;
    void HowTo()
    {
        if (guide != null)
        {
            if (guide.WindowState == WindowState.Minimized)
                guide.WindowState = WindowState.Normal;
            guide.Activate();
            return;
        }
        var w = Dialog("如何派活", this, 650);
        w.SizeToContent = SizeToContent.Manual;
        w.ResizeMode = ResizeMode.CanResize;
        w.MinWidth = 430;
        w.MinHeight = 425;
        w.Height = Math.Min(551, w.MaxHeight);
        var pane = new DispatchGuide(spec => DispatchHints.Read(host, spec), Clipboard.SetText,
            () => { w.Close(); ShowPage(2); settingsGuide?.Jump(2); },
            key => ProjectReadiness.Show(w, host, key), w.Close);
        pane.Attach(w);
        w.Closed += (_, _) => guide = null;
        guide = w;
        try
        {
            w.Show();
        }
        catch { guide = null; throw; }
    }
}
