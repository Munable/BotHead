namespace BotHead;

internal sealed class WriterBusyException() : IOException(WorkQueue.WriterReason);
internal sealed class DeferredBeforeSendException(string reason) : IOException(reason);
internal sealed class WorkQueue
{
    readonly Store store;
    readonly object gate;
    public event Action<Job>? Changed;
    public event Action<Job>? StateChanged;
    public Func<bool> Controlled = () => false;
    public Func<bool> ExternalWork = () => false;
    public Func<string,bool> Authorized = _ => true;
    public Func<string, bool> NativeWriter = _ => false;
    internal const string WriterReason = "原线程仍由 Codex 持有，尚未提交。释放后自动继续，也可以撤回并在原对话中补充";
    readonly Dictionary<string, long> retryAfter = new();
    bool AwaitingWriter(Job job)
    {
        if (job.Request.Client != "codex" || job.Thread == "")
            return false;
        long tick = Environment.TickCount64;
        if (retryAfter.TryGetValue(job.Thread, out var at) && at > tick)
            return true;
        if (NativeWriter(job.Thread))
        {
            retryAfter[job.Thread] = tick + 1800;
            return true;
        }
        retryAfter.Remove(job.Thread);
        return false;
    }
    public Func<Job, Task>? Launch;
    public bool Active => store.Read(s => s.Jobs.Values.Any(j => j.Busy));
    public bool Exclusive => store.Read(s => s.Jobs.Values.Any(j => j.Busy && j.Request.Exclusive));
    public WorkQueue(Store store, object gate)
    {
        this.store = store;
        this.gate = gate;
        foreach (var j in store.Read(s => s.Jobs.Values.Where(j => j.Busy).ToArray()))
        {
            if (j.State == "paused")
                continue;
            if (j.State == "preparing")
                Update(j.Id, j => j with { State = "queued", Reason = "未提交，重新核对项目" });
            else
                Update(j.Id, j => j with { State = "hold", Reason = "上次会话中断，核对原线程，未重复发送" });
        }
    }
    public static string RequestId(string owner, string key) => Hash(Utf(owner + "\n" + key))[..32];
    public static string Digest(Ticket t) => Hash(JsonSerializer.SerializeToUtf8Bytes(t, Json));
    public static Ticket Attach(Ticket t, string[]? files) => ProjectFiles.Attach(t, files);
    public Job Receive(string owner, Ticket t)
    {
        Require(Regex.IsMatch(t.Key, @"^[a-zA-Z0-9._-]{4,100}\z"), "请为该目标使用固定请求编号");
        string id = RequestId(owner, t.Key);
        string digest = Digest(t);
        lock (gate)
        {
            Require(Authorized(owner) && store.Find(owner)?.Grant.Jobs == true, "本机未授权接单");
            if (store.FindJob(id) is Job duplicate)
            {
                Require(digest == duplicate.Digest, "同一请求编号的内容已改变，原任务保持不变");
                return duplicate;
            }
            Require(!store.Read(s => s.Reserved), "目标机已留给自己，未接收新任务");
            Require(t.Project.Length is > 0 and <= 64 && t.Title.Trim().Length is > 0 and <= 80 && t.Goal.Trim().Length is > 0 and <= 12000, "项目、短标题与独立目标为必填项");
            Require(t.Client is "codex" or "antigravity", "客户端不可用");
            Require(t.Mode is "default" or "persistent" or "swarm", "不支持该模式，未发送");
            Require(t.Client != "antigravity" || t.Exclusive, "Antigravity 桌面任务需要独占这台电脑");
            Require(t.Mode == "default" || t.Mode == "persistent" && t.Client == "codex" || t.Mode == "swarm" && t.Client == "antigravity", "客户端与模式不匹配");
            Require(!t.Title.Any(char.IsControl) && !t.Project.Any(char.IsControl) && !t.Goal.Contains('\0'), "目标标题、内容或项目键无效");
            Require(t.Model.Length <= 120 && !t.Model.Any(char.IsControl) && (t.Tools?.Length ?? 0) <= 32 &&
                (t.Tools ?? []).All(x => !string.IsNullOrWhiteSpace(x) && x.Length <= 130 && !x.Any(char.IsControl)), "模型或工具无效");
            string root = store.Read(s => s.Projects.GetValueOrDefault(t.Project)?.Root) ?? throw new InvalidOperationException("目标机尚未关联项目");
            Require(ProjectFiles.LocalPath(root) && Directory.Exists(root), "本机项目路径不存在");
            string thread = "", nativeProject = "";
            Job? paused = null;
            if (t.Parent != "")
            {
                Job p = Get(owner, t.Parent);
                Require(p.Thread != "" && p.Request.Client == t.Client && p.Request.Project == t.Project && p.Root == root, "原线程与本机项目不匹配");
                Require(p.Request.Exclusive == t.Exclusive && p.Request.Mode == t.Mode && p.Request.Model == t.Model &&
                    (p.Request.Tools ?? []).SequenceEqual(t.Tools ?? [], StringComparer.OrdinalIgnoreCase),
                    "追加要求必须保留原线程的模式、模型、工具与整机占用方式");
                thread = p.Thread;
                nativeProject = p.NativeProject;
                if (p.State == "paused")
                {
                    Require(!store.Read(s => s.Jobs.Values.Any(j => !j.Terminal && j.Request.Parent == p.Id && j.PriorTurn == p.Turn)),
                        "原线程已有一条恢复请求，等待开始或撤回后再补充");
                    paused = p;
                }
            }
            ProjectFiles.Deliver(root, id, t.Files);
            var saved = t with
            {
                Files = t.Files?.Select(f => f with { Body = [] }).ToArray()
            };
            var job = new Job(id, owner, saved, "queued", paused == null ? "已送达，等待调度" : "等待返回原线程", Now, Now, Thread: thread, Root: root, Digest: digest, NativeProject: nativeProject, PriorTurn: paused?.Turn ?? "");
            store.Change(s => s.Jobs.Add(job.Id, job));
            store.Note("已收件 " + job.Id + " · " + job.Request.Project);
            Changed?.Invoke(job);
            return job;
        }
    }
    public static string Prompt(Job j) => ProjectFiles.Prompt(j);
    public Job Get(string owner, string id)
    {
        Job? job = store.FindJob(id);
        Require(job != null && job.Owner == owner, "无此任务或未授权");
        return job!;
    }
    public Job Update(string id, Func<Job, Job> edit)
    {
        lock (gate)
        {
            var old = store.FindJob(id) ?? throw new InvalidOperationException("任务不存在");
            var next = edit(old);
            if (next.State != "queued" && next.BlockedBy != "")
                next = next with
                {
                    BlockedBy = ""
                };
            if (old == next)
                return old;
            next = next with
            {
                Updated = Math.Max(Now, old.Updated + 1)
            };
            store.Change(s => s.Jobs[id] = next);
            if (next.State != old.State)
                store.Note($"{id} · {next.Label} · {next.Thread} · {next.Turn}");
            if (next.State != old.State)
                StateChanged?.Invoke(next);
            Changed?.Invoke(next);
            return next;
        }
    }
    // A named exclusive task can coexist with an already running, explicitly
    // background-only Codex turn. No unknown, preparing, or interrupted work
    // is considered safe, and we still accept only one exclusive owner.
    static bool Independent(Job j) => !j.Request.Exclusive && j.Request.Client == "codex" &&
        j.State == "running" && j.Thread != "" && j.Turn != "" && j.Interaction == "";
    bool Conflicting(Job job) => store.Read(s => s.Jobs.Values.Any(other =>
        other.Id != job.Id && other.Busy && !PausedParent(other, job) &&
        (other.Request.Exclusive || job.Thread != "" && other.Thread == job.Thread || job.Request.Exclusive && !Independent(other))));
    internal const string OtherWorkReason = "另有工作或本机线程状态待核对";
    // Project and model checks may be slow. Repeat the checks at the point
    // where a goal will leave the queue, while the machine lock is held.
    public Job RequireReady(Job job, bool draft = false)
    {
        lock (gate)
        {
            var pending = store.FindJob(job.Id);
            Require(pending?.State == "preparing", "任务状态已变化，未提交");
            Require(Authorized(job.Owner) && store.Find(job.Owner)?.Grant.Jobs == true, "已撤销接单权限");
            Require(store.Read(s => s.Projects.TryGetValue(job.Request.Project, out var p) && p.Root == job.Root) && Directory.Exists(job.Root), "项目目录发生变化");
            string? reason = store.Read(s => s.Reserved) ? "已留给本机使用" :
                Controlled() ? "正在接管或维护" :
                Conflicting(job) || job.Request.Exclusive && ExternalWork() ? OtherWorkReason : null;
            if (reason != null)
            {
                if (draft)
                    throw new InvalidOperationException(reason + "。请在 Antigravity 核对未发送的草稿");
                throw new DeferredBeforeSendException(reason);
            }
            return pending!;
        }
    }
    public Job BeginSubmit(Job job, Func<Job, Job> change)
    {
        lock (gate)
        {
            var pending = RequireReady(job, job.Request.Client == "antigravity");
            if (job.PriorTurn == "")
                return Update(job.Id, change);
            var prior = Get(job.Owner, job.Request.Parent);
            Require(PausedParent(prior, job), "原暂停回合已改变，未继续");
            // Resolve the interrupted turn in the same durable transaction as
            // crossing the submission boundary. A withdrawn or rejected queue
            // entry leaves the original visible and resumable.
            long at = Math.Max(Now, Math.Max(pending.Updated, prior.Updated) + 1);
            var next = change(pending) with
            {
                Updated = at
            };
            var closed = prior with
            {
                State = "resolved",
                Reason = "已确认在原线程继续",
                Updated = at
            };
            store.Change(s => { s.Jobs[prior.Id] = closed; s.Jobs[next.Id] = next; });
            store.Note(next.Id + " · 续接 " + prior.Id + " · " + next.Label);
            Changed?.Invoke(closed);
            Changed?.Invoke(next);
            return next;
        }
    }
    static bool PausedParent(Job prior, Job next) => prior.State == "paused" && next.PriorTurn != "" && prior.Id == next.Request.Parent &&
        prior.Turn == next.PriorTurn && prior.Owner == next.Owner && prior.Thread == next.Thread && prior.Request.Client == next.Request.Client;
    public void ResolveManually(string id)
    {
        lock (gate)
        {
            Require(!store.Read(s => s.Jobs.Values.Any(j => !j.Terminal && j.Request.Parent == id && j.PriorTurn != "")), "已有恢复请求，请先撤回或等待提交");
            Update(id, j =>
            {
                Require(j.State is "hold" or "paused", "任务状态已改变，请重新核对");
                return j with
                {
                    State = "resolved",
                    Reason = "本机用户确认已结束"
                };
            });
        }
    }
    internal static Ticket Continuation(Job p, string attempt)
    {
        Require(attempt == "" || Guid.TryParseExact(attempt, "N", out _), "续作凭据无效");
        return p.Request with
        {
            Parent = p.Id,
            Key = "continue." + p.Id + (attempt == "" ? "" : "." + attempt),
            Files = null,
            Goal = "请从这条会话刚才中断的位置继续。先核对已完成的工作，沿用原目标和要求，不要重复已经完成的操作。"
        };
    }
    public Job Continue(string owner, string id, string attempt = "")
    {
        lock (gate)
        {
            var p = Get(owner, id);
            var request = Continuation(p, attempt);
            var pending = store.Read(s => s.Jobs.Values.FirstOrDefault(j => j.Owner == owner && j.Request.Parent == p.Id && j.PriorTurn != "" &&
                j.PriorTurn == p.Turn && j.State is not ("cancelled" or "rejected")));
            if (pending != null)
                return pending;
            var existing = store.FindJob(RequestId(owner, request.Key));
            if (existing != null && existing.Request.Parent == p.Id && existing.PriorTurn == p.Turn)
                return existing;
            Require(p.State == "paused" && p.Thread != "" && p.Turn != "", "没有已核实的暂停回合");
            Require(!Controlled(), "请先交还控制权");
            return Receive(owner, request);
        }
    }
    public Job Withdraw(string owner, string id)
    {
        lock (gate)
        {
            var job = Get(owner, id);
            if (job.State == "cancelled")
                return job;
            Require(job.State == "queued", "已开始核对或执行，无法从队列撤回");
            return Update(id, j => j with { State = "cancelled", Reason = "发起方已撤回" });
        }
    }
    const string ExclusiveReason = "独占任务未结束", SameThreadReason = "原线程尚未结束", FullReason = "并发已满";
    // Only link to a job this sender owns. The ID is a navigational hint,
    // never a reservation or permission to release someone else's work.
    internal static string Blocker(Job candidate, string reason, IEnumerable<Job> others)
    {
        if (candidate.State != "queued" || candidate.Owner == "")
            return "";
        return others.Where(j => j.Id != candidate.Id && j.Owner == candidate.Owner && j.Busy && !PausedParent(j, candidate))
            .Where(j => reason switch
            {
                ExclusiveReason => j.Request.Exclusive,
                SameThreadReason => candidate.Thread != "" && j.Thread == candidate.Thread,
                OtherWorkReason => candidate.Request.Exclusive && !Independent(j),
                FullReason => true,
                _ => false
            }).OrderBy(j => j.Created).ThenBy(j => j.Id, StringComparer.Ordinal).FirstOrDefault()?.Id ?? "";
    }
    public void Tick()
    {
        if (Launch == null)
            return;
        lock (gate)
        {
            var jobs = store.Read(s => s.Jobs.Values.Where(j => !j.Terminal).OrderByDescending(j => j.PriorTurn != "").ThenBy(j => j.Created).ToList());
            var busy = jobs.Where(j => j.Busy).ToList();
            foreach (var job in jobs.Where(j => !j.Busy))
            {
                var blockers = job.PriorTurn == "" ? busy : busy.Where(active => !PausedParent(active, job)).ToList();
                string? reason = store.Read(s => s.Reserved) ? "已留给本机使用" :
                    !Authorized(job.Owner) || store.Find(job.Owner)?.Grant.Jobs != true ? "配对或接单权限已撤销" :
                    Controlled() ? "正在接管或维护" :
                    blockers.Any(j => j.Request.Exclusive) ? ExclusiveReason :
                    job.Thread != "" && blockers.Any(j => j.Thread == job.Thread) ? SameThreadReason :
                    AwaitingWriter(job) ? WriterReason :
                    job.Request.Exclusive && (blockers.Any(j => !Independent(j)) || ExternalWork()) ? OtherWorkReason :
                    blockers.Count >= 3 ? FullReason : null;
                if (reason != null)
                {
                    string blocking = Blocker(job, reason, blockers);
                    Update(job.Id, j => j with { Reason = reason, BlockedBy = blocking });
                    continue;
                }
                var next = Update(job.Id, j => j with { State = "preparing", Reason = "核对项目、客户端和能力" });
                busy.Add(next);
                _ = Task.Run(() => Fire(() => Launch(next), ex => Update(next.Id, j =>
                {
                    if (j.Terminal)
                        return j;
                    if (ex is DeferredBeforeSendException && j.State == "preparing" && j.Turn == "")
                        return j with
                        {
                            State = "queued",
                            Reason = ex.Message
                        };
                    if (ex is WriterBusyException && j.State == "preparing" && j.Thread != "" && j.Turn == "")
                    {
                        retryAfter[j.Thread] = Environment.TickCount64 + 4000;
                        return j with
                        {
                            State = "queued",
                            Reason = WriterReason
                        };
                    }
                    return j with
                    {
                        State = j.State == "preparing" ? "rejected" : "hold",
                        Reason = (j.State == "preparing" ? "未发出 · " : "已尝试发送，请查原线程 · ") + Short(ex.Message, 320)
                    };
                })));
            }
        }
    }
}
