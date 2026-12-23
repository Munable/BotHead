namespace BotHead;

internal record TakeoverPlan(string Kind, string Message, string JobId = "", string Thread = "", string Turn = "", string Review = "", string ReviewId = "")
{
    public bool Ready => Kind is "ready" or "paused" or "waiting" or "recover";
}
internal sealed partial class Studio
{
    // Only the owner of the actual, still-current turn may request an interrupt.
    // Previewing the desktop has no path to this operation.
    NativeReview ReviewNow() => new(Codex.Info, Agy.Info, Clients.Codex != null, Clients.Antigravity != null);
    TakeoverPlan Plan(Link link)
    {
        lock (gate)
        {
            var plan = InspectPlan(link);
            if (!plan.Ready && plan.Kind != "pause")
                return plan;
            var review = ReviewNow();
            return plan with
            {
                Review = review.Message,
                ReviewId = review.Id
            };
        }
    }
    TakeoverPlan InspectPlan(Link link)
    {
        lock (gate)
        {
            var grant = GrantFor(link.Peer.Id);
            Require(grant is { View: true, Control: true }, "对方未授权接管");
            Require(Network.Get(link.Peer.Id) == link, "连接已变化");
            if (Store.Read(s => s.Reserved))
                return new("blocked", "这台电脑已留给本机使用");
            if (ServiceBusy || Service.Busy)
                return new("blocked", "正在维护，暂时不能接管");
            if (Hub?.Journal.All().Any(x=>x.Occupies && x.Lane=="exclusive")==true)
                return new("blocked", "独占操作尚未结束，暂时只可观看");
            if (Control.Busy)
                return new("blocked", "当前由 " + Control.Owner + " 操作");
            var job = Store.Read(s => s.Jobs.Values.FirstOrDefault(j => j.Busy && j.Request.Exclusive));
            if (job == null)
                return new("ready", "可以接管");
            bool own = job.Owner == link.Peer.Id && grant!.Jobs;
            string title = "「" + job.Request.Title + "」";
            if (job.State == "paused")
                return new("paused", title + " 已暂停", own ? job.Id : "", job.Thread, job.Turn);
            if (job.State == "waiting" && job.Request.Client == "antigravity")
                return new("waiting", title + " 正在等待原生交互。恢复工作时将自动交还。");
            if (job.State == "hold")
            {
                bool stopped = job.Request.Client == "codex" ? !Codex.Owns(job) && !Codex.Info.External.Any(n => n.Id == job.Thread) :
                    !Clients.IsOpen("antigravity") || Agy.Info.Available && !Agy.Info.OtherWork;
                if (stopped)
                    return new("recover", title + " 状态待核对。已保留原线程，不会重发目标。");
            }
            if (job.State != "running" || job.Turn == "" || job.Thread == "")
                return new("blocked", title + " 正在变更或核对状态，请等待原生回执");
            if (job.Request.Mode == "swarm")
                return new("blocked", "无法确认 Swarm 成员是否全部暂停，请先在原生应用检查团队状态");
            if (!own)
                return new("blocked", "独占任务由其他电脑发起，请发起方先暂停该轮工作");
            if (job.Request.Client == "codex" && !Codex.Owns(job))
                return new("blocked", "当前核心已失去回合控制权，请先核对原线程");
            return new("pause", "将中断 " + Ui.AppName(job.Request.Client) + " 的当前回合 " + title + "。已保存的改动保留，正在执行的操作可能未完成。交还后可在同一条会话中继续。", job.Id, job.Thread, job.Turn);
        }
    }
    async Task<TakeoverPlan> Pause(Link link, JsonObject args)
    {
        var plan = Plan(link);
        Require(plan.Kind == "pause" && plan.JobId == args.Str("jobId") && plan.Thread == args.Str("thread") && plan.Turn == args.Str("turn"),
            "原生回合已变化，未执行中断");
        Require(plan.ReviewId == "" || plan.ReviewId == args.Str("reviewId"), "对方的原生工作已变化，未中断独占回合");
        var job = Queue.Get(link.Peer.Id, plan.JobId);
        if (job.Request.Client == "codex")
            await Codex.Pause(job);
        else
            await Agy.Pause(job);
        return Plan(link);
    }
    Job ResumeFor(string owner, string id, string attempt = "")
    {
        Require(Store.Find(owner)?.Grant.Jobs == true, "已撤销接单权限");
        return Queue.Continue(owner, id, attempt);
    }
    // Use the same durable request id on both sides of a handoff. The reply
    // can be lost after the receiver has committed, even before first status.
    static bool SameResume(Job parent, Job next) =>
        parent.Thread != "" && parent.Turn != "" && next.Owner == parent.Owner &&
        next.Request.Parent == parent.Id && next.Thread == parent.Thread && next.PriorTurn == parent.Turn &&
        next.Request.Project == parent.Request.Project && next.Request.Client == parent.Request.Client &&
        next.Id == WorkQueue.RequestId(parent.Owner, next.Request.Key);

