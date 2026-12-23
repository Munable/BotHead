namespace BotHead;

// The journal is durable. Evidence that a particular worker is still running
// an operation is deliberately short-lived and belongs to one connection.
internal sealed record TaskReading(string State,string Label,string Note,long? ConfirmedAt=null);

internal sealed partial class Station
{
    sealed record Confirmation(string Session,string State,long At,long Tick);
    readonly ConcurrentDictionary<string,Confirmation> confirmations=new();
    readonly ConcurrentDictionary<string,long> downloaded=new();

    internal static string OriginName(string? origin) => origin switch
    {
        "codex"=>"Codex","antigravity"=>"Antigravity","manual"=>"手动运行",
        "experience"=>"本机体验","tool"=>"工具提交",_=>"来源未记录"
    };

    // Called only after matching the original id and packet digest. Device
    // inventory, a live socket and MCP calls never renew this evidence.
    void ConfirmWork(string id,string session,string state,long started)
    {
        if(!Studio.StatusTimely(Stopwatch.GetElapsedTime(started)))return;
        confirmations[id]=new(session,state,Now,Environment.TickCount64);
    }

    internal TaskReading ReadTask(DirectWork work)
    {
        if(work.Receiving && work.State=="done")
            return work.Retrieved ? new("done","主机已取回","主机已确认取回并校验结果。") :
                new("pending","待主机确认","执行端已完成，尚未收到主机的取回确认。");
        if(work.Terminal)return new(work.State,work.Label,work.Note);
        if(work.State=="hold")return new("hold","待核对",work.Note);

        bool local=work.Peer==studio.Identity.Key;
        var session=local ? "" : studio.Network.Get(work.Peer)?.Session;
        if(work.Receiving)
        {
            if(work.Cancel)return new(work.State,"正在停止",work.Note);
            if(work.State=="receiving" && session==null)
                return new("checking","等待重连","正在等待主机恢复连接，程序尚未启动。");
            return new(work.State,work.Label,work.Note);
        }

        var last=confirmations.GetValueOrDefault(work.Id);
        bool current=last!=null && last.Session==session && last.State==work.State &&
            Now-last.At is >=0 and < PeerObservation.ValidMs &&
            Environment.TickCount64-last.Tick is >=0 and < PeerObservation.ValidMs;
        if(work.Cancel)
            return new("checking","请求停止",work.Outputs!=null?"正在停止取回。":
                work.Offered ? "尚未确认停止，将继续核对原任务。" : "正在从主机队列撤回。",last?.At);
        if(work.State is "starting" or "running" && !current)
        {
            if(session==null)return new("checking","等待重连","连接中断，恢复后自动核对原任务。",last?.At);
            return new("checking","等待确认",work.State=="starting" ? "正在确认执行端是否已启动。" :
                "正在核对原任务，尚无新的执行回执。",last?.At);
        }
        if(work.State=="checking" && session==null)
            return new("checking","等待重连",work.Outputs==null ?
                "连接中断，恢复后自动核对原任务。" : "恢复连接后将继续取回结果。",last?.At);
        if(work.State=="checking")
            return new("checking","等待确认",work.Note.StartsWith("连接中断")?
                "已重新连接，正在核对原任务。":work.Note,last?.At);
        if(session==null && work.State is "fetching" or "sending")
            return new("checking","等待重连",work.Outputs==null?"连接中断，恢复后继续核对输入。":"连接中断，恢复后继续取回结果。",last?.At);
        if(work.State is "fetching" or "sending" or "staging" && !working.ContainsKey(work.Id))
            return new("checking","等待恢复","主机将从原记录继续处理。",last?.At);
        if(work.State=="fetching" && downloaded.TryGetValue(work.Id,out var bytes) && bytes>0)
            return new("fetching",work.Label,work.Note+" · 已接收 "+TransferSize(bytes),last?.At);
        return new(work.State,work.Label,work.Note,last?.At);
    }
    static string TransferSize(long bytes)=>bytes>=1048576 ? $"{bytes/1048576d:0.#} MiB" :
        bytes>=1024 ? $"{bytes/1024d:0.#} KiB" : bytes+" B";

    internal TaskReading ReadDelegation(Outgoing sent)
    {
        var job=sent.Snapshot!;
        if(job.Terminal)return new(job.State,WorkHistory.Badge(job,true),job.Reason);
        var seen=studio.Observation(sent.Peer);
        bool matches=seen.Fresh(Now) && seen.Last?.Allowed.Jobs==true && seen.Last.Jobs.Any(j=>
            j.Owner==studio.Identity.Key && j.Id==sent.Id && j.Digest==sent.Digest && j.State==job.State &&
            j.Request.Key==job.Request.Key && j.Updated==job.Updated);
        if(!matches)return new("checking",seen.Link?.Live==true?"等待确认":"等待重连",
            "上次记录 · "+job.Label+"。等待原设备核对这项委派。");
        return new(job.State,WorkHistory.Badge(job,true),job.Reason,seen.Confirmed);
    }
}
