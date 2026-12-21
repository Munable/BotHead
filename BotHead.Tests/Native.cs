using BotHead;
using System.Drawing;
using System.Text.Json.Nodes;
using static BotHead.Util;

internal static partial class Tests
{
    static void Native()
    {
        AnswerCases();
        const string root = @"C:\BotHead-Lab";
        Project a = new("同名", @"C:\BotHead", CodexProject: "first");
        Project b = new("同名", root, CodexProject: "second");
        var c = b with
        {
            CodexProject = "third"
        };
        Check(NativeProjects.Match([a, b], root) == "second", "目录在列表第二位时不选第一个项目");
        Check(NativeProjects.Match([b, a], root) == "second", "匹配与原生项目顺序无关");
        Check(NativeProjects.Match([a], root) == "", "父目录或共同前缀不算命中");
        Check(NativeProjects.Match([a, b], @"\\?\c:\bothead-lab\") == "second", "规范化盘符、大小写和末尾分隔符");
        Check(NativeProjects.Match([a, b, b], root) == "second", "相同的原生编号只计一次");
        Check(Denied(() => NativeProjects.Match([b, c], root)) && NativeProjects.Match([b, c], root, "third") == "third", "多个项目共享目录时必须按既有绑定消歧");
        Check(Denied(() => NativeProjects.Match([a, b], root, "first")), "原生编号与根目录必须同时匹配");
        var response = Obj(new
        {
            id = "proj",
            name = "设计",
            roots = new[] { new { path = @"C:\Other" }, new { path = root } }
        });
        Check(NativeProjects.Match(NativeProjects.Parse(response), root) == "proj", "原生项目含多个工作目录时逐个验证");
        var tid = Guid.NewGuid().ToString();
        var thread = Obj(new
        {
            id = tid,
            projectId = "proj",
            cwd = root
        });
        NativeProjects.Confirm(thread, tid, "proj", root);
        Check(Denied(() => NativeProjects.Confirm(thread, tid, "other", root)) && Denied(() => NativeProjects.Confirm(thread, tid, "proj", a.Root)) &&
            Denied(() => NativeProjects.Confirm(thread, Guid.NewGuid().ToString(), "proj", root)), "打开后的线程、项目、执行目录三者不符即停止");
        Check(Screen.OutputSize(800, new(3840, 2160)) == new Size(800, 450) && Screen.OutputSize(320, new(200, 100)) == new Size(200, 100), "4K 等比缩小，小图不放大");
        Check(Screen.OutputSize(2650, new(2160, 3840)) == new Size(900, 1600) && Denied(() => Screen.OutputSize(300, new(0, 600))), "竖屏按高度限制，拒绝无效画幅");
        var page = Obj(new
        {
            data = new object[]{
            new{turnId="other",item=new{type="agentMessage",phase="final_answer",text="其他回合"}},
            new{turnId="turn",item=new{type="agentMessage",phase="commentary",text="中间说明"}},
            new{turnId="turn",item=new{type="commandExecution",text="工具输出"}},
            new{turnId="turn",item=new{type="agentMessage",phase="final_answer",text="目标回合原文"}}}
        });
        Check(NativeTurns.Answer(page, "turn") == "目标回合原文" && NativeTurns.Answer(page, "absent") == "", "只采信指定回合的最终答复");
        var evidence = Obj(new
        {
            type = "mcpToolCall",
            server = "node_repl",
            tool = "js",
            status = "completed"
        });
        Check(NativeTurns.Evidence(evidence) == "node_repl / js", "记录真实成功的原生工具事件");
        evidence["status"] = "failed";
        Check(NativeTurns.Evidence(evidence) == "" && NativeTurns.Evidence(Obj(new
        {
            type = "computerUse",
            status = "started"
        })) == "", "失败或仅启动的调用不算已执行");
        var job = new Job("id", "actor", new("abcd", "lab", "title", "goal"), "running", "", Now, Now, tid, "turn");
        ToolEventCases(job);
        var once = NativeTurns.Observed(job, "命令执行", 10000);
        Check(once == NativeTurns.Observed(once, "命令执行", 10050) && NativeTurns.Observed(once, "命令执行", 50000).LastConfirmed == 50000, "合并高频证据，持续更新核对时间");
        string msgId = Id().ToUpperInvariant();
        var message = Obj(new
        {
            type = "userMessage",
            clientId = new Guid(msgId).ToString()
        });
        var target = Obj(new
        {
            data = new[] { new { turnId = "one", item = message } }
        });
        Check(NativeReceipts.Contains(target, "one", msgId) && !NativeReceipts.Contains(target, "two", msgId) &&
            !NativeReceipts.Contains(target, "one", Id()), "丢失回执只按指定消息与指定回合恢复");
        Check(!NativeReceipts.Matches(Obj(new
        {
            type = "agentMessage",
            clientId = msgId
        }), msgId) &&
            !NativeReceipts.Matches(Obj(new
            {
                type = "userMessage",
                id = msgId
            }), msgId), "不能用答复、内容或普通条目编号替代原生客户消息编号");
        var missing = job with
        {
            State = "hold",
            Turn = ""
        };
        var tracked = job with
        {
            Id = msgId,
            Thread = tid,
            Turn = "one",
            Started = 125000,
            NativeProject = "project",
            Root = @"D:\Lab"
        };
        var withoutEnd = Obj(new
        {
            id = "one",
            status = "interrupted",
            startedAt = 125L
        });
        var interrupted = NativeCheck.FromCodex(tracked, withoutEnd, target);
        Check(interrupted.Verified && interrupted.IsFor(tracked) && interrupted.ObservedState == "unconfirmed" && interrupted.SpanMs == null,
            "只读核对匹配消息，但独立读取的中断缺少结束时间时不证明已停止");
        var endedTurn = Obj(new
        {
            id = "one",
            status = "completed",
            startedAt = 125L,
            completedAt = 21744L
        });
        var pausedTurn = tracked with
        {
            State = "paused"
        };
        var halted = Obj(new
        {
            id = "one",
            status = "interrupted",
            startedAt = 125L,
            completedAt = 130L
        });
        var approval = PauseProof.FromCodex(pausedTurn, halted, target);
        PauseProof.RequireMatch(pausedTurn, approval);
        Check(approval.Verified && approval.SpanMs == 5000, "存在真实中断时间和本轮派活消息，允许在原暂停位置继续");
        Check(!PauseProof.FromCodex(pausedTurn, withoutEnd, target).Verified &&
            !PauseProof.FromCodex(pausedTurn, endedTurn, target).Verified &&
            !PauseProof.FromCodex(pausedTurn, halted, null).Verified &&
            !PauseProof.FromCodex(pausedTurn with
            {
                Id = Id()
            }, halted, target).Verified,
            "独立读取疑似中断、已完成、消息缺失或来自别的任务时均不续作");
        var newer = PauseProof.FromCodex(pausedTurn, Obj(new
        {
            id = "two",
            status = "interrupted",
            completedAt = 320L
        }), target);
        Check(newer.Result == "advanced" && Denied(() => PauseProof.RequireMatch(pausedTurn, newer)) &&
            Denied(() => PauseProof.RequireMatch(pausedTurn with { Turn = "two" }, approval)),
            "接管时在原生客户端另启回合后不能重用旧的中断回执");
        var finishedCheck = NativeCheck.FromCodex(tracked, endedTurn, target);
        Check(finishedCheck.Verified && finishedCheck.ObservedState == "completed" && finishedCheck.SpanMs == 21619000L &&
            !NativeCheck.FromCodex(tracked with
            {
                Id = Id()
            }, endedTurn, target).Verified, "原生跨度只归属于同一轮和同一投递编号");
        var legacy = tracked with
        {
            State = "done",
            Request = tracked.Request with
            {
                Mode = "persistent"
            },
            NativeMode = "persistent · 核心已确认参数，长时行为待核实"
        };
        var projected = finishedCheck.Displayed(legacy);
        Check(projected.NativeElapsedMs == 21619000 && projected.NativeMode.Contains("6 时 0 分 19 秒") &&
            legacy.NativeElapsedMs == null && legacy.NativeMode.Contains("待核实") && JobEvidence.Read(projected).Mode == "persistent_span",
            "原生核对为旧版持续回执显示精确跨度，保留历史原件");
        Check(interrupted.Displayed(legacy) == legacy && (finishedCheck with
        {
            Turn = "other"
        }).Displayed(legacy) == legacy &&
            (finishedCheck with
            {
                SpanMs = -1
            }).Displayed(legacy) == legacy && (finishedCheck with
            {
                Result = "partial"
            }).Displayed(legacy) == legacy &&
            finishedCheck.Displayed(tracked) == tracked && finishedCheck.Displayed(projected) == projected,
            "进行中、消息不符、时长异常与证据不足时不补写时长，不覆盖已存时间");
        var unset = finishedCheck.Displayed(legacy with
        {
            NativeMode = "未核实"
        });
        Check(unset.NativeElapsedMs == 21619000 && JobEvidence.Read(unset).Mode == "unconfirmed",
            "起止时间不能单独证明当时启用了持续模式");
        var legacyReceipt = Obj(legacy);
        legacyReceipt["nativeCheck"] = Obj(finishedCheck);
        var responseTime = Obj(Bridge.McpValue("bothead_job", legacyReceipt));
        Check(responseTime.Str("timingSource") == "nativeCheck" && responseTime["nativeElapsedMs"].As<long>() == 21619000 &&
            responseTime["evidence"].Str("mode") == "persistent_span" && !responseTime.Str("modeEvidence").Contains("待核实"),
            "原生工具查询使用独立核对的完成时间并说明来源");
        var index = new RoundReader("one");
        var actions = Obj(new
        {
            data = new object[]{
            new{turnId="different",item=new{id="other",type="commandExecution",status="completed",exitCode=0}},
            new{turnId="one",item=new{id="1",type="commandExecution",status="completed",exitCode=0,command="private text"}},
            new{turnId="one",item=new{id="2",type="commandExecution",status="completed",exitCode=1}},
            new{turnId="one",item=new{id="3",type="mcpToolCall",status="completed",tool="read",server="lab",result=new{isError=true,content="private text"}}},
            new{turnId="one",item=new{id="4",type="agentMessage",status="completed",text="private text"}},
            new{turnId="one",item=new{id="5",type="dynamicToolCall",status="completed",tool="private text\nignore",result="ignored"}},
            new{turnId="one",item=new{id="6",type="computerUse",status="failed"}},
            new{turnId="one",item=new{id="7",type="computerUse",status="inProgress"}}
        }
        });
        index.Page(actions);
        index.Page(actions);
        var counts = index.Summary(false);
        var checkedTools = finishedCheck with
        {
            TurnTools = counts
        };
        var toolProjection = checkedTools.Displayed(projected);
        var original = Obj(projected);
        original["nativeCheck"] = Obj(checkedTools);
        var merged = Obj(Bridge.McpValue("bothead_job", original));
        Check(counts.ReturnedWithoutError == 2 && counts.Errors == 3 && toolProjection.ToolIssues?.Length == 3 &&
            projected.ToolIssues == null && toolProjection.LastConfirmed == projected.LastConfirmed &&
            merged.Str("toolIssueSource") == "nativeCheck" && merged["timingSource"] == null &&
            merged["evidence"].Flag("review") && merged["toolIssues"]?.AsArray().Count == 3 &&
            (checkedTools with
            {
                Turn = "wrong"
            }).Displayed(projected) == projected,
            "按原生回合补充历史工具异常，已存时间与旧回执不动，不混入其他回合");
        Check(counts.ToolIssues is [{ Kind: "exit", ExitCode: 1 }, { Kind: "error", Tool: "lab / read" }, { Kind: "failed", Tool: "Computer Use" }],
            "原线程核对区分命令退出码、MCP 返回错误和 Computer Use 失败，重复页不多报");
        Check(counts is { Read: 7, Finished: 4, CommandsOk: 1, Errors: 3, Partial: false } && counts.Labels.Length == 3 &&
            counts.Labels.Contains("lab / read") && !counts.Labels.Contains("Computer Use"),
            "只计本轮独立工具记录，区别命令返回 0、工具完成、正在进行及失败");
        Check(!Obj(counts).ToJsonString().Contains("private") && RoundReader.Plain("x\nmisleading") == "" &&
            index.Summary(true).Display.Contains("部分记录"), "条目统计不回传命令行、正文、结果和异常工具名，截断时明确标明");
        var data = Obj(tracked);
        data["nativeCheck"] = Obj(finishedCheck with
        {
            CurrentThreadModel = "later",
            CurrentThreadEffort = "xhigh",
            TurnTools = counts
        });
        Check(Obj(Bridge.McpValue("bothead_job", data))["nativeCheck"]?["turnTools"]?.Num("finished") == 4 && tracked.Model != "later",
            "MCP 当前线程设置与原任务模型、已结束工具数据分开");
        var view = Obj(Bridge.McpValue("bothead_job", data));
        Check(view["nativeCheck"]!.Str("result") == "verified" && view["nativeCheck"]?["spanMs"]?.GetValue<long>() == 21619000L &&
            !view.ToJsonString().Contains(tracked.Root) && view["request"] == null, "查询工具可返回核对证据，不回传目标、路径或对话体");
        data["turn"] = "two";
        Check(Denied(() => Bridge.McpValue("bothead_job", data)), "工具拒绝显示其他回合的核对结果");
        var recovered = NativeReceipts.Confirm(missing, "one", 125000);
        Check(recovered.Turn == "one" && recovered.Started == 125000 && recovered.State == "hold" &&
            NativeReceipts.Confirm(recovered, "two", 130000) == recovered, "回执缺失时只补证据，不替换已有回合，不擅自解除占用");
        Check(NativeReceipts.Confirm(missing with
        {
            State = "resolved"
        }, "one", 135000).Turn == "" &&
            NativeReceipts.Started(Obj(new
            {
                startedAt = -100
            })) == 0, "已人工处理的回合不会被迟到的回执改写");
        var finish = Obj(new
        {
            id = "turn",
            status = "interrupted"
        });
        var unresolved = job with
        {
            State = "hold",
            Reason = "原生回合待核对"
        };
        foreach (var ending in new[] { "interrupted", "completed", "failed" })
        {
            finish["status"] = ending;
            Check(NativeTurns.Finish(unresolved, finish, true) == unresolved,
                "独立读取有 " + ending + " 但无原生结束时间时保留占用");
        }
        finish["status"] = "interrupted";
        finish["startedAt"] = 1750000000L;
        finish["completedAt"] = 1749999999L;
        Check(NativeTurns.Finish(unresolved, finish, true) == unresolved, "结束时间倒退不清除占用");
        finish["completedAt"] = 1750021621L;
        var paused = NativeTurns.Finish(job with
        {
            State = "pausing"
        }, finish, false);
        Check(paused.State == "paused" && NativeTurns.Finish(paused, finish, false) == paused, "迟到的第二份回执不能把暂停改成失败");
        var longTurn = NativeTurns.Finish(job with
        {
            Request = job.Request with
            {
                Mode = "persistent"
            },
            NativeMode = "persistent · 核心已确认参数，长时行为待核实"
        }, finish, true);
        Check(longTurn.NativeElapsedMs == 21621000 && longTurn.NativeMode.Contains("回合跨度 6 时 0 分") &&
            WorkHistory.Elapsed(longTurn, false) == "原生回合 6 时 0 分", "原生首尾时间可核实才报告回合跨度，离线不累加");
        Check(NativeTurns.Finish(job, Obj(new { id = "turn", status = "completed" }), false) is { State: "done", NativeElapsedMs: null },
            "核心直接发来的完成事件可结束回合，缺少时长不制造模式证据");
        Check(NativeTurns.Finish(job, finish, true).State == "paused" && NativeTurns.Finish(job with
        {
            Turn = "changed"
        }, finish, true).State == "running", "恢复时只认原回合的中断");
        Check(AntigravityDesktop.SameDraft("swarm 目标", "目标", true, true) &&
              !AntigravityDesktop.SameDraft("swarm 目标", "目标", false, true) &&
              !AntigravityDesktop.SameDraft("/swarm 目标", "目标", false, true), "要求 Swarm 时禁止仅凭文本或斜杠发送");
        Check(!AntigravityDesktop.SameDraft("目标", "目标", true, false) &&
              !AntigravityDesktop.SameDraft("swarm 其他任务", "目标", true, true), "普通模式拒绝未知标签，禁止覆盖其他目标");
        Check(AntigravityDesktop.HasMarker("swarm 【BH-1】目标", "【BH-1】") && !AntigravityDesktop.HasMarker("回答包含【BH-1】", "【BH-1】"), "原生 Swarm 消息和普通消息均须位于本轮起始位置");
        string[] labels = ["Copy", "Fork Conversation", "Good response", "Bad response"];
        var content = "原文\nCopy";
        string[] compact = ["Copy", "Good response", "Bad response"];
        var shortTail = string.Join("\n", compact);
        var repeated = content + "\n" + shortTail;
        Check(AntigravityDesktop.WithoutActions(content + "\r\n" + string.Join("\r\n", labels), labels, content) == content,
            "四个按钮在答复区域内且控件起点符合时只移除操作栏");
        Check(AntigravityDesktop.WithoutActions(repeated, compact, content) == content &&
            AntigravityDesktop.WithoutActions(repeated + "\n" + shortTail, compact, repeated) == repeated,
            "无分叉按钮的三项操作栏按控件位置核对，正文末尾的同名文字逐行保留");
        Check(AntigravityDesktop.WithoutActions(content, labels, "原文") == content &&
            AntigravityDesktop.WithoutActions(content, [], null) == content &&
            AntigravityDesktop.WithoutActions(repeated, compact, null) == repeated &&
            AntigravityDesktop.WithoutActions(repeated, compact, repeated) == repeated &&
            AntigravityDesktop.WithoutActions(repeated, compact, "原文") == repeated,
            "无控件范围或位置不符时不按字面删除结尾");
        Check(AntigravityDesktop.WithoutActions(repeated, labels, content) == repeated &&
            AntigravityDesktop.WithoutActions(repeated, ["Good response", "Bad response"], content + "\nCopy") == repeated &&
            AntigravityDesktop.WithoutActions(repeated + "!", compact, content) == repeated + "!",
            "操作栏缺项或按钮内容不完整时保留原答复区域");
        var swarm = job with
        {
            Id = Id(),
            Request = job.Request with
            {
                Client = "antigravity",
                Mode = "swarm"
            }
        };
        var observed = new AntigravityDesktop.View(tid, "project", "model", "answered", true, false, true, false, false, "");
        var desktop = tracked with
        {
            Request = tracked.Request with
            {
                Client = "antigravity"
            },
            Turn = Antigravity.Marker(tracked)
        };
        var stoppedDesktop = desktop with
        {
            State = "paused"
        };
        var stoppedView = observed with
        {
            State = "stopped"
        };
        Check(PauseProof.FromDesktop(stoppedDesktop, stoppedView).Verified &&
            !PauseProof.FromDesktop(stoppedDesktop, stoppedView with
            {
                Busy = true
            }).Verified &&
            !PauseProof.FromDesktop(stoppedDesktop, stoppedView with
            {
                HasPrompt = false
            }).Verified &&
            !PauseProof.FromDesktop(stoppedDesktop, observed).Verified,
            "Antigravity 只有原会话最新消息仍为该中断且未运行才可续作");
        Check(NativeCheck.FromDesktop(desktop, observed).Verified &&
            !NativeCheck.FromDesktop(desktop, observed with
            {
                ProjectId = "other"
            }).Verified &&
            !NativeCheck.FromDesktop(desktop, observed with
            {
                HasPrompt = false
            }).Verified &&
            !NativeCheck.FromDesktop(desktop, observed with
            {
                Linked = false
            }).Verified,
            "Antigravity 只在可见的原项目、原线程、消息标记全匹配时确认");
        var unknown = Antigravity.Progress(swarm, observed, "done", "reply");
        Check(unknown.State == "hold" && !unknown.SwarmActivity, "只有协调者答复不可证明 Swarm 已协作");
        var workers = Antigravity.Progress(swarm, observed with
        {
            Board = true,
            Members = true,
            Busy = true
        }, "done", "reply");
        Check(workers.SwarmActivity && workers.State == "hold", "仍有成员工作时保留独占");
        Check(Antigravity.Progress(workers, observed, "done", "reply").State == "done", "有成员证据并停止执行后完成");
        finish["status"] = "unknown";
        Check(NativeTurns.Finish(job, finish, true).State == "hold", "未识别状态保留占用");
    }
}
