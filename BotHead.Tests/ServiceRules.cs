using BotHead;
using System.Text.Json;
using static BotHead.Util;
internal static partial class Tests
{
    static void ServiceRules(string temp)
    {
        long now = Now;
        var code = new CodexInfo("1", "已登录", true, [], [], [], now);
        var ag = new AgyInfo("未打开，登录待核实", "", false, false, [], now);
        string State(CodexInfo c, AgyInfo a, bool codex = true, bool agy = true) =>
            Availability.Describe(false, false, false, [], c, a, codex, agy, now);
        Check(State(code, ag) == "空闲" && State(code with
        {
            Checked = now - 85000
        }, ag) == "核对中", "过期的客户端清单不视为空闲");
        Check(State(code with
        {
            Status = "核对失败 · 中断"
        }, ag) == "核对中" && State(code, ag with
        {
            Checked = now + 120000
        }) == "核对中", "状态读取失败和时钟回拨不放开独占调度");
        Check(State(code with
        {
            Checked = 0
        }, ag, false) == "空闲" && State(code, ag with
        {
            Checked = 0
        }, true, false) == "空闲", "没有安装的另一客户端不阻塞已就绪的客户端");
        Check(State(code, ag with
        {
            OtherWork = true,
            Checked = 0
        }) == "占用", "已有原生会话的占用不会因超时丢失");
        var access = new Access(true, true, true);
        Check(Denied(() => Maintenance.Authorize("codex", "open", access)), "派活与接管授权不包含远程维护");
        var manage = access with
        {
            Maintain = true
        };
        Check(Denied(() => Maintenance.Authorize("codex", "upgrade", manage)), "执行更新需要单独授权");
        Check(Denied(() => Maintenance.Authorize("custom", "open", manage)) && Denied(() => Maintenance.Authorize("codex", "custom", manage)), "维护仅允许固定的客户端和动作");
        var plan = new ServiceOrder(Id(), "A", "antigravity", "restart", "queued", "", Now);
        using (var test = new Studio(Path.Combine(temp, "service-review"), Free()))
        {
            var order = plan with
            {
                State = "running"
            };
            var allowed = manage with
            {
                Updates = true
            };
            var owner = new Friend(order.Owner, "发起端", "127.0.0.1", allowed, "测试");
            test.Store.Change(s => { s.Friends[owner.Id] = owner; s.Service = order; });
            test.Codex.Info = code;
            test.Agy.Info = ag;
            test.Service.RequireCurrent(order);
            bool Blocked() => Denied(() => test.Service.RequireCurrent(order));
            Check(Denied(() => test.Service.RequireCurrent(order with { Id = Id() })) &&
                Denied(() => test.Service.RequireCurrent(order with { Action = "close" })) &&
                Denied(() => test.Service.RequireCurrent(order with { Owner = test.Identity.Key })),
                "执行中的维护请求仍核对编号、操作和发起方");
            test.Store.Change(s => s.Reserved = true);
            Check(Blocked(), "等待商店期间改为自用会阻止后续维护");
            test.Store.Change(s => { s.Reserved = false; s.Friends[owner.Id] = owner with { Grant = access }; });
            Check(Blocked(), "维护开始后撤销管理权也会阻止后续操作");
            test.Store.Change(s => s.Friends[owner.Id] = owner);
            test.Agy.Info = ag with
            {
                Status = "有未发送草稿"
            };
            bool draft = Blocked();
            test.Agy.Info = ag with
            {
                Status = "未找到消息框"
            };
            Check(draft && Blocked(), "等待期间出现草稿或无法核实消息框时不关闭应用");
            test.Agy.Info = ag with
            {
                OtherWork = true
            };
            Check(Blocked(), "开始后出现原生活动也须停止维护");
            test.Agy.Info = ag;
            order = order with
            {
                Client = "codex",
                Action = "upgrade"
            };
            test.Store.Change(s => { s.Service = order; s.Friends[owner.Id] = owner with { Grant = manage }; });
            Check(Blocked(), "安装更新前复查独立更新权限");
            test.Store.Change(s => s.Friends[owner.Id] = owner);
            test.Service.RequireCurrent(order);
            test.Codex.Info = code with
            {
                External = [new NativeThread(Id(), "工作", "model", "default", "工作中", "lab", now)]
            };
            Check(Blocked(), "维护执行前发现新 Codex 回合，停止影响该应用的操作");
            test.Codex.Info = code;
            test.Store.Change(s => s.Service = order with { State = "cancelled" });
            Check(Blocked() && Maintenance.ChangesClient("reload") && !Maintenance.ChangesClient("check"),
                "已撤销的维护失效，入口重连与只读检查独立处理");
        }
        Check(Maintenance.Waiting(plan, false, false, false, true) != null && Maintenance.Waiting(plan, false, false, true, false) != null, "维护避开本机线程与独占工作");
        Check(Maintenance.Waiting(plan, true, false, false, false) != null && Maintenance.Waiting(plan, false, true, false, false) != null, "自用和接管优先于远端维护");
        Check(Maintenance.Waiting(plan with
        {
            Action = "open"
        }, false, false, true, false) == null, "故障恢复允许重新打开客户端");
        Check(Integration.Parse("antigravity", @"bothead  stdio enabled  C:\Program Files\BotHead\BotHead.exe --mcp").State == "moved", "识别含空格的旧入口");
        Check(Integration.Parse("antigravity", "another stdio enabled executable").State == "missing", "保留其他工具");
        Check(Integration.Parse("antigravity", @"bothead stdio enabled C:\Apps\BotHead.exe --mcp-full") is {State:"manual",Full:true} &&
            !Integration.Parse("codex", """{"name":"bothead","transport":{"type":"stdio","command":"BotHead.exe","args":["--mcp-full"]}}""").CanRegister,
            "保留手工选择的完整入口与原生客户端逐项授权");
        Check(!Integration.Parse("codex", """{"name":"bothead","transport":{"type":"http"}}""").CanRegister, "不覆盖用户已有的同名 MCP");
        Check(!Integration.Parse("codex", """{"name":"bothead","enabled":false,"transport":{"type":"stdio","command":"BotHead.exe","args":["--mcp"]}}""").CanRegister, "不会重新启用手动停用的服务");
        var store = new Store(Path.Combine(temp, "pause"));
        string peer = Id();
        store.Change(s => s.Friends[peer] = new(peer, "测试机", "127.0.0.1", access, "测试机"));
        var queue = new WorkQueue(store, new());
        var t = new Ticket("desk-test", "lab", "测试", "不能复制的初始目标", "codex", "persistent");
        var item = queue.Receive(peer, t);
        Check(Denied(() => queue.Continue(peer, item.Id)), "无法对未启动的工作发送恢复指令");
        queue.Update(item.Id, j => j with { State = "paused", Thread = Id(), Turn = Id(), Started = Now });
        queue = new WorkQueue(new Store(store.Root), new());
        var prior = queue.Get(peer, item.Id);
        Check(prior.State == "paused", "重启不会自动恢复键鼠或暂停的任务");
        queue.Controlled = () => true;
        Check(Denied(() => queue.Continue(peer, item.Id)), "接管期间禁止恢复任务");
        queue.Controlled = () => false;
        var next = queue.Continue(peer, item.Id);
        Check(next.Thread == prior.Thread && next.PriorTurn == prior.Turn && next.Request.Goal != prior.Request.Goal && next.Request.Mode == prior.Request.Mode, "继续操作保留原生线程和模式，不重发初始目标");
        Check(queue.Continue(peer, item.Id).Id == next.Id, "重复请求继续不会添加两轮");
        Check(queue.Get(peer, item.Id).State == "paused" && next.State == "queued", "恢复请求等待原生提交期间仍保留暂停记录");
        Check(Denied(() => queue.ResolveManually(item.Id)), "提交前不能提前确认原暂停工作结束");
        queue.Withdraw(peer, next.Id);
        Check(queue.Get(peer, item.Id).State == "paused", "撤回恢复请求后仍能继续原线程");
        var attempt = Id();
        var retry = queue.Continue(peer, item.Id, attempt);
        Check(retry.Id != next.Id && queue.Continue(peer, item.Id, Id()).Id == retry.Id, "明确重试使用新编号，重复点击仅保留一条在途请求");
        queue.Update(retry.Id, j => j with { State = "preparing" });
        var begun = queue.BeginSubmit(retry, x => x with { State = "sending" });
        Check(queue.Get(peer, item.Id).State == "resolved" && begun.State == "sending", "原生提交前原子更新暂停回合及新请求");
        Check(queue.Continue(peer, item.Id, attempt).Id == retry.Id, "续作回执重试不会额外提交");
        var encoded = JsonSerializer.Serialize(Bridge.McpValue("bothead_job", Obj(prior)), Json);
        Check(encoded.Contains(prior.Id) && encoded.Contains("startedAt") && !encoded.Contains("goal") && !encoded.Contains("root"), "MCP 查询仅返回必要状态");
    }
}
