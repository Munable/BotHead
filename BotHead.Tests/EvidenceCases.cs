using System.Windows;
using System.Windows.Controls;
using BotHead;
using static BotHead.Util;

internal static partial class Tests
{
    static void EvidenceCases(Studio studio, string? folder)
    {
        var at = Now - 21615000;
        var t = new Ticket("CHECK-51", "light", "灯塔海岸 · 预览晨雾", "核对试拍画面，沿用当前晨雾参数。保持项目内容不变。", Mode: "persistent", Tools: ["render"]);
        var sample = new Job("31EE7FF354DA44C2840077896F1DBB2B", studio.Identity.Key, t, "queued", "另一项独占工作仍在执行", at, at, Root: @"D:\Studio\Light");
        var e = JobEvidence.Read(sample);
        Check(!e.TurnConfirmed && e.Delivery == "received" && e.Mode == "unconfirmed", "排队回执只确认收件");
        var waiting = sample with
        {
            Thread = "原线程",
            Turn = "旧回合",
            Started = at,
            Request = t with
            {
                Parent = "p"
            }
        };
        var value = Obj(Bridge.McpValue("bothead_followup", Obj(new
        {
            target = "试验",
            job = waiting
        })));
        Check(value.Flag("delivered") && !value.Flag("started") && !value["job"]!["evidence"].Flag("turnConfirmed"),
            "原线程和上一轮编号都不代表这一轮已开始");
        var rejected = sample with
        {
            State = "rejected",
            Reason = "对方未接收 · 项目不存在"
        };
        Check(JobEvidence.Read(rejected).Delivery == "declined" && JobEvidence.Read(rejected with
        {
            Reason = "原生项目变化"
        }).Delivery == "received",
            "执行机未接收与收件后的项目校验失败分开");
        Check(JobEvidence.Read(sample with
        {
            State = "unknown"
        }).Delivery == "unknown", "回执不明不推断已送达");
        var working = sample with
        {
            State = "running",
            Reason = "原生回合已启动",
            Started = at + 1000,
            Updated = at + 5000,
            Model = "模型 A",
            NativeMode = "persistent · 核心已确认参数，长时行为待核实",
            Thread = "98d004be-31d0-49cf-97e2-30a75361c61a",
            Turn = "31ffd05f-551f-42c1-8a32-70514c3ff85f",
            NativeProject = "模拟联调项目",
            LastConfirmed = at + 4800
        };
        var done = working with
        {
            State = "done",
            Reason = "原生回合已结束",
            NativeElapsedMs = 21606000,
            Updated = at + 21607000,
            NativeMode = "persistent · 参数已确认，原生回合跨度 6 时 0 分",
            CompletedTools = ["render / preview"]
        };
        Check(JobEvidence.Read(working).Mode == "persistent_parameter" && JobEvidence.Read(done).Mode == "persistent_span",
            "已确认持续参数和原生起止时间严格区分");
        var request = Obj(Bridge.Brief(working));
        Check(request["requestedTools"]?.AsArray().Count == 1 && request["completedTools"]?.AsArray().Count == 0,
            "要求使用的 MCP 与实际工具回执分列");
        var swarm = working with
        {
            Request = t with
            {
                Mode = "swarm",
                Client = "antigravity"
            },
            NativeMode = "已核对命令标签"
        };
        Check(JobEvidence.Read(swarm).Mode == "swarm_unverified" && JobEvidence.Read(swarm with
        {
            SwarmActivity = true
        }).Mode == "swarm_members",
            "Swarm 命令标签不能作为成员活动证据");
        InteractionCases(working);
        var need = done with
        {
            Interaction = "命令执行授权、需要补充信息",
            Reason = "原生回合已结束，有原生请求未处理，请核对结果"
        };
        Check(WorkHistory.InFilter(need, 3) && !WorkHistory.InFilter(need, 4) && WorkHistory.Badge(need, true).Contains("需核对") &&
            !WorkHistory.InFilter(done, 3) && WorkHistory.InFilter(done, 4), "回合结束但交互未批准时列入需处理");
        var changes = new ModelChanges();
        var change = Obj(new
        {
            threadId = working.Thread,
            turnId = working.Turn,
            fromModel = working.Model,
            toModel = "模型 B"
        });
        var early = working with
        {
            State = "sending",
            Turn = ""
        };
        Check(changes.Observe(early, change) == early && changes.Confirm(working with
        {
            Turn = "other"
        }).InitialModel == "",
            "模型变更不套用到同一线程的另一个回合");
        changes.Observe(early, change);
        var rerouted = changes.Confirm(working);
        Check(rerouted.InitialModel == "模型 A" && rerouted.Model == "模型 B" && JobEvidence.Read(rerouted).Review &&
            WorkHistory.Badge(rerouted, true).Contains("模型变化"), "回合确认前到达的模型变化保留到运行态");
        var finished = NativeTurns.Finish(rerouted, Obj(new
        {
            id = working.Turn,
            status = "completed"
        }), false);
        Check(changes.Observe(finished, change) == finished && WorkHistory.InFilter(finished, 3) &&
            !WorkHistory.InFilter(finished, 4) && Obj(Bridge.Brief(finished)).Flag("modelChanged") &&
            finished.InitialModel == "模型 A" && finished.Model == "模型 B", "结束回执不会覆盖模型切换提示");
        var view = Dialogs.JobView(null, studio, working, null);
        var content = (FrameworkElement)view.Window.Content;
        if (content is Panel panel)
            panel.Background = Ui.Brush("Back");
        void Show(Job j, string file, int width = 632, int height = 752)
        {
            view.Navigate(j);
            content.Measure(new(width, height));
            content.Arrange(new Rect(0, 0, width, height));
            content.UpdateLayout();
            if (folder != null)
                Ui.Snapshot(content, Path.Combine(folder, file + ".png"));
        }
        var attached = working with
        {
            Request = working.Request with
            {
                Files = [new("晨雾色卡.png", "", []), new("晨间试拍分镜与光照清单.md", "", []), new("第二机位.mp4", "", [])]
            }
        };
        Show(attached, "detail-references");
        Check(Elements(content).OfType<Button>().Any(b => b.Content is "核对文件") &&
            Elements(content).OfType<TextBlock>().Any(t => t.Text == "晨雾色卡.png"),
            "已送达的参考资料在详情中逐项列出，可按需只读核对");
        var fileProof = new FileCheck(attached.Id, attached.Digest, Now, [new("verified", 24500), new("changed"), new("missing")], "partial");
        var files = ReferencePanel.Draw(attached, fileProof, () => Task.CompletedTask, false);
        files.Measure(new Size(440, 480));
        files.Arrange(new Rect(new Point(), files.DesiredSize));
        files.UpdateLayout();
        if (folder != null)
            Ui.Snapshot(files, Path.Combine(folder, "files-partial.png"));
        Check(new[] { "一致", "已改变", "未找到" }.All(expected => Elements(files).OfType<TextBlock>().Any(t => t.Text == expected)),
            "窄详情按原顺序显示每一份文件是否可用");
        var receipt = NativeCheck.For(working, "verified", "项目、目录、原线程与本轮消息一致。尚无可靠的回合结束时间。", "unconfirmed") with
        {
            CurrentThreadModel = "模型 A",
            CurrentThreadEffort = "persistent",
            TurnTools = new(33, 4, 2, 1, ["命令执行", "文件变更", "lab / inspect"], true, [new("lab / inspect", "error")], 3)
        };
        var checkedPanel = Dialogs.ReceiptProof(receipt);
        checkedPanel.Measure(new Size(410, 600));
        checkedPanel.Arrange(new Rect(new Point(), checkedPanel.DesiredSize));
        checkedPanel.UpdateLayout();
        if (folder != null)
            Ui.Snapshot(checkedPanel, Path.Combine(folder, "native-tools.png"));
        Check(new[] { "部分记录", "命令返回 0", "线程当前设置", "尚无可靠", "返回错误", "次调用需核对" }.All(key =>
            Elements(checkedPanel).OfType<TextBlock>().Any(t => t.Text.Contains(key))) && checkedPanel.ActualHeight < 320,
            "窄详情分清原生回执、已读取的工具和当前线程设置");
        var mismatch = Dialogs.ReceiptProof(receipt with
        {
            Result = "mismatch",
            Note = "项目不一致"
        });
        Check(!Elements(mismatch).OfType<TextBlock>().Any(t => t.Text.Contains("命令返回") || t.Text.Contains("线程当前设置")),
            "原项目不匹配时不展示可能属于其他线程的设置或工具统计");
        Show(working, "detail-active");
        Check(Elements(content).OfType<TextBlock>().Any(v => v.Text == "参数已确认"), "工作详情展示模式证据");
        var issues = done with
        {
            ToolIssues = [new("渲染机 / inspect", "error"), new("Computer Use", "denied"), new("命令执行", "exit", 1)]
        };
        Show(issues, "detail-tool-status", 478, 604);
        Check(new[] { "本轮工具提示", "调用被拒绝", "返回错误", "返回码 1", "已结束 · 需核对" }.All(key =>
            Elements(content).OfType<TextBlock>().Any(t => t.Text == key)) && WorkHistory.InFilter(issues, 3),
            "窄工作详情把回合已结束和工具调用的异常分开，保留退出码");
        Check(!JobEvidence.CheckOutcome(done with
        {
            ToolIssues = [new("命令执行", "exit", 1)]
        }),
            "一次非零返回码单独提示，不代替用户判定工作结果");
        Show(need, "detail-action");
        Check(Elements(content).OfType<TextBlock>().Any(v => v.Text == "请回原生应用处理") &&
            Elements(content).OfType<TextBlock>().Any(v => v.Text.Contains("原线程") && v.Text.Contains("本轮已经结束")) &&
            Elements(content).OfType<TextBlock>().Any(v => v.Text == "命令执行授权、需要补充信息"), "交互类别、已结束状态、回原应用处理单独提示");
        Show(working with
        {
            Interaction = "未代为批准 · item/fileChange/requestApproval",
            Reason = "有原生请求未处理，请核对回合进展"
        }, "detail-request", 478, 562);
        Check(Elements(content).OfType<TextBlock>().Any(v => v.Text == "文件更改授权") &&
            Elements(content).OfType<TextBlock>().Any(v => v.Text.Contains("先不要重新派活")) &&
            !Elements(content).OfType<TextBlock>().Any(v => v.Text.Contains("item/fileChange")), "工作中交互显示可读的请求类型，没有内部事件名");
        Show(finished, "detail-model");
        Check(Elements(content).OfType<TextBlock>().Any(v => v.Text == "执行期间模型发生变化") &&
            Elements(content).OfType<TextBlock>().Any(v => v.Text == "模型 A   →   模型 B"), "详情保留变更前后的模型");
        Show(sample, "detail-queue", 480, 524);
        Check(Elements(content).OfType<TextBlock>().Any(v => v.Text == "等待调度") &&
            !Elements(content).OfType<TextBlock>().Any(v => v.Text == "已确认启动"), "窄屏切到排队回执时移除前轮进度");
        var wait = sample with
        {
            Id = "F1C5D84802544420824A396277A97306",
            BlockedBy = working.Id,
            Request = sample.Request with
            {
                Key = "CHECK-53",
                Title = "先看效果 · 等待预览"
            },
            Reason = "独占任务未结束"
        };
        studio.Store.Change(s => { s.Jobs[working.Id] = working; s.Jobs[wait.Id] = wait; });
        Show(wait, "detail-waiting", 516, 580);
        var jump = Elements(content).OfType<Button>().First(b => System.Windows.Automation.AutomationProperties.GetName(b).StartsWith("查看占用任务 · "));
        jump.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        content.UpdateLayout();
        if (folder != null)
            Ui.Snapshot(content, Path.Combine(folder, "detail-blocker.png"));
        Check(Elements(content).OfType<TextBlock>().Any(t => t.Text == "工作中") &&
            Elements(content).OfType<TextBlock>().Any(t => t.Text == "返回排队记录"),
            "不新开窗口即可查阅占用任务，保留排队记录入口");
        var back = Elements(content).OfType<Button>().First(b => System.Windows.Automation.AutomationProperties.GetName(b) == "返回排队记录");
        studio.Store.Change(s => s.Jobs[wait.Id] = wait with { State = "cancelled", Reason = "已撤回", Updated = Now, BlockedBy = "" });
        back.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        content.UpdateLayout();
        Check(Elements(content).OfType<TextBlock>().Any(t => t.Text == "已撤回") &&
            !Elements(content).OfType<Button>().Any(b => System.Windows.Automation.AutomationProperties.GetName(b).StartsWith("查看占用任务 · ")),
            "查看占用时排队状态发生变化，返回后读取最新记录");
        Size preferred = new(652, 798);
        void Fits(Rect area, Rect small)
        {
            var r = DetailPlacement.Beside(area, small, preferred);
            Check(r.HasValue && area.Contains(r.Value) && !r.Value.IntersectsWith(small) && r.Value.Width >= 504 && r.Value.Height >= 442,
                "置顶小屏旁边的详情不重叠，工作区 " + area + "，小屏 " + small);
        }
        Fits(new(0, 0, 1706, 922), new(629, 284, 448, 354));
        Fits(new(0, 0, 1280, 680), new(814, 300, 448, 354));
        Fits(new(-1536, 50, 1536, 856), new(-1518, 585, 330, 234));
        Fits(new(0, 0, 960, 1080), new(308, 34, 330, 234));
        Check(DetailPlacement.Beside(new(0, 0, 854, 480), new(185, 45, 448, 354), preferred) == null,
            "没有足够空间时不强行把详情挤在小屏旁边");
        view.Window.Close();
        PromptCases(studio, done, folder);
        SharingCases(folder);
        PowerLayout(studio, folder);
        ProofCardChecks(folder);
    }
}
