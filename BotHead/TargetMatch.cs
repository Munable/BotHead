namespace BotHead;

// This snapshot is for selection. The executor still resolves and verifies
// the project and the native client at the point of use.
internal sealed record ProjectCatalog(Project[] Rows, long Observed)
{
    internal string Match(Project project, long at)
    {
        if (Observed <= 0 || at - Observed is < 0 or > 145000)
            return "unknown";
        var matches = Rows.Where(row => row.CodexProject != "" && NativeProjects.Same(row.Root, project.Root))
            .Select(p => p.CodexProject).Distinct().ToArray();
        if (project.CodexProject != "")
            return matches.Contains(project.CodexProject) ? "linked" : "changed";
        return matches.Length switch
        {
            0 => "new",
            1 => "found",
            _ => "choice"
        };
    }
    internal ProjectHint Describe(Project p, long at) => new(p.Key, Match(p, at), p.AgyProject != "");
}
internal sealed record ProjectHint(string Key, string Codex, bool AntigravityLinked)
{
    internal static string Describe(string value) => value switch
    {
        "linked" => "目录与原生项目匹配",
        "found" => "目录可匹配唯一项目",
        "new" => "首次执行时核对并创建项目",
        "choice" => "同一目录有多个 Codex 项目，请在执行机选择",
        "changed" => "原 Codex 项目已不匹配，请在执行机重新核对",
        "absent" => "执行机缺少此项目键或目录",
        "legacy" => "对方版本未提供原生项目预检",
        "unspecified" => "未限制项目，执行前需核对项目键",
        "bound" => "已关联，发送前核对原生桌面",
        "unbound" => "尚未关联 Antigravity 项目",
        _ => "原生项目清单待核对"
    };
}

internal sealed record MatchSpec(string Project, string Client = "codex", string Mode = "default", string Model = "", string[]? Tools = null)
{
    internal static MatchSpec? Parse(JsonObject args)
    {
        string project = args.Str("project");
        if (project == "" && !new[] { "model", "mode", "tools", "client" }.Any(k => args[k] != null))
            return null;
        var spec = new MatchSpec(project, args.Str("client", "codex"), args.Str("mode", "default"), args.Str("model"), args["tools"]?.As<string[]>());
        Require(project.Length <= 64 && !project.Any(char.IsControl) && spec.Model.Length <= 120 && !spec.Model.Any(char.IsControl) &&
            (spec.Tools?.Length ?? 0) <= 32 && (spec.Tools ?? []).All(t => !string.IsNullOrWhiteSpace(t) && t.Length <= 130 && !t.Any(char.IsControl)),
            "请核对项目键、模型和工具名");
        Require(spec.Client is "codex" or "antigravity" &&
            (spec.Mode == "default" || spec.Client == "codex" && spec.Mode == "persistent" || spec.Client == "antigravity" && spec.Mode == "swarm"),
            "该客户端不支持指定模式");
        return spec;
    }
}

