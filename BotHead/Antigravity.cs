namespace BotHead;

internal record AgyInfo(string Status, string Model, bool Available, bool OtherWork, string[] Projects, long Checked, string LocalThread = "");

// Work inside the official desktop. The CLI has a separate history and must never
// stand in for a desktop thread or for an actual reply from that thread.
internal sealed class Antigravity(Store store, WorkQueue queue)
{
    readonly SemaphoreSlim gate = new(1, 1);
    public volatile AgyInfo Info = new("正在核对", "", false, false, [], 0);

    public static nint Window()
    {
        var path = Clients.Antigravity;
        if (path == null)
            return 0;
        foreach (var p in Process.GetProcessesByName("Antigravity"))
        {
            using (p)
                try
                {
                    if (p.MainWindowHandle != 0 && string.Equals(p.MainModule?.FileName, path, StringComparison.OrdinalIgnoreCase))
                        return p.MainWindowHandle;
                }
                catch { }
        }
        return 0;
    }
    static void RequireDesktop() => Require(Screen.Available(), "锁屏或桌面不可用，请在本机解锁");
    static AntigravityDesktop Adapter(string root)
    {
        var window = Window();
        Require(window != 0, "未找到已打开的 Antigravity");
        return new(window, root);
    }
    public Action<string>? Launched;
    async Task<AntigravityDesktop> Open(string root, Action? ensure = null)
    {
        RequireDesktop();
        Require(Clients.Antigravity != null, "请先在本机安装并登录 Antigravity");
        bool stopped = !Clients.Running("antigravity");
        ensure?.Invoke();
        Clients.Open("antigravity", path: root);
        if (stopped)
            Launched?.Invoke("antigravity");
        for (int i = 0; i < 35; i++)
        {
            await Task.Delay(500);
            ensure?.Invoke();
            if (Window() == 0)
                continue;
            try
            {
                var d = Adapter(root);
                if (d.Inspect().Detail == "")
                    return d;
            }
            catch (Exception) when (i < 34) { }
        }
        throw new InvalidOperationException("未能读取 Antigravity 桌面，请核对登录并打开可访问的消息框");
    }
    public static object Inspect() => Adapter(Path.Combine(Home, "Projects", "BotHead-Lab")).Inspect();

