namespace BotHead;

internal record Device(string Id, string Name, string MachineName, string Build, Access Allowed,
    string[] Projects, bool Reserved, string Controller, string State, Job[] Jobs,
    CodexInfo Codex, bool CodexWindow, bool Agy, bool AgyWindow, long At, AgyInfo? AntigravityInfo = null, MaintenanceView? ClientsInfo = null, bool SharingPaused = false, long ViewRevision = 0, ProjectHint[]? ProjectHints = null, StatusBatch? Batch = null, StationOffer? Station = null);
internal sealed partial class Studio : IDisposable
{
    public readonly Store Store;
    internal readonly LocalPreviews Previews;
    internal readonly WorkPower Power;
    public readonly Identity Identity;
    public readonly Network Network;
    public readonly WorkQueue Queue;
    public readonly Control Control;
    public readonly Codex Codex;
    public readonly Antigravity Agy;
    public readonly Maintenance Service;
    public readonly DialogueEvidence Dialogue = new();
    public readonly ConnectionTrace Trace = new();
    public readonly ConcurrentDictionary<string, Device> Remote = new();
    public readonly ConcurrentDictionary<string, long> Seen = new();
    readonly ConcurrentDictionary<string, Pictures> captures = new();
    readonly ConcurrentDictionary<string, string> observed = new();
    readonly ConcurrentDictionary<string, (string Session, long After)> retries = new();
    public bool IsFresh(string id) => Observation(id).Fresh(Now);
    readonly CancellationTokenSource stop = new();
    readonly object gate = new();
    public event Action<Job>? Ended;
    public event Action<Job>? Notice;
    void Announce(Job job)
    {
        if (!WorkNotice.Visible(job))
            return;
        if (job.Terminal)
            Ended?.Invoke(job);
        Notice?.Invoke(job);
    }
    public event Action? Updated;
    public Func<Task>? StopRequested;
    public Action? ShowRequested;
    internal Action? OpenStation;
    public Func<string, Task>? ShowController;
    internal readonly Station? Hub;
    public Studio(string root, int? loopbackPort = null, IDesktop? testInput = null, bool? fixedHost = null, int? lanPort = null)
    {
        Store = new(root);
        Previews = new(Store);
        Identity = new(root);
        Network = new(Store, Identity, loopbackPort ?? lanPort ?? Port, loopbackPort.HasValue);
        foreach (var (key, last) in Store.Read(s => s.LastKnown.ToArray()))
        {
            if (Store.Find(key) == null || last.Last.Id != key)
                continue;
            Remote[key] = last.Last;
            Seen[key] = last.Seen;
        }
        Queue = new(Store, gate);
        Require(testInput == null || loopbackPort.HasValue, "测试输入只能用于本地回环");
        Control = new(testInput ?? new WindowsInput(), gate);
#if BOTHEAD_LAB
        Control.TestGuard = e =>
        {
            if (Lab.FixtureRequired)
                Require(Lab.Surface != null, "缺少测试窗口，已停止输入");
            Lab.Surface?.Guard(e);
        };
#endif
        Control.Changed += who => Store.Note(who == "" ? "已交还本机控制" : "正在由 " + who + " 接管");
        Control.Released += (session, token, reason) =>
        {
            var link = Network.Online.FirstOrDefault(l => l.Session == session);
            if (link != null)
                _ = Task.Run(() => Fire(() => link.Call("controlEnded", new { token, reason }, 2), _ => { }));
        };
        Codex = new(Store, Queue);
        Agy = new(Store, Queue);
        if (fixedHost ?? !loopbackPort.HasValue)
            Hub = new Station(this,gate,stop.Token);
        Power = new(Store, () => Hub?.Occupied==true || Store.Read(s => WorkPower.Working(s.Jobs.Values, Codex.Info, Agy.Info, Now)));
        Service = new(this, gate);
        Codex.Launched = Agy.Launched = Service.WatchOpened;
        Queue.Launch = Run;
        Queue.NativeWriter = Codex.WriterHeld;
        Queue.Controlled = () => Control.Busy || ServiceBusy || Service.Busy || Hub?.NativeBlocked==true;
        Queue.Authorized = id => Hub == null || Hub.NativeFrom(id);
        Queue.ExternalWork = () =>
        {
            var code = Codex.Info;
            var ag = Agy.Info;
            return Availability.OtherWork(code, ag) || Availability.Pending(code, ag, Clients.Codex != null, Clients.Antigravity != null, Now);
        };
        Queue.StateChanged += Announce;
        Queue.Changed += job =>
        {
            if (job.Request.Exclusive && job.State == "running" && Control.Busy)
                Control.Release();
            Updated?.Invoke();
        };
        if(Hub!=null) Network.BeforeForget=Hub.Detach;
        Network.Handle = Handle;
        Network.Closed += link =>
        {
            lock (observationLock)
                observed.TryRemove(new KeyValuePair<string, string>(link.Peer.Id, link.Session));
            if (Store.Find(link.Peer.Id) == null)
                Trace.Forget(link.Peer.Id);
            else if (Network.Get(link.Peer.Id) == null)
                Trace.Record(link.Peer.Id, -1);
            Control.Release(link.Session);
            LiveFrames.Clear(link);
            watchers.TryRemove(link.Session, out _);
            if (captures.TryRemove(link.Session, out var feed))
                feed.Dispose();
            Updated?.Invoke();
        };
        Network.Opened += link => _ = Task.Run(() => Observe(link));
    }
    // Direct-only workers have no reason to start a Codex background
    // connection, inspect an AI window or watch native conversation locks.
    // Existing native work continues to be reconciled after a permission change.
    internal bool NeedsNative => Hub==null || !Hub.ResourceMode && (Hub.Plan.Native || Hub.Plan.Permissions.Control)
        || Store.Read(s=>s.Jobs.Values.Any(j=>!j.Terminal));
    public void Start(bool outbound = false)
    {
        Store.Note($"BotHead {Util.Version} · {Machine} · {Identity.Key[..10]}");
        Network.Start(outbound);
        if(Hub?.ResourceMode==true)Hub.RefreshPrograms();
        else _ = Task.Run(() => Service.Refresh());
        _ = Task.Run(() => Fire(async () =>
        {
            while (!stop.IsCancellationRequested)
            {
                if(!NeedsNative)
                {
                    await Task.Delay(2400,stop.Token);
                    continue;
                }
                await Agy.Refresh();
                await Task.Delay(Agy.Info.Available ? 4000 : 8500, stop.Token);
            }
        }, _ => { }));
        _ = Task.Run(() => Fire(async () =>
        {
            while (!stop.IsCancellationRequested)
            {
                if(!NeedsNative)
                {
                    await Task.Delay(2400,stop.Token);
                    continue;
                }
                using var wake = new WriterWake();
                long inventory = 0;
                while(!stop.IsCancellationRequested && NeedsNative)
                {
                    long now = Environment.TickCount64;
                    bool full = now >= inventory;
                    if (full)inventory = now + 60000;
                    await Codex.Refresh(full);
                    await wake.Next(stop.Token);
                }
                if(!stop.IsCancellationRequested && !NeedsNative)await Codex.Idle();
            }
        }, _ => { }));
        StartQueues();
    }

