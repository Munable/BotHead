namespace BotHead;

internal sealed partial class Studio
{
    sealed record Transmission(string Machine, string Digest, Lazy<Task<Job>> Result);
    readonly ConcurrentDictionary<string, Transmission> sending = new();

    // Within this process all callers share one network submission. After
    // restart the durable receipt, not the in-memory task, is authoritative.
    public async Task<Job> Dispatch(string machine, Ticket ticket, string origin = "tool")
    {
        string id = WorkQueue.RequestId(Identity.Key, ticket.Key);
        string digest = WorkQueue.Digest(ticket);
        var candidate = new Transmission(machine, digest, new(() => Deliver(machine, ticket, id, digest, origin)));
        var current = sending.GetOrAdd(id, candidate);
        Require(current.Digest == digest && current.Machine == machine,
            "该请求编号正在投递，不可更换目标或内容 · " + id);
        try
        {
            return await current.Result.Value;
        }
        finally { sending.TryRemove(new KeyValuePair<string, Transmission>(id, current)); }
    }

    internal object DeliveryStatus(string caller, JsonObject request)
    {
        string id = request.Str("id");
        if (request.Flag("checkMissing"))
        {
            string key = request.Str("requestId");
            Require(key.Length is >= 4 and <= 100 && WorkQueue.RequestId(caller, key) == id, "原请求编号不匹配");
            if (Store.FindJob(id) == null)
                return new
                {
                    missingReceipt = true,
                    id,
                    owner = caller,
                    requestId = key
                };
        }
        return Queue.Get(caller, id);
    }

    static bool MayResubmit(Outgoing prior) => prior.State == "unknown" ||
        prior.Snapshot is Job j && JobEvidence.Read(j).Delivery == "declined";
    async Task<Job?> CheckDelivery(Link link, Outgoing saved, string request)
    {
        string id = saved.Id;
        JsonObject response;
        try
        {
            response = await link.Call("query", new
            {
                id,
                checkMissing = true,
                requestId = request
            }, 18);
        }
        catch (Exception ex)
        {
            throw new IOException("原收件记录尚未核对，本次未重新投递 · " + id + " · " + Short(ex.Message, 120), ex);
        }
        if (response.Flag("missingReceipt"))
        {
            Require(response.Str("id") == id && response.Str("owner") == Identity.Key &&
                response.Str("requestId") == request && link.Live && Network.Get(link.Peer.Id) == link,
                "未确认对应电脑和请求，本次未重新投递 · " + id);
            Require(MayResubmit(saved),
                "对方缺少一条此前已确认的回执，未重新投递。请核对原线程 · " + id);
            return null;
        }
        var prior = response.As<Job>();
        Require(ReceiptMatches(prior, id, Identity.Key, saved.Digest, request),
            "原回执与请求不匹配，未重新投递 · " + id);
        Remember(saved.Peer, prior);
        return Store.Read(s => s.Sent[id].Snapshot) ?? prior;
    }

    async Task<Job> Deliver(string machine, Ticket ticket, string id, string digest, string origin)
    {
        var previous = Store.Read(s => s.Sent.GetValueOrDefault(id));
        var link = Select(machine == "auto" && previous != null ? previous.Peer : machine, ticket.Project, ticket.Client, ticket.Mode, ticket.Model, ticket.Tools);
        Require(Hub==null || Hub.NativeTarget(link.Peer.Id),"请在主机启用资源，并在对应执行端明确开放原生 AI 委派。");
        if (previous != null)
        {
            Require(previous.Digest == digest && previous.Peer == link.Peer.Id, "同一请求编号不可更换目标或内容");
            if (await CheckDelivery(link, previous, ticket.Key) is { } found)
                return found;
        }
        lock (receiptLock)
        {
            var current = Store.Read(s => s.Sent.GetValueOrDefault(id));
            if (current != null)
            {
                Require(current.Peer == link.Peer.Id && current.Digest == digest, "请求记录已变化，请查原编号 · " + id);
                if (!MayResubmit(current))
                    return current.Snapshot ?? throw new InvalidOperationException("请核对已送达的原任务 · " + id);
                Require(previous != null, "同编号的工作已登记，请先核对回执 · " + id);
            }
            var description = ticket with
            {
                Files = ticket.Files?.Select(f => f with { Body = [] }).ToArray()
            };
            var pending = new Job(id, Identity.Key, description, "unknown", "正在核对回执，请勿改号重发", Now, Now, Digest: digest);
            Store.Change(s => s.Sent[id] = new(link.Peer.Id, id, digest, "unknown", ticket.Title, Now, pending, current?.Origin ?? origin));
        }
        Job j;
        try
        {
            j = (await link.Call("submit", ticket, 45)).As<Job>();
        }
        catch (IOException) { throw new IOException("回执不明，请凭原任务编号核对 · " + id); }
        catch (InvalidOperationException ex)
        {
            if (Store.Read(s => s.Sent[id].Snapshot) is Job pending && pending.State == "unknown")
                Remember(link.Peer.Id, pending with
                {
                    State = "rejected",
                    Reason = "对方未接收 · " + Short(ex.Message),
                    Updated = Now
                });
            throw;
        }
        Require(ReceiptMatches(j, id, Identity.Key, digest, ticket.Key), "回执与目标不匹配，请核对原任务编号 · " + id);
        Remember(link.Peer.Id, j);
        for (int i = 0; i < 16 && j.State is "queued" or "preparing" or "sending"; i++)
        {
            if (j.State == "queued" && i >= 2)
                break;
            await Task.Delay(380);
            try
            {
                var next = (await link.Call("query", new
                {
                    id
                })).As<Job>();
                if (!ReceiptMatches(next, id, Identity.Key, digest, ticket.Key))
                    break;
                j = next;
            }
            catch { break; }
        }
        Remember(link.Peer.Id, j);
        return Store.Read(s => s.Sent.GetValueOrDefault(id)?.Snapshot) ?? j;
    }
}
