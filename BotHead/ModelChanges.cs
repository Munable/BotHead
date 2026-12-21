namespace BotHead;

// The app can report a route change before or after turn/start returns.
// Match by thread and turn. A late notification from an earlier round
// must not mark the next job on a resumed thread.
internal sealed class ModelChanges
{
    readonly ConcurrentDictionary<string, (string Turn, string From, string To)> pending = new();
    internal Job Observe(Job j, JsonObject notice)
    {
        if (j.Terminal || j.Thread == "" || notice.Str("threadId") != j.Thread)
            return j;
        var turn = notice.Str("turnId");
        if (turn == "" || j.Turn != "" && j.Turn != turn)
            return j;
        pending[j.Id] = (turn, Short(notice.Str("fromModel"), 100), Short(notice.Str("toModel"), 100));
        return Confirm(j);
    }
    internal Job Confirm(Job j)
    {
        if (j.Turn == "" || !pending.TryRemove(j.Id, out var route) || j.Terminal || j.Turn != route.Turn)
            return j;
        var before = j.InitialModel != "" ? j.InitialModel : j.Model != "" ? j.Model : route.From != "" ? route.From : "未知";
        return j with
        {
            InitialModel = before,
            Model = route.To == "" ? "未知" : route.To,
            LastConfirmed = Now
        };
    }
    internal void Forget(string id) => pending.TryRemove(id, out _);
    internal void Clear() => pending.Clear();
}
