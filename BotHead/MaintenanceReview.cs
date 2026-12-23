namespace BotHead;

// A service request can spend minutes waiting for an application or a store.
// A queue admission is not permission to close a newly busy client.
internal sealed partial class Maintenance
{
    internal static bool ChangesClient(string action) => action is "restart" or "close" or "upgrade" or "reload";

    internal static bool CheckExternal(string client, CodexInfo code, AgyInfo ag, long now) =>
        client == "codex"
            ? Availability.Unknown(code, now) || code.External.Length != 0
            : Availability.Unknown(ag, now) || ag.OtherWork || ag.Status is "有未发送草稿" or "未找到消息框";

    string? Blocked(ServiceOrder order)
    {
        if(studio.Hub?.Occupied==true) return "等待资源任务结束";
        bool own = order.Owner == studio.Identity.Key;
        var jobs = studio.Store.Read(s => s.Jobs.Values.Where(j => j.Busy).ToArray());
        bool busy = jobs.Any(j => j.Request.Client == order.Client || j.Request.Exclusive);
        string? reason = Waiting(order, !own && studio.Store.Read(s => s.Reserved),
            studio.Control.Busy || studio.ServiceBusy, busy, CheckExternal(order.Client, studio.Codex.Info, studio.Agy.Info, Now));
        if (reason == null && order.Action == "open" && studio.Queue.Exclusive && jobs.Any(j => j.State != "hold"))
            return "等待当前独占工作结束后打开应用";
        return reason;
    }

    internal void RequireCurrent(ServiceOrder order)
    {
        lock (gate)
        {
            Require(!life.IsCancellationRequested && Order is { State: "running" } active &&
                active.Id == order.Id && active.Owner == order.Owner && active.Client == order.Client && active.Action == order.Action,
                "维护请求已失效，请查看当前维护记录");
            Authorize(order.Client, order.Action, Grant(order.Owner));
            if (Blocked(order) is string reason)
                throw new InvalidOperationException("维护条件变化，后续操作已停止。" + reason);
        }
    }

    // Re-read the native state immediately before an operation which can
    // interrupt a thread. A concurrent or failed refresh cannot grant access.
    internal async Task BeforeChange(ServiceOrder order)
    {
        RequireCurrent(order);
        if (!ChangesClient(order.Action))
            return;
        var before = Now;
        if (order.Client == "codex")
        {
            var prior = studio.Codex.Info;
            await studio.Codex.Refresh(false);
            var current = studio.Codex.Info;
            Require(!ReferenceEquals(prior, current) && current.Checked >= before &&
                !studio.Codex.HasExternalWriter(), "尚未确认 Codex 可以安全维护，原生写入或状态待核对");
        }
        else
        {
            var prior = studio.Agy.Info;
            await studio.Agy.Refresh();
            var current = studio.Agy.Info;
            Require(!ReferenceEquals(prior, current) && current.Checked >= before,
                "尚未取得新的 Antigravity 状态，未继续维护");
        }
        RequireCurrent(order);
    }
}
