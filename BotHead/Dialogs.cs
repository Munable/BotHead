using System.Windows;
using System.Windows.Controls;
using static BotHead.Ui;

namespace BotHead;

internal static class Dialogs
{
    public static Access? Confirm(Window owner, Pairing pair, Access? current = null) =>
        PairReview.Show(owner, pair, current);
    public static void Reconnect(Window owner, Studio host, Friend peer)
    {
        var window = ReconnectView(owner, host, peer);
        var timer = Timer(950, () => { if (host.IsFresh(peer.Id)) window.Close(); });
        try
        {
            window.ShowDialog();
        }
        finally { timer.Stop(); }
    }

    static StackPanel ToolLines(ToolIssue[] issues)
    {
        var lines = new StackPanel();
        foreach (var issue in issues.OrderByDescending(i => i.Review).Take(12))
        {
            var state = Text(issue.Description, 12, issue.Review ? "Amber" : "Sub", true);
            var name = Text(issue.Tool, 13, "Ink", false, true);
            lines.Children.Add(Docked(state.Space(12).DockAt(Dock.Right), name).Space(0, 4));
        }
        return lines;
    }
    internal static Border ReceiptProof(NativeCheck check)
    {
        bool match = check.Verified;
        string tone = match ? "Green" : "Amber";
        var title = Text(match ? "原线程已匹配" : "原线程待核对", 14, tone, true);
        var when = Text(check.Source + "    " + When(check.Checked), 12, "Sub");
        var panel = Stack(Docked(when.Space(8).DockAt(Dock.Right), title));
        title.ToolTip = "只读核对时的记录，不能据此判定桌面侧栏分组。";
        bool unclear = match && check.ObservedState is "unconfirmed" or "failed" or "waiting" or "interrupted";
        var detail = Text(check.Note, 13, unclear || !match ? "Amber" : "Ink", false, true);
        panel.Children.Add(detail.Space(0, 6));
        if (match && check.SpanMs.HasValue)
        {
            var span = Text("原生回合跨度    " + VerifiedSpan(check.SpanMs.Value), 12, "Sub", false, true);
            span.ToolTip = "按原生起止时刻计算，包含等待时间。";
            panel.Children.Add(span.Space(0, 4));
        }
        if (match && check.TurnTools is { } tools)
        {
            panel.Children.Add(Rule().Space(0, 10, 0, 8));
            var coverage = Text(tools.Partial ? "本轮部分记录" : "本轮工具记录", 12, tools.Partial ? "Amber" : "Sub", true);
            var count = Text(tools.Finished == 0 ? "尚未读到已完成的工具调用" : tools.Finished + " 次工具调用已结束", 13, "Ink", true);
            if (tools.ReturnedWithoutError is int returned)
                count.Text = returned > 0 ? returned + " 次工具返回未报错" :
                    tools.Errors == 0 ? "暂无工具结束记录" : "有工具异常";
            count.ToolTip = "仅核对原生调用状态和命令返回码，操作效果请在原线程查看。";
            panel.Children.Add(Docked(coverage.Space(8).DockAt(Dock.Right), count));
            if (tools.Labels.Length > 0)
                panel.Children.Add(Text("调用过    " + string.Join("、", tools.Labels.Take(5)) + (tools.Labels.Length > 5 ? " 等" : ""), 12, "Sub", false, true).Space(0, 3));
            if (tools.CommandsOk > 0 || tools.Errors > 0)
            {
                var line = new WrapPanel();
                if (tools.CommandsOk > 0)
                    line.Children.Add(Text(tools.CommandsOk + " 次命令返回 0", 12, "Green").Space(0, 0, 16));
                if (tools.Errors > 0)
                    line.Children.Add(Text(tools.Errors + " 次调用需核对", 12, "Amber"));
                panel.Children.Add(line.Space(0, 3));
            }
            if (tools.ToolIssues is { Length: > 0 } issues)
                panel.Children.Add(ToolLines(issues));
        }
        if (match && check.CurrentSettings != "")
        {
            panel.Children.Add(Rule().Space(0, 10, 0, 8));
            panel.Children.Add(Text("线程当前设置    " + check.CurrentSettings, 12, "Ink", true, true));
            panel.Children.Add(Text("此前各轮的启动参数见各自回执。", 12, "Sub", false, true).Space(0, 2));
        }
        return Box(panel, 14, match ? "AccentSoft" : "CautionSoft");
    }
    internal static Window ReconnectView(Window owner, Studio host, Friend peer)
    {
        var w = Dialog("恢复连接", owner, 496);
        var current = host.Store.Find(peer.Id) ?? throw new InvalidOperationException("设备已解除配对");
        var ip = new TextBox
        {
            Text = current.Address,
            MaxLength = 32,
            VerticalContentAlignment = VerticalAlignment.Center
        };
        System.Windows.Automation.AutomationProperties.SetName(ip, "对方当前的局域网地址");
        var status = Text("仅连接已配对的电脑，验证通过后才更新地址。", 13, "Sub", false, true);
        var connect = AsyncBtn("连接", async () =>
        {
            ip.IsEnabled = false;
            status.Text = "正在核对原配对和当前地址…";
            status.Foreground = Brush("Sub");
            try
            {
                var address = Lan.ReadAddress(ip.Text);
                await Task.Run(() => host.Network.Reconnect(peer.Id, address));
                status.Text = "设备身份已核对，等待最新状态…";
                status.Foreground = Brush("Green");
            }
            catch (Exception ex)
            {
                status.Foreground = Brush("Amber");
                status.Text = ex switch
                {
                    InvalidOperationException => Short(ex.Message, 120),
                    System.Security.Authentication.AuthenticationException => "未能核实原配对身份。请检查两端设备和地址，原配对保持不变。",
                    _ => "暂时无法连接。请检查对方是否在同一局域网内并已打开 BotHead。"
                };
            }
            finally { ip.IsEnabled = true; }
        }, "Positive");
        connect.IsDefault = true;
        w.Content = Scroll(Stack(Text(current.Name, 20, "Ink", true, true),
            Text(current.MachineName + "    ·    设备 " + Short(current.Id, 12), 13, "Sub", false, true).Space(0, 3),
            Text("对方当前的局域网地址", 14, "Ink", true).Space(0, 22),
            Text("可在对方 BotHead 的「项目与连接」中查看。", 13, "Sub", false, true).Space(0, 4, 0, 10),
            Docked(connect.Space(10).DockAt(Dock.Right), ip), status.Space(0, 12)).Space(24, 22, 24, 23));
        w.Loaded += (_, _) => { ip.Focus(); ip.SelectAll(); };
        return w;
    }
    public static void Add(Window owner, Studio host) => PairSetup.Show(owner, host);
    public static void Map(Window owner, Studio studio, Project? existing = null)
    {
        var w = Dialog("关联项目", owner, 580);
        var alias = new TextBox { Text = existing?.Key ?? "" };
        var root = new TextBox { Text = existing?.Root ?? "" };
        var choose = Btn("选择目录", () =>
        {
            var d = new Microsoft.Win32.OpenFolderDialog { Title = "选择本机项目目录" };
            if (d.ShowDialog(w) == true)
            {
                root.Text = d.FolderName;
                if (alias.Text == "")
                    alias.Text = d.SafeFolderName;
            }
        });
        var save = Btn("关联此项目", () =>
        {
            string key = alias.Text.Trim(), path = root.Text.Trim();
            Require(Regex.IsMatch(key, @"^[\p{L}\p{N} _.-]{1,60}$"), "请填写不超过 60 字的项目键");
            Require(ProjectFiles.LocalPath(path), "请选本机项目子目录");
            path = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
            Require(Path.GetPathRoot(path) != path, "请选本机项目子目录");
            if (!Directory.Exists(path))
            {
                if (MessageBox.Show(w, "创建新目录？\n" + path, "BotHead", MessageBoxButton.OKCancel) != MessageBoxResult.OK)
                    return;
                Directory.CreateDirectory(path);
            }
            studio.Store.Change(s =>
            {
                Require(!s.Jobs.Values.Any(j => !j.Terminal && j.Request.Project == key), "先等待此项目任务结束");
                Require(!s.Projects.ContainsKey(key) || s.Projects[key].Root == path, "项目键已存在，请先取消旧关联");
                if (!s.Projects.ContainsKey(key))
                    s.Projects[key] = new(key, path);
                if (existing != null && existing.CodexProject != "" && NativeProjects.Same(path, existing.Root))
                    s.Projects[key] = s.Projects[key] with
                    {
                        CodexProject = existing.CodexProject
                    };
            });
            w.Close();
        }, "Positive");
        w.Content = Stack(Text("为本机指定项目", 22, "Ink", true), Text("两台电脑使用同一项目键，各自指定本地目录。关联后，已获接单权限的电脑可以给此项目派活。", 13, "Sub", false, true).Space(0, 8),
            Text("项目键", 13).Space(0, 16, 0, 6), alias, Text("本机目录", 13).Space(0, 16, 0, 6),
            Docked(choose.Space(8).DockAt(Dock.Right), root), save.Space(0, 20)).Space(24, 24, 24, 24);
        w.ShowDialog();
    }
    public static async Task LinkCodex(Window owner, Studio studio, Project project)
    {
        Require(Directory.Exists(project.Root), "本机目录不存在，请重新关联目录");
        var matches = await studio.Codex.Choices(project);
        var w = Dialog("核对 Codex 项目", owner, 615);
        var choices = Stack();
        void Option(string name, string id)
        {
            bool chosen = id != "" && id == project.CodexProject;
            var bind = AsyncBtn(id == "" ? "创建并关联" : chosen ? "确认关联" : "选择", async () =>
            {
                if (project.CodexProject != "" && id != project.CodexProject && MessageBox.Show(w,
                    "更改关联后，原会话仍保留在老项目中，向原会话续作前需要恢复原关联。继续更改？", "更改 Codex 项目",
                    MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
                    return;
                await studio.Codex.ConnectProject(project, id);
                w.Close();
            }, chosen || matches.Length <= 1 ? "Positive" : "Secondary");
            var meta = Stack(Text(name, 15, "Ink", true, true),
                Text(id == "" ? "以当前目录作为根目录，不会发送任务" : id, 12, "Sub", false, true).Space(0, 3));
            choices.Children.Add(Box(Docked(bind.Space(12).DockAt(Dock.Right), meta), 14, "Tile").Space(0, 0, 0, 9));
        }
        foreach (var m in matches)
            Option((m.CodexProject == project.CodexProject ? "已关联    " : "") + m.Key, m.CodexProject);
        if (matches.Length == 0)
            Option("在 Codex 新建本机项目", "");
        string explanation = matches.Length == 0 ? "未在原生核心中找到这个目录。可在此创建后核对。" :
            matches.Length == 1 ? "已找到目录一致的原生项目。请选择并核对。" : "多个原生项目使用同一目录。请选择你要使用的项目编号。";
        var open = Btn("在 Codex 打开目录", () => Clients.Open("codex", path: project.Root));
        var close = Btn("关闭", w.Close, "Quiet");
        var folder = Btn("复制目录", () => Clipboard.SetText(project.Root), "Secondary");
        var footer = Docked(close.DockAt(Dock.Right), Row(open, folder.Space(9)));
        open.HorizontalAlignment = HorizontalAlignment.Left;
        w.Content = Scroll(Stack(Text("选择 Codex 项目", 22, "Ink", true), Text(project.Key + "   /   " + project.Root, 14, "Sub", false, true).Space(0, 9),
            Text(explanation, 14, "Ink", false, true).Space(0, 23, 0, 10), choices,
            Rule().Space(0, 12, 0, 14), Text("在桌面应用中找到工作", 15, "Ink", true),
            Text("侧栏和核心项目可能不同。已有回合可从工作详情直达原线程。若想把目录固定在侧栏，先核对“项目”下是否已有此文件夹。缺少时，可复制目录并在侧栏的“＋”中添加本地项目。", 13, "Sub", false, true).Space(0, 7),
            Text("打开目录将请求新对话，不会发送目标。", 12, "Sub").Space(0, 8),
            footer.Space(0, 16)).Space(24, 20, 24, 22));
        w.ShowDialog();
    }
    static readonly Dictionary<(Studio, string, string), (Window Window, Action<Job> Navigate)> details = new();
    public static void JobInfo(Window owner, Studio studio, Job snapshot, Friend? peer)
    {
        var key = (studio, peer?.Id ?? "", snapshot.Id);
        if (details.TryGetValue(key, out var existing))
        {
            existing.Navigate(snapshot);
            if (existing.Window.WindowState == WindowState.Minimized)
                existing.Window.WindowState = WindowState.Normal;
            existing.Window.Activate();
            return;
        }
        // The user may keep a receipt open while watching or controlling
        // another PC. A modal WPF dialog disables every window on this thread.
        var view = JobView(null, studio, snapshot, peer);
        var window = view.Window;
        if (owner is Mini mini)
            DetailPlacement.Place(mini, window);
        details[key] = (window, view.Navigate);
        var clock = Timer(1000, view.Refresh);
        void Cleanup()
        {
            clock.Stop();
            details.Remove(key);
        }
        window.Closed += (_, _) => Cleanup();
        try
        {
            window.Show();
        }
        catch { Cleanup(); throw; }
    }
    internal static (Window Window, Action Refresh, Action<Job> Navigate) JobView(Window? owner, Studio studio, Job snapshot, Friend? peer)
    {
        var w = Dialog("工作详情", owner, 652);
        w.SizeToContent = SizeToContent.Manual;
        w.Height = Math.Min(798, w.MaxHeight);
        var content = Stack();
        var time = Text("", 13, "Sub", false, true);
        var actions = new WrapPanel();
        var title = Text("", 21, "Ink", true);
        var location = Text("", 13, "Sub");
        var id = Text("", 12, "Sub");
        var copy = Btn("复制编号", () => Clipboard.SetText(snapshot.Id), "Quiet");
        var scroll = Scroll(content.Space(24, 0, 24, 12));
        var prompts = new ReceiptPrompts(scroll, actions, () => DialogueReceipt.Read(studio, peer, snapshot));
        w.PreviewKeyDown += (_, e) =>
        {
            if (e.Key != System.Windows.Input.Key.Escape)
                return;
            e.Handled = true;
            if (prompts.IsOpen)
            {
                prompts.Close();
                prompts.Toggle.Focus();
            }
            else
                w.Close();
        };
        var bottom = prompts.Footer(copy, id);
        var openingNote = Text("", 13, "Sub", false, true).Space(0, 0, 0, 10);
        openingNote.Visibility = Visibility.Collapsed;
        bool opening = false;
        int visit = 0;
        w.Closed += (_, _) => visit++;
        void ShowOpening(string text, string color)
        {
            openingNote.Text = text;
            openingNote.Foreground = Brush(color);
            openingNote.Visibility = Visibility.Visible;
        }
        var previous = "";
        Job[] chain = [];
        NativeCheck? checkedRound = null;
        FileCheck? checkedFiles = null;
        bool readingFiles = false;
        long readAt = 0;
        var reading = new HashSet<string>();
        int index = 0;
        Job? origin = null;
        Button returnToQueue = null!;
        void SelectRound(Job j)
        {
            prompts.Close();
            snapshot = j;
            visit++;
            opening = false;
            openingNote.Visibility = Visibility.Collapsed;
            openingNote.Text = "";
            checkedRound = null;
            checkedFiles = null;
            readingFiles = false;
            readAt = 0;
            previous = "";
            Refresh();
            scroll.ScrollToTop();
        }
        Button back = null!, forward = null!, rounds = null!;
        DockPanel navigation = null!;
        back = Btn("上一条", () => { if (index > 0) SelectRound(chain[index - 1]); }, "Quiet").WithIcon("\uE76B", "Sub", 13);
        forward = Btn("下一条", () => { if (index + 1 < chain.Length) SelectRound(chain[index + 1]); }, "Quiet").WithIcon("\uE76C", "Sub", 13);
        rounds = Btn("", () => { }, "Secondary");
        rounds.Click += (_, _) => Popup(rounds, chain.Select((r, n) => (
            $"{n + 1}    {When(r.Created, true)}  ·  {WorkHistory.Kind(r)}  ·  {r.Label}    {r.Request.Title}",
            n == index, (Action)(() => SelectRound(r)))));
        navigation = Docked(back.DockAt(Dock.Left), forward.DockAt(Dock.Right), rounds.Space(10, 0, 10));
        returnToQueue = Btn("返回排队记录", () =>
        {
            if (origin == null)
                return;
            var queueRecord = origin;
            origin = null;
            SelectRound(queueRecord);
        }, "Secondary").WithIcon("\uE72B", "Green", 13);
        returnToQueue.HorizontalAlignment = HorizontalAlignment.Left;
        var header = Stack(returnToQueue.Space(0, 0, 0, 11), title, location.Space(0, 5), navigation.Space(0, 12));
        w.Content = Docked(header.Space(24, 19, 24, 15).DockAt(Dock.Top),
            Box(Stack(openingNote, actions, bottom.Space(0, 6)), 13).Space(24, 6, 24, 20).DockAt(Dock.Bottom), scroll);
        void Refresh()
        {
            returnToQueue.Visibility = origin == null ? Visibility.Collapsed : Visibility.Visible;
            var records = WorkHistory.On(studio, peer);
            snapshot = records.FirstOrDefault(j => j.Id == snapshot.Id) ?? snapshot;
            var j = snapshot;
            chain = WorkHistory.Rounds(j, records);
            index = Array.FindIndex(chain, r => r.Id == j.Id);
            navigation.Visibility = chain.Length > 1 ? Visibility.Visible : Visibility.Collapsed;
            rounds.Content = $"本线程的派活记录    ·    {index + 1} / {chain.Length}    ▾";
            back.IsEnabled = index > 0;
            forward.IsEnabled = index < chain.Length - 1;
            bool online = peer == null || studio.IsFresh(peer.Id);
            bool own = peer == null || j.Owner == studio.Identity.Key;
            var rights = peer == null ? null : studio.Remote.GetValueOrDefault(peer.Id)?.Allowed;
            bool actionable = own && online && (peer == null || rights?.Jobs == true);
            prompts.Update(online, rights?.Jobs == true);
            var blocker = WorkHistory.WaitingFor(j, records);
            var sent=peer!=null && studio.Hub!=null ? studio.Store.Read(s=>s.Sent.GetValueOrDefault(j.Id)) : null;
            var receipt=sent?.Snapshot!=null && sent.Peer==peer?.Id ? studio.Hub!.ReadDelegation(sent) : null;
            bool pending=receipt?.State=="checking" && !j.Terminal;
            string mark = j.Id + j.State + j.Updated + online + rights + blocker?.Id + blocker?.Updated + pending;
            if (mark != previous)
                time = Text("", 13, "Sub", false, true);
            time.Text = (pending ? receipt!.Label + "    ·    " : online ? "" : "离线快照    ·    ") + WorkHistory.Elapsed(j, online && !pending, peer == null ? 0 : studio.Remote.GetValueOrDefault(peer.Id)?.At ?? 0) +
                "    ·    最近事件 " + When(j.Updated);
            if(receipt?.ConfirmedAt is long at)time.Text+="    ·    执行端确认 "+When(at);
            time.Foreground = Brush(online && !pending ? "Sub" : "Amber");
            if (mark == previous)
                return;
            previous = mark;
            title.Text = j.Request.Title;
            title.ToolTip = j.Request.Title;
            location.Text = HistoryScope.Route(studio.Store, studio.Identity.Key, peer, j.Owner) + "    /    " + j.Request.Project + "    /    " + AppName(j.Request.Client);
            location.ToolTip = location.Text;
            id.Text = "任务 " + j.Id;
            id.ToolTip = j.Id;
            content.Children.Clear();
            actions.Children.Clear();
            var displayed = checkedRound?.Displayed(j) ?? j;
            var state = Text(pending ? receipt!.Label : WorkHistory.Badge(displayed, online), 17, pending || !online && !j.Terminal ? "Amber" : Tone(displayed), true);
            var statusHeading = Docked(state.DockAt(Dock.Left));
            statusHeading.LastChildFill = false;
            bool canCheck = JobEvidence.Read(j).TurnConfirmed;
            if (actionable && (canCheck || peer != null && !j.Terminal))
            {
                bool busy = reading.Contains(j.Id);
                Button lookup = null!;
                lookup = AsyncBtn(busy ? "正在核对…" : canCheck ? "核对原线程" : readAt == 0 ? "核对回执" : "已核对  " + Clock(readAt), async () =>
                {
                    if (!reading.Add(j.Id))
                        return;
                    lookup.Content = "正在核对…";
                    try
                    {
                        var link = peer == null ? null : studio.Select(peer.Id);
                        var latest = link == null ? j : await studio.ReadJob(link, j.Id);
                        if (snapshot.Id != j.Id)
                            return;
                        var current = JobEvidence.Read(latest).TurnConfirmed ? await studio.CheckOriginal(latest, link) : null;
                        if (snapshot.Id == j.Id)
                        {
                            checkedRound = current;
                            readAt = Now;
                        }
                    }
                    finally
                    {
                        reading.Remove(j.Id);
                        if (snapshot.Id == j.Id)
                        {
                            previous = "";
                            Refresh();
                        }
                    }
                }, "Secondary");
                lookup.IsEnabled = !busy;
                lookup.FontSize = 12;
                lookup.Padding = new(9, 4, 9, 4);
                lookup.ToolTip = canCheck ? "只读核对原项目、线程和本轮消息。不会切换窗口或发送任务。" :
                    "向执行机查询这一轮的最新记录，不会再次派活";
                statusHeading.Children.Add(lookup.DockAt(Dock.Right));
            }
            var reason = Text(pending ? receipt!.Note : j.Reason, 14, pending || j.State is "unknown" or "hold" or "waiting" || j.Interaction != "" ? "Amber" : "Ink", false, true);
            var status = Box(Stack(statusHeading,
                ProgressStrip.For(displayed).Space(0, 14), Rule().Space(0, 12, 0, 9), reason, time.Space(0, 4)), 16, "Tile");
            content.Children.Add(status);
            if (blocker != null)
            {
                var jump = Btn("", () =>
                {
                    origin ??= snapshot;
                    SelectRound(blocker);
                });
                jump.Content = Docked(Icon("\uE76C", 13, "Sub").Space(10).DockAt(Dock.Right),
                    Stack(Text(online ? "正在等待这项工作" : "上次记录中的占用任务", 12, "Amber"),
                        Text(blocker.Request.Title, 14, "Ink", true).Space(0, 4)));
                jump.ToolTip = "打开占用任务的详情 · " + blocker.Request.Title;
                System.Windows.Automation.AutomationProperties.SetName(jump, "查看占用任务 · " + blocker.Request.Title);
                jump.HorizontalContentAlignment = HorizontalAlignment.Stretch;
                content.Children.Add(jump.Space(0, 10));
            }
            if (checkedRound != null && checkedRound.IsFor(j))
            {
                content.Children.Add(ReceiptProof(checkedRound).Space(0, 10));
            }
            if (j.InitialModel != "")
                content.Children.Add(Box(Stack(Text("执行期间模型发生变化", 14, "Amber", true),
                    Text(j.InitialModel + "   →   " + j.Model, 13, "Ink", false, true).Space(0, 4),
                    Text("模式依据保留启动时的回执，请回原生应用核对这一轮。", 12, "Sub", false, true).Space(0, 4)), 12, "CautionSoft").Space(0, 10));
            if (j.Interaction != "")
                content.Children.Add(Box(Stack(Text("请回原生应用处理", 14, "Amber", true),
                    Text(NativeInteractions.Format(j.Interaction), 14, "Ink", true, true).Space(0, 4),
                    Text(NativeInteractions.Hint(j), 13, "Sub", false, true).Space(0, 6)), 12, "CautionSoft").Space(0, 10));
            var issues = j.ToolIssues ?? [];
            if (checkedRound is { Verified: true, TurnTools.ToolIssues: { } readIssues } && checkedRound.IsFor(j))
                issues = issues.Except(readIssues).ToArray();
            if (issues.Length > 0)
            {
                var tips = Text("按工具和状态合并显示，最多 12 项。请在原线程查看重试和最终结果。", 12, "Sub", false, true);
                var heading = Text("本轮工具提示", 14, "Amber", true);
                content.Children.Add(Box(Stack(heading, ToolLines(issues).Space(0, 4), tips.Space(0, 8)), 12, "Tile").Space(0, 10));
            }
            if (j.State == "unknown")
                content.Children.Add(Text("先核对这条回执。换编号重发可能让目标执行两次。", 13, "Amber", false, true).Space(0, 10));
            content.Children.Add(Text(WorkHistory.Kind(j), 15, "Ink", true).Space(0, 18, 0, 6));
            content.Children.Add(Text(j.Request.Goal == "" ? "由另一台电脑发起，详细内容请到执行机查看。" : j.Request.Goal, 14, "Sub", false, true));
            if (j.Request.Files?.Length > 0)
            {
                async Task VerifyFiles()
                {
                    if (readingFiles)
                        return;
                    int here = visit;
                    readingFiles = true;
                    previous = "";
                    Refresh();
                    try
                    {
                        var result = await studio.InspectFiles(j, peer == null ? null : studio.Select(peer.Id));
                        if (visit == here && result.IsFor(snapshot))
                            checkedFiles = result;
                    }
                    finally
                    {
                        if (here == visit)
                        {
                            readingFiles = false;
                            previous = "";
                            Refresh();
                        }
                    }
                }
                bool inspect = actionable && JobEvidence.Read(j).Delivery == "received";
                content.Children.Add(ReferencePanel.Draw(j, checkedFiles, inspect ? VerifyFiles : null, readingFiles).Space(0, 12));
            }
            content.Children.Add(Rule().Space(0, 17, 0, 6));
            void Field(string label, string value)
            {
                var key = Text(label, 13, "Sub");
                key.Width = 86;
                key.VerticalAlignment = VerticalAlignment.Top;
                content.Children.Add(Docked(key.DockAt(Dock.Left), Text(value == "" ? "待确认" : value, 13, "Ink", false, true)).Space(0, 9));
            }
            Field("发起时间", When(j.Created, true));
            if (own)
                Field("请求编号", j.Request.Key);
            if (j.Root != "")
                Field("执行目录", j.Root);
            if (j.NativeProject != "")
                Field(j.Request.Client == "codex" ? "核心项目" : "原生项目", j.NativeProject);
            Field("模型", j.Model == "" && j.Request.Model != "" ? j.Request.Model + "（请求）" : j.Model);
            Field("模式依据", displayed.NativeMode);
            if (j.Request.Mode == "persistent" && displayed.NativeElapsedMs != null)
                Field("计时说明", (j.NativeElapsedMs == null ? "本次从原线程核对。" : "") + "原生回合跨度包含等候时间。");
            if (j.Request.Tools?.Length > 0)
                Field("要求可用", string.Join("、", j.Request.Tools));
            if (j.CompletedTools?.Length > 0)
                Field("完成记录", string.Join("、", j.CompletedTools));
            Field("占用方式", j.Request.Exclusive ? "整机独占" : "后台");
            Field("原生线程", j.Thread);
            Field(j.Request.Client == "codex" ? "回合编号" : "消息标记", j.Turn);
            if (j.LastConfirmed > 0)
                Field("原生核对", When(j.LastConfirmed));
            if (j.Thread != "" && actionable && (peer == null || rights?.Control == true))
            {
                var open = AsyncBtn(opening ? "正在打开…" : "打开原线程", async () =>
                {
                    if (opening)
                        return;
                    int here = visit;
                    opening = true;
                    ShowOpening(j.Request.Client == "codex" ? "正在核对账号、项目和原线程。打开时不会发送消息。" :
                        "正在请求打开原线程，不会发送消息。", "Sub");
                    try
                    {
                        var link = peer == null ? null : studio.Select(peer.Id);
                        var report = link == null ? await Task.Run(() => studio.Focus(j)) :
                            (await link.Call("focus", new
                            {
                                id = j.Id
                            }, 35)).As<ThreadOpening>();
                        if (here != visit || j.Thread != snapshot.Thread)
                            return;
                        report = report.For(j);
                        ShowOpening(When(Now) + "   " + report.Display, report.ThreadSeen ? "Green" : report.WindowSeen ? "Blue" : "Amber");
                        if (peer != null && rights?.View == true && studio.Previews.Allowed && studio.Network.Get(peer.Id) == link &&
                            studio.Observation(peer.Id).Watchable(Now))
                            openingNote.Text += "  点「观看现场」选择单窗或整个桌面。";
                    }
                    catch (TimeoutException)
                    {
                        if (visit == here)
                            ShowOpening("核对或打开原线程超时。请在原生应用中查看当前会话。", "Amber");
                    }
                    catch (Exception e)
                    {
                        if (visit == here)
                            ShowOpening("未能确认原线程已打开。" + Short(e.Message, 100), "Amber");
                    }
                    finally
                    {
                        if (here == visit)
                        {
                            opening = false;
                            previous = "";
                            Refresh();
                        }
                    }
                }, "Positive").WithIcon("\uE8A7", "OnAccent").Space(0, 0, 9, 4);
                open.IsEnabled = !opening;
                open.ToolTip = peer == null ? "请求原生应用显示这个线程，不发送消息" :
                    "请求对方切换到原生窗口。可再点「观看现场」选择只读画面。";
                actions.Children.Add(open);
            }
            if (peer != null && online && rights?.View == true)
            {
                actions.Children.Add(Scopes.Observe(studio, peer, j).Space(0, 0, 9, 4));
            }
            if (j.State == "queued" && actionable)
                actions.Children.Add(AsyncBtn("撤回排队", async () =>
                {
                    if (peer != null)
                        await studio.ReadJob(studio.Select(peer.Id), j.Id, withdraw: true);
                    else
                        studio.Queue.Withdraw(j.Owner, j.Id);
                    w.Close();
                }, "Danger").Space(0, 0, 9, 4));
            if (j.State == "paused" && actionable && !(checkedRound?.IsFor(j) == true && checkedRound.Result == "advanced"))
                actions.Children.Add(AsyncBtn("继续原线程", async () =>
                {
                    await studio.ResumeJob(j, peer);
                    w.Close();
                }, "Secondary").Space(0, 0, 9, 4));
            if (j.State is "hold" or "paused" && peer == null)
                actions.Children.Add(Btn("核对结束", () =>
                {
                    if (MessageBox.Show(w, "请先在原生应用确认工作已停止。释放占用后，下一项排队任务可能立即开始。", "核对结束", MessageBoxButton.OKCancel) != MessageBoxResult.OK)
                        return;
                    studio.Queue.ResolveManually(j.Id);
                    w.Close();
                }).Space(0, 0, 9, 4));
            actions.Children.Add(Btn("关闭", w.Close, "Quiet").Space(0, 0, 0, 4));
        }
        Refresh();
        return (w, Refresh, selected => { origin = null; SelectRound(selected); }
        );
    }
}
