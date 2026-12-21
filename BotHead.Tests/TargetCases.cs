using System.Net;
using System.IO;
using BotHead;
using static BotHead.Util;

internal static partial class Tests
{
    static Device Candidate(string key, string name, string readiness = "linked")
    {
        long now = Now;
        return new(key, name, name, "0.3.1", new(true), ["lab"], false, "", "空闲", [],
            new CodexInfo("x", "已登录", true, [new("pro", ["persistent", "high"], true), new("lite", ["low"], false)],
                ["studio"], [], now), true, true, true, now,
            new AgyInfo("可用", "A", true, false, ["lab"], now), ProjectHints: [new("lab", readiness, true)]);
    }

    static Device WorkingCandidate(Device d) => d with
    {
        State = "占用",
        Codex = d.Codex with { External = [new("run-a", "渲染", "", "", "工作中", "lab", d.At - 2000)] }
    };

    static async Task TargetCases(string root)
    {
        long now = Now;
        var p = new Project("lab", Path.Combine(root, "选择现场"));
        var x = p with
        {
            CodexProject = "p-x"
        };
        var y = p with
        {
            CodexProject = "p-y"
        };
        var other = x with
        {
            Root = Path.Combine(root, "其它现场")
        };
        var cat = new ProjectCatalog([x, y, other], now);
        Check(cat.Match(p, now) == "choice" && cat.Match(x, now) == "linked", "同一目录里有多个项目时必须先选定原生关联");
        Check((cat with
        {
            Rows = [y, other]
        }).Match(x, now) == "changed" && (cat with
        {
            Rows = [other]
        }).Match(p, now) == "new",
            "项目 ID 在其它目录出现不代表原关联仍有效");
        Check((cat with
        {
            Rows = [x, x]
        }).Match(p, now) == "found" && cat.Match(x, now - 1) == "unknown" &&
            cat.Match(x, now + 145001) == "unknown", "唯一目录匹配可用，过期或时钟倒退时等待核对");
        var device = Candidate("art", "美术机");
        var friend = new Friend("art", "美术机", "127.0.0.1", new(), "art");
        var codex = new MatchSpec("lab", "codex", "persistent", "", ["Studio"]);
        var agy = new MatchSpec("lab", "antigravity", "swarm", "A");
        TargetMatch Match(Device d, MatchSpec? spec = null) => TargetMatch.Evaluate(friend, d, true, spec ?? codex);
        Check(Match(device).Eligible && !Match(device with
        {
            Id = "other"
        }).Eligible &&
            !TargetMatch.Evaluate(friend, device, false, codex).Eligible, "选机需要同一台电脑在本次连接上的状态");
        Check(new[] { "choice", "changed", "unknown" }.All(k => !Match(Candidate("art", "美术", k)).Eligible) &&
            !Match(device with
            {
                Projects = []
            }).Eligible && !Match(device with
            {
                ProjectHints = []
            }).Eligible, "关联需要人处理时不自动选机");
        Check(Match(device with
        {
            ProjectHints = null
        }).ProjectStatus == "legacy" &&
            Match(device with
            {
                ProjectHints = null
            }).Priority > Match(Candidate("art", "美术", "new")).Priority,
            "旧版协议只用项目键预检，优先有原生目录核对的执行机");
        Check(!Match(device, codex with
        {
            Model = "lite"
        }).Eligible && !Match(device, codex with
        {
            Model = "other"
        }).Eligible &&
            Match(device, codex with
            {
                Mode = "default",
                Model = "lite"
            }).Eligible, "指定模型与模式同时核对，不退回默认模型");
        var many = Match(device with
        {
            Reserved = true,
            Allowed = new()
        }, codex with
        {
            Tools = ["unknown", "UNKNOWN"]
        });
        Check(!many.Eligible && many.Reasons.Length == 3 && many.Reasons.Last().EndsWith("unknown"), "同时说明接单权限、自用和缺少的 MCP，去掉重名工具");
        Check(!Match(device with
        {
            Codex = device.Codex with
            {
                Checked = device.At - 75001
            }
        }).Eligible &&
            !Match(device with
            {
                Codex = device.Codex with
                {
                    External = [new("a", "渲染", "", "", "待核对", "lab", 0)]
                }
            }).Eligible &&
            !Match(device with
            {
                Controller = "接手机"
            }).Eligible, "原生状态过期、占用矛盾或接管时均不自动选机");
        var working = WorkingCandidate(device);
        var queued = device with
        {
            State = "排队",
            Jobs = [new("job", "owner", new("key1", "lab", "试运行", "只读核对"), "queued", "等待", now, now)]
        };
        Check(!Match(working).Eligible && Match(working).CanQueue && Match(working, agy).CanQueue &&
            !Match(queued).Eligible && Match(queued).CanQueue && !Match(device).CanQueue &&
            !TargetMatch.Evaluate(friend, working, false, codex).CanQueue, "只允许对已确认有工作或排队的在线机器明确指定排队");
        Check(new[]
        {
            working with { Reserved = true }, working with { Allowed = new() }, working with { Controller = "接管" },
            working with { ProjectHints = null }, working with { Projects = [] }, working with { State = "维护中" },
            working with { ProjectHints = [new("lab", "choice", true)] }, working with { State = "排队" },
            device with { State = "占用" }, queued with { State = "占用" }
        }.All(d => !Match(d).CanQueue) && !Match(working, codex with { Project = "" }).CanQueue &&
            !Match(working, codex with { Tools = ["unknown"] }).CanQueue &&
            !Match(working, agy with { Model = "other" }).CanQueue, "状态矛盾、旧版项目、权限、维护、工具或模型异常时不建议排队");
        Check(Match(device, agy).Eligible && !Match(device, agy with
        {
            Model = "other"
        }).Eligible &&
            !Match(device, agy with
            {
                Tools = ["studio"]
            }).Eligible &&
            !Match(device with
            {
                ProjectHints = [new("lab", "linked", false)]
            }, agy).Eligible, "Antigravity 预检分别处理桌面模型、项目关联和无法预检的工具");
        Check(!Match(device with
        {
            AgyWindow = false,
            AntigravityInfo = device.AntigravityInfo! with
            {
                Available = false
            }
        }, agy).Eligible,
            "已安装但关闭的 Antigravity 留给用户明确指定");
        var cold = device with
        {
            AgyWindow = false,
            AntigravityInfo = device.AntigravityInfo! with
            {
                Available = false
            }
        };
        var future = cold with
        {
            AntigravityInfo = cold.AntigravityInfo! with
            {
                Checked = cold.At + 1
            }
        };
        Check(Match(cold, agy).Reasons.Any(r => r.StartsWith("应用未打开")) && Match(future, agy).Reasons.Contains("Antigravity 状态待核对") &&
            !Match(future, agy).Reasons.Any(r => r.StartsWith("应用未打开")),
            "核对时间晚于设备快照时只提示待核对，和真实冷启动条件分开");
        int invalid = 0;
        foreach (var args in new[] { Obj(new { client = "codex", mode = "swarm" }), Obj(new { tools = new[] { "\n" } }), Obj(new { client = "other" }), Obj(new { project = "bad\rkey" }) })
        {
            try
            {
                MatchSpec.Parse(args);
            }
            catch (InvalidOperationException) { invalid++; }
        }
        Check(invalid == 4 && MatchSpec.Parse(new()) == null, "预检拒绝无效参数，兼容无参数状态查询");

        int a = Free(), b = Free();
        while (b == a)
            b = Free();
        using var sender = new Studio(Path.Combine(root, "targets"), Free());
        using var left = new Studio(Path.Combine(root, "art"), a);
        using var right = new Studio(Path.Combine(root, "design"), b);
        var preferred = new[] { left.Identity.Key, right.Identity.Key }.Max(StringComparer.Ordinal)!;
        int submits = 0, rename = 0, work = 0;
        void Setup(Studio remote)
        {
            remote.Network.PairMode(true);
            remote.Network.Confirm = _ => Task.FromResult<Access?>(new(true));
            var handler = remote.Network.Handle;
            string id = remote.Identity.Key;
            remote.Network.Handle = async (link, op, data) =>
            {
                if (op == "status")
                {
                    var device = Candidate(id, id == preferred ? "已关联" : "新目录", id == preferred ? "linked" : "new");
                    if (Volatile.Read(ref work) > 0 && id == preferred)
                        device = WorkingCandidate(device);
                    if (Volatile.Read(ref rename) > 0 && id == preferred)
                        return device with
                        {
                            Name = "北边的工作站",
                            MachineName = Machine
                        };
                    return device;
                }
                if (op == "submit")
                    Interlocked.Increment(ref submits);
                return await handler(link, op, data);
            };
            remote.Network.Start();
        }
        Setup(left);
        Setup(right);
        await Task.Delay(160);
        sender.Network.Confirm = _ => Task.FromResult<Access?>(new(true));
        await sender.Network.Join(IPAddress.Loopback, left.Identity.Key, true, a);
        await sender.Network.Join(IPAddress.Loopback, right.Identity.Key, true, b);
        await Until(() => sender.IsFresh(left.Identity.Key) && sender.IsFresh(right.Identity.Key));
        var bridge = new Bridge(sender);
        const string status = "bothead_status";
        async Task<System.Text.Json.Nodes.JsonObject> Query(object arg) => Obj(Bridge.McpValue(status, Obj(await bridge.Call(status, Obj(arg)))));
        var report = await Query(codex);
        var selection = report["selection"]!;
        Check(selection.Str("automatic") == preferred && selection["targets"]!.AsArray().Count == 2 &&
            selection["targets"]![0].Flag("eligible") && sender.Select("auto", "lab", "codex", "persistent", "", ["studio"]).Peer.Id == preferred,
            "两路 TLS 上的状态预检与实际选机顺序相同，已关联优先于新建目录");
        Check(!report.ToJsonString().Contains(root.Split(Path.DirectorySeparatorChar).Last()) &&
            (await Query(new
            {
            }))["selection"] == null && (await Query(new
            {
                mode = "persistent"
            }))["selection"]?["automatic"] == null,
            "不泄露目录，未指定项目时不承诺具体执行机");
        var missing = (await Query(new
        {
            project = "lab",
            tools = new[] { "missing" }
        }))["selection"]!;
        Check(missing["automatic"] == null && missing["targets"]!.AsArray().All(t => !t.Flag("eligible") && t!["reasons"]!.AsArray().Count > 0) &&
            submits == 0, "候选都缺少所需工具时给出原因，所有预检均不派活");
        var sameLink = sender.Network.Get(preferred)!;
        Volatile.Write(ref work, 1);
        await Until(() => sender.Candidates(codex).Any(m => m.Id == preferred && m.CanQueue), 7000);
        var waiting = (await Query(codex))["selection"]!;
        var busyRow = waiting["targets"]!.AsArray().Single(t => t.Str("id") == preferred)!;
        Check(busyRow.Flag("canQueue") && !busyRow.Flag("eligible") && busyRow["session"] == null &&
            !waiting.ToJsonString().Contains(sameLink.Session) && !string.IsNullOrEmpty(waiting.Str("automatic")) &&
            waiting.Str("automatic") != preferred && sender.Select("auto", "lab").Peer.Id == waiting.Str("automatic") &&
            sender.Select(preferred) == sameLink && submits == 0, "真实双连接状态区分可排队和可自动选择，隐藏连接标识，预检零发送");
        var before = sender.Store.Find(preferred)!;
        sender.Network.RefreshAlias(sameLink, Candidate("different", "甲") with
        {
            MachineName = Machine
        });
        sender.Network.RefreshAlias(sameLink, Candidate(preferred, "乙") with
        {
            MachineName = Machine,
            Controller = "有人接管"
        });
        sender.Network.RefreshAlias(sameLink, Candidate(preferred, "丙") with
        {
            MachineName = "wrong-machine"
        });
        sender.Network.RefreshAlias(sameLink, Candidate(preferred, "非法\n名称") with
        {
            MachineName = Machine
        });
        Check(sender.Store.Find(preferred) == before, "控制中、身份不符、名称异常或系统名不符时不更新显示名");
        Volatile.Write(ref rename, 1);
        await Until(() => sender.Store.Find(preferred)?.Name == "北边的工作站", 7000);
        Check(sender.Select("北边的工作站") == sameLink && sender.IsFresh(preferred) &&
            sender.Store.Find(preferred) == before with
            {
                Name = "北边的工作站"
            } && new Store(sender.Store.Root).Find(preferred)?.Name == "北边的工作站",
            "同一 TLS 连接同步新名称并持久化，不影响原地址、授权和选机");
        await sender.Network.Join(IPAddress.Loopback, preferred, false, left.Identity.Key == preferred ? a : b);
        Check(sender.Select("北边的工作站") == sameLink && sender.Store.Find(preferred) == sameLink.Peer &&
            sender.Store.Find(preferred)!.Name == "北边的工作站", "重复的连接携带旧名称时正式连接与配对记录仍同步");
        var named = sender.Store.Find(preferred)!;
        var inactive = sender.Store.Read(s => s.Friends.Values.Single(p => p.Id != preferred));
        sender.Network.Get(inactive.Id)!.Dispose();
        await Until(() => sender.Network.Get(inactive.Id) == null);
        sender.Store.Change(s => s.Friends[inactive.Id] = inactive with { Name = named.Name });
        Check(Denied(() => sender.Select(named.Name)) && Denied(() => ReceiptSearch.Query(sender, Obj(new { machine = named.Name }))) &&
            sender.Select(named.Id.ToLowerInvariant()) == sameLink && submits == 0,
            "重名时即使只有一台在线也不按名称投递，必须按完整身份核对");
        sender.Store.Change(s => s.Friends[inactive.Id] = inactive with { MachineName = named.Name });
        Check(Denied(() => sender.Select(named.Name)) && sender.Select(named.Id) == sameLink,
            "另一台的系统名与自定义名称相同也保持歧义");
        Friend one = named with
        {
            Name = "灯塔美术",
            Id = "ABCDE1A"
        }, two = one with
        {
            Id = "ABCDE2B"
        };
        Check(PeerNames.Label(one, [one, two], "local") == "ABCDE1 · 灯塔美术" &&
            PeerNames.Label(two, [one, two], "local") == "ABCDE2 · 灯塔美术" &&
            PeerNames.Label(one, [one], "local") == one.Name &&
            PeerNames.Label(one, [one], "灯塔美术") == "ABCD · 灯塔美术",
            "设备同名时用可辨别的身份前缀，前四位相同时继续区分");
        Check(PeerNames.ShortName("DESKTOP-138X-A631", 10) == "DESKT…A631" &&
            PeerNames.ShortName("东侧美术机", 7) == "东侧美术机" &&
            PeerNames.ShortName("甲乙丙丁戊己庚辛壬癸", 7) == "甲乙丙…辛壬癸", "窄栏缩略名称保留开头与结尾");
    }
}
