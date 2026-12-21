using System.Diagnostics;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using BotHead;
using static BotHead.Util;

internal static partial class Tests
{
    // Exercise the application's own WPF content in memory. No Show(), real
    // desktop frames, keyboard events, production ledger or network calls.
    static void ProfileUi(string folder)
    {
        string output = Path.GetFullPath(folder);
        Directory.CreateDirectory(output);
        Exception? error = null;
        var worker = new Thread(() =>
        {
            try
            {
                var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                app.Resources = new ResourceDictionary { Source = new Uri("/BotHead;component/Theme.xaml", UriKind.Relative) };
                using var studio = new Studio(Path.Combine(output, "scratch-" + Id()));
                var metrics = new List<object>();
                using var proc = Process.GetCurrentProcess();
                void Measure(string label, Action step, int count)
                {
                    step();
                    long alloc = GC.GetAllocatedBytesForCurrentThread();
                    proc.Refresh();
                    double cpu = proc.TotalProcessorTime.TotalMilliseconds;
                    var timer = Stopwatch.StartNew();
                    var times = new List<double>();
                    for (int i = 0; i < count; i++)
                    {
                        double start = timer.Elapsed.TotalMilliseconds;
                        step();
                        times.Add(timer.Elapsed.TotalMilliseconds - start);
                    }
                    timer.Stop();
                    proc.Refresh();
                    double cpuMs = (proc.TotalProcessorTime.TotalMilliseconds - cpu) / count;
                    double kib = (GC.GetAllocatedBytesForCurrentThread() - alloc) / (1024.0 * count);
                    times.Sort();
                    var row = new
                    {
                        label,
                        count,
                        avgMs = Math.Round(timer.Elapsed.TotalMilliseconds / count, 3),
                        p95Ms = Math.Round(times[(int)Math.Ceiling(count * .95) - 1], 3),
                        cpuMs = Math.Round(cpuMs, 3),
                        kib = Math.Round(kib, 2)
                    };
                    Console.WriteLine(JsonSerializer.Serialize(row, Json));
                    metrics.Add(row);
                }
                Measure("client-window", () => Clients.IsOpen("codex"), 20);
                Measure("address", () => Lan.Display(), 20);
                Measure("status", () => studio.Status(), 40);
                WorkspaceView(studio, output, Measure);
                Atomic(Path.Combine(output, "cost.json"), JsonSerializer.SerializeToUtf8Bytes(metrics, Json));
                app.Shutdown();
            }
            catch (Exception ex) { error = ex; }
        });
        worker.SetApartmentState(ApartmentState.STA);
        worker.Start();
        worker.Join();
        if (error != null)
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(error).Throw();
    }

