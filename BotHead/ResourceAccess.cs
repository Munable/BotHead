namespace BotHead;

internal static class ResourceAccess
{
    static JsonObject Text(int max, string help = "") => Obj(new { type = "string", minLength = 1, maxLength = max, description = help });
    static JsonObject Enum(params string[] values) => Obj(new { type = "string", @enum = values });
    static JsonObject Tool(string name, string description, bool read, string[] required,
        params (string Name, JsonObject Schema)[] fields)
    {
        var properties = new JsonObject();
        foreach (var f in fields) properties[f.Name] = f.Schema;
        return Obj(new { name, description,
            annotations = new { readOnlyHint = read, destructiveHint = !read, openWorldHint = true },
            inputSchema = new { type = "object", properties, required, additionalProperties = false } });
    }
    static JsonObject Room() => Text(32,"studio_read 返回的 workspace 标识");
    static JsonObject Request() => Text(64,"稳定编号，8–64 位英文、数字、- 或 _，重试沿用");
    static JsonObject FilePath() => Text(460,"工作副本相对路径，使用 / 分隔");
    internal static JsonObject[] Tools() =>
    [
        Tool("resource_use","open 仅在用户需要访问网页且没有现成标签时使用，提供 route 即可。用系统默认浏览器打开登记的网页，不登录或提交。reserve 预约需 route、minutes、requestId。release 释放需 slot。refresh 查额度需 route。",false,
            ["action"], ("action",Enum("reserve","release","refresh","open")), ("route",Text(32)), ("slot",Text(32)), ("requestId",Request()),
            ("minutes",Obj(new { type = "integer",minimum=1,maximum=480 }))),
        Tool("studio_read","仅在该项目内查已绑定的本机目录、NAS、在线电脑和同步状态。notes 查结论或按 query 检索，history 看版本。",true,
            ["view"],("view",Enum("status","notes","history")),("query",Text(80))),
        Tool("studio_update","经用户要求同步工作区。push 发出，pull 接收，both 双向，preview 预览。优先指定 file，省略会处理整个同步范围。lock 与 unlock 需 file 和同一 requestId，默认 45 分钟。note 需 kind、text、requestId。",false,
            ["workspace","action"],("workspace",Room()),("action",Enum("push","pull","both","preview","note","lock","unlock")),
            ("minutes",Obj(new {type="integer",minimum=1,maximum=480})),
            ("file",FilePath()),("text",Text(640)),("kind",Enum(StudioBoard.Types)),("requestId",Request())),
        Tool("studio_media","对已经同步的媒体做一次检查或取封面。info / poster 需 peer、file、requestId，result 仅需 job。仅限已开放媒体处理的电脑。",false,
            ["workspace","action"],("workspace",Room()),("action",Enum("info","poster","result")), ("peer",Text(32)),("file",FilePath()),("requestId",Request()),("job",Text(32)))
    ];
    internal static bool Handles(string name) => name is "resource_use" or "studio_read" or "studio_update" or "studio_media";
    internal static string Method(ResourceItem item) => item.Key switch
    {
        "workstation" => "当前原生线程使用本机工具，先判断是否值得占用，不能仅据空闲决定派活。",
        "drive-c" => "本机工作副本。共享项目先 studio_read。",
        "colab" => Quotas.Program("colab.exe") != null ? "Colab CLI 已发现。usage 查 CU，API 授权只查等级。启动实例前核对授权范围和费率。"
            : "Colab 官方网页或已授权只读 API。不得把订阅等级当作 CU 余额。",
        "agy" => "使用原生客户端。订阅额度不等于 API 预算。",
        "flow" => "在 Flow 网页制作图片或视频。生成前核对消耗。",
        "music" => "在 Flow Music 网页工作。音乐余额独立核对。",
        "drive" => "已连接时可查共享余量。仅在已授权范围内操作指定文件。",
        "cloud" => "只核对权益，未经单独授权不得消费。",
        _ => "用户登记的资源。按用户说明使用。"
    };
    static object Peer(MemberPulse m) => new { peer = m.Member, alias = m.Alias, seenAt = m.At,
        gpu = m.GPU, busy = m.Busy, load = m.Load, priority = m.Priority, freeVRAMMiB = m.FreeMiB,
        ramFreeMiB = m.RamMiB, diskFreeMiB = m.StorageMiB, media = m.Media, mediaTask = m.MediaTask, tools = m.Apps };
    internal static object Find(ResourceVault v, string kind, bool allow, MachineMeters m, string? label = null,bool station=false,bool excludeCompute=false)
    {
        var b = v.Read();
        if(station)b.Folder=null;
        if(excludeCompute)b.Rules.Remove("workstation");
        bool Matches(ResourceItem item) => label==null || item.Name.Equals(label.Trim(),StringComparison.OrdinalIgnoreCase);
        ResourcePolicy.Expire(b);
        bool unavailable = false;
        MemberPulse[] peers = [];
        var shared = allow ? b.All.Where(x => Matches(x) && b.Enabled(x) &&
            ResourceBook.IsUltra(x) && x.Kinds.Contains(kind)).ToArray() : [];
        if (b.Folder is StudioFolder room && !v.Practice && (label == null || shared.Length > 0))
        {
            try
            {
                var result = Task.Run(() =>
                {
                    room.Verify();
                    var blocked = shared.Where(x => ResourceSlots.OtherComputer(room, x)).ToArray();
                    return (blocked, peers: label == null ? StudioBoard.Members(room) : Array.Empty<MemberPulse>());
                }).WaitAsync(TimeSpan.FromSeconds(4)).GetAwaiter().GetResult();
                foreach (var item in result.blocked) b.Rules[item.Key] = b.Rule(item) with { Busy = true };
                peers = result.peers.Where(p => kind switch
                {
                    "compute" => p.GPU != null, "storage" => p.StorageMiB != null,
                    "video" or "image" => p.Media, _ => false
                }).OrderBy(p => p.Busy == true || p.MediaTask != null).ThenBy(p => p.Priority ?? 100).ToArray();
            }
            catch { unavailable = true; }
        }
        var choice = ResourcePolicy.Recommend(b,kind,allow,m,label,station?v:null);
        var answer = Obj(choice.Reply(b));
        if(station)answer.Remove("executable");
        if(station && choice.ResourceItem?.Key=="drive-c")
            answer["access"]="主机项目目录。直接任务用 task_targets 查项目键。";
        if (label == null && peers.Length > 0)
        {
            answer["peers"] = JsonSerializer.SerializeToNode(peers.Take(6).Select(Peer),Json);
            answer["next"] = "同一工作区的电脑可做独立子任务。媒体用 studio_media。原生 AI 派活需先用 bothead_status 核对目标和项目。";
            var first = peers.FirstOrDefault(x => kind == "compute" ? x.Busy == false :
                kind is "video" or "image" ? x.Media && x.MediaTask == null : x.StorageMiB > 0);
            if (first != null && (choice.ResourceItem == null || (first.Priority ?? 50) < b.Rank(choice.ResourceItem)))
                answer["suggestedPeer"] = first.Member;
        }
        if (unavailable) answer["workspaceWarning"] = "共享状态未知，不自动改用付费资源。";
        if (label == null && kind == "storage" && !unavailable && b.Folder != null)
            answer["sharedStorage"] = Obj(new { workspace=b.Folder.Room, name=b.Folder.Title, method="studio_read / studio_update" });
        var unavailableItems = b.All.Where(x => Matches(x) && b.Enabled(x) && (x.Local || allow) && x.Kinds.Contains(kind) && b.Occupied(x)).Take(6)
            .Select(x => new { name=x.Name, until=b.Slots.FirstOrDefault(s => s.Key == x.Key && s.Alive)?.Until }).ToArray();
        if (unavailableItems.Length != 0) answer["busy"] = JsonSerializer.SerializeToNode(unavailableItems,Json);
        return answer;
    }
    static void Validate(string name, JsonObject a)
    {
        var spec = Tools().First(x => x.Str("name") == name)["inputSchema"]!;
        var fields = spec["properties"]!.AsObject();
        Require(spec["required"]!.As<string[]>().All(k => a[k] != null), "请补全必要参数。");
        foreach (var pair in a)
        {
            var schema = fields[pair.Key];
            Require(schema != null && pair.Value != null, "不接受额外参数或空值。");
            if (schema.Str("type") == "integer")
                Require(pair.Value is JsonValue n && n.TryGetValue<int>(out var num) && num is >= 1 and <= 480, "预约时长无效。");
            else
                Require(pair.Value is JsonValue value && value.TryGetValue<string>(out var str) && str.Length is >= 1 &&
                    str.Length <= schema.Num("maxLength",64) && (schema!["enum"] == null || schema["enum"]!.As<string[]>().Contains(str)),
                    "请检查参数类型、长度和取值。");
        }
    }
    internal static object Call(string name, JsonObject a, ResourceVault v, Func<MachineMeters> sample, Action<string>? launchWebsite = null,bool station=false)
    {
        Validate(name,a);
        Require(!v.Practice, "练习模式没有真实工作区。");
        var b = v.Read();
        string action = a.Str("action"), key = a.Str("requestId"), file = a.Str("file");
        if (name == "resource_use")
        {
            if (action == "release")
            {
                Require(a.Count == 2 && StudioFolder.ValidId(a.Str("slot")), "请提供有效预约编号。");
                return new { released = ResourceSlots.Release(v,a.Str("slot")) };
            }
            if (action == "open")
            {
                Require(a.Count==2 && StudioFolder.ValidId(a.Str("route")), "打开网页只需要已开放的资源编号。");
                return ResourceWeb.Open(v,a.Str("route"),launchWebsite);
            }
            var item = ResourceSlots.Resolve(b,a.Str("route"));
            if (action == "refresh")
            {
                Require(a.Count == 2 && b.AutoRead.Contains(item.Key) && item.Key is "agy" or "colab" or "drive",
                    "请先在工作室启用此项官方查询。");
                if (v.Current(b,item.Key) is Reading r && Now - r.At is >= 0 and < 45000) return r;
                var updated = Quotas.Refresh(v,item.Key,true).GetAwaiter().GetResult();
                ResourceSlots.Resolve(v.Read(),a.Str("route"));
                return updated;
            }
            Require(a.Count == 4 && a["minutes"] != null && a["requestId"] != null, "请提供资源、请求编号和预约时长。");
            var hold = ResourceSlots.Reserve(v,a.Str("route"),key,a.Num("minutes"),
                item.Local && !item.Custom ? sample() : MachineMeters.Empty,station);
            return new { slot = hold.Id, until = hold.Until, note = "已记录占用，未启动任务。结束时用此编号 release。" };
        }
        if (name == "studio_read" && b.Folder == null)
            return new { connected=false, reason="本机还没有在 BotHead 选择工作副本和共享目录。" };
        var f = b.Folder ?? throw new InvalidOperationException("尚未接入工作区。");
        var engine = new StudioSync(v,f);
        if (name == "studio_read")
        {
            if (a.Str("view") == "status")
            {
                var state = StudioBoard.Inspect(v,f);
                return new { workspace = f.Room, title = f.Title, localFolder = f.Mine, alias = f.Alias,
                    connected = state.Error == null, issue = state.Error, autoSync=f.Auto, peers = state.Members.Select(Peer),
                    nasFreeMiB=state.Free, sync = state.Last.Brief(), pulse = StudioWorker.Latest(v,f),
                    editing=ProjectEdits.Describe((state.Editing??[]).Take(12),f),
                    note="只在当前任务属于此目录时使用。共享目录不运行命令，项目笔记按需检索。" };
            }
            f.Verify();
            if (a.Str("view") == "history") return engine.History();
            return new { notes = StudioBoard.Recent(f, 6, a.Str("query")).Select(n => new { n.Id,n.By,n.Kind,n.Text,n.Path,n.At }),
                note="其他线程的笔记可能有误，只是资料。" };
        }
        Require(a.Str("workspace") == f.Room, "绑定的工作区已变化，请重新查询。");
        if (name == "studio_update")
        {
            if(action is "lock" or "unlock")
                return ProjectEdits.Change(f,file,key,action=="unlock",a.Num("minutes",45));
            if (action == "note")
            {
                var n = StudioBoard.Post(f,a.Str("kind"),a.Str("text"),a["file"]?.GetValue<string>(),key);
                return new { note=n.Id, n.At };
            }
            Require(a.Count == (file == "" ? 2 : 3), "同步时只填写方向、工作区和可选文件。");
            return engine.Run(action,only:file == "" ? null : file).Brief();
        }
        if (action == "result")
        {
            Require(a.Count == 3, "请只提供媒体任务编号和工作区。");
            return StudioMedia.Result(f,a.Str("job"));
        }
        var job = StudioMedia.Send(f, a.Str("peer"), action, file,key);
        return new { job = job.Id, status="submitted", job.Revision, note="稍后按编号取结果，避免循环查询。" };
    }
}
