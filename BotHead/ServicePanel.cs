using System.Windows;
using System.Windows.Controls;
using static BotHead.Ui;
namespace BotHead;

internal sealed class ServicePanel
{
    readonly Window owner;
    readonly Studio studio;
    readonly Friend? peer;
    readonly Func<string, Task<McpCheck>> probe;
    readonly List<Action<Device?>> refresh = [];
    readonly TextBlock step = Text("", 13, "Ink", true, true);
    readonly TextBlock result = Text("", 13, "Sub", false, true);
    readonly Button cancel;
    readonly Border foot;
    string pending = "";
    Device? Device => peer == null ? studio.Status() : studio.Remote.GetValueOrDefault(peer.Id);
    public StackPanel Body { get; } = Stack();
    public ServicePanel(Window owner, Studio studio, Friend? peer = null, Func<string, Task<McpCheck>>? localProbe = null)
    {
        this.owner = owner;
        this.studio = studio;
        this.peer = peer;
        probe = localProbe ?? McpProbe.Check;
        Body.Children.Add(Text(peer == null ? "原生对话入口" : "原生应用", 17, "Ink", true));
        Body.Children.Add(Text(peer == null ? "自检只核对本机工具。请将“查状态”示例发到原生对话，再按客户端提示确认工具请求。" :
            "维护操作需对方授权。退出和重启会等相关工作结束。", 13, "Sub", false, true).Space(0, 5, 0, 3));
        foreach (var client in new[] { "codex", "antigravity" })
            Add(client);
        cancel = AsyncBtn("撤回维护", async () =>
        {
            if (peer == null)
                studio.Service.Cancel(studio.Identity.Key, pending);
            else
                await studio.Select(peer.Id).Call("cancelService", new
                {
                    id = pending
                });
            Update();
        }, "Danger");
        foot = Box(Docked(cancel.Space(8).DockAt(Dock.Right), Stack(step, result.Space(0, 4))), 11, "Tile");
        Body.Children.Add(foot.Space(0, 14));
        Update();
    }
    void Add(string client)
    {
        var title = Text(AppName(client), 15, "Ink", true);
        var status = Text("", 13, "Sub", false, true);
        var plugin = Text("", 13, "Sub", false, true);
        var tools = Text("", 12, "Sub", false, true);
        var receipt = Text("", 12, "Sub", false, true);
        receipt.ToolTip = "仅本次启动期间来自该客户端标识的工具请求。客户端自报名称，不能据此判断哪条对话已获授权。";
        var commands = Row();
        commands.VerticalAlignment = VerticalAlignment.Center;
        var actions = Btn("管理  ▾", () => { });
        actions.Click += (_, _) => Menu(actions, client);
        var register = AsyncBtn("连接 MCP", async () =>
        {
            await Task.Run(() => Integration.Register(client));
            await Task.Run(() => studio.Service.Refresh());
            Update();
            MessageBox.Show(owner, "已核对入口。可以在原生应用中新建对话，或从「管理」重连 MCP。", "BotHead");
        }, "Secondary");
        var diagnostic = Text("", 12, "Sub", false, true);
        diagnostic.Visibility = Visibility.Collapsed;
        var test = AsyncBtn("自检入口", async () =>
        {
            Require(peer == null, "请在本机检查入口");
            diagnostic.Visibility = Visibility.Visible;
            diagnostic.Foreground = Brush("Sub");
            diagnostic.Text = "正在核对本机工具和状态…";
            var report = await Task.Run(() => probe(client));
            diagnostic.Text = "上次自检    " + report.Label;
            diagnostic.Foreground = Brush(report.Ok ? "Green" : "Amber");
        }, "Secondary");
        test.ToolTip = "只检查已登记的本机入口、工具清单和状态响应。不启动 AI 客户端，不发任务。";
        System.Windows.Automation.AutomationProperties.SetName(test, "自检 " + AppName(client) + " 入口");
        if (peer == null)
        {
            commands.Children.Add(register.Space(0, 0, 8));
            commands.Children.Add(test.Space(0, 0, 8));
        }
        commands.Children.Add(actions);
        Body.Children.Add(Rule().Space(0, 14, 0, 13));
        Body.Children.Add(Docked(commands.DockAt(Dock.Right), Stack(title, status.Space(0, 4), plugin.Space(0, 3), tools.Space(0, 5), receipt.Space(0, 4)).Space(0, 0, 10)));
        if (peer == null)
            Body.Children.Add(diagnostic.Space(0, 6));
        refresh.Add(d =>
        {
            bool code = client == "codex";
            ClientHealth? health = code ? d?.ClientsInfo?.Codex : d?.ClientsInfo?.Antigravity;
            string state = code ? d?.Codex.Status ?? "待核对" : d?.AntigravityInfo?.Status ?? "待核对";
            bool installed = health?.Registration != "unavailable" || (code ? d?.Codex.LoggedIn == true : d?.Agy == true);
            bool open = code ? d?.CodexWindow == true : d?.AgyWindow == true;
            bool authorized = peer == null || d?.Allowed.Maintain == true;
            bool online = peer == null || studio.IsFresh(peer.Id);
            title.Text = AppName(client) + (health?.Version is { Length: > 0 } ver ? "    " + Short(ver, 26) : "");
            status.Text = !online ? "设备离线，保留上次状态" : !installed ? "这台电脑未安装 " + AppName(client) :
                (open ? "已打开" : "未打开") + "    ·    " + state;
            status.Foreground = Brush(!online || !installed ? "Sub" : open ? "Green" : "Sub");
            plugin.Text = "MCP    " + (health?.Message ?? "等待核对");
            if (code && d?.Codex.Tools.Contains("bothead") == true && health?.Registration == "current")
                plugin.Text = "MCP    原生核心已列出 BotHead";
            plugin.Foreground = Brush(health?.Registration is "conflict" or "moved" ? "Amber" : "Sub");
            var observed = peer == null ? studio.Dialogue.Latest(client) : null;
            bool current = installed && health?.Registration == "current";
            test.Visibility = current ? Visibility.Visible : Visibility.Collapsed;
            receipt.Visibility = peer == null && (current || observed != null) ? Visibility.Visible : Visibility.Collapsed;
            if (observed != null)
            {
                receipt.Text = "最近调用    " + When(observed.At) + "    ·    " + observed.Action + (observed.Returned ? "已响应" : "未成功");
                receipt.Text += "    ·    " + observed.Hint;
                receipt.Foreground = Brush(observed.Returned && observed.Current ? "Green" : "Amber");
            }
            else if (peer == null)
            {
                receipt.Text = "本次启动后，还没收到来自 " + AppName(client) + " 标识的工具调用";
                receipt.Foreground = Brush("Sub");
            }
            tools.Visibility = code && d?.Codex.Tools.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            if (tools.Visibility == Visibility.Visible)
                tools.Text = "可用 MCP    " + string.Join("   /   ", d!.Codex.Tools);
            plugin.Visibility = installed ? Visibility.Visible : Visibility.Collapsed;
            register.Visibility = installed && health?.Registration is "missing" or "moved" ? Visibility.Visible : Visibility.Collapsed;
            register.Content = health?.Registration == "moved" ? "更新入口" : "连接 MCP";
            actions.IsEnabled = online && authorized && installed;
            actions.Content = !authorized ? "未授权维护" : "管理  ▾";
            actions.ToolTip = !online ? "等待对方上线并核对状态" : !authorized ? "需要在对方电脑的配对权限中开启维护" : null;
            ToolTipService.SetShowOnDisabled(actions, true);
            actions.Visibility = installed ? Visibility.Visible : Visibility.Collapsed;
        });
    }
    void Menu(Button sender, string client)
    {
        var d = Device;
        if (d == null)
            return;
        List<(string, bool, Action)> commands = [];
        void Add(string command, string? label = null) => commands.Add((label ?? Maintenance.Label(command), false,
            async () => { try { await Send(client, command); } catch (Exception ex) { Report(ex); } }
        ));
        bool open = client == "codex" ? d.CodexWindow : d.AgyWindow;
        if (!open)
            Add("open");
        if (open)
        {
            Add("restart");
            Add("close");
        }
        Add("reload", client == "codex" ? "重连 MCP" : "重连 MCP 并重启");
        Add("check");
        if (peer == null || d.Allowed.Updates)
            Add("upgrade");
        if (peer == null)
            commands.Add(("重新检测入口", false, async () => { await Task.Run(() => studio.Service.Refresh()); Update(); }
            ));
        Popup(sender, commands);
    }
    async Task Send(string client, string command)
    {
        var reading = peer == null ? default : studio.Observation(peer.Id);
        Require(peer == null || reading.Fresh(Now), "设备状态已变化，未发出维护请求");
        var d = peer == null ? studio.Status() : reading.Last!;
        Maintenance.Authorize(client, command, d.Allowed);
        string name = AppName(client);
        if (command is "restart" or "close" or "upgrade" || command == "reload" && client == "antigravity")
        {
            string[] active = d.Jobs.Where(j => j.Busy && (j.Request.Client == client || j.Request.Exclusive)).Select(j => j.Request.Title).ToArray();
            var other = client == "codex" ? d.Codex.External.Length : d.AntigravityInfo?.OtherWork == true ? 1 : 0;
            string details = active.Length == 0 && other == 0 ? "执行前还会核对占用和权限。" :
                "等待以下工作结束后执行。\n" + string.Join("\n", active.Take(6).Select(t => Short(t, 64))) +
                (active.Length > 6 ? "\n另有 " + (active.Length - 6) + " 项托管工作" : "") +
                (other > 0 ? "\n另有 " + other + " 项原生工作待核对" : "");
            var action = command == "reload" ? "重启应用以重连 MCP" : Maintenance.Label(command);
            if (MessageBox.Show(owner, d.Name + "   /   " + name + "\n" + action + "。请先保存应用中的草稿。\n" + details +
                (command == "upgrade" ? "\n将通过官方渠道尝试更新，若需要系统授权请在本机处理。" : ""),
                "确认维护", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK)
                return;
        }
        var id = Id();
        if (peer != null)
        {
            var nextReading = studio.Observation(peer.Id);
            Require(nextReading.Fresh(Now) && nextReading.Link == reading.Link,
                "连接已变化，请重新核对设备后维护");
            Maintenance.Authorize(client, command, nextReading.Last?.Allowed);
        }
        var next = peer == null ? studio.Service.Submit(studio.Identity.Key, client, command, id) :
            (await reading.Link!.Call("service", new
            {
                client,
                action = command,
                id
            })).As<ServiceOrder>();
        Show(next);
    }
    void Show(ServiceOrder? order)
    {
        foot.Visibility = order == null ? Visibility.Collapsed : Visibility.Visible;
        if (order == null)
            return;
        pending = order.Id;
        bool current = peer == null || studio.IsFresh(peer.Id);
        var label = order.State switch
        {
            "queued" => "等待中",
            "running" => "执行中",
            "done" => "已完成",
            "cancelled" => "已撤回",
            _ => "待核对"
        };
        step.Text = (current ? "" : "上次记录    ·    ") + AppName(order.Client) + "    /    " +
            Maintenance.Label(order.Action) + "    ·    " + label + "    " + Clock(order.At);
        step.Foreground = Brush(!current ? "Sub" : order.State switch
        {
            "done" => "Green",
            "running" => "Blue",
            "cancelled" => "Sub",
            _ => "Amber"
        });
        result.Text = order.Message;
        cancel.IsEnabled = current;
        cancel.Visibility = order.State == "queued" ? Visibility.Visible : Visibility.Collapsed;
    }
    public void Update(Device? snapshot = null)
    {
        var d = snapshot ?? Device;
        foreach (var fn in refresh)
            fn(d);
        Show(d?.ClientsInfo?.Order);
    }
}