    // Also used by the isolated local trial. Independent of any window,
    // native AI thread, MCP client or foreground UI timer.
    internal void StartQueues()
    {
        _ = Task.Run(() => Fire(async () =>
        {
            while (!stop.IsCancellationRequested)
            {
                Control.Expire();
                foreach (var feed in captures.Values)
                    feed.Cleanup();
                try
                {
                    if (!Network.Sleeping)
                    {
                        if(Hub?.ResourceMode!=true){Service.Tick();Queue.Tick();}
                        Hub?.Tick();
                    }
                }
                catch (Exception ex) { Store.Note("队列暂停 · " + Short(ex.Message)); }
                await Task.Delay(300, stop.Token);
            }
        }, _ => { }));
    }
    long viewRevision;
    public Access GrantFor(string key)
    {
        return Store.Read(s =>
        {
            var grant = s.Friends.GetValueOrDefault(key)?.Grant ?? throw new InvalidOperationException("设备已解除配对");
            if(Hub!=null) grant=Hub.Effective(key,grant);
            return s.SharingPaused ? grant with
            {
                View = false,
                Control = false
            } : grant;
        });
    }
    public void SetReserved(bool reserved)
    {
        if (reserved)
            Control.StopAccepting("对方已留给本机，已收回控制");
        lock (gate)
        {
            if (Store.Read(s => s.Reserved) == reserved)
                return;
            Store.Change(s => s.Reserved = reserved);
            if (reserved)
                Control.Release();
        }
        Store.Note(reserved ? "本机已留给自己，暂停接单和调度" : "本机已恢复接单");
        Updated?.Invoke();
    }
    public void PauseSharing(bool paused)
    {
        if (paused)
            Control.StopAccepting("对方已暂停共享，已收回控制");
        Link[] peers;
        long revision;
        lock (gate)
        {
            if (Store.Read(s => s.SharingPaused) == paused)
                return;
            Store.Change(s => s.SharingPaused = paused);
            revision = ++viewRevision;
            peers = Network.Online;
            if (paused)
            {
                Control.Release();
                watchers.Clear();
                foreach (var p in peers)
                {
                    p.Preview.Reset();
                    if (captures.TryRemove(p.Session, out var feed))
                        feed.Dispose();
                }
            }
        }
        if (paused)
            foreach (var p in peers)
                _ = Fire(() => p.Call("viewStopped", new { revision }, 3), _ => { });
        Store.Note(paused ? "本机已暂停画面共享，控制权已收回" : "已恢复按配对权限共享，默认仅观看");
        Updated?.Invoke();
    }
    readonly object receiptLock = new();
    void Remember(string id, Job job)
    {
        lock (receiptLock)
        {
            var old = Store.Read(s => s.Sent.GetValueOrDefault(job.Id));
            if (old == null || old.Peer != id || job.Owner != Identity.Key || old.Digest != job.Digest ||
                old.Snapshot != null && old.Snapshot.Request.Key != job.Request?.Key)
                return;
            if (old.Snapshot is Job prior && prior.State != "unknown" && !prior.Reason.StartsWith("对方未接收") && (prior.Terminal || prior.Updated > job.Updated || prior.Updated == job.Updated && prior.State == job.State))
                return;
            Store.Change(s => s.Sent[job.Id] = old with { State = job.State, Updated = Now, Snapshot = job });
            retries.TryRemove(job.Id, out _);
            if (old.State != job.State)
                Announce(job);
        }
    }
    void Cache(string id, Device d)
    {
        var previous = Store.Read(s => s.LastKnown.GetValueOrDefault(id));
        if (previous != null && Now - previous.Seen < 120000 && previous.Last.State == d.State && previous.Last.Allowed == d.Allowed &&
            previous.Last.Jobs.Select(j => (j.Id, j.Updated)).SequenceEqual(d.Jobs.Select(j => (j.Id, j.Updated))))
            return;
        Store.Change(s => { if (s.Friends.ContainsKey(id)) s.LastKnown[id] = new(d, Now); });
    }
    async Task RecheckReceipts(Link link, Device d)
    {
        if (!d.Allowed.Jobs)
            return;
        bool CanQuery(Outgoing record) => !retries.TryGetValue(record.Id, out var tried) ||
            tried.Session != link.Session || tried.After < Now;
        var visible = d.Jobs.Select(j => j.Id).ToHashSet();
        var missing = Store.Read(s => s.Sent.Values.Where(o => o.Peer == d.Id && o.Snapshot?.Terminal != true &&
            !visible.Contains(o.Id) && CanQuery(o) && o.State is not ("done" or "rejected" or "failed" or "cancelled" or "resolved")).Take(5).ToArray());
        foreach (var sent in missing)
        {
            if (!link.Live || stop.IsCancellationRequested || Network.Get(d.Id) != link ||
                !Remote.TryGetValue(d.Id, out var latest) || !latest.Allowed.Jobs)
                break;
            if (latest.Jobs.Any(j => j.Id == sent.Id) || Store.Read(s => s.Sent.GetValueOrDefault(sent.Id)?.Snapshot?.Terminal) == true)
                continue;
            retries[sent.Id] = (link.Session, Now + 60000);
            try
            {
                var reply = (await link.Call("query", new
                {
                    id = sent.Id
                }, 5)).As<Job>();
                if (reply.Id == sent.Id && link.Live && !stop.IsCancellationRequested && Network.Get(d.Id) == link &&
                    Remote.TryGetValue(d.Id, out var current) && current.Allowed.Jobs)
                {
                    Remember(d.Id, reply);
                    Updated?.Invoke();
                }
            }
            catch { /* Absence of a receipt never triggers another submission. */ }
        }
    }
    async Task Observe(Link link)
    {
        var id = link.Peer.Id;
        Task reconcile = Task.CompletedTask;
        try
        {
            while (link.Live && !stop.IsCancellationRequested)
            {
                try
                {
                    long start = Stopwatch.GetTimestamp();
                    var payload = await link.Call("status", link.Receiver.Request(), 8);
                    var d = link.Receiver.Read(payload.As<Device>(), id);
                    if (Network.Get(id) != link)
                        return;
                    if (!AcceptObservation(link, d, start))
                        return;
                    if (!Control.Busy && d.Name != link.Peer.Name)
                        Network.RefreshAlias(link, d);
                    LiveFrames.Trim(link);
                    Cache(id, d);
                    if(Hub?.ResourceMode!=true)foreach (var j in d.Jobs.Where(j => j.Owner == Identity.Key))
                        Remember(d.Id, j);
                    // A missing historical receipt can take several seconds to read. Never
                    // block the health/permission poll or pile up batches on this connection.
                    if (Hub?.ResourceMode!=true && reconcile.IsCompleted)
                        reconcile = Fire(() => RecheckReceipts(link, d), _ => Store.Note("历史回执暂时无法核对，稍后重试"));
                    Updated?.Invoke();
                }
                catch (Exception ex)
                {
                    link.Receiver.Reset();
                    if (link.Live && Network.Get(id) == link)
                    {
                        Trace.Record(id, -1);
                        Store.Note("状态核对失败 · " + Short(ex.Message));
                    }
                }
                await Task.Delay(2200, stop.Token);
            }
        }
        catch (OperationCanceledException) { }
    }
    public Device Status(string? forPeer = null)
    {
        Access allowed;
        bool paused;
        long revision;
        lock (gate)
        {
            paused = Store.Read(s => s.SharingPaused);
            revision = viewRevision;
            allowed = forPeer == null ? new Access(true, !paused, !paused, true, true) : GrantFor(forPeer);
        }
        var reserved = Store.Read(s => s.Reserved);
        if(Hub?.ResourceMode==true && forPeer!=null)
        {
            var shared=Hub.Offer(forPeer);
            string summary=shared==null?"未开放":shared.Block??(shared.Occupied.Length>0?"使用中":"在线");
            return new(Identity.Key,Store.Read(s=>s.Alias),Machine,Util.Version,new(),[],shared!=null && reserved,"",
                summary,[],new("","未开放",false,[],[],[],Now),false,false,false,Now,Station:shared);
        }
        var controller = Control.Owner;
        var jobs = Store.Read(s => s.Jobs.Values.OrderByDescending(j => j.Created).ToArray());
        var (code, catalog) = Codex.ReadInventory();
        var ag = Agy.Info;
        long at = Now;
        bool installed = Clients.Antigravity != null;
        var state = Availability.Describe(reserved, controller != "", ServiceBusy || Service.Busy, jobs, code, ag, Clients.Codex != null, installed, at);
        if (Hub?.Occupied==true && !reserved && controller=="") state="占用";
        var offer=forPeer!=null ? Hub?.Offer(forPeer) : null;
        if (Hub!=null && forPeer!=null && !allowed.Jobs)
            return new(Identity.Key,Store.Read(s=>s.Alias),Machine,Util.Version,allowed,[],Hub.IsController(forPeer) && reserved,"",
                Hub.IsController(forPeer)?state:"未开放",[],new("","未开放",false,[],[],[],at),false,false,false,at,
                SharingPaused:paused,ViewRevision:revision,Station:offer);
        var list = jobs.Where(j => !j.Terminal).Concat(jobs.Where(j => j.Terminal).OrderByDescending(j => j.Updated).Take(30)).Select(j =>
            forPeer == null || allowed.Jobs && forPeer == j.Owner ? j : j with
            {
                Request = j.Request with
                {
                    Goal = "",
                    Key = "",
                    Files = null,
                    Parent = "",
                    Tools = null
                },
                Root = "",
                Owner = "",
                Digest = "",
                Interaction = "",
                BlockedBy = "",
                Reason = j.Label,
                CompletedTools = null,
                ToolIssues = null,
                NativeProject = "",
                PriorTurn = ""
            }).ToArray();
        var projects = Store.Read(s => s.Projects.Values.ToArray()).Where(p => Directory.Exists(p.Root)).ToArray();
        var hints = allowed.Jobs ? projects.Select(p => catalog.Describe(p, at)).ToArray() : Array.Empty<ProjectHint>();
        return new(Identity.Key, Store.Read(s => s.Alias), Machine, Util.Version, allowed,
            projects.Select(p => p.Key).ToArray(), reserved, controller, state,
            list, code, Clients.IsOpen("codex"), installed, Clients.IsOpen("antigravity"), at, ag, Service.Status(forPeer), paused, revision, hints, Station:offer);
    }
    async Task Run(Job job)
    {
        Require(GrantFor(job.Owner).Jobs, "接单权限已撤销");
        Require(Store.Read(s => s.Projects.GetValueOrDefault(job.Request.Project)?.Root) == job.Root && Directory.Exists(job.Root), "项目映射已改变");
        if (job.Request.Client == "codex")
            await Codex.Start(job);
        else
            await Agy.Start(job);
    }
    public async Task<object> Handle(Link link, string op, JsonObject data)
    {
        string key = link.Peer.Id;
        Require(Network.Get(key) == link, "连接已失效");
        if(Hub?.ResourceMode==true)
            Require(op=="status" || op.StartsWith("work.",StringComparison.Ordinal),"只支持资源状态和已开放的程序。");
        if (op == "release")
        {
            // Releasing this session’s exact token requires no new privilege.
            Control.Release(link.Session, data.Str("token"));
            return new
            {
                ok = true
            };
        }
        var a = GrantFor(key);
        if (Hub!=null && op.StartsWith("work.",StringComparison.Ordinal))
            return await Hub.Handle(key,op,data);
        if (Hub!=null && op is not ("status" or "receipt" or "viewStopped" or "controlEnded"))
            Require(Hub.IsController(key),"只接受本机指定的主机。");
        switch (op)
        {
            case "status":
                return link.Publisher.Reply(Status(key), data);
            case "service":
                return Service.Submit(key, data.Str("client"), data.Str("action"), data.Str("id"));
            case "cancelService":
                Service.Cancel(key, data.Str("id"));
                return new
                {
                    ok = true
                };
#if BOTHEAD_LAB
            case "fixture" when Lab.Surface != null && a.Control && a.View:
                return await Lab.Surface.Dispatcher.InvokeAsync(() => Lab.Surface.Report(host: Control.Owner));
#endif
            case "receipt":
                return new
                {
                    machine = Machine,
                    run = Short(data.Str("run"), 80),
                    device = Identity.Key,
                    now = Now
                };
            case "submit":
                Require(a.Jobs,"未开放原生 AI。");
                return Queue.Receive(key, data.As<Ticket>());
            case "query":
                Require(a.Jobs, "未授权查询工作详情");
                return DeliveryStatus(key, data);
            case "withdraw":
                Require(a.Jobs, "未授权撤回任务");
                return Queue.Withdraw(key, data.Str("id"));
            case "checkFiles":
                Require(a.Jobs, "未授权核对参考资料");
                var files = await LocalFiles(Queue.Get(key, data.Str("id")));
                Require(link.Live && Network.Get(key) == link && GrantFor(key).Jobs, "授权或连接已变更，已停止核对");
                return files;
            case "nativeCheck":
                Require(a.Jobs, "未授权核对原线程");
                var verified = await CheckLocal(Queue.Get(key, data.Str("id")));
                Require(link.Live && Network.Get(key) == link && GrantFor(key).Jobs, "授权或连接已变更，已停止核对");
                return verified;
            case "result":
                Require(a.Jobs, "没有读取结果权限");
                var job = Queue.Get(key, data.Str("id"));
                AnswerPages.Ready(job);
                AnswerPages.Start(data);
                var result = job.Request.Client == "codex" ? await Codex.ReadResult(job) : await Agy.ReadResult(job);
                var page = AnswerPages.Read(job, result, data);
                Require(link.Live && Network.Get(key) == link && GrantFor(key).Jobs, "授权或连接已变更，不再返回答复");
                return page;
            case "viewStopped":
                link.ViewStopped(data["revision"]!.GetValue<long>());
                LiveFrames.Clear(link);
                return new
                {
                    ok = true
                };
            case "windows":
                Require(a.View, "未授权观看");
                var windows = Screen.Windows();
                Require(link.Live && GrantFor(key).View, "观看授权已变更");
                return new
                {
                    items = windows
                };
            case "frame":
                long requested;
                Pictures feed;
                lock (gate)
                {
                    Require(GrantFor(key).View, "未授权观看或已暂停共享");
                    requested = viewRevision;
                    feed = captures.GetOrAdd(link.Session, _ => new());
                }
                var frame = (await feed.Grab(data["hwnd"]?.GetValue<long>() ?? 0, data.Num("pid"), data.Num("width", 640))).ForReader(data.Str("known"));
                lock (gate)
                {
                    var current = GrantFor(key);
                    Require(requested == viewRevision && current.View && Network.Get(key) == link, "观看权限已变化或已暂停共享");
                    MarkShared(link, frame.Window == 0);
                    if (frame.Window == 0 && current.Control && frame.Layout.Valid && frame.Layout == DisplayLayout.Current)
                        frame = frame with
                        {
                            Proof = link.Preview.Mint(frame.Layout, frame.Sampled)
                        };
                    return frame;
                }
            case "controlPlan":
                return Plan(link);
            case "pauseJob":
                return await Pause(link, data);
            case "resumeJob":
                return ResumeFor(key, data.Str("id"), data.Str("attempt"));
            case "acquire":
                Require(a.View && a.Control, "未授权控制");
#if BOTHEAD_LAB
                if (Lab.FixtureRequired)
                    Require(Lab.Surface != null, "缺少联调窗口");
                Lab.Surface?.Guard();
#endif
                link.Preview.Consume(data.Str("proof"), DisplayLayout.Current);
                string token;
                lock (gate)
                {
                    var review = ReviewNow();
                    review.Check(data.Str("reviewId"));
                    token = Control.Acquire(link.Session, link.Peer.Name, a.View && a.Control, () => !InspectPlan(link).Ready,
                        () => review.Covers(Codex.Info, Agy.Info));
                }
                try
                {
                    Require(ShowController != null, "执行机未启动本机收回控制面板");
                    await ShowController!(link.Peer.Name).WaitAsync(TimeSpan.FromSeconds(3));
                    Control.Expire();
                    Require(link.Live && Control.HeldBy(link.Session, token) && link.Preview.Current(DisplayLayout.Current), "现场已变化，接管未生效");
                    return new
                    {
                        token
                    };
                }
                catch { Control.Release(link.Session, token); throw; }
            case "input":
                Require(a.Control && a.View, "未授权控制");
                Control.Input(link.Session, data.Str("token"), data.Num("sequence"), data["events"].As<Stroke[]>(), () => link.Live && GrantFor(key) is { Control: true, View: true } && link.Preview.Current(DisplayLayout.Current));
                return new
                {
                    ok = true
                };
            case "controlEnded":
                link.Ended(data.Str("token"), data.Str("reason"));
                return new
                {
                    ok = true
                };
            case "focus":
                var target = Queue.Get(key, data.Str("id"));
                return await Focus(target, link);
            default:
                throw new InvalidOperationException("不支持该操作");
        }
    }

