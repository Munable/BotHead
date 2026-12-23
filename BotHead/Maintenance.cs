namespace BotHead;

// A closed set of operations on the two native clients. The wire never takes
// executable paths, command lines, update URLs, or credentials.
internal record ServiceOrder(string Id, string Owner, string Client, string Action, string State, string Message, long At)
{
    public bool Pending => State is "queued" or "running";
}
internal record ClientHealth(string Version, string Registration, string Message, bool Running);
internal record MaintenanceView(ClientHealth Codex, ClientHealth Antigravity, ServiceOrder? Order);
internal sealed partial class Maintenance : IDisposable
{
    readonly Studio studio;
    readonly object gate;
    readonly CancellationTokenSource life = new();
    readonly SemaphoreSlim checks = new(1, 1);
    volatile bool running;
    public volatile ClientHealth Codex = new("", "unknown", "正在核对", false), Agy = new("", "unknown", "正在核对", false);
    readonly RecoveryWatch recovery = new();
    public Maintenance(Studio studio, object gate)
    {
        this.studio = studio;
        this.gate = gate;
        var existing = Order;
        if (existing is { State: "running" })
            Set(existing with
            {
                State = "check",
                Message = "维护途中应用重启，已停止重试，请核对客户端状态",
                At = Now
            });
    }
    public ServiceOrder? Order => studio.Store.Read(s => s.Service);
    public bool Busy => running;
    public MaintenanceView Status(string? peer)
    {
        var o = Order;
        if (peer != null && peer != o?.Owner)
            o = null;
        return new(Codex, Agy, o);
    }
    internal static string Label(string action) => action switch
    {
        "open" => "打开应用",
        "close" => "退出应用",
        "restart" => "重启应用",
        "check" => "检查更新",
        "upgrade" => "更新并打开",
        "reload" => "重连 MCP",
        _ => throw new InvalidOperationException("不支持的维护动作")
    };
    void Set(ServiceOrder next)
    {
        studio.Store.Change(s => s.Service = next);
        studio.Store.Note("维护 " + next.Client + " · " + Label(next.Action) + " · " + next.Message);
    }
    Access? Grant(string owner) => owner == studio.Identity.Key ? new(true, true, true, true, true) :
        studio.Store.Find(owner) is Friend peer ? studio.Hub?.Effective(owner,peer.Grant)??peer.Grant : null;
    internal static void Authorize(string client, string action, Access? access)
    {
        Require(client is "codex" or "antigravity", "客户端不可用");
        _ = Label(action);
        Require(access?.Maintain == true, "没有客户端维护权限");
        if (action == "upgrade")
            Require(access?.Updates == true, "没有更新权限");
    }
    public ServiceOrder Submit(string owner, string client, string action, string id)
    {
        lock (gate)
        {
            Authorize(client, action, Grant(owner));
            Require(Guid.TryParseExact(id, "N", out _), "需要维护编号");
            if (Order is ServiceOrder last)
            {
                if (last.Id == id && last.Owner == owner)
                {
                    Require(last.Client == client && last.Action == action, "请求与原维护编号不一致");
                    return last;
                }
                Require(!last.Pending, "还有未结束的维护操作");
            }
            var next = new ServiceOrder(id, owner, client, action, "queued", "已登记，等待核对占用", Now);
            Set(next);
            return next;
        }
    }
    public void Cancel(string owner, string id)
    {
        lock (gate)
        {
            var next = Order ?? throw new InvalidOperationException("未找到维护请求");
            Require(next.Id == id && (next.Owner == owner || owner == studio.Identity.Key) && next.State == "queued", "维护已开始，或无权取消");
            Set(next with
            {
                State = "cancelled",
                Message = "已撤回维护",
                At = Now
            });
        }
    }
    internal static string? Waiting(ServiceOrder order, bool reserved, bool controlled, bool busy, bool other)
    {
        if (reserved)
            return "本机已留给自己";
        if (controlled)
            return "正在接管或配置客户端";
        if (order.Action is "open" or "check")
            return null;
        if (busy)
            return "等待工作结束或核对原线程";
        if (other)
            return "等待本机原生会话结束或状态核实";
        return null;
    }
    public void Tick()
    {
        lock (gate)
        {
            if (running || Order is not { State: "queued" } next)
                return;
            try
            {
                Authorize(next.Client, next.Action, Grant(next.Owner));
            }
            catch
            {
                Set(next with
                {
                    State = "cancelled",
                    Message = "维护授权已撤销",
                    At = Now
                });
                return;
            }
            string? block = Blocked(next);
            if (block != null)
            {
                if (next.Message != block)
                    Set(next with
                    {
                        Message = block,
                        At = Now
                    });
                return;
            }
            next = next with
            {
                State = "running",
                Message = "正在" + Label(next.Action),
                At = Now
            };
            Set(next);
            running = true;
            _ = Task.Run(() => Execute(next));
        }
    }
    async Task Execute(ServiceOrder order)
    {
        var state = "done";
        string text;
        try
        {
            RequireCurrent(order);
            string name = order.Client;
            if (order.Action == "check")
                text = await CheckUpdate(name);
            else if (order.Action == "reload")
            {
                var m = await Integration.Check(name);
                Require(m.State == "current", "请先在目标机连接当前版本的 MCP · " + m.Message);
                if (name == "codex")
                {
                    await BeforeChange(order);
                    var tools = await studio.Codex.Reload();
                    Require(tools.Contains("bothead"), "已请求重载，原生核心未报告 BotHead 工具");
                    text = "Codex 核心已重载 MCP 并确认 bothead，已打开的对话可能需要刷新";
                }
                else
                {
                    await Restart(order);
                    text = "Antigravity 已重新打开，工具是否可用需在原生对话核对";
                }
            }
            else if (order.Action == "upgrade")
                text = await Upgrade(order);
            else if (order.Action == "open")
                text = await Open(name, order);
            else if (order.Action == "close")
            {
                await Close(order);
                text = "已核对，客户端窗口已关闭";
            }
            else
            {
                await Restart(order);
                text = "已重新打开，未重发任何任务";
            }
        }
        catch (Exception ex) { state = "check"; text = "请核对 · " + Short(ex.GetBaseException().Message, 160); }
        finally { await Refresh(); }
        lock (gate)
        {
            running = false;
            if (Order?.Id == order.Id)
                Set(order with
                {
                    State = state,
                    Message = text,
                    At = Now
                });
        }
    }
    public async Task Refresh()
    {
        if (!await checks.WaitAsync(0))
            return;
        try
        {
            Clients.RefreshInstall();
            async Task<ClientHealth> Read(string name)
            {
                string? path = Clients.AppPath(name);
                if (path == null)
                    return new("", "unavailable", "未安装桌面应用", false);
                var registration = await Integration.Check(name);
                return new(VersionOf(name), registration.State, registration.Message, Clients.IsOpen(name));
            }
            Codex = await Read("codex");
            Agy = await Read("antigravity");
        }
        catch (Exception ex) { studio.Store.Note("客户端检测 · " + Short(ex.Message)); }
        finally { checks.Release(); }
    }
    static string VersionOf(string client)
    {
        try
        {
            var path = Clients.AppPath(client);
            if (path == null)
                return "";
            if (client == "codex")
            {
                var version = Regex.Match(path, @"OpenAI\.Codex_([0-9.]+)_", RegexOptions.IgnoreCase);
                return version.Success ? version.Groups[1].Value : "";
            }
            return FileVersionInfo.GetVersionInfo(path).ProductVersion?.Split('+')[0] ?? "";
        }
        catch { return ""; }
    }
    static async Task Until(Func<bool> ready, int seconds, string why)
    {
        long start = Environment.TickCount64;
        while (!ready())
        {
            if (Environment.TickCount64 - start >= seconds * 1000L)
                throw new IOException(why);
            await Task.Delay(500);
        }
    }
    async Task<string> Open(string client, ServiceOrder? order = null)
    {
        if (Clients.IsOpen(client))
            return "应用窗口已打开，未切换会话";
        if (order != null)
            RequireCurrent(order);
        bool cold = !Clients.Running(client);
        Clients.Open(client);
        await Until(() => Clients.IsOpen(client), 30, "未能确认应用窗口，请核对安装与登录");
        if (cold)
            Track(client);
        return "已确认应用窗口，原会话与运行状态单独核对";
    }
    async Task Close(ServiceOrder order)
    {
        // This is a normal close request. A prompt, a tray resident or a client
        // that refuses to quit is left intact, never killed.
        string client = order.Client;
        await BeforeChange(order);
        using var app = Clients.AppProcess(client);
        if (app == null)
        {
            Require(!Clients.Running(client), "未找到可正常退出的窗口，应用可能仍在后台，未强制结束");
            return;
        }
        RequireCurrent(order);
        lock (gate)
            recovery.Stop(client);
        Require(app.CloseMainWindow(), "应用不接受退出请求，请检查是否有待处理的对话框");
        await Until(() => app.HasExited, 18, "客户端仍在运行，可能已收起到托盘或有未保存的工作，未强制结束");
    }
    async Task Restart(ServiceOrder order)
    {
        await Close(order);
        await Open(order.Client, order);
    }
    static string Winget
    {
        get
        {
            var p = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "WindowsApps", "winget.exe");
            Require(File.Exists(p), "请在本机 Microsoft Store 检查更新");
            return p;
        }
    }
    const string ProductId = "9PLM9XGG6VKS";
    async Task<string> CheckUpdate(string name)
    {
        if (name == "antigravity")
        {
            Require(Clients.IsOpen(name), "请先打开 Antigravity 再核对更新提示");
            return new AntigravityDesktop(Antigravity.Window(), studio.Store.Root).UpdateOffered(false)
                ? "官方客户端已提供重启更新" : "当前窗口未显示可更新提示";
        }
        try
        {
            string list = await Clients.Run(Winget, Home, ["list", "--id", ProductId, "--exact", "--source", "msstore", "--upgrade-available", "--disable-interactivity"], 55);
            return list.Contains(ProductId, StringComparison.OrdinalIgnoreCase) ? "Microsoft Store 列出可用更新" : "商店未列出适用的更新";
        }
        catch { throw new InvalidOperationException("商店未返回可验证的版本清单，请在本机 Microsoft Store 核对"); }
    }
    async Task<string> Upgrade(ServiceOrder order)
    {
        string name = order.Client;
        string version = VersionOf(name);
        Require(version != "", "无法确认已安装的版本");
        if (name == "antigravity")
        {
            Require(Clients.IsOpen(name), "请先打开 Antigravity 核对更新");
            await BeforeChange(order);
            lock (gate)
                recovery.Stop(name);
            Require(new AntigravityDesktop(Antigravity.Window(), studio.Store.Root).UpdateOffered(true), "原生窗口没有可确认的重启更新按钮");
        }
        else
        {
            Require((await CheckUpdate(name)).Contains("列出可用更新"), "商店未列出可用更新");
            await Close(order);
            try
            {
                RequireCurrent(order);
                await Clients.Run(Winget, Home, ["upgrade", "--id", ProductId, "--exact", "--source", "msstore", "--disable-interactivity"], 300);
            }
            finally { Clients.RefreshInstall(); await Open(name, order); }
        }
        await Until(() => VersionOf(name) != "" && VersionOf(name) != version && Clients.IsOpen(name), 95,
            "未确认版本变化及窗口重开，未自动重试");
        Track(name);
        return "版本 " + version + " → " + VersionOf(name) + "，已重开，原生会话能力待复核";
    }
    // Start watching only processes opened by a user-requested action.
    public void WatchOpened(string client)
    {
        long revision;
        lock (gate)
            revision = recovery.Revision(client);
        _ = Task.Run(() => Fire(async () =>
        {
            for (int i = 0; i < 40 && !life.IsCancellationRequested; i++)
            {
                await Task.Delay(700, life.Token);
                if (Clients.IsOpen(client))
                {
                    Track(client, revision);
                    return;
                }
            }
        }, ex => { if (!life.IsCancellationRequested) studio.Store.Note(client + " 未能核对窗口 · " + Short(ex.Message)); }));
    }
    void Track(string client, long? expected = null)
    {
        var process = Clients.AppProcess(client);
        if (process == null)
            return;
        try
        {
            var run = ClientRun.Capture(client, process);
            lock (gate)
            {
                if (!recovery.Attach(run, expected ?? recovery.Revision(client)))
                {
                    process.Dispose();
                    return;
                }
            }
            _ = Task.Run(() => ObserveExit(process, run));
        }
        catch
        {
            process.Dispose();
            studio.Store.Note(client + " 未能核对本次启动，正常使用不受影响，异常退出后暂不自动打开");
        }
    }
    async Task ObserveExit(Process process, ClientRun run)
    {
        string client = run.Client;
        try
        {
            int code;
            using (process)
            {
                await process.WaitForExitAsync(life.Token);
                code = process.ExitCode;
            }
            bool confirmed = false;
            if (code != 0)
            {
                for (int i = 0; i < 3 && !confirmed; i++)
                {
                    await Task.Delay(i == 0 ? 3500 : 2200, life.Token);
                    lock (gate)
                        if (!recovery.Watching(run))
                            return;
                    if (Clients.Running(client))
                        break;
                    confirmed = run.HasFailure();
                }
            }
            Task<string>? started = null;
            lock (gate)
            {
                if (!recovery.Watching(run))
                    return;
                bool available = code != 0 && !life.IsCancellationRequested && !Busy && !studio.ServiceBusy && !studio.Control.Busy &&
                    !studio.Store.Read(s => s.Reserved) && Order?.Pending != true && !Clients.Running(client) && Screen.Available();
                switch (recovery.Finished(run, code, confirmed, available, Environment.TickCount64))
                {
                    case RecoveryDecision.Unconfirmed:
                        studio.Store.Note(client + " 退出原因未核实，保持关闭");
                        break;
                    case RecoveryDecision.Limit:
                        studio.Store.Note(client + " 五分钟内已尝试恢复两次，停止自动打开");
                        break;
                    case RecoveryDecision.Reopen:
                        studio.Store.Note(client + " 已核实本次应用故障，尝试重新打开，不重发目标");
                        running = true;
                        started = Open(client);
                        break;
                }
            }
            if (started != null)
            {
                try
                {
                    await started;
                }
                finally { lock (gate) running = false; }
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception e)
        {
            lock (gate)
                if (recovery.Watching(run))
                    recovery.Stop(client);
            studio.Store.Note(client + " 未能核实或恢复本次退出，不再重试 · " + Short(e.Message));
        }
    }
    public void Dispose() => life.Cancel();
}