    public async Task<string> Prepare(Project p, bool create)
    {
        await gate.WaitAsync();
        try
        {
            var native = await Open(p.Root);
            var context = native.PrepareProject(create);
            Require(context.ProjectId != "" && context.Linked && context.IsNew, "请先选中对应的本机项目");
            return context.ProjectId;
        }
        finally { gate.Release(); }
    }
    public void Bind(Project p, string projectId)
    {
        Require(Guid.TryParseExact(projectId, "D", out _), "缺少项目编号");
        store.Change(s =>
        {
            Require(!s.Jobs.Values.Any(j => j.Request.Project == p.Key && !j.Terminal), "请等项目任务结束后关联");
            Require(s.Projects.GetValueOrDefault(p.Key) == p, "本机项目已改变");
            Require(!s.Projects.Values.Any(q => q.Key != p.Key && q.AgyProject == projectId), "该原生项目已绑定其他目录");
            s.Projects[p.Key] = p with
            {
                AgyProject = projectId
            };
        });
        store.Note("已核对 Antigravity 项目 · " + p.Key);
    }
    internal static string Marker(Job j) => "【BH-" + j.Id[..12] + "】";
    static string Message(Job j)
    {
        // Use a line separator accepted by Chromium; never synthesize Enter.
        var text = WorkQueue.Prompt(j).Trim().ReplaceLineEndings("\u2028").Replace('\t', ' ');
        string title = j.Request.Parent == "" ? j.Request.Title.Trim() + "。" : "";
        string s = Marker(j) + title + text;
        Require(!s.Any(char.IsControl), "目标中有不支持的控制字符");
        return s;
    }
    string RequireBinding(Job j)
    {
        var p = store.Read(s => s.Projects.GetValueOrDefault(j.Request.Project));
        Require(p != null && p.Root == j.Root && Guid.TryParseExact(p.AgyProject, "D", out _), "请在目标机的项目设置中关联 Antigravity");
        Require(j.NativeProject == "" || p!.AgyProject == j.NativeProject, "原生项目编号已改变，已保留现场");
        return p!.AgyProject;
    }
    public async Task Start(Job j)
    {
        Require(j.Request.Exclusive, "Antigravity 需要独占桌面");
        Require(j.Request.Mode is "default" or "swarm", "不支持所选 Antigravity 模式，未发送");
        bool swarm = j.Request.Mode == "swarm";
        Require(!(j.Request.Tools?.Length > 0), "无法预先核实指定的 Antigravity 工具，未向原生应用发送");
        string projectId = RequireBinding(j);
        string text = Message(j);
        await gate.WaitAsync();
        try
        {
            void Ensure()
            {
                queue.RequireReady(j);
                Require(RequireBinding(j) == projectId, "原生项目关联已变化");
            }
            Ensure();
            var native = await Open(j.Root, Ensure);
            Ensure();
            var view = j.Thread == "" ? native.PrepareProject(false) : native.SelectThread(j.Thread, projectId, ensure: Ensure);
            Require(view.Linked && view.ProjectId == projectId && view.Thread == j.Thread, "项目或会话编号不匹配");
            RequireDesktop();
            if (swarm && j.Thread != "")
            {
                var parent = store.FindJob(j.Request.Parent);
                Require(parent?.Request.Mode == "swarm" && parent.Thread == j.Thread && parent.SwarmActivity,
                    "原线程未核实 Swarm 成员活动，未提交续作，请到原生会话核对");
            }
            bool command = swarm && j.Thread == "";
            void VerifyPause()
            {
                if (j.PriorTurn == "")
                    return;
                var paused = PauseProof.Parent(store, j);
                PauseProof.RequireMatch(paused, PauseProof.FromDesktop(paused, native.Inspect(Marker(paused))));
            }
            VerifyPause();
            Ensure();
            string model = native.Compose(text, j.Request.Model, j.Thread, projectId, command);
            VerifyPause();
            RequireDesktop();
            queue.BeginSubmit(j, x => x with
            {
                State = "sending",
                Model = model,
                NativeProject = projectId,
                NativeMode = command ? "已核对 Swarm 命令标签，未核实协作行为" : swarm ? "原 Swarm 会话，待观察本轮协作" : "桌面默认 · 等待原生回执",
                Reason = "已核对项目、模型与目标，等待原生消息回执"
            });
            native.Submit(text, model, j.Thread, projectId, command);
            for (int i = 0; i < 18; i++)
            {
                await Task.Delay(450);
                var v = native.Inspect(Marker(j));
                if (Observe(j, v))
                    return;
            }
            throw new InvalidOperationException("未能确认原生消息，未重新提交");
        }
        finally { gate.Release(); }
    }
    public async Task Pause(Job job)
    {
        await gate.WaitAsync();
        try
        {
            RequireDesktop();
            var native = Adapter(job.Root);
            string project = RequireBinding(job);
            queue.Update(job.Id, j =>
            {
                Require(j.State == "running" && j.Turn == job.Turn && j.Thread == job.Thread, "回合已改变，未中断");
                return j with
                {
                    State = "pausing",
                    Reason = "正在等待原生应用确认中断"
                };
            });
            native.StopTurn(job.Thread, project, Marker(job));
            for (int i = 0; i < 25; i++)
            {
                await Task.Delay(400);
                var v = native.Inspect(Marker(job));
                if (!v.HasPrompt || v.Thread != job.Thread || !v.Linked || v.ProjectId != project)
                    continue;
                if (v.State == "stopped" && !v.Busy)
                {
                    queue.Update(job.Id, j => j with { State = "paused", Reason = "原生桌面已停止，可在原线程继续", LastConfirmed = Now });
                    return;
                }
                if (v.State == "answered" && !v.Busy && Observe(job, v))
                    return;
            }
            throw new InvalidOperationException("原生桌面未给出可核实的停止标记，请检查原会话");
        }
        catch
        {
            queue.Update(job.Id, j => j.State == "pausing" ? j with { State = "hold", Reason = "中断结果待核对，未重试" } : j);
            throw;
        }
        finally { gate.Release(); }
    }
    bool Observe(Job j, AntigravityDesktop.View view)
    {
        if (!view.Linked || !view.HasPrompt || !Guid.TryParse(view.Thread, out _) || view.ProjectId != RequireBinding(j) ||
           j.Thread != "" && view.Thread != j.Thread)
            return false;
        var (state, reason) = view.State switch
        {
            "running" => ("running", "原生桌面已显示正在工作"),
            "answered" => ("done", "原生桌面已给出本轮答复"),
            "waiting" => ("waiting", "需要在原生应用中处理"),
            "error" => ("hold", "原生应用显示重试，请核对现场，未重发"),
            _ => ("hold", "原生会话已收到目标，暂不能确认执行状态")
        };
        queue.Update(j.Id, current => Progress(current, view, state, reason));
        return true;
    }
    internal static Job Progress(Job current, AntigravityDesktop.View view, string state, string reason)
    {
        if (current.Terminal)
            return current;
        long started = current.Started != 0 ? current.Started : state is "running" or "done" or "waiting" ? Now : 0;
        bool swarm = current.Request.Mode == "swarm";
        bool proof = swarm && (current.SwarmActivity || view.Board && view.Members);
        string mode = swarm ? proof ? "Swarm · 已观察到协作面板与成员活动" : view.Board ? "Swarm · 已见协作面板，成员活动待核实" :
            "Swarm · 已核对命令，协作行为待核实" : "桌面默认 · " + (started == 0 ? "待核实" : "原生消息已确认");
        if (swarm && state == "done" && (!proof || view.Busy))
        {
            state = "hold";
            reason = proof ? "协调线程已回复，成员仍在执行或等待核对" : "协调线程已回复，未观察到成员活动，请在原生应用中核对";
        }
        return current with
        {
            Thread = view.Thread,
            Turn = started == 0 ? "" : Marker(current),
            Started = started,
            LastConfirmed = current.State != state || Now - current.LastConfirmed > 30000 ? Now : current.LastConfirmed,
            State = state,
            Reason = reason,
            NativeMode = mode,
            SwarmActivity = proof
        };
    }
    Job? Active() => store.Read(s => s.Jobs.Values.FirstOrDefault(j => j.Busy && j.Request.Client == "antigravity" && j.State is not ("preparing" or "paused" or "pausing")));
    void Keep(Job? j, string why)
    {
        if (j != null)
            queue.Update(j.Id, old => old.Terminal ? old : old with { State = "hold", Reason = why });
    }
    public async Task Refresh()
    {
        if (!await gate.WaitAsync(0))
            return;
        var job = Active();
        try
        {
            var projects = store.Read(s => s.Projects.Values.Where(p => p.AgyProject != "" && Directory.Exists(p.Root)).ToArray());
            var keys = projects.Select(p => p.Key).ToArray();
            if (Window() == 0)
            {
                bool installed = Clients.Antigravity != null;
                Info = new(installed ? "未打开，登录待核实" : "未安装", "", false, false, keys, Now);
                Keep(job, "Antigravity 已关闭，保留原线程占用，未重发");
                return;
            }
            var native = Adapter(job?.Root ?? projects.FirstOrDefault()?.Root ?? store.Root);
            var state = native.Inspect(job == null ? "" : Marker(job));
            if (job != null && !Observe(job, state))
                Keep(job, "原线程当前不可见或状态已变化，请回到原生会话核对");
            bool other = (state.Busy || state.State is "running" or "waiting") && (job == null || job.Thread != state.Thread);
            var model = state.Model.Split(". Applies to ", StringSplitOptions.None)[0];
            string detail = state.Detail != "" ? state.Detail : state.Draft ? "有未发送草稿" : other ? "本机原生线程在执行" : model == "" ? "登录与模型待核实" : "桌面已就绪";
            Info = new(detail, model, state.Detail == "" && !state.Draft && model != "", other, keys, Now, other ? state.Thread : "");
        }
        catch (Exception ex)
        {
            Info = new("待核对 · " + Short(ex.Message, 110), "", false, true, Info.Projects, Now);
            Keep(job, "读取不到原生状态 · " + Short(ex.Message, 100));
        }
        finally { gate.Release(); }
    }
    public async Task Focus(Job j, Action ensure)
    {
        string project = RequireBinding(j);
        Require(await gate.WaitAsync(3500), "Antigravity 正在处理其他请求，请稍后再打开");
        try
        {
            void Recheck()
            {
                ensure();
                Require(RequireBinding(j) == project, "项目关联已改变，已停止切换应用");
            }
            Recheck();
            var native = await Open(j.Root, Recheck);
            native.SelectThread(j.Thread, project, ensure: Recheck);
        }
        finally { gate.Release(); }
    }
    public async Task<NativeCheck> Check(Job j)
    {
        if (!await gate.WaitAsync(1000))
            return NativeCheck.For(j, "unavailable", "原生应用正在进行其他操作，请稍后核对。");
        try
        {
            if (Window() == 0 || !Screen.Available())
                return NativeCheck.For(j, "not_visible", "原生窗口未打开或桌面不可见。没有启动应用或切换会话。");
            if (RequireBinding(j) != j.NativeProject)
                return NativeCheck.For(j, "mismatch", "项目关联已变化，请核对本机项目。");
            var view = Adapter(j.Root).Inspect(Marker(j));
            return j.State == "paused" ? PauseProof.FromDesktop(j, view) : NativeCheck.FromDesktop(j, view);
        }
        finally { gate.Release(); }
    }
    public async Task<string> ReadResult(Job j)
    {
        Require(j.State == "done" || j.State == "resolved" && j.Turn != "", "尚未确认原生答复");
        string project = RequireBinding(j);
        await gate.WaitAsync();
        try
        {
            return Adapter(j.Root).ReadReply(j.Thread, project, Marker(j));
        }
        finally { gate.Release(); }
    }
}
