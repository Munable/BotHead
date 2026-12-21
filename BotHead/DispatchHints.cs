namespace BotHead;

// Copy-only suggestions for an existing conversation. The desk has no field
// for the goal, does not read conversations and has no tool that can send it.
internal sealed record DispatchHints(Friend[] Peers, string[] Projects, TargetMatch[] Matches,
    string LocalName, DialogueEvidence.Entry? Entry = null, string Source = "", string Setup = "")
{
    public static DispatchHints Read(Studio studio, MatchSpec spec)
    {
        var peers = studio.ReadPeers();
        var at = Now;
        var (keys, local) = studio.Store.Read(s => (s.Projects.Keys.ToArray(), s.Alias));
        var projects = keys.Concat(peers.Where(p => p.Status.Fresh(at) && p.Status.Last!.Allowed.Jobs)
            .SelectMany(p => p.Status.Last!.Projects));
        var latest = new[] { "codex", "antigravity" }.Select(name => (name, entry: studio.Dialogue.Latest(name)))
            .OrderByDescending(o => o.entry?.At ?? 0).First();
        return new(peers.Select(p => p.Peer).ToArray(), SafeProjects(projects), studio.Candidates(spec, peers, at),
            local, latest.entry, latest.name, EntryHint(studio.Service.Codex, studio.Service.Agy));
    }
    internal static string EntryHint(ClientHealth code, ClientHealth agy)
    {
        bool codex = code.Registration == "current", antigravity = agy.Registration == "current";
        if (codex || antigravity)
            return (codex && antigravity ? "对话入口" : codex ? "Codex" : "Antigravity") + " 已配置，等待对话发来第一次查询。";
        if (code.Registration == "unknown" || agy.Registration == "unknown")
            return "正在检查本机的对话入口。";
        return "请先配置要用的对话入口。";
    }
    public static string[] SafeProjects(IEnumerable<string> projects) => projects
        .Where(s => s.Trim() == s && ProjectReadiness.Example(new(s)) != "")
        .Distinct(StringComparer.Ordinal).OrderBy(s => s != "lab").ThenBy(s => s, StringComparer.CurrentCulture).ToArray();
    public string Display(Friend f) => PeerNames.Label(f, Peers, LocalName);
    internal static string Target(Friend f, Friend[] peers, string local)
    {
        bool name = f.Name.Trim() == f.Name && Regex.IsMatch(f.Name, @"\A[\p{L}\p{Nd} _.-]{1,36}\z")
            && !string.Equals(f.Name, "auto", StringComparison.OrdinalIgnoreCase)
            && !string.Equals(f.Name, local, StringComparison.OrdinalIgnoreCase)
            && peers.Count(p => PeerNames.Matches(p, f.Name)) == 1;
        if (name)
            return "「" + f.Name + "」";
        return Regex.IsMatch(f.Id, @"\A[0-9A-Fa-f]{64}\z") ? "设备 ID 为 " + f.Id + " 的电脑" : "";
    }
    // Scope opt-in to the exact target, connection and wording seen by the user.
    // A reconnect between polls, including one with the same name, resets it.
    internal sealed record QueueOption(string Id, string Alias, string Target, string Session, MatchSpec Spec, string State);
    internal QueueOption? QueueFor(int page, MatchSpec spec, string selected)
    {
        if (page != 1 || selected == "" || !Projects.Contains(spec.Project) || ProjectReadiness.Example(spec) == "")
            return null;
        var chosen = Peers.FirstOrDefault(p => p.Id == selected);
        var match = Matches.FirstOrDefault(m => m.Id == selected);
        if (chosen == null || match is not { Online: true, CanQueue: true } || match.Name != chosen.Name)
            return null;
        var target = Target(chosen, Peers, LocalName);
        return target == "" ? null : new(selected, chosen.Name, target, match.Session, spec, match.State);
    }
    // When there is a named target, losing it can never turn the sentence
    // into an auto-selection, even while the user is in the copy operation.
    internal HintText Compose(int page, MatchSpec spec, string selected, QueueOption? consent = null)
    {
        if (page == 2)
            return new(DialogueExamples.History, "要接着做，可从工作详情复制「补充要求」，带上原任务编号。");
        string query = ProjectReadiness.Example(spec);
        bool hasProject = Projects.Contains(spec.Project) && query != "";
        if (page == 0)
            return new(hasProject ? query : DialogueExamples.Inspect,
            "结果会回到这条对话，不会发出新任务。");
        if (!hasProject)
            return new("", "请先选择要用的项目。项目键有特殊字符时，请直接在原生对话中说明。");
        string name;
        bool queue = false;
        if (selected != "")
        {
            var chosen = Peers.FirstOrDefault(p => p.Id == selected);
            var state = Matches.FirstOrDefault(m => m.Id == selected);
            var offer = QueueFor(page, spec, selected);
            if (offer != null && offer != consent)
                return new("", "如果要先看上一轮效果，请等结果出来后再决定。");
            queue = offer != null;
            if (chosen == null || state == null || state.Name != chosen.Name || !state.Eligible && !queue)
                return new("", "所选电脑现在不可用，已保留你的选择。可以先查状态。");
            name = Target(chosen, Peers, LocalName);
            if (name == "")
                return new("", "无法唯一确认所选电脑，请先核对设备。");
        }
        else
        {
            if (!Matches.Any(m => m.Eligible))
                return new("", Matches.Any(m => m.CanQueue) ? "请在上方选定电脑。只有已确定执行的工作才适合排队。" :
                    "还没有符合条件的空闲电脑。先查状态，或查看项目预检。");
            name = "符合条件的一台空闲电脑";
        }
        var model = Ui.AppName(spec.Client) + " " + Ui.ModeName(spec.Mode) + "模式";
        string what = spec.Project == "lab" ? "只读核对电脑名和项目目录，不改文件，不操作其他应用。" :
            "仅传递目标、限制和必要的参考文件。目标不明确时先问我，暂不发送。";
        string task = spec.Project == "lab" ? "这次联调" : "刚才确认的工作";
        if (queue)
            return new($"请用 BotHead 把{task}只交给{name}，在项目「{spec.Project}」用 {model}执行。整机独占，有冲突就排队，不要改派。{what}请核对送达、排队或启动状态。",
                "还在排队时，可去「工作记录」查看原因或撤回。");
        return new($"请用 BotHead 把{task}交给{name}，在项目「{spec.Project}」用 {model}执行。{what}请核对送达、启动和模式生效情况。",
            spec.Project == "lab" ? "发送后会执行一次只读联调。" : "回到已确认目标的对话发送，对方将开始执行。");
    }
}
internal sealed record HintText(string Sentence, string Note)
{
    internal bool Ready => Sentence != "";
}