    internal TargetMatch[] Candidates(MatchSpec criteria, (Friend Peer, PeerObservation Status)[]? peers = null, long? at = null)
    {
        peers ??= ReadPeers();
        long when = at ?? Now;
        return peers.Where(p=>Hub==null || Hub.CanSend(p.Peer.Id) && p.Status.Last?.Station!=null).Select(p => TargetMatch.Evaluate(p.Peer, p.Status.Last, p.Status.Fresh(when), criteria)
                with
        {
            Confirmed = p.Status.Confirmed,
            Session = p.Status.Link?.Session ?? ""
        })
            .OrderByDescending(m => m.Eligible).ThenBy(m=>Hub?.Plan.Rank(m.Id)??0).ThenBy(m => m.Priority).ThenBy(m => m.Id, StringComparer.Ordinal).ToArray();
    }
    public Link Select(string machine, string? project = null, string client = "codex", string mode = "default", string model = "", string[]? tools = null)
    {
        if (machine == "auto")
        {
            var all = Network.Online;
            Require(!string.IsNullOrWhiteSpace(project), "自动选机需要指定项目键");
            var criteria = new MatchSpec(project!, client, mode, model, tools);
            var peers = all.Select(l => (Peer: l.Peer, Status: Observation(l.Peer.Id))).Where(p => p.Status.Link != null && (Hub==null || Hub.CanSend(p.Peer.Id))).ToArray();
            var found = Candidates(criteria, peers).FirstOrDefault(m => m.Eligible);
            var choice = found == null ? null : peers.First(p => p.Peer.Id == found.Id).Status.Link;
            return choice?.Live == true ? choice : throw new InvalidOperationException("没有已确认空闲且匹配的电脑，未发送。用 bothead_status 加项目键核对原因");
        }
        return Network.Named(machine);
    }
    internal Link ReceiptLink(string machine, string id)
    {
        var saved = Store.Read(s => s.Sent.GetValueOrDefault(id));
        // An existing task must never take the idle-machine path. Resolve
        // its exact destination before doing any work on the network.
        if (machine is "" or "auto")
        {
            Require(saved != null && saved.Id == id && saved.Peer != "" && saved.Peer != "auto",
                "本机没有对应的派出回执，请核对任务号或先查派活历史。未改选其他电脑。");
            machine = saved!.Peer;
        }
        var link = Select(machine);
        Require(saved == null || saved.Peer == link.Peer.Id, "原任务来自另一台电脑，请按原回执核对设备");
        return link;
    }
    internal async Task<Job> ReadJob(Link link, string id, bool withdraw = false)
    {
        var saved = Store.Read(s => s.Sent.GetValueOrDefault(id));
        Require(saved == null || saved.Peer == link.Peer.Id, "原任务与所选设备不匹配");
        var reply = (await link.Call(withdraw ? "withdraw" : "query", new
        {
            id
        }, 30)).As<Job>();
        Require(reply.Id == id && reply.Owner == Identity.Key && (!withdraw || reply.State == "cancelled") &&
            (saved == null || saved.Digest == reply.Digest && (saved.Snapshot == null || saved.Snapshot.Request.Key == reply.Request.Key)),
            "工作回执不匹配，请按原编号核对");
        Remember(link.Peer.Id, reply);
        return Store.Read(s => s.Sent.GetValueOrDefault(id)?.Snapshot) ?? reply;
    }
    readonly SemaphoreSlim checkingNative = new(1, 1);
    async Task<NativeCheck> CheckLocal(Job job)
    {
        if (NativeCheck.Before(job) is { } missing)
            return missing;
        if (!await checkingNative.WaitAsync(1500))
            return NativeCheck.For(job, "unavailable", "另一条原生记录正在核对，请稍后再试。");
        try
        {
            return job.Request.Client == "codex" ? await Codex.Check(job) : await Agy.Check(job);
        }
        catch (Exception)
        {
            return NativeCheck.For(job, "unavailable", "未能读取原生记录，已保留原有回执。请核对电脑的原生应用和项目。");
        }
        finally { checkingNative.Release(); }
    }
    public async Task<NativeCheck> CheckOriginal(Job job, Link? remote)
    {
        if (NativeCheck.Before(job) is { } missing)
            return missing;
        try
        {
            var observation = remote == null ?
                await Task.Run(() => CheckLocal(job)).WaitAsync(TimeSpan.FromSeconds(22)) :
                (await remote.Call("nativeCheck", new
                {
                    id = job.Id
                }, 24)).As<NativeCheck>();
            if (observation.IsFor(job))
                return observation;
            return NativeCheck.For(job, "mismatch", "回执已变化，请重新核对这一轮。");
        }
        catch (Exception)
        {
            return NativeCheck.For(job, "unavailable", "核对未完成。请检查连接、双方版本和接单权限。工作没有重发。");
        }
    }
    internal static bool ReceiptMatches(Job reply, string id, string owner, string digest, string request) =>
        reply.Id == id && reply.Owner == owner && reply.Digest == digest && reply.Request?.Key == request;
    public void Dispose()
    {
        stop.Cancel();
        Power.Dispose();
        Control.Release();
        Network.Dispose();
        Service.Dispose();
        Codex.Dispose();
        foreach (var f in captures.Values)
            f.Dispose();
        Identity.Dispose();
    }
}