    Job PrepareResume(Friend peer, Job parent)
    {
        lock (receiptLock)
        {
            Require(parent.Owner == Identity.Key, "不是这项工作的发起方");
            var old = Store.Read(s => s.Sent.Values.Where(o => o.Peer == peer.Id && o.Snapshot != null)
                .Select(o => o.Snapshot!).FirstOrDefault(j => SameResume(parent, j) && j.State is not ("cancelled" or "rejected")));
            if (old != null)
                return old;
            Require(parent.State == "paused" && parent.Turn != "" && parent.Thread != "", "原生任务已经改变，请先核对暂停回合");
            var request = WorkQueue.Continuation(parent, Id());
            string id = WorkQueue.RequestId(Identity.Key, request.Key);
            var pending = new Job(id, Identity.Key, request, "unknown", "正在核对续作回执，请勿另发要求", Now, Now,
                Thread: parent.Thread, Root: parent.Root, Digest: WorkQueue.Digest(request), PriorTurn: parent.Turn, NativeProject: parent.NativeProject);
            Store.Change(s => s.Sent.Add(id, new(peer.Id, id, pending.Digest, pending.State, request.Title, Now, pending)));
            return pending;
        }
    }
    internal static string ResumeAttempt(Job parent, Job pending)
    {
        string prefix = "continue." + parent.Id + ".";
        string attempt = pending.Request.Key.StartsWith(prefix, StringComparison.Ordinal) ? pending.Request.Key[prefix.Length..] : "";
        Require(SameResume(parent, pending) && Guid.TryParseExact(attempt, "N", out _) &&
            pending.Digest == WorkQueue.Digest(WorkQueue.Continuation(parent, attempt)), "续作与上次请求不一致，请先核对上次回执");
        return attempt;
    }
    public async Task<Job> ResumeJob(Job job, Friend? peer)
    {
        if (peer == null)
            return ResumeFor(job.Owner, job.Id, Id());
        var link = Select(peer.Id);
        var pending = PrepareResume(peer, job);
        if (pending.State != "unknown")
            return pending;
        string attempt = ResumeAttempt(job, pending);
        Job next;
        try
        {
            next = (await link.Call("resumeJob", new
            {
                id = job.Id,
                attempt
            })).As<Job>();
        }
        catch (IOException)
        {
            throw new IOException("续作回执不明，重连后会按原编号核对 · " + pending.Id);
        }
        catch (InvalidOperationException ex)
        {
            if (Store.Read(s => s.Sent.GetValueOrDefault(pending.Id)?.State) == "unknown")
                Remember(peer.Id, pending with
                {
                    State = "rejected",
                    Reason = "对方未接收 · " + Short(ex.Message),
                    Updated = Now
                });
            throw;
        }
        Require(SameResume(job, next), "续作回执与原线程不匹配，已保留待核对");
        if (next.Id == pending.Id)
        {
            Require(next.Digest == pending.Digest, "续作内容不匹配");
            Remember(peer.Id, next);
        }
        else
        {
            // The person at the executing PC may already have resumed this
            // exact paused turn. Resolve only the unsent local placeholder.
            lock (receiptLock)
            {
                Store.Change(s =>
                {
                    if (s.Sent.GetValueOrDefault(pending.Id)?.State == "unknown")
                        s.Sent.Remove(pending.Id);
                    s.Sent.TryAdd(next.Id, new(peer.Id, next.Id, next.Digest, next.State, next.Request.Title, Now, next));
                });
            }
            Remember(peer.Id, next);
        }
        return Store.Read(s => s.Sent.GetValueOrDefault(next.Id)?.Snapshot) ?? next;
    }
}