internal sealed record TargetMatch(string Id, string Name, bool Online, string State, string ProjectStatus, string ProjectDetail, string[] Reasons, string Model = "", long Confirmed = 0)
{
    public bool Eligible => Online && Reasons.Length == 0;
    // An advisory for named requests only. The receiving queue still checks
    // permissions, the project, other work and the native client again.
    public bool CanQueue { get; private init; }
    [JsonIgnore] internal string Session { get; init; } = "";
    [JsonIgnore] internal int Priority => ProjectStatus switch { "linked" or "bound" => 0, "found" => 1, "new" => 2, _ => 3 };
    internal static TargetMatch Evaluate(Friend peer, Device? d, bool fresh, MatchSpec request)
    {
        TargetMatch NotReady(string why) => new(peer.Id, peer.Name, false, "离线", "unknown", "重新连接后核对", [why]);
        if (!fresh || d == null || d.Id != peer.Id)
            return NotReady("尚无当前连接上的有效状态");
        var reasons = new List<string>();
        var status = Activity.Status(d);
        var activity = Activity.Read(d);
        bool busy = d.State switch
        {
            "占用" => activity.Occupied > 0,
            "排队" => activity.Occupied == 0 && activity.Queued > 0,
            _ => false
        };
        if (!d.Allowed.Jobs)
            reasons.Add("对方未授权接单");
        if (d.Reserved)
            reasons.Add("已留给本机用户");
        else if (d.Controller != "")
            reasons.Add("正在由用户接管");
        else if (d.State == "空闲" && (activity.Occupied > 0 || activity.Queued > 0))
            reasons.Add("占用与线程不一致，请等待状态刷新");
        else if (d.State != "空闲")
            reasons.Add(busy ? "已有工作，不参与自动选择" : status + "，暂不自动选择");
        var hint = d.ProjectHints?.FirstOrDefault(h => h.Key == request.Project);
        bool present = d.Projects.Contains(request.Project);
        string check = "absent", availableModel = "";
        if (request.Client == "codex")
        {
            var code = d.Codex;
            if (present)
                check = hint?.Codex ?? (d.ProjectHints == null ? "legacy" : "unknown");
            if (request.Project == "")
                check = "unspecified";
            if (check is not ("linked" or "found" or "new" or "legacy" or "unspecified"))
                reasons.Add(ProjectHint.Describe(check));
            if (request.Mode is not ("default" or "persistent"))
                reasons.Add("Codex 模式不匹配");
            if (Availability.Unknown(code, d.At))
                reasons.Add("Codex 状态待核对");
            else if (!code.LoggedIn)
                reasons.Add("Codex 未安装或未登录");
            else
            {
                var model = code.Models.FirstOrDefault(m => request.Model == "" ? m.Default : m.Name == request.Model);
                availableModel = model?.Name ?? "";
                if (model == null)
                    reasons.Add(request.Model == "" ? "无法确认默认模型" : "未列出指定模型");
                else if (request.Mode == "persistent" && !model.Efforts.Contains("persistent"))
                    reasons.Add("当前模型未列出持续模式");
                if (request.Tools is { Length: > 0 })
                {
                    var missing = request.Tools.Where(t => !code.Tools.Contains(t, StringComparer.OrdinalIgnoreCase)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
                    if (missing.Length > 0)
                        reasons.Add("尚未列出所需工具    " + string.Join("、", missing));
                }
            }
        }
        else if (request.Client == "antigravity")
        {
            var ag = d.AntigravityInfo;
            if (present)
                check = ag?.Projects.Contains(request.Project) == true && hint?.AntigravityLinked != false ? "bound" : "unbound";
            if (request.Project == "")
                check = "unspecified";
            if (check is not ("bound" or "unspecified"))
                reasons.Add(ProjectHint.Describe(check));
            if (!d.Agy)
                reasons.Add("未安装 Antigravity");
            else if (ag == null || Availability.Unknown(ag, d.At))
                reasons.Add("Antigravity 状态待核对");
            else if (!ag.Available)
                reasons.Add(!d.AgyWindow ? "应用未打开，明确指定后可尝试启动并核对登录" : ag.Status);
            else if (request.Model != "" && !string.Equals(request.Model, ag.Model, StringComparison.OrdinalIgnoreCase))
                reasons.Add("桌面当前模型不匹配");
            if (ag is { Available: true } && !Availability.Unknown(ag, d.At))
                availableModel = ag.Model;
            if (request.Mode is not ("default" or "swarm"))
                reasons.Add("Antigravity 模式不匹配");
            if (request.Tools is { Length: > 0 })
                reasons.Add("无法预先确认 Antigravity 工具，未自动选择");
        }
        else
            reasons.Add("尚不支持该客户端");
        return new(peer.Id, peer.Name, true, status, check, ProjectHint.Describe(check), reasons.ToArray(), availableModel)
        {
            CanQueue = busy && reasons.Count == 1 && d.Allowed.Jobs && !d.Reserved && d.Controller == "" &&
                request.Project != "" && present && hint != null && check is "linked" or "found" or "new" or "bound"
        };
    }
}