    static IEnumerable<FrameworkElement> Elements(DependencyObject root)
    {
        if (root is FrameworkElement x)
            yield return x;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            foreach (var child in Elements(VisualTreeHelper.GetChild(root, i)))
                yield return child;
    }
    static void WorkspaceView(Studio studio, string? folder = null, Action<string, Action, int>? measure = null)
    {
        var code = new CodexInfo("1.0", "已登录", true, [], ["bothead"], [
            new NativeThread("native-1","场景 · 初稿预览","模型 A","persistent","原生端持有 · 待核对","灯塔", Now - 21600000)
        ], Now);
        studio.Codex.Info = code;
        studio.Service.Codex = new("1.0", "current", "已关联当前版本", true);
        studio.Service.Agy = new("", "unavailable", "未安装", false);
        studio.Store.Change(s => s.Alias = "测试工作室");
        var dashboard = new Dashboard(studio, () => true, () => { }) { Addresses = () => "192.0.2.14" };
        var root = (FrameworkElement)dashboard.Content;
        void Arrange(double w, double h)
        {
            for (int i = 0; i < 3; i++)
            {
                root.Measure(new Size(w, h));
                root.Arrange(new Rect(0, 0, w, h));
                root.UpdateLayout();
            }
        }
        void Draw(int page, int width, int height, string tag)
        {
            Arrange(width, height);
            dashboard.ShowPage(page);
            Arrange(width, height);
            dashboard.Refresh();
            Arrange(width, height);
            Check(Math.Abs(root.ActualWidth - width) < 2 && Math.Abs(root.ActualHeight - height) < 2, "离屏看板按可用区域排版 · " + tag);
            if (folder != null)
                Ui.Snapshot(root, Path.Combine(folder, tag + ".png"));
        }
        Draw(0, 826, 529, "new-narrow");
        void ExpandSetup()
        {
            var setup = Elements(root).OfType<Button>().Single(b => System.Windows.Automation.AutomationProperties.GetAutomationId(b) == "BotHead.Welcome.Setup");
            setup.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Arrange(826, 529);
        }
        Check(Elements(root).OfType<Button>().Single(b => b.Content is "配置原生对话").ActualHeight == 0,
            "第一次打开先显示连接和练习，技术设置按需展开");
        ExpandSetup();
        var landing = Elements(root).OfType<TextBlock>().ToArray();
        var pairingHint = landing.Single(t => t.Text.StartsWith("两边点「添加电脑」"));
        Check(pairingHint.ActualHeight < 30 && FittedName.Width(pairingHint, pairingHint.Text) <= pairingHint.ActualWidth + 1,
            "窄屏配对引导不折成单字尾行");
        Check(landing.Any(t => t.Text.Contains("Codex") && t.Text.Contains("MCP 已关联") &&
            t.ToolTip is string tip && tip.Contains("还没收到")) &&
            landing.Any(t => t.Text.Contains("Antigravity") && t.Text.Contains("未检测到入口")) &&
            landing.Any(t => t.Text.Contains("已准备联调目录 lab")) &&
            Elements(root).OfType<Button>().Count(b => b.Visibility == Visibility.Visible &&
                System.Windows.Automation.AutomationProperties.GetName(b) == "添加电脑") == 1,
            "首次使用保留一个添加入口，分别说明对话入口和本机项目，不把关联当成实际调用");
        var originalAgy = studio.Service.Agy;
        var originalCode = studio.Service.Codex;
        studio.Service.Agy = new("1", "missing", "未关联", true);
        studio.Service.Codex = new("1", "conflict", "同名工具", true);
        studio.Store.Change(s => s.Projects["test-missing"] = new("test-missing", Path.Combine(studio.Store.Root, "absent")));
        dashboard.Refresh();
        Arrange(826, 529);
        Check(landing.Any(t => t.Text.Contains("待连接 MCP")) && landing.Any(t => t.Text.Contains("已有同名入口")) &&
            landing.Any(t => t.Text.Contains("1 个目录需要核对")) && dashboard.Previews.Count == 0,
            "本机注册和目录状态在原页面更新，无配对时不取帧");
        if (folder != null)
            Ui.Snapshot(root, Path.Combine(folder, "new-check.png"));
        var settingsLink = Elements(root).OfType<Button>().Single(b => b.Content is "管理项目目录");
        settingsLink.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Arrange(826, 529);
        Check(Elements(root).OfType<TextBlock>().Single(t => t.Text == "项目映射").TranslatePoint(new(), root).Y is > 100 and < 200,
            "首次配置项目从首页跳到本机项目映射");
        studio.Service.Codex = originalCode;
        studio.Service.Agy = originalAgy;
        studio.Store.Change(s => s.Projects.Remove("test-missing"));
        var called = new DialogueEvidence.Entry("查询状态", true, Now, Util.Version);
        Check(WelcomeEntry.Read(originalCode, called).Status == "已收到调用" &&
            WelcomeEntry.Read(originalCode, called with
            {
                BridgeVersion = "0.0.0"
            }).Status == "重连 MCP" &&
            WelcomeEntry.Read(originalCode, called with
            {
                Returned = false
            }).Status == "调用未成功" &&
            WelcomeEntry.Read(originalAgy, called).Tone != "Green",
            "旧入口、失败调用和失效配置都不算本机当前对话成功");
        Draw(0, 1295, 796, "new-wide");
        Draw(0, 826, 529, "new-narrow");
        PracticeChecks(studio, dashboard, root, Arrange, folder);
        ExpandSetup();
        var goToSetup = Elements(root).OfType<Button>().Single(b => b.Content is "配置原生对话");
        goToSetup.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Arrange(826, 529);
        Check(Elements(root).OfType<TextBlock>().Single(t => t.Text == "原生对话入口").TranslatePoint(new(), root).Y is > 100 and < 200,
            "第一次从空看板配置原生对话就定位到客户端");
        dashboard.ShowPage(0);
        Arrange(826, 529);
        dashboard.SetWatch(true);
        Check(!dashboard.WatchMode, "未配对电脑时不进入专注看屏");
        var now = Now;
        Job Sample(int i, string state, string title)
        {
            long when = now - i * 60000;
            return new(i.ToString(), "owner", new("request-" + i, "lab", title, "只核对测试文件", Mode: "persistent"), state,
                state == "queued" ? "另有工作或本机线程状态待核对" : state == "hold" ? "正在核对原线程，未重发任务" :
                state == "paused" ? "原生回合已中断" : state == "running" ? "原生回合已启动" : "已完成", when, when + 2500, "thread-" + i, "turn-" + i, when,
                "persistent · 已核对参数", "模型 A", LastConfirmed: when + 1500);
        }
        Job[] samples = [Sample(1,"queued","美术 · 预览三种晨雾浓度并注明渲染设置"),Sample(2,"paused","海边灯塔 · 校对交班卡"),
            Sample(4,"hold","转场音效 · 排查同步问题"),Sample(3,"done","玩法 · 手柄震动调节"),Sample(5,"done","参考图校对")];
        void Remember(string id, string name)
        {
            var peer = new Friend(id, name, id == "first" ? "192.168.1.101" : "192.168.1.102", new(true, true, true), id == "first" ? "ART-PC" : "TEST-2");
            var remote = new Device(id, name, name, "0.0.0", peer.Grant, ["lab"], false, "", "占用", samples, code, true, true, false, now - 600000);
            studio.Store.Change(s => s.Friends.Add(id, peer));
            studio.Remote[id] = remote;
            studio.Seen[id] = remote.At;
        }
        Remember("first", "东侧 · 美术机");
        Draw(0, 1295, 796, "offline-wide");
        dashboard.SetWatch(true);
        Arrange(1295, 796);
        if (folder != null)
            Ui.Snapshot(root, Path.Combine(folder, "watch-offline-wide.png"));
        Check(dashboard.WatchMode && dashboard.Previews.Count == 1 && dashboard.Previews.First().View.ActualWidth > 1070,
            "单机离线仍提供恢复入口，专注布局扩展至宽屏");
        Draw(0, 825, 529, "offline-narrow");
        var historySwitch = Elements(root).OfType<Button>().Single(b => System.Windows.Automation.AutomationProperties.GetName(b) == "查看上次记录");
        Check(historySwitch.ActualWidth > 0 && Elements(root).OfType<Button>().Where(b =>
            System.Windows.Automation.AutomationProperties.GetName(b).EndsWith("查看上次记录") && b != historySwitch).All(b => b.ActualHeight == 0),
            "单台离线默认只保留重连与练习，历史内容收起");
        historySwitch.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Arrange(825, 529);
        Check(Elements(root).OfType<Button>().Any(b => b != historySwitch && System.Windows.Automation.AutomationProperties.GetName(b).EndsWith("查看上次记录") && b.ActualHeight > 0),
            "展开上次记录能直接查看旧任务");
        historySwitch.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Remember("second", "西侧 · 玩法机 / 超长的测试设备名称");
        Draw(0, 1295, 796, "pair-wide");
        Draw(0, 825, 529, "pair-narrow");
        var sampleTarget = studio.Remote["first"] with
        {
            State = "空闲",
            At = now
        };
        var withHints = sampleTarget with
        {
            ProjectHints = [new("lab", "linked", false)],
            Codex = sampleTarget.Codex with
            {
                Models = [new("默认", [], true)]
            }
        };
        Check(DialogueExamples.Client(withHints) == "codex" &&
            DialogueExamples.Client(withHints with
            {
                ProjectHints = [new("lab", "changed", false)]
            }) == "" &&
            DialogueExamples.Client(withHints with
            {
                ProjectHints = []
            }) == "" &&
            DialogueExamples.Client(withHints with
            {
                Codex = withHints.Codex with
                {
                    Models = []
                }
            }) == "",
            "首次联调的示例遵守项目关联预检，原生目录有变化或缺少默认模型时不引导发送");
        Check(DialogueExamples.Client(sampleTarget) == "codex" && DialogueExamples.Dispatch(sampleTarget, true).Contains("lab") &&
            !DialogueExamples.Dispatch(sampleTarget, false).Contains(sampleTarget.Name), "仅为已核对的联调项目生成派活示例，重名时使用设备号");
        Check(DialogueExamples.Client(sampleTarget with
        {
            Projects = ["生产"]
        }) == "" &&
            DialogueExamples.Client(sampleTarget with
            {
                Allowed = new Access()
            }) == "" && DialogueExamples.Client(sampleTarget with
            {
                Reserved = true
            }) == "" &&
            DialogueExamples.Client(sampleTarget with
            {
                At = now + 76000
            }) == "", "示例不自动选择真实工程、自用、未授权或状态过期的电脑");
        var labels = Elements(root).OfType<TextBlock>().Where(t => System.Windows.Automation.AutomationProperties.GetName(t) is "东侧 · 美术机" or "西侧 · 玩法机 / 超长的测试设备名称").ToArray();
        Point At(FrameworkElement e) => e.TranslatePoint(new Point(), root);
        Check(labels.Length == 2 && Math.Abs(At(labels[0]).Y - At(labels[1]).Y) < 10 && At(labels[1]).X - At(labels[0]).X >= 300, "窄屏同时排列两台设备的预览");
        Check(labels[1].Text.StartsWith("西") && labels[1].Text.EndsWith("名称") && labels[1].Text.Contains('…') &&
            labels[1].ToolTip!.ToString()!.Contains("西侧 · 玩法机 / 超长的测试设备名称"),
            "长机名保留两端可辨信息，辅助名称和浮层保留全名");
        var take = Elements(root).OfType<Button>().Where(TakeAction).ToArray();
        Check(take.Length == 2 && take.All(b => !b.IsEnabled && b.Visibility == Visibility.Collapsed), "离线收起不可用的接管操作");
        var again = Elements(root).OfType<Button>().Where(b => System.Windows.Automation.AutomationProperties.GetName(b) == "恢复连接").ToArray();
        Check(again.Length == 2 && again.All(b => b.IsEnabled && At(b).Y + b.ActualHeight < root.ActualHeight && At(b).X + b.ActualWidth <= root.ActualWidth),
            "窄屏两张离线卡直接显示恢复连接操作");
        var recovery = Dialogs.ReconnectView(dashboard, studio, studio.Store.Find("first")!);
        var layout = (FrameworkElement)recovery.Content;
        layout.Measure(new Size(480, double.PositiveInfinity));
        layout.Arrange(new Rect(0, 0, 480, layout.DesiredSize.Height));
        layout.UpdateLayout();
        Check(Elements(layout).OfType<TextBox>().Single().Text == studio.Store.Find("first")!.Address && !studio.Network.PairingOpen,
            "恢复连接预填已有地址，不打开新配对");
        if (folder != null)
            Ui.Snapshot(layout, Path.Combine(folder, "recovery.png"));
        recovery.Close();
        var cap = BotHead.Activity.Read(studio.Remote["first"]);
        Check(cap.Running == 0 && cap.Checking == 3 && cap.Queued == 1, "原生端持有、已暂停和待核对单独计数");
        Check(cap.Paused == 1 && cap.Unconfirmed == 2 && cap.Waiting == 0 &&
            cap.Threads.Contains("已暂停 1") && cap.Threads.Contains("待核对 2"), "暂停回合单独标明，不混入进度未知数");
        var state = code.External[0];
        var mix = studio.Remote["first"] with
        {
            Jobs = [.. samples, Sample(6, "running", "晨雾阴影"), Sample(7, "waiting", "对照画面") with
            {
                Reason = "需要在原生应用回复"
            }, Sample(8, "running", "核对灯塔光源和晨雾") with { Thread = "native-2" }],
            Codex = code with { External = [state, state with { Id = "native-2", Title = "灯塔 · 核对参考图", State = NativeAttention.Permission }] }
        };
        var split = BotHead.Activity.Read(mix);
        Check(split is { Occupied: 6, Running: 1, Waiting: 2, Checking: 5, Paused: 1, Unconfirmed: 2, Queued: 1 } &&
            split.Threads == "待处理 2   ·   另 4 项" && split.Breakdown.Contains("运行 1") &&
            BotHead.Activity.Status(mix) == "等待处理", "原生授权和等待回复优先，派活与同一条原生线程只占一项");
        var resultCounts = Obj(Bridge.McpValue("bothead_status", Obj(new { local = mix, peers = Array.Empty<object>() })))["local"]!;
        Check(resultCounts["activity"].Num("checking") == 5 && resultCounts["checkingDetails"].Num("waiting") == 2 &&
            resultCounts["checkingDetails"].Num("paused") == 1 && resultCounts["checkingDetails"].Num("unconfirmed") == 2,
            "原生对话状态保留占用值，另列互不重叠的待处理、暂停和待核对项");
        var linked = mix.Jobs.Single(j => j.Id == "8");
        var external = mix.Codex.External;
        var later = linked with { State = "queued", Id = "9", Reason = "上一轮仍在等待授权", Started = 0, Turn = "" };
        var previousLinked = linked with { State = "done" };
        Check(BotHead.Activity.Listed(linked with { Thread = "NATIVE-2" }, external) &&
            !BotHead.Activity.Listed(linked with { Request = linked.Request with { Client = "antigravity" } }, external) &&
            !BotHead.Activity.Listed(linked with { Thread = "" }, external) &&
            !BotHead.Activity.Listed(later, external, hidePast: true) &&
            !BotHead.Activity.Listed(previousLinked, external) && BotHead.Activity.Listed(previousLinked, external, hidePast: true) &&
            !BotHead.Activity.Listed(linked with { Thread = "pending-1" }, [state with { Id = "pending-1" }]),
            "仅按本机同客户端已知线程关联，保留排队和历史，匿名记录不关联");
        Job? opened = null;
        var activityPanel = new MiniWork(studio, null, () => { }, j => opened = j, null, () => mix with
        {
            Name = studio.Store.Read(s => s.Alias), At = Now
        }).Panel;
        activityPanel.Measure(new Size(336, double.PositiveInfinity));
        activityPanel.Arrange(new Rect(0, 0, 336, activityPanel.DesiredSize.Height));
        activityPanel.UpdateLayout();
        var strip = Elements(activityPanel).OfType<ActivityCounts>().Single();
        var parts = strip.Children.OfType<TextBlock>().ToArray();
        Check(parts.Select(t => t.Text).SequenceEqual(["待处理 2", "运行 1", "已暂停 1", "待核对 2", "排队 1"]) &&
            parts.All(t => t.ActualWidth > 28 && t.TextWrapping == TextWrapping.NoWrap &&
                t.TranslatePoint(new(), strip).Y == parts[0].TranslatePoint(new(), strip).Y),
            "窄工作列表五项常见数量同一行可见，数字不会单独换行");
        var crowded = new ActivityCounts { Width = 180 };
        crowded.Update(new BotHead.Activity(129, 462, 106) { Waiting = 125, Paused = 210 }, false);
        crowded.Measure(new Size(180, double.PositiveInfinity));
        crowded.Arrange(new Rect(0, 0, 180, crowded.DesiredSize.Height));
        crowded.UpdateLayout();
        var moved = crowded.Children.OfType<TextBlock>().ToArray();
        Check(moved.Length == 6 && moved.Last().TranslatePoint(new(), crowded).Y > 20 &&
            moved.All(t => t.TextWrapping == TextWrapping.NoWrap && t.TranslatePoint(new(), crowded).X + t.ActualWidth <= 180) &&
            moved.Any(t => t.Text == "待核对 127") && moved.Last().Text == "排队 106", "三位数与各自标签一起换行，离线保留上次提示");
        if (folder != null)
            Ui.Snapshot(activityPanel, Path.Combine(folder, "activity-mixed.png"));
        var related = Elements(activityPanel).OfType<Button>().Single(b =>
            System.Windows.Automation.AutomationProperties.GetName(b) == "工作详情 · " + linked.Request.Title);
        related.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(opened == linked && Elements(activityPanel).OfType<TextBlock>().Count(t => t.Text == linked.Request.Title) == 0 &&
            Elements(related).OfType<TextBlock>().Any(t => t.Text.EndsWith(linked.Request.Title) && t.Text.StartsWith("关联派活")),
            "同一线程只展示一次，保留单独回到派活详情的入口");
        string linkId = Guid.NewGuid().ToString();
        var counterpart = linked with { Thread = linkId };
        var waitingNext = later with { Thread = linkId, Request = later.Request with { Title = "明确排队的补充要求" } };
        string targetId = "";
        var collision = mix with
        {
            Jobs = [counterpart, waitingNext, previousLinked with { Thread = linkId, Id = "10", Request = previousLinked.Request with { Title = "早前完成的工作" } }],
            Codex = mix.Codex with { External = [external[1] with { Id = linkId }] }
        };
        var linkedPanel = new MiniWork(studio, null, () => { }, j => opened = j, () => { },
            () => collision with { Name = "测试工作室", At = Now }, t => targetId = t).Panel;
        linkedPanel.Measure(new Size(336, double.PositiveInfinity));
        linkedPanel.Arrange(new Rect(0, 0, 336, linkedPanel.DesiredSize.Height));
        linkedPanel.UpdateLayout();
        var linkedButtons = Elements(linkedPanel).OfType<Button>().ToArray();
        Button NamedAction(string name) => linkedButtons.Single(b => System.Windows.Automation.AutomationProperties.GetName(b) == name);
        NamedAction("查看原生线程记录 · " + external[1].Title).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(targetId == linkId && opened == linked && BotHead.Activity.Read(collision) is { Waiting: 1, Running: 0, Queued: 1 },
            "待授权的原生工作只占一项，线程记录不误开派活详情");
        NamedAction("工作详情 · " + linked.Request.Title).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(opened == counterpart && linkedButtons.Count(b =>
            System.Windows.Automation.AutomationProperties.GetName(b).StartsWith("工作详情 · ")) == 3,
            "原生占用、派活详情、后续排队和历史入口各自可查");
        NamedAction("工作详情 · " + waitingNext.Request.Title).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(opened == waitingNext, "同线程排队要求仍指向自身，不打开前一轮");
        if (folder != null)
            Ui.Snapshot(linkedPanel, Path.Combine(folder, "activity-linked.png"));
        Check(WorkHistory.InFilter(state, 3, true) && !WorkHistory.InFilter(state, 1, true) && WorkHistory.InFilter(state with
        {
            State = "工作中"
        }, 1, true)
            && !WorkHistory.InFilter(state with
            {
                State = "工作中"
            }, 1, false), "原生会话失联或无运行凭据时不归入工作中");
        Check(WorkHistory.InFilter(samples[0], 3, false) && !WorkHistory.InFilter(samples[0], 2, false), "离线的排队快照不能当作本时刻的已知队列");
        var active = Sample(7, "running", "时长");
        Check(WorkHistory.Elapsed(active, false, active.Started - 1) == "断线前记录 · 时长待核对" &&
            WorkHistory.Elapsed(active, true, active.Started - 5) == "时长待核对" &&
            Ui.Duration(long.MaxValue) == "时长待核对" && Ui.Duration(now, now) == "不足 1 秒",
            "时钟不一致时不把负时长显示为没有运行，零跨度仍可区分");
        Check(WorkHistory.Elapsed(active, false, active.Started + 45000).Contains("45 秒") &&
            WorkHistory.Elapsed(active with
            {
                State = "paused",
                Updated = active.Started + 57000
            }, true, now).Contains("暂停前运行 57 秒") &&
            WorkHistory.Elapsed(active with
            {
                State = "resolved",
                LastConfirmed = active.Started + 42000,
                Updated = now
            }, true).Contains("42 秒"),
            "断线、暂停与继续后原轮次的用时不会跟着当前时钟增长");
        studio.Store.Change(s =>
        {
            foreach (var job in samples)
                s.Jobs[job.Id] = job;
            for (int i = 6; i <= 36; i++)
            {
                var j = Sample(i, "done", "历史工作 " + i);
                s.Jobs.Add(j.Id, j);
            }
        });
        Draw(1, 825, 529, "history-narrow");
        Draw(1, 1295, 796, "history-wide");
        Check(Elements(root).OfType<TextBlock>().Any(t => t.Text == "场景 · 初稿预览"), "工作记录可见原生客户端中的独立线程");
        var search = Elements(root).OfType<TextBox>().Single();
        var rail = Elements(root).OfType<ScrollViewer>().Single(v => System.Windows.Automation.AutomationProperties.GetName(v) == "工作记录列表");
        double Pos(FrameworkElement el) => el.TranslatePoint(new(), root).Y;
        double startY = Pos(search);
        var top = Elements(root).OfType<Button>().Single(b => b.Content is "回到顶部");
        rail.ScrollToVerticalOffset(1860);
        Arrange(1295, 796);
        Check(rail.VerticalOffset > 1550 && top.Visibility == Visibility.Visible && Pos(search) == startY && Pos(search) < Pos(rail),
            "下翻工作记录，筛选栏和搜索框常驻，出现回到顶部");
        string Which(TextBlock t) => t.Text.StartsWith("历史工作 ") ? t.Text : "";
        var pinned = Elements(root).OfType<TextBlock>().First(t => Which(t) != "" && Pos(t) > Pos(rail) + 10 && Pos(t) < Pos(rail) + rail.ViewportHeight);
        string keepTitle = pinned.Text;
        double keepY = Pos(pinned);
        double offset = rail.VerticalOffset;
        studio.Store.Change(s => s.Jobs.Add("85", Sample(85, "running", "新工作 · 校对完整画面")));
        dashboard.Refresh();
        Arrange(1295, 796);
        double afterY = Pos(Elements(root).OfType<TextBlock>().Single(t => t.Text == keepTitle));
        Console.WriteLine($"History scroll {offset}/{rail.VerticalOffset}, position {keepY}/{afterY}");
        Check(rail.VerticalOffset > offset && Math.Abs(keepY - afterY) <= 2,
            "新增工作排在前面时，保持正在阅读的记录位置");
        Check(top.Content is "↑  新增 1 条", "固定栏提示新增匹配记录的数量");
        studio.Store.Change(s => s.Jobs["85"] = s.Jobs["85"] with { Reason = "正在处理新的回合" });
        dashboard.Refresh();
        Arrange(1295, 796);
        Check(top.Content is "↑  新增 1 条" && Elements(root).OfType<TextBlock>().Any(t => t.Text == "正在处理新的回合"),
            "同一记录更新内容不会重复计数，刷新不只依赖时间戳");
        if (folder != null)
            Ui.Snapshot(root, Path.Combine(folder, "history-scrolled.png"));
        top.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Arrange(825, 529);
        Check(rail.VerticalOffset < 1 && top.Visibility == Visibility.Collapsed && top.Content is "回到顶部" && Pos(search) < Pos(rail),
            "回到顶部后收起按钮，窄屏保留筛选与搜索");
        void Filter(string name)
        {
            var button = Elements(root).OfType<Button>().Single(b => b.Content is string value && value.StartsWith(name + "  "));
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Arrange(825, 529);
        }
        void ChangeNotice(string state, string detail)
        {
            studio.Store.Change(s => s.Jobs["85"] = s.Jobs["85"] with { State = state, Reason = detail, Updated = Now });
            dashboard.Refresh();
            Arrange(825, 529);
        }
        Filter("通知");
        rail.ScrollToVerticalOffset(925);
        Arrange(825, 529);
        ChangeNotice("waiting", "回到原生对话确认工具");
        Check(rail.VerticalOffset > 900 && top.Content is "↑  新增 1 条",
            "工作中变为等待，已下翻的通知页面能看到新提醒");
        ChangeNotice("waiting", "仍在等待你确认");
        Check(top.Content is "↑  新增 1 条", "等待中的描述或时间变化不重复计入通知");
        ChangeNotice("running", "原线程已继续");
        Check(top.Content is "回到顶部", "原对话恢复工作后移除已经失效的等待提醒");
        ChangeNotice("waiting", "等待核对操作");
        top.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Arrange(825, 529);
        rail.ScrollToVerticalOffset(975);
        Arrange(825, 529);
        ChangeNotice("done", "已完成");
        Check(rail.VerticalOffset > 860 && top.Content is "↑  新增 1 条" &&
            Elements(root).OfType<TextBlock>().Any(t => t.Text == "新工作 · 校对完整画面"),
            "已看过的等待提示变为完成通知，保留位置并单独提示");
        if (folder != null)
            Ui.Snapshot(root, Path.Combine(folder, "history-notice-arrived.png"));
        Filter("已结束");
        Check(rail.VerticalOffset < 1 && top.Content is "回到顶部", "换筛选后不会把通知新增数带到已结束");
        Filter("全部");
        rail.ScrollToVerticalOffset(2210);
        Arrange(825, 529);
        search.Text = "历史工作";
        Arrange(825, 529);
        Check(rail.VerticalOffset < 1 && Elements(root).OfType<TextBlock>().Any(t => t.Text == "历史工作 6"),
            "改动搜索开始浏览新列表，不继承上一列表的滚动位置");
        studio.Store.Change(s => s.Jobs.Remove("85"));
        search.Text = "校对交班卡";
        Arrange(1295, 796);
        Check(Elements(root).OfType<TextBlock>().Any(t => t.Text == "海边灯塔 · 校对交班卡") &&
            !Elements(root).OfType<TextBlock>().Any(t => t.Text == "转场音效 · 排查同步问题"), "按中文关键词筛选与重排工作记录");
        studio.Store.Change(s =>
        {
            var j = Sample(52, "done", "灯塔演练 · 远景检查");
            s.Jobs.Add(j.Id, j);
            var k = Sample(51, "running", "灯塔演练 · 收束光束") with
            {
                Thread = j.Thread,
                Request = j.Request with
                {
                    Key = "request-51",
                    Title = "灯塔演练 · 收束光束",
                    Parent = j.Id
                }
            };
            s.Jobs.Add(k.Id, k);
            var next = Sample(50, "queued", "灯塔演练 · 再看倒影") with
            {
                Thread = j.Thread,
                Started = 0,
                Turn = "",
                Request = j.Request with
                {
                    Key = "request-50",
                    Title = "灯塔演练 · 再看倒影",
                    Parent = k.Id
                }
            };
            s.Jobs.Add(next.Id, next);
        });
        search.Text = "灯塔演练";
        Arrange(825, 529);
        Button ButtonWith(string key) => Elements(root).OfType<Button>().Single(b => b.Content is string s && s.Contains(key));
        void Tap(string key)
        {
            ButtonWith(key).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Arrange(825, 529);
        }
        bool Includes(string s) => Elements(root).OfType<TextBlock>().Any(t => t.Text.Contains(s));
        Tap("按线程合并");
        Check(Elements(root).OfType<Button>().Any(b => b.Content is "自用" && b.IsEnabled) && Elements(root).OfType<Button>().Any(b => b.Content is "暂停共享" && b.IsEnabled), "宽屏转窄屏时侧栏立即使用短标签");
        Check(Includes("3 条记录   ·   1 组") && Includes("工作中 1") && Includes("排队 1") && Includes("收束光束") && !Includes("再看倒影"),
            "按线程折叠时保留运行中的补充要求和其它工作数量");
        if (folder != null)
            Ui.Snapshot(root, Path.Combine(folder, "history-folded.png"));
        Tap("展开 3 条");
        Arrange(1080, 790);
        Check(Includes("远景检查") && Includes("再看倒影") && Includes("收束光束") && ButtonWith("收起 3 条").IsEnabled,
            "展开后仍可单独核对每一轮，包含排队项");
        if (folder != null)
            Ui.Snapshot(root, Path.Combine(folder, "history-chain.png"));
        search.Text = "request-50";
        Arrange(825, 529);
        Check(Includes("再看倒影") && !Includes("远景检查") && !Includes("收束光束"), "合并视图搜索精确请求编号不会显示未匹配的同线程轮次");
        search.Text = "灯塔演练";
        Arrange(825, 529);
        Tap("收起 3 条");
        Check(!Includes("远景检查") && Includes("收束光束"), "重绘后仍可折叠原线程");
        Tap("按线程合并");
        search.Text = "";
        var recent = Sample(98, "done", "整夜完成 · 长时回执") with
        {
            Created = now - 21619700,
            Started = now - 21605200,
            Updated = now - 5200,
            LastConfirmed = now - 5200,
            NativeElapsedMs = 21600000
        };
        var ask = Sample(107, "waiting", "角色色板 · 等待确认") with
        {
            Updated = now - 70000,
            Reason = "需要在原生应用中处理",
            Owner = studio.Identity.Key
        };
        studio.Store.Change(s =>
        {
            s.Jobs.Add(recent.Id, recent);
            s.Sent.Add(ask.Id, new("first", ask.Id, ask.Digest, ask.State, ask.Request.Title, now - 46000, ask));
        });
        search.Text = "没有匹配的内容";
        dashboard.ShowNotices();
        Arrange(825, 529);
        var filter = Elements(root).OfType<Button>().Single(b => b.Content is string s && s.StartsWith("通知"));
        var list = Elements(root).OfType<ScrollViewer>().Single(v => System.Windows.Automation.AutomationProperties.GetName(v) == "工作记录列表");
        var first = Elements(list).OfType<Button>().First(b => b.Content is StackPanel);
        Check(Elements(root).OfType<TextBox>().Single().Text == "" && Includes("按本机收到时间排列") &&
            Elements(first).OfType<TextBlock>().Any(b => b.Text == recent.Request.Title) && !Includes("场景 · 初稿预览"),
            "通知入口清除旧搜索，最近结束的长工作排在第一项，不混入独立原生线程");
        Check(filter.ActualHeight > 18 && Pos(filter) < Pos(list) && filter.TranslatePoint(new(filter.ActualWidth, 0), root).X < 825 &&
            list.ViewportHeight > 249, "最小窗口仍能看清通知筛选，保留至少两条结果的空间");
        if (folder != null)
            Ui.Snapshot(root, Path.Combine(folder, "history-notices.png"));
        Check(Includes("收到回执") && Includes(ask.Request.Title) && Includes("本机记录"),
            "通知页区分本机结束、收到回执和离线的待处理快照");
        var received = Sample(108, "done", "色板 · 本机收到的验证") with
        {
            Owner = "second",
            Updated = now - 20000
        };
        studio.Store.Change(s => s.Jobs[received.Id] = received);
        var book = studio.Store.Read(s => s.Sent);
        var origin = studio.Store.Find("first")!;
        var outbox = new HistoryScope(RecordSource.Sent, origin.Id);
        Check(outbox.Include(studio.Identity.Key, origin, ask, book) &&
            !outbox.Include(studio.Identity.Key, studio.Store.Find("second"), ask, book) &&
            !outbox.Include(studio.Identity.Key, origin, ask with
            {
                Digest = "unverified"
            }, book) &&
            !outbox.Include(studio.Identity.Key, origin, ask with
            {
                Owner = ""
            }, book),
            "本机派出核对本机回执、接收电脑、所有者和内容摘要");
        void FilterSource(RecordSource kind, string peer = "")
        {
            dashboard.FilterRecords(kind, peer);
            Arrange(825, 529);
        }
        FilterSource(RecordSource.Sent);
        Check(Includes(ask.Request.Title) && Includes("本机   →   东侧") && Includes("1 条通知") &&
            !Includes(received.Request.Title) && !Includes(recent.Request.Title), "在通知中只查派出记录，保持指定接收电脑和离线状态");
        if (folder != null)
            Ui.Snapshot(root, Path.Combine(folder, "history-sent.png"));
        FilterSource(RecordSource.Received, "second");
        Check(Includes(received.Request.Title) && !Includes(ask.Request.Title) && Includes("   →   本机") &&
            Includes("1 条通知"), "按发起电脑查本机收到的工作，只列对方交给本机的任务");
        if (folder != null)
            Ui.Snapshot(root, Path.Combine(folder, "history-received.png"));
        FilterSource(RecordSource.Received, "first");
        Check(!Includes(received.Request.Title) && !Includes(ask.Request.Title) && Includes("0 条通知"),
            "互换方向时不能把发往另一台的工作当作收件");
        var historyBox = Elements(root).OfType<TextBox>().Single();
        historyBox.Text = "色板";
        Arrange(825, 529);
        Check(Includes("这台电脑派来") && ButtonWith("不限电脑").ActualHeight > 20 &&
            ButtonWith("清除来源和电脑").TranslatePoint(new(0, 0), root).Y < 480, "空记录能按电脑或来源放宽，按钮无需滚动");
        if (folder != null)
            Ui.Snapshot(root, Path.Combine(folder, "history-empty-peer.png"));
        Tap("不限电脑");
        Check(Includes(received.Request.Title) && Includes("1 条通知") && historyBox.Text == "色板" &&
            !Includes(ask.Request.Title), "不限电脑时继续限定本机收件、通知和当前关键词");
        FilterSource(RecordSource.Received, "first");
        Tap("清除来源和电脑");
        Check(Includes(received.Request.Title) && Includes(ask.Request.Title) &&
            Includes("条通知") && historyBox.Text == "色板", "恢复所有来源时保留通知和搜索词");
        historyBox.Clear();
        FilterSource(RecordSource.Native);
        Check(Includes("通知里没有匹配的工作") && Includes("在「全部」中有 3 条记录"), "合成原生活动与工作通知分别统计");
        Tap("全部");
        Check(Includes("3 条记录") && Includes("场景 · 初稿预览") && !Includes(received.Request.Title) && !Includes(ask.Request.Title),
            "直接查看原生工作时保留各端占用，排除派活记录");
        FilterSource(RecordSource.Native, studio.Identity.Key);
        Check(Includes("1 条记录") && !Includes("离线快照"), "只查本机直接开始的原生工作");
        dashboard.ShowNotices();
        Arrange(825, 529);
        Check(Includes(received.Request.Title) && Includes(ask.Request.Title) && Includes(recent.Request.Title),
            "工作通知总入口重置来源与电脑筛选");
        studio.Store.Change(s => { s.Jobs.Remove(recent.Id); s.Sent.Remove(ask.Id); s.Jobs.Remove(received.Id); });
        Tap("全部");
        var endNow = Now;
        string ThreadId() => Guid.NewGuid().ToString();
        var late = new LocalRun(ThreadId(), ThreadId(), endNow - 5040000);
        var finished = new LocalRun(ThreadId(), ThreadId(), endNow - 1200000, endNow - 30000, "completed", endNow - 29000);
        studio.Store.Change(s => s.LocalRuns = [late, finished]);
        var localNotes = studio.Codex.Journal;
        NativeThread[] PollLocal() => localNotes.Read([], true, ids =>
        {
            var data = new System.Text.Json.Nodes.JsonArray();
            foreach (string key in ids)
                data.Add(Obj(new
                {
                    id = key,
                    name = key == late.Thread ? "纸片 · 暖色对照" : "纸片 · 裁切尺寸",
                    cwd = @"D:\测试\灯塔",
                    model = "模型 A",
                    reasoningEffort = "persistent"
                }));
            return Task.FromResult(data);
        }, _ => throw new InvalidOperationException(), (_, _) => Task.FromResult<System.Text.Json.Nodes.JsonObject?>(null), _ => false, _ => false)
            .GetAwaiter().GetResult();
        studio.Codex.Info = code with
        {
            External = PollLocal()
        };
        dashboard.Refresh();
        var localSearch = Elements(root).OfType<TextBox>().Single();
        localSearch.Text = "纸片";
        Arrange(825, 529);
        Check(Includes("结束时间待核对") && Includes("纸片 · 暖色对照") && Includes("纸片 · 裁切尺寸") &&
            Elements(root).OfType<Button>().Count(b => b.Content is "打开原线程") == 2 &&
            Elements(root).OfType<Button>().Count(b => b.Content is "确认已停止") == 1,
            "本机独立原生回合保留原线程入口，只有缺少结束证据的回合可本机核对");
        if (folder != null)
            Ui.Snapshot(root, Path.Combine(folder, "history-native-local.png"));
        LocalRun Older(LocalRun run, string state, int hours)
        {
            var stamp = endNow - hours * 3600000;
            return new(run.Thread, ThreadId(), stamp - 60000, stamp, state, stamp + 12000);
        }
        var older = Older(finished, "failed", 3);
        var oldLate = Older(late, "interrupted", 2);
        studio.Store.Change(s => s.LocalRuns = [late, older, oldLate, finished, Older(late, "completed", 4)]);
        studio.Codex.Info = code with
        {
            External = PollLocal()
        };
        dashboard.Refresh();
        Arrange(825, 529);
        Tap("按线程合并");
        Check(Includes("5 条记录   ·   2 组") && Includes("有 1 轮失败或中断") &&
            Elements(root).OfType<Button>().Count(b => b.Content is "打开原线程") == 2 &&
            Elements(root).OfType<Button>().Count(b => b.Content is "确认已停止") == 1,
            "本机的原生回合按本线程归组，待核对回合仍能打开或单独确认，历史异常不被隐藏");
        Tap("展开此前 2 轮");
        Tap("展开此前 1 轮");
        Check(Includes("已中断") && Includes("失败") &&
            Elements(root).OfType<DockPanel>().Any(p => p.ToolTip?.ToString()?.Contains(older.Turn) == true),
            "展开后可区分每轮起止时间、结果与原回合编号");
        if (folder != null)
            Ui.Snapshot(root, Path.Combine(folder, "history-native-chain.png"));
        localSearch.Text = older.Turn;
        Arrange(825, 529);
        Check(Includes("1 条记录   ·   1 组") && Includes("纸片 · 裁切尺寸") && !Includes("暖色对照") &&
            !Elements(root).OfType<Button>().Any(b => b.Content is string s && s.Contains("此前")),
            "搜索本机原生回合只显示指定项，不展开其他轮次");
        localSearch.Text = "纸片";
        Arrange(825, 529);
        Tap("通知");
        Check(Includes("4 条通知") && Elements(root).OfType<Button>().Count(b => b.Content is "打开原线程") == 4 &&
            !Elements(root).OfType<Button>().Any(b => b.Content is string s && s.Contains("此前")),
            "通知逐回合保留，不受线程合并开关影响");
        Tap("全部");
        Tap("按线程合并");
        studio.Store.Change(s => s.LocalRuns = [late, finished]);
        studio.Codex.Info = code with
        {
            External = PollLocal()
        };
        dashboard.Refresh();
        Arrange(825, 529);
        Tap("通知");
        Check(Includes("纸片 · 裁切尺寸") && !Includes("纸片 · 暖色对照") && Includes("原生回合"),
            "未确认终态的本机原生工作不混到完成通知中");
        localSearch.Text = finished.Turn;
        Arrange(825, 529);
        Check(Includes("纸片 · 裁切尺寸"), "已结束的本机原生记录支持按精确回合号搜索");
        studio.Codex.Info = code with
        {
            LoggedIn = false
        };
        dashboard.Refresh();
        Arrange(825, 529);
        Check(!Includes("纸片 · 裁切尺寸"), "退出当前账号后工作列表不展示本机旧回合名称");
        studio.Store.Change(s => s.LocalRuns = []);
        PollLocal();
        studio.Codex.Info = code;
        localSearch.Text = "";
        Tap("全部");
        var approval = new NativeThread(ThreadId(), "配色试验 · 恢复预览", "模型 A", "xhigh", "等待授权", "动画样片", Now - 226500);
        var held = new NativeThread(ThreadId(), "配色试验 · 晚霞", "模型 B", "persistent", NativeAttention.Unknown, "动画样片", Now - 125000);
        studio.Codex.Info = code with
        {
            External = [held, approval],
            Checked = Now
        };
        dashboard.Refresh();
        localSearch.Text = "配色试验";
        Arrange(825, 529);
        Check(Elements(root).OfType<TextBlock>().Any(t => t.Text.Contains("再决定是否授权") && t.Text.Contains("上次检查")) &&
            Elements(root).OfType<TextBlock>().Any(t => t.Text.Contains("进度未确认")) &&
            BotHead.Activity.Status(studio.Status()) == "等待处理" && Includes("推理 xhigh") && Includes("持续参数"),
            "窄屏原生线程区分明确等待和占用待核对，显示上次检查与推理参数");
        if (folder != null)
            Ui.Snapshot(root, Path.Combine(folder, "history-attention.png"));
        localSearch.Text = "";
        var originalPeer = studio.Remote["first"];
        var otherJob = Sample(781, "done", "同名误导项");
        var earlier = Sample(782, "done", "恢复预览 · 校对第一次") with
        {
            Thread = approval.Id
        };
        studio.Remote["first"] = originalPeer with
        {
            Jobs = [earlier, otherJob with { Reason = approval.Id }, earlier with
            {
                Id = "783",
                Request = earlier.Request with { Client = "antigravity", Title = "同号其它客户端" }
            }],
            Codex = code with
            {
                External = [held, approval]
            }
        };
        Draw(0, 825, 529, "card-native");
        var nativeChoices = Elements(root).OfType<Button>().Where(b =>
            System.Windows.Automation.AutomationProperties.GetName(b).StartsWith("查看原生线程记录")).ToArray();
        Check(nativeChoices.Length == 2 && System.Windows.Automation.AutomationProperties.GetName(nativeChoices[0]).Contains("恢复预览"),
            "总览只给有精确编号的原生线程提供入口，先列明确的授权等待");
        var focus = ThreadFocus.ForCodex("first", approval.Id);
        Check(focus != null && focus.Matches("first", approval.Id.ToUpperInvariant()) && !focus.Matches("second", approval.Id) &&
            !focus.Matches("first", approval.Id, "antigravity") && ThreadFocus.ForCodex("first", Guid.Empty.ToString("D")) == null &&
            ThreadFocus.ForCodex("first", "pending-12345") == null,
            "精确线程必须匹配电脑、客户端和非空有效编号");
        nativeChoices[0].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Arrange(825, 529);
        var within = Elements(root).OfType<TextBox>().Single();
        Check(within.Text == "" && Includes("只看原线程") && Includes("2 条记录") && Includes("校对第一次") &&
            Includes("离线快照") && Includes("时长待核对") && !Includes("同名误导项") && !Includes("同号其它客户端") && !Includes("晚霞") &&
            !Elements(root).OfType<Button>().Any(b => b.Content is "打开原线程"),
            "总览点入只显示所选电脑的这一线程，排除内容引用、其他客户端和本机同号");
        if (folder != null)
            Ui.Snapshot(root, Path.Combine(folder, "history-focused.png"));
        within.Text = "第一次";
        Arrange(825, 529);
        Check(Includes("1 条记录") && Includes("校对第一次"), "原线程内还能按关键词查某轮");
        within.Text = "同名误导";
        Arrange(825, 529);
        Check(Includes("这一线程没有匹配的记录") && !Includes("同名误导项"), "关键词不扩大线程范围");
        Tap("清空关键词");
        Check(Includes("只看原线程") && Includes("2 条记录") && within.Text == "" && !Includes("同名误导项"),
            "空记录清空关键词后仍在同一线程");
        within.Text = "第一次";
        Arrange(825, 529);
        Tap("排队");
        Check(Includes("在「全部」中有 1 条记录") && !Includes("同名误导项"),
            "状态筛选隐藏的记录数只统计所选线程和搜索词");
        if (folder != null)
            Ui.Snapshot(root, Path.Combine(folder, "history-empty-state.png"));
        Tap("切回所有状态");
        Check(Includes("只看原线程") && Includes("1 条记录") && Includes("校对第一次") && within.Text == "第一次",
            "从空记录恢复状态不会扩大到其他线程或清除关键词");
        within.Text = "同名误导";
        Arrange(825, 529);
        Tap("清除线程筛选");
        Check(Includes("同名误导项") && within.Text == "同名误导", "清除线程筛选保留电脑与现有关键词");
        studio.Remote["first"] = originalPeer;
        dashboard.ShowRecords(studio.Identity.Key, approval.Id);
        Arrange(825, 529);
        Check(Includes("1 条记录") && Includes("再决定是否授权") && !Includes("晚霞") &&
            Elements(root).OfType<Button>().Count(b => b.Content is "打开原线程") == 1,
            "从本机原生工作直接定位到唯一原线程");
        studio.Codex.Info = code;
        dashboard.Refresh();
        Arrange(825, 529);
        Check(Includes("暂时没有这条线程的记录") && Includes("本机 Codex，核对当前账号") && !Includes("恢复预览"),
            "精确筛选的本机会话已不可见时，不保留上次的标题或打开按钮");
        dashboard.ShowNotices();
        Arrange(825, 529);
        Check(Elements(root).OfType<Button>().All(b => b.Content is not "清除线程筛选" ||
            b.ActualHeight == 0) &&
            Includes("条通知"), "切到全部工作通知重置原线程筛选");
        studio.Codex.Info = code;
        dashboard.Refresh();
        Tap("全部");
        Draw(2, 825, 529, "settings-narrow");
        Check(Elements(root).OfType<TextBlock>().Any(t => t.Text.StartsWith("本机地址    ")), "窄屏无需打开配对也能查本机地址");
        TextBlock Block(string text) => Elements(root).OfType<TextBlock>().Single(t => t.Text == text);
        double GuideY(string text) => Pos(Block(text));
        double CodexEntryY() => Pos(Elements(root).OfType<Button>().Single(b => System.Windows.Automation.AutomationProperties.GetName(b) == "自检 Codex 入口"));
        Tap("对话入口");
        double toolsY = Pos(ButtonWith("对话入口"));
        Check(toolsY > 60 && GuideY("原生对话入口") > toolsY && GuideY("原生对话入口") < 220 &&
            CodexEntryY() < root.ActualHeight,
            "小窗口直达原生连接和自检入口，无需找滚动条");
        if (folder != null)
            Ui.Snapshot(root, Path.Combine(folder, "settings-entry.png"));
        Tap("偏好与退出");
        Check(Pos(ButtonWith("退出 BotHead")) + ButtonWith("退出 BotHead").ActualHeight <= root.ActualHeight &&
            Pos(ButtonWith("对话入口")) == toolsY && Pos(ButtonWith("退出 BotHead")) > toolsY, "切换到偏好与退出，工具栏位置不变");
        var quiet = Elements(root).OfType<CheckBox>().Single(c => c.Content is "系统通知隐藏工作标题和说明");
        Check(quiet.IsChecked == false && Pos(quiet) > toolsY && Pos(quiet) + quiet.ActualHeight < root.ActualHeight &&
            quiet.ToolTip?.ToString()?.Contains("Ctrl+Shift+N") == true, "窄屏能找到系统通知隐私设置及看板快捷键");
        quiet.IsChecked = true;
        quiet.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
        Arrange(825, 529);
        Check(studio.Store.Read(s => s.PrivateNotices && s.Sound), "系统通知可以隐藏标题和说明，保留独立声音");
        if (folder != null)
            Ui.Snapshot(root, Path.Combine(folder, "settings-notices.png"));
        Tap("项目目录");
        Check(GuideY("项目映射") > toolsY && GuideY("项目映射") < 190, "项目定位后标题仍在快捷入口下方");
        Draw(2, 1295, 796, "settings-wide");
        var original = studio.Codex.Info;
        var editor = Elements(root).OfType<TextBox>().Single();
        editor.Text = "甲机 · 未保存输入";
        studio.Codex.Info = original with
        {
            LoggedIn = false
        };
        dashboard.Refresh();
        Arrange(1295, 796);
        Check(Elements(root).OfType<TextBox>().Single().Text == "甲机 · 未保存输入" && studio.Store.Read(s => s.Alias) == "测试工作室",
            "登录状态变化重绘项目页后保留未保存的电脑名，不修改对外显示");
        studio.Codex.Info = original;
        dashboard.Refresh();
        Arrange(1295, 796);
        var option = Elements(root).OfType<CheckBox>().Single(c => c.Content is "软件渲染界面");
        Check(option.IsChecked == false, "默认沿用系统的界面渲染方式");
        var currentRender = System.Windows.Media.RenderOptions.ProcessRenderMode;
        option.IsChecked = true;
        option.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
        studio.Store.Change(s => s.Sound = false);
        Check(System.Windows.Media.RenderOptions.ProcessRenderMode == System.Windows.Interop.RenderMode.SoftwareOnly &&
            new Store(studio.Store.Root).Read(s => s.SoftwareRendering && !s.Sound && s.PrivateNotices), "软件渲染仅设在当前进程并独立保存，不会被其它偏好覆盖");
        option.IsChecked = false;
        option.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
        Check(!studio.Store.Read(s => s.SoftwareRendering) &&
            System.Windows.Media.RenderOptions.ProcessRenderMode == System.Windows.Interop.RenderMode.Default,
            "本机可恢复使用系统渲染偏好");
        System.Windows.Media.RenderOptions.ProcessRenderMode = currentRender;
        Check(Elements(root).OfType<TextBlock>().Any(t => t.Text == DialogueExamples.Inspect), "原生对话引导默认仅查询状态");
        var dispatch = Elements(root).OfType<Button>().Single(b => b.Content is "派个测试  ▾");
        dispatch.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Arrange(1295, 796);
        Check(Elements(root).OfType<Button>().Any(b => b.Content is "复制示例" && !b.IsEnabled), "没有在线联调机不允许复制派活示例");
        var historyTab = Elements(root).OfType<Button>().Single(b => b.Content is "找记录");
        historyTab.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Arrange(1295, 796);
        Check(Elements(root).OfType<TextBlock>().Any(t => t.Text == DialogueExamples.History), "只读查找派活历史不含重发命令");
        var catalog = studio.Codex.Inventory;
        var folders = Enumerable.Range(1, 8).Select(x => new Project("灯塔" + x,
            Path.Combine(studio.Store.Root, "projects", "海面-" + x), CodexProject: "目录-" + x)).ToArray();
        foreach (var f in folders.Skip(1))
            Directory.CreateDirectory(f.Root);
        studio.Store.Change(s => { foreach (var f in folders) s.Projects.Add(f.Key, f); });
        studio.Codex.Inventory = new(folders.Skip(2).ToArray(), Now);
        dashboard.Refresh();
        Arrange(825, 529);
        Tap("项目目录");
        TextBox FindBox() => Elements(root).OfType<TextBox>().Single(t => System.Windows.Automation.AutomationProperties.GetName(t) == "搜索项目键或本机目录");
        var find = FindBox();
        Check(Includes("Codex 关联有变化") && Includes("目录不存在") && Includes("Codex 匹配") &&
            Includes("9 / 9 项") && ButtonWith("只看待核对").Content is "只看待核对  2" && Pos(find) > toolsY && Pos(find) < 280,
            "多项目显示目录缺失、核心关联有变化和确实匹配三种状态");
        if (folder != null)
            Ui.Snapshot(root, Path.Combine(folder, "settings-projects.png"));
        Tap("只看待核对");
        Check(Includes("2 / 9 项") && GuideY("项目映射") < 190, "只看待核对保留两个项目和搜索位置");
        find.Text = "灯塔 海面-2";
        Arrange(825, 529);
        Check(Includes("1 / 9 项") && ButtonWith("查看全部").Content is "查看全部  1" && Pos(find) < 280,
            "多个搜索词可分别匹配项目键和目录，取消待核对筛选仍保留关键词");
        if (folder != null)
            Ui.Snapshot(root, Path.Combine(folder, "settings-filtered.png"));
        studio.Codex.Inventory = new(folders.Skip(1).ToArray(), Now);
        dashboard.Refresh();
        Arrange(825, 529);
        Check(FindBox().Text == "灯塔 海面-2" && Includes("0 / 9 项") && Includes("当前筛选下没有待核对的项目") &&
            GuideY("项目映射") < 190, "实时清单变更后继续使用原搜索词和筛选方式，更新关联状态");
        Tap("查看全部");
        Check(Includes("1 / 9 项") && !Includes("Codex 关联有变化"), "取消筛选后可看到修复的关联");
        FindBox().Clear();
        Arrange(825, 529);
        Tap("对话入口");
        Arrange(1295, 796);
        Check(GuideY("原生对话入口") > 100 && GuideY("原生对话入口") < root.ActualHeight - 100 &&
            CodexEntryY() < root.ActualHeight, "展开双列后保留先前定位的原生入口");
        Arrange(825, 529);
        var settingsRail = Elements(root).OfType<ScrollViewer>().Single(b => System.Windows.Automation.AutomationProperties.GetName(b) == "项目与连接内容");
        Console.WriteLine($"Settings reflow {GuideY("原生对话入口")} at {settingsRail.VerticalOffset} of {settingsRail.ScrollableHeight}");
        Check(GuideY("原生对话入口") > 100 && GuideY("原生对话入口") < 190, "切回窄窗口仍定位在原生入口");
        settingsRail.ScrollToVerticalOffset(140);
        Arrange(825, 529);
        dashboard.Refresh();
        Arrange(825, 529);
        Check(Math.Abs(settingsRail.VerticalOffset - 140) < 2, "主动离开已定位的位置后滚动不回弹");
        studio.Store.Change(s => { foreach (var f in folders) s.Projects.Remove(f.Key); });
        studio.Codex.Inventory = catalog;
        var samplePeer = studio.Store.Find("first")!;
        long lastConfirm = Now - 600000;
        for (int n = 0; n < 32; n++)
            studio.Trace.Record("first", n == 5 ? -1 : 3 + n, lastConfirm - (31 - n) * 2200 - (n < 6 ? 4940000 : 0));
        var timing = studio.Trace.Read("first");
        Check(timing.Length == ConnectionTrace.Limit && timing.Count(r => !r.Ok) == 1 && timing[0].ResponseMs == 7,
            "每台只保留最近的状态查询，断线有单独标记");
        studio.Store.Note("联调设备连接断开，控制权已释放");
        studio.Store.Note("测试设备 已连接 · 模拟网络");
        studio.Store.Note("已交还本机控制");
        studio.Store.Note("工作编号 TEST-LOG-31 · 原生回合已结束");
        var summary = ConnectionTrace.Snapshot(studio);
        Check(summary.Contains("设备 1") && !summary.Contains(samplePeer.Name) && !summary.Contains(samplePeer.Address) &&
            !summary.Contains("TEST-LOG-31") && !summary.Contains(studio.Identity.Key), "可复制的诊断只给计数，排除地址名称和原始日志");
        Check(EventPanel.Category("已交还本机控制") == 3 && EventPanel.Category("对方连接断开，控制权已释放") == 4 &&
            EventPanel.Category("新的连接") == 1 && EventPanel.Category("已结束") == 2, "优先标出连接或工作异常");
        Draw(3, 826, 529, "events-narrow");
        Check(Elements(root).OfType<TextBlock>().Any(t => t.Text.Contains("上次恢复") && t.Text.Contains("两次确认间隔 1 小时 22 分") &&
            t.ToolTip?.ToString()?.Contains("未采样") == true) && summary.Contains("两次确认间隔 1 小时 22 分"),
            "窄窗口和诊断摘要保留上一次恢复前后的采样间隔，避免冒充网络中断时长");
        Check(Elements(root).OfType<TextBlock>().Any(t => t.Text.Contains("已确认 27 次") && t.Text.Contains("未确认 1 次")), "连接记录用文字显示未确认次数");
        Draw(3, 1295, 796, "events-wide");
        var eventQuery = Elements(root).OfType<TextBox>().Single();
        eventQuery.Text = "TEST-LOG";
        Arrange(1295, 796);
        Check(Elements(root).OfType<TextBlock>().Any(b => b.Text.Contains("TEST-LOG-31")) &&
            !Elements(root).OfType<TextBlock>().Any(b => b.Text.Contains("测试设备 已连接")), "按任务号筛选活动");
        studio.Store.Note("工作编号 TEST-LOG-32 · 已排队");
        dashboard.Refresh();
        Arrange(1295, 796);
        Check(eventQuery.Text == "TEST-LOG" && Elements(root).OfType<TextBlock>().Any(b => b.Text.Contains("TEST-LOG-32")),
            "新增日志不重置查找条件");
        eventQuery.Text = "";
        if (measure != null)
        {
            foreach (var (page, tag) in new[] { (0, "overview"), (1, "history"), (2, "settings"), (3, "events") })
            {
                dashboard.ShowPage(page);
                Arrange(1295, 796);
                measure(tag, () => { dashboard.Refresh(); Arrange(1295, 796); }, 24);
            }
        }
        dashboard.Close();
        EvidenceCases(studio, folder);
        ScopeCases(folder);
        PairViews(folder);
        HandoffCases(folder);
        TrendCases(folder);
    }
}
