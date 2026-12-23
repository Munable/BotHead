namespace BotHead;

internal record NativeThread(string Id, string Title, string Model, string Mode, string State, string Project, long Since)
{
    [JsonIgnore]
    public LocalRun? Review
    {
        get; init;
    }
}
internal record ModelInfo(string Name, string[] Efforts, bool Default);
internal record CodexInfo(string Version, string Status, bool LoggedIn, ModelInfo[] Models, string[] Tools, NativeThread[] External, long Checked);
internal sealed class Codex : IDisposable
{
    readonly Store store;
    readonly WorkQueue queue;
    readonly Func<string[]> writers;
    readonly SemaphoreSlim opening = new(1, 1), projectGate = new(1, 1);
    readonly ConcurrentDictionary<string, string> active = new();
    readonly ConcurrentDictionary<string, string> bound = new();
    readonly ConcurrentDictionary<string, JsonObject> done = new();
    readonly ModelChanges models = new();
    readonly NativeInteractions interactions = new();
    Job ConfirmSignals(Job j) => interactions.Confirm(models.Confirm(j));
    readonly ConcurrentDictionary<string, long> reconcileAfter = new();
    readonly SemaphoreSlim reconciling = new(1, 1);
    readonly SemaphoreSlim refreshing = new(1, 1);
    readonly NativeInventoryLock account = new();
    volatile CodexRpc? rpc;
    public volatile CodexInfo Info = new("", "正在核对", false, [], [], [], 0);
    ProjectCatalog inventory = new([], 0);
    internal ProjectCatalog Inventory
    {
        get => Volatile.Read(ref inventory); set => Volatile.Write(ref inventory, value);
    }
    public Project[] Available => Inventory.Rows;
    internal (CodexInfo Code, ProjectCatalog Catalog) ReadInventory() => account.Read(() => (Info, Inventory));
    void CheckSource(CodexRpc source, long noticed)
    {
        Require(account.Matches(noticed, () => ReferenceEquals(rpc, source) && !source.Closed),
            "Codex 账号或连接已变化，请重新核对。");
    }
    public Action<string>? Launched;
    internal readonly NativeJournal Journal;
    public Codex(Store store, WorkQueue queue, Func<string[]>? observedWriters = null)
    {
        this.store = store;
        Journal = new(store);
        this.queue = queue;
        writers = observedWriters ?? ExternalWriters;
    }
    async Task<CodexRpc> Get()
    {
        await opening.WaitAsync();
        try
        {
            if (rpc is { Closed: false })
                return rpc;
            if (rpc != null)
                ReleaseLost();
            var r = new CodexRpc(store.Root);
            r.Notification += (method, data) => { if (ReferenceEquals(rpc, r)) OnEvent(method, data); };
            r.Request += (id, method, parameters) =>
            {
                try
                {
                    string thread = NativeInteractions.Source(method, parameters);
                    if (ReferenceEquals(rpc, r) && active.TryGetValue(thread, out var job))
                        queue.Update(job, j => interactions.Request(j, method, parameters));
                }
                finally
                {
                    // A failed local write must never leave a permission request waiting on this adapter.
                    _ = Fire(() => r.Decline(id, "需要用户在原生客户端中继续处理。BotHead 不代为授权。"), _ => { });
                }
            };
            r.Lost += () => _ = Task.Run(async () =>
            {
                await opening.WaitAsync();
                try
                {
                    if (ReferenceEquals(rpc, r))
                        ReleaseLost();
                }
                finally { opening.Release(); }
            });
            try
            {
                var v = await r.Start();
                Info = Info with
                {
                    Version = v
                };
                rpc = r;
                return r;
            }
            catch { r.Dispose(); throw; }
        }
        finally { opening.Release(); }
    }
    void ReleaseLost()
    {
        foreach (var pair in active.ToArray())
            if (active.TryRemove(pair))
                queue.Update(pair.Value, j => j.Terminal || j.State == "paused" ? j : j with { State = "hold", Reason = "App Server 断开，未重发目标" });
        bound.Clear();
        done.Clear();
        models.Clear();
        interactions.Clear();
        InvalidateAccount("原生连接已断开，正在重新核对");
        rpc?.Dispose();
        rpc = null;
    }
    // A late inventory reply must not republish an old account after a
    // disconnect, logout or account change. Anonymous occupancy is retained.
    internal void InvalidateAccount(string status = "账号信息已变化，正在重新核对", string[]? writers = null, long at = 0)
    {
        account.Reset(() =>
        {
            var previous = Info.External;
            var pending = Journal.Unavailable(writers ?? previous.Select(t => t.Id).Where(id => Guid.TryParseExact(id, "D", out _)));
            if (writers == null)
                pending = pending.Concat(previous.Where(t => t.Id.StartsWith("pending-", StringComparison.Ordinal)))
                    .DistinctBy(t => t.Id).ToArray();
            Inventory = new([], 0);
            Info = new(Info.Version, status, false, [], [], pending, at);
        });
    }
    bool Publish(CodexRpc source, long observed, Action publish)
        => account.Publish(observed, () => ReferenceEquals(rpc, source) && !source.Closed, publish);
    public async Task<string[]> Reload()
    {
        var r = await Get();
        long noticed = account.Version;
        await r.Call("config/mcpServer/reload");
        var tools = await Tools(r);
        Require(Publish(r, noticed, () => Info = Info with { Tools = tools }), "原生连接或账号发生变化，请重新核对");
        return tools;
    }
#if BOTHEAD_LAB
    public async Task<string> TestAccount(string nonce)
    {
        var r = await Get();
        var account = (await r.Call("account/read", new
        {
            refreshToken = false
        }))["account"];
        var value = account.Str("email");
        return value == "" ? "" : Hash(Utf(nonce + "|" + value.ToLowerInvariant()));
    }
#endif
    static async Task<string[]> Tools(CodexRpc r, string? threadId = null)
    {
        var result = await r.Call("mcpServerStatus/list", new
        {
            threadId,
            detail = "toolsAndAuthOnly",
            limit = 100
        }, 35);
        return result["data"]!.AsArray().Where(n => n?["tools"] is JsonObject o && o.Count > 0).Select(n => n.Str("name")).ToArray();
    }
    internal async Task Idle()
    {
        await opening.WaitAsync();
        try
        {
            if(!active.IsEmpty)return;
            var previous=rpc;
            rpc=null;
            previous?.Dispose();
            Info=new("","未开放原生 AI",false,[],[],[],0);
            Inventory=new([],0);
        }
        finally {opening.Release();}
    }
    public async Task Refresh(bool full)
    {
        await refreshing.WaitAsync();
        try
        {
            var r = await Get();
            long noticed = account.Version;
            bool checkAccount = full || !Info.LoggedIn;
            var models = Info.Models;
            var inventory = Inventory;
            if (checkAccount)
            {
                bool ok = (await r.Call("account/read", new
                {
                    refreshToken = false
                }))["account"] != null;
                if (!ok)
                {
                    InvalidateAccount("请先登录 Codex", writers(), Now);
                    return;
                }
                models = (await r.Call("model/list", new
                {
                    limit = 100
                }))["data"]!.AsArray().Select(n =>
                    new ModelInfo(n.Str("model"), n!["supportedReasoningEfforts"]!.AsArray().Select(a => a.Str("reasoningEffort")).ToArray(), n.Flag("isDefault"))).ToArray();
                inventory = new(await NativeProjects.List(r), Now);
            }
            async Task<JsonArray> List(string[] page, bool archived)
            {
                CheckSource(r, noticed);
                var data = (await r.Call("thread/list", new
                {
                    includedThreadIds = page,
                    currentAccountOnly = true,
                    archived,
                    limit = 100,
                    useStateDbOnly = true
                }))["data"]!.AsArray();
                CheckSource(r, noticed);
                return data;
            }
            var ext = await Journal.Read(writers(), checkAccount, page => List(page, false),
                id => Last(r, id), (thread, turn) => NativeTurns.Find(r, thread, turn, 2), WriterHeld, bound.ContainsKey,
                archived: page => List(page, true), ensure: () => CheckSource(r, noticed),
                publish: update => Publish(r, noticed, update));
            if (!Publish(r, noticed, () =>
            {
                Inventory = inventory;
                Info = Info with
                {
                    Status = "已登录",
                    LoggedIn = true,
                    Models = models,
                    External = ext,
                    Checked = Now
                };
            }))
                return;
            if (checkAccount)
            {
                try
                {
                    var tools = await Tools(r);
                    if (!Publish(r, noticed, () => Info = Info with { Tools = tools }))
                        return;
                }
                catch (Exception ex) { Publish(r, noticed, () => Info = Info with { Tools = [] }); store.Note("MCP 清单暂不可用 · " + Short(ex.Message)); }
            }
            if (reconciling.Wait(0))
                _ = Fire(async () =>
                {
                    try
                    {
                        var uncertain = store.Read(s => s.Jobs.Values.Where(j => j.Request.Client == "codex" && j.Thread != "" && j.State == "hold").ToArray());
                        foreach (var j in uncertain)
                        {
                            if (r.Closed || !ReferenceEquals(rpc, r))
                                break;
                            if (reconcileAfter.GetValueOrDefault(j.Id) > Environment.TickCount64)
                                continue;
                            reconcileAfter[j.Id] = Environment.TickCount64 + (j.Turn == "" ? 30000 : 10000);
                            await Reconcile(r, j);
                        }
                        foreach (var id in reconcileAfter.Keys)
                            if (!uncertain.Any(j => j.Id == id))
                                reconcileAfter.TryRemove(id, out _);
                    }
                    finally { reconciling.Release(); }
                }, _ => { });
        }
        catch (Exception ex) { InvalidateAccount("核对失败 · " + Short(ex.Message, 130)); }
        finally { refreshing.Release(); }
    }
    internal bool HasExternalWriter() => writers().Length != 0;
    string[] ExternalWriters()
    {
        var dir = Path.Combine(Clients.CodexHome, "thread-writer-locks");
        if (!Directory.Exists(dir))
            return [];
        return Directory.EnumerateFiles(dir, "*.lock").Where(p =>
            Guid.TryParseExact(Path.GetFileNameWithoutExtension(p), "D", out _) && IsOpen(p))
            .Select(p => Path.GetFileNameWithoutExtension(p)).Where(id => !bound.ContainsKey(id)).ToArray();
    }
    public static bool WriterHeld(string thread)
    {
        if (!Guid.TryParseExact(thread, "D", out _))
            return false;
        var path = Path.Combine(Clients.CodexHome, "thread-writer-locks", thread + ".lock");
        return File.Exists(path) && IsOpen(path);
    }
    internal static bool Contended(string message, string thread) =>
        Guid.TryParseExact(thread, "D", out _) && message.Contains("thread " + thread + " already has an active writer", StringComparison.OrdinalIgnoreCase);
    static bool IsOpen(string file)
    {
        try
        {
            using var s = File.Open(file, FileMode.Open, FileAccess.Read, FileShare.None);
            return false;
        }
        catch (FileNotFoundException) { return false; }
        catch (DirectoryNotFoundException) { return false; }
        catch (IOException) { return true; }
        catch (UnauthorizedAccessException) { return true; }
    }
    internal static async Task<JsonNode?> Last(CodexRpc r, string threadId)
    {
        var turns = await r.Call("thread/turns/list", new
        {
            threadId,
            sortDirection = "desc",
            limit = 1,
            itemsView = "notLoaded"
        });
        return turns["data"]?.AsArray().FirstOrDefault();
    }
    async Task Reconcile(CodexRpc r, Job j)
    {
        try
        {
            var found = j.Turn == "" ? await NativeReceipts.Find(r, j) : await NativeTurns.Find(r, j.Thread, j.Turn);
            if (found == null || r.Closed || !ReferenceEquals(rpc, r))
                return;
            if (j.Turn == "")
            {
                var current = queue.Update(j.Id, x => x.State == "hold" && x.Thread == j.Thread && x.NativeProject == j.NativeProject ?
                    ConfirmSignals(NativeReceipts.Confirm(x, found.Str("id"), NativeReceipts.Started(found))) : x);
                if (current.Turn != found.Str("id") || current.Terminal)
                    return;
                store.Note($"{j.Id} · 原生消息已核实 · {current.Thread} · {current.Turn}");
                if (done.TryRemove(current.Turn, out var completed))
                {
                    Complete(j.Id, completed, recovering: true);
                    return;
                }
            }
            if (NativeTurns.Ended(found))
                Complete(j.Id, found, recovering: true);
        }
        catch { /* A failed read never releases a job or repeats its command. */ }
    }
    public async Task<Project[]> Choices(Project local)
    {
        var r = await Get();
        long noticed = account.Version;
        var projects = await NativeProjects.List(r);
        Require(Publish(r, noticed, () => Inventory = new(projects, Now)), "Codex 账号或连接已变化，未使用上一份项目清单");
        return projects.Where(p => NativeProjects.Same(p.Root, local.Root)).DistinctBy(p => p.CodexProject).ToArray();
    }
    public async Task ConnectProject(Project local, string selected)
    {
        await projectGate.WaitAsync();
        try
        {
            Require(!store.Read(s => s.Jobs.Values.Any(j => j.Request.Project == local.Key && !j.Terminal)), "等待该项目的工作结束后再修改关联");
            var r = await Get();
            long noticed = account.Version;
            Require((await r.Call("account/read", new
            {
                refreshToken = false
            }))["account"] != null, "请先登录 Codex");
            CheckSource(r, noticed);
            string id = await NativeProjects.Ensure(r, local.Root, selected);
            var projects = await NativeProjects.List(r);
            NativeProjects.Match(projects, local.Root, id);
            Require(Publish(r, noticed, () =>
            {
                store.Change(s =>
                {
                    Require(s.Projects.GetValueOrDefault(local.Key) == local && !s.Jobs.Values.Any(j => j.Request.Project == local.Key && !j.Terminal),
                        "本机项目或任务已变化，请重新核对");
                    s.Projects[local.Key] = local with
                    {
                        CodexProject = id
                    };
                });
                Inventory = new(projects, Now);
            }), "Codex 账号或连接已变化，未保存项目关联");
            store.Note("已核对 Codex 项目 · " + local.Key + " · " + id);
        }
        finally { projectGate.Release(); }
    }
    async Task<string> ResolveProject(CodexRpc r, Job j, long noticed)
    {
        await projectGate.WaitAsync();
        try
        {
            var mapped = store.Read(s => s.Projects.GetValueOrDefault(j.Request.Project)) ?? throw new InvalidOperationException("项目关联已取消");
            CheckSource(r, noticed);
            string id = await NativeProjects.Resolve(r, j, mapped);
            Require(Publish(r, noticed, () =>
            {
                if (!Available.Any(p => p.CodexProject == id && NativeProjects.Same(p.Root, j.Root)))
                {
                    // Resolve verified this particular ID and root. Do not
                    // refresh the timestamp of unrelated inventory entries.
                    var prior = Inventory;
                    var updated = new ProjectCatalog([.. prior.Rows, mapped with { CodexProject = id }], prior.Observed);
                    Interlocked.CompareExchange(ref inventory, updated, prior);
                }
                if (mapped.CodexProject == "")
                {
                    store.Change(s =>
                    {
                        Require(s.Projects.GetValueOrDefault(mapped.Key) == mapped, "项目关联已改变，未提交");
                        s.Projects[mapped.Key] = mapped with
                        {
                            CodexProject = id
                        };
                    });
                }
            }), "Codex 账号或连接已变化，未提交任务");
            return id;
        }
        finally { projectGate.Release(); }
    }
    public bool Owns(Job j) => active.GetValueOrDefault(j.Thread) == j.Id && rpc is { Closed: false };
    public async Task Pause(Job job)
    {
        Require(Owns(job) && job.Turn != "", "此轮并非由当前 Codex 核心持有");
        var r = rpc!;
        queue.Update(job.Id, j =>
        {
            Require(j.Thread == job.Thread && j.Turn == job.Turn && j.State == "running", "回合已改变，请重新检查");
            return j with
            {
                State = "pausing",
                Reason = "等待原生核心确认中断"
            };
        });
        try
        {
            await r.Call("turn/interrupt", new
            {
                threadId = job.Thread,
                turnId = job.Turn
            }, 16);
            for (int i = 0; i < 120; i++)
            {
                var current = store.FindJob(job.Id);
                if (current?.Terminal == true || current?.State == "paused")
                    return;
                await Task.Delay(100);
            }
            throw new InvalidOperationException("未确认原生回合已中断");
        }
        catch
        {
            queue.Update(job.Id, j => j.State == "pausing" ? j with { State = "hold", Reason = "未核对暂停状态，请返回原生客户端" } : j);
            throw;
        }
    }
    public async Task Start(Job j)
    {
        var t = j.Request;
        Require(t.Mode is "persistent" or "default", "Codex 不支持该模式");
        var r = await Get();
        if (!Info.LoggedIn || Info.Models.Length == 0)
            await Refresh(true);
        var (noticed, settings) = account.Read(() => (account.Version, Info));
        CheckSource(r, noticed);
        Require(settings.LoggedIn, settings.Status);
        var selected = t.Model == "" ? settings.Models.FirstOrDefault(m => m.Default) : settings.Models.FirstOrDefault(m => m.Name == t.Model);
        Require(selected != null, "目标机缺少所选模型");
        if (t.Mode == "persistent")
            Require(selected!.Efforts.Contains("persistent"), "模型未声明支持持续模式");
        var goal = WorkQueue.Prompt(j);
        string? model = t.Model == "" && t.Mode == "default" ? null : selected!.Name;
        bool resume = j.Thread != "";
        for (int k = 0; resume && bound.ContainsKey(j.Thread) && k < 80; k++)
            await Task.Delay(100);
        Require(!resume || !bound.ContainsKey(j.Thread), "原回合仍未释放，暂未提交");
        string? sandbox = NativeProjects.Same(j.Root, Path.Combine(store.Root, "Projects", "BotHead-Lab")) ? "workspace-write" : null;
        string projectId = await ResolveProject(r, j, noticed);
        var config = t.Mode == "persistent" ? new
        {
            model_reasoning_effort = "persistent"
        } : null;
        queue.RequireReady(j);
        CheckSource(r, noticed);
        JsonObject opened;
        if (resume)
        {
            try
            {
                opened = await r.Call("thread/resume", new
                {
                    threadId = j.Thread,
                    excludeTurns = true,
                    model,
                    sandbox,
                    config
                });
            }
            catch (IOException ex) when (Contended(ex.Message, j.Thread)) { throw new WriterBusyException(); }
        }
        else
            opened = await r.Call("thread/start", new
            {
                cwd = j.Root,
                projectId,
                model,
                config,
                sandbox,
                historyMode = "paginated",
                ephemeral = false,
                allowProviderModelFallback = false
            });
        var threadId = opened["thread"].Str("id");
        Require(Guid.TryParseExact(threadId, "D", out _) && ReferenceEquals(rpc, r) && !r.Closed, "原生线程不可用");
        Require(bound.TryAdd(threadId, j.Id), "该线程正在处理上一轮工作");
        bool attempted = false;
        try
        {
            CheckSource(r, noticed);
            NativeProjects.Confirm(opened["thread"], resume ? j.Thread : threadId, projectId, j.Root);
            Require(NativeProjects.Same(opened.Str("cwd"), j.Root), "原生执行目录不一致");
            store.Note($"{j.Id} · 项目 {projectId} · 工作区权限 {opened["sandbox"].Str("type")} · {opened.Str("model")} · {opened.Str("reasoningEffort")}");
            if (!resume)
                await r.Call("thread/name/set", new
                {
                    threadId,
                    name = t.Title
                });
            if (model != null)
                Require(model == opened.Str("model"), "所选模型未生效");
            if (t.Mode == "persistent")
                Require(opened.Str("reasoningEffort") == "persistent", "持续模式未被客户端接受");
            if (t.Tools?.Length > 0)
            {
                var installed = await Tools(r, threadId);
                var missing = t.Tools.Except(installed, StringComparer.OrdinalIgnoreCase).ToArray();
                Require(missing.Length == 0, "缺少 MCP · " + string.Join(", ", missing));
            }
            await NativeProjects.VerifyProject(r, j.Root, projectId);
            if (j.PriorTurn != "")
            {
                var paused = PauseProof.Parent(store, j);
                PauseProof.RequireMatch(paused, await PauseProof.Read(r, paused));
            }
            Require(ReferenceEquals(rpc, r) && !r.Closed, "原生连接已变化");
            string mode = opened.Str("reasoningEffort", "默认") +
                (t.Mode == "persistent" ? " · 核心已确认参数，长时行为待核实" : " · 核心已确认");
            queue.BeginSubmit(j, x =>
            {
                CheckSource(r, noticed);
                return x with
                {
                    Thread = threadId,
                    NativeProject = projectId,
                    State = "sending",
                    NativeMode = mode,
                    Model = opened.Str("model", "未知"),
                    Reason = "原生线程已建，正在确认回合"
                };
            });
            active[threadId] = j.Id;
            attempted = true;
            var result = await r.Call("turn/start", new
            {
                threadId,
                clientUserMessageId = new Guid(j.Id).ToString(),
                input = new[] { new { type = "text", text = goal } },
                model,
                effort = t.Mode == "persistent" ? "persistent" : null
            }, 90);
            var turn = result["turn"].Str("id");
            Require(turn != "", "原生回合未返回编号");
            queue.Update(j.Id, x =>
            {
                Require(x.Turn == "" || x.Turn == turn, "回合回执冲突，已保留原生消息编号");
                return x.Terminal || x.State == "paused" ? x : ConfirmSignals(x with
                {
                    Turn = turn,
                    Started = x.Started != 0 ? x.Started : Now,
                    LastConfirmed = Now,
                    State = x.State == "hold" ? "hold" : "running",
                    Reason = x.State == "hold" || x.Interaction != "" ? x.Reason : "原生回合已启动"
                });
            });
            if (done.TryRemove(turn, out var completed))
                Complete(j.Id, completed);
            if ((t.Exclusive || !queue.Exclusive && !Clients.IsOpen("codex")) && !queue.Controlled() && !store.Read(s => s.Reserved))
                try
                {
                    bool stopped = !Clients.Running("codex");
                    Clients.Open("codex", threadId);
                    if (stopped)
                        Launched?.Invoke("codex");
                }
                catch (Exception ex) { store.Note("未能唤起原线程 · " + ex.Message); }
        }
        catch
        {
            if (!attempted)
                await Detach(threadId, j.Id);
            throw;
        }
    }
    void OnEvent(string method, JsonObject data)
    {
        if (method == "account/updated")
        {
            if (NativeInventoryLock.RequiresReset(data))
                InvalidateAccount();
            return;
        }
        var thread = data.Str("threadId");
        if (!active.TryGetValue(thread, out string? id))
            return;
        var job = store.FindJob(id);
        if (job == null || job.Terminal)
            return;
        if (job.Turn == "" && method is "item/started" or "item/completed" && NativeReceipts.Matches(data["item"], id))
        {
            string accepted = data.Str("turnId");
            job = queue.Update(id, j => ConfirmSignals(NativeReceipts.Confirm(j, accepted, Now)));
            if (job.Turn != "" && done.TryRemove(job.Turn, out var earlyTurn))
                Complete(job.Id, earlyTurn);
            return;
        }
        if (method == "turn/completed" && data["turn"] is JsonObject turn)
        {
            string tid = turn.Str("id");
            if (job.Turn == "")
            {
                done[tid] = turn;
                if (store.FindJob(id)?.Turn == tid && done.TryRemove(tid, out var early))
                    Complete(id, early);
            }
            else if (job.Turn == tid)
                Complete(id, turn);
        }
        else if (method == "item/completed" && data["item"] is JsonObject item)
        {
            if (job.Turn != "" && job.Turn != data.Str("turnId"))
                return;
            if (ToolEvent.Read(item) is { } tool)
            {
                var current = queue.Update(id, j => interactions.Tool(j, thread, data.Str("turnId"), tool.Name, tool.Issue));
                if (tool.Issue is { } issue)
                {
                    if (job.ToolIssues?.Contains(issue) != true && current.ToolIssues?.Contains(issue) == true)
                        store.Note($"{id} · {issue.Tool} · {issue.Description}");
                }
                else if (job.CompletedTools?.Contains(tool.Name) != true && current.CompletedTools?.Contains(tool.Name) == true)
                    store.Note($"{id} · 原生工具已返回 · {tool.Name}");
            }
        }
        else if (method == "model/rerouted")
            queue.Update(id, j => models.Observe(j, data));
    }
    void Complete(string id, JsonObject turn, bool recovering = false)
    {
        var job = queue.Update(id, j => NativeTurns.Finish(j, turn, recovering));
        if ((job.Terminal || job.State == "paused") && bound.GetValueOrDefault(job.Thread) == job.Id)
            _ = Fire(() => Detach(job.Thread, job.Id), _ => { });
    }
    async Task Detach(string threadId, string id)
    {
        var owner = rpc;
        var pair = new KeyValuePair<string, string>(threadId, id);
        if (!bound.TryGetValue(threadId, out var held) || held != id)
            return;
        active.TryRemove(pair);
        models.Forget(id);
        interactions.Forget(id);
        try
        {
            if (owner is { Closed: false })
                await owner.Call("thread/unsubscribe", new
                {
                    threadId
                });
        }
        finally { bound.TryRemove(pair); }
    }
    internal async Task<Action> Locate(Job job)
    {
        var r = await Get();
        long noticed = account.Version;
        void Current() => CheckSource(r, noticed);
        Current();
        await ThreadLocation.Confirm(r, job);
        Current();
        return Current;
    }
    public async Task<NativeCheck> Check(Job job)
    {
        var r = await Get();
        long noticed = account.Version;
        CheckSource(r, noticed);
        var result = await NativeCheck.Read(r, job);
        CheckSource(r, noticed);
        return result;
    }
    public async Task<string> ReadResult(Job job)
    {
        Require(job.Thread != "" && job.Turn != "" && job.Terminal, "尚无该任务的原始结果");
        var r = await Get();
        long noticed = account.Version;
        CheckSource(r, noticed);
        await ThreadLocation.Confirm(r, job);
        CheckSource(r, noticed);
        Require(NativeReceipts.Contains(await NativeReceipts.Head(r, job.Thread, job.Turn), job.Turn, job.Id),
            "原线程的本轮派活消息与回执未匹配，没有读取答复。");
        CheckSource(r, noticed);
        var text = await NativeTurns.ReadAnswer(r, job.Thread, job.Turn);
        CheckSource(r, noticed);
        return text;
    }
    public void Dispose()
    {
        rpc?.Dispose();
    }
}
