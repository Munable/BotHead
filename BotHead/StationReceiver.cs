namespace BotHead;

internal sealed partial class Station
{
    // Chunk writes are serialized independently of the AI/desktop lock. A
    // complete, hash-verified blob can be shared only by the same controller.
    readonly SemaphoreSlim uploads = new(1,1);
    readonly ConcurrentDictionary<string,CancellationTokenSource> running = new();
    string Blobs(string owner) => StationFiles.MakeDir(Path.Combine(Journal.Base,"cache",owner));
    string Blob(string owner,string sha)
    {
        Require(StationFiles.ValidHash(sha) && StationFiles.ValidHash(owner),"素材指纹无效。");
        return StationFiles.Within(Blobs(owner),sha);
    }
    string RunRoot(string id) => Path.Combine(Journal.Base,"runs",id);
    bool Accepted(string key) => key==studio.Identity.Key ? CanUseLocal : IsController(key);
    StationTool Permitted(string owner,WorkPacket packet)
    {
        var plan=Plan;
        Require(Accepted(owner) && plan.Revision==packet.Revision,"执行权限或设备配置已变化，请重新核对。");
        var tool=StationPrograms.Tools(plan).SingleOrDefault(x=>x.Name==packet.Operation)
            ?? throw new InvalidOperationException("执行端未开放此操作。");
        StationFiles.Validate(packet,tool,true);
        return tool;
    }
    DirectWork Incoming(string owner,string id,string digest)
    {
        var item=Journal.Find(id,true);
        Require(item!=null && item.Peer==owner && item.Packet.Digest()==digest,"没有匹配的执行记录。");
        // If a terminal write failed, the previous on-disk "running" must
        // not produce fresh confirmations after our executor has gone away.
        if(item!.State is "starting" or "running" && !running.ContainsKey(id))
            lock(gate)
            {
                item=Journal.Find(id,true)!;
                if(item.State is "starting" or "running" && !running.ContainsKey(id))
                    item=Journal.Update(id,true,x=>x with {State="hold",Note="程序结束回执缺失，请在资源电脑核对。未重跑。"});
            }
        return item!;
    }
    static WorkReply Reply(DirectWork item) => new(item.Id,item.Packet.Digest(),item.State,item.Note,item.Completed,item.Outputs);
    internal async Task<object> Handle(string owner,string op,JsonObject data)
    {
        string id=data.Str("id"), digest=data.Str("digest");
        Require(StationFiles.ValidId(id) && StationFiles.ValidHash(digest),"请核对任务号和输入版本。");
        // A former controller cannot provision more work. Only the original
        // owner may cancel its own already-accepted task.
        if(op=="work.cancel")
        {
            lock(gate)
            {
                var x=Journal.Find(id,true);
                if(x==null)return Journal.Warning is {} reason ? new WorkReply(id,digest,"hold",reason) :
                    new WorkReply(id,digest,"absent","未找到接收记录。");
                return Reply(CancelHere(Incoming(owner,id,digest)));
            }
        }
        Require(Accepted(owner),"仅接受已指定主机的工作。");
        if(Journal.Warning is {} warning && (op is "work.prepare" or "work.part" or "work.commit" ||
            op=="work.query" && Journal.Find(id,true)==null))return new WorkReply(id,digest,"hold",warning);
        if(op=="work.query")
        {
            if(Journal.Find(id,true)==null) return new WorkReply(id,digest,"absent","执行端未接收。");
            return Reply(Incoming(owner,id,digest));
        }
        if(op=="work.received")
        {
            var work=Incoming(owner,id,digest);
            Journal.Retrieved(work.Id);
            return new {id,ok=true};
        }
        if(op=="work.read")
        {
            var item=Incoming(owner,id,digest);
            int index=data.Num("index",-1);
            Require(item.State=="done" && item.Outputs!=null && index>=0 && index<item.Outputs.Length, "结果尚不可用。");
            var result=item.Outputs![index];
            var file=StationFiles.Within(Path.Combine(RunRoot(id),"outputs"),result.Name);
            long offset=data["offset"]!.GetValue<long>();
            var bytes=await StationFiles.Piece(file,result.Bytes,offset,stopping);
            Require(Accepted(owner),"权限已改变。");
            return new { id, digest, offset, bytes };
        }
        Require(op is "work.prepare" or "work.part" or "work.commit","不支持的工作请求。");
        await uploads.WaitAsync(stopping);
        try
        {
            DirectWork item;
            if(op=="work.prepare")
            {
                var packet=data["packet"].As<WorkPacket>();
                Require(packet.Id==id && packet.Digest()==digest,"任务版本不匹配。");
                lock(gate)
                {
                    var tool=Permitted(owner,packet);
                    if(Journal.Find(id,true)==null)
                    {
                        if(studio.Store.Read(s=>s.Reserved))return new WorkReply(id,digest,"queued","已暂停接单");
                        Require(Journal.Pending().Count(x=>x.Receiving && x.State=="receiving")<96,"等待接收的任务已满。");
                        Journal.Save(new(id,owner,studio.Store.Find(owner)?.Name??"本机",true,"receiving",
                            "正在接收主机文件",Now,Now,tool.Lane,packet,Tool:tool));
                    }
                    item=Incoming(owner,id,digest);
                }
            }
            else item=Incoming(owner,id,digest);
            if(item.State!="receiving") return Reply(item);
            if(studio.Store.Read(s=>s.Reserved))return new WorkReply(id,digest,"queued","已暂停接单");
            var job=item.Packet;
            Require(Accepted(owner) && Plan.Revision==job.Revision,"设备或操作权限已变化。");
            if(op=="work.part")
            {
                string sha=data.Str("sha");
                var f=job.Files.FirstOrDefault(x=>x.Sha==sha) ?? throw new InvalidOperationException("未声明的输入。");
                string path=Blob(owner,f.Sha);
                string part=path+".part";
                if(!File.Exists(path))
                {
                    long end=StationFiles.Append(part,f.Bytes,data["offset"]!.GetValue<long>(),data["bytes"].As<byte[]>());
                    if(end==f.Bytes) await SealBlob(part,path,f.Sha);
                    else return new WorkReply(id,digest,"receiving","接收分块",Missing:sha,Offset:end);
                }
            }
            foreach(var file in job.Files)
            {
                string path=Blob(owner,file.Sha);
                if(File.Exists(path))continue;
                var part=new FileInfo(path+".part");
                StationFiles.Plain(part.FullName);
                long offset=part.Exists?part.Length:0;
                if(offset==file.Bytes) { await SealBlob(part.FullName,path,file.Sha);continue; }
                Require(offset<file.Bytes,"缓存分块大小不匹配。");
                return new WorkReply(id,digest,"receiving","等待输入",Missing:file.Sha,Offset:offset);
            }
            if(op!="work.commit") return new WorkReply(id,digest,"ready","文件已接收");
            lock(gate)
            {
                item=Incoming(owner,id,digest);
                if(item.State!="receiving")return Reply(item);
                var tool=Permitted(owner,job);
                string? wait=Blocked(tool.Lane,Meters(),owner==studio.Identity.Key);
                if(wait!=null) return new WorkReply(id,digest,"queued",wait);
                var accepted=Journal.Save(item with { State="starting",Note="正在核对输入文件" });
                var lifetime=CancellationTokenSource.CreateLinkedTokenSource(stopping);
                lifetime.CancelAfter(TimeSpan.FromHours(24));
                running[id]=lifetime;
                var config=Plan;
                _=Task.Run(()=>Execute(accepted,config,lifetime));
                return Reply(accepted);
            }
        }
        finally { uploads.Release(); }
    }
    async Task SealBlob(string part,string path,string sha)
    {
        if(await StationFiles.Sha(part,stopping)!=sha)
        {
            File.Delete(part);
            throw new InvalidOperationException("传入文件与提交版本不符，未执行。");
        }
        File.Move(part,path,false);
    }
    async Task Execute(DirectWork item,StationPlan config,CancellationTokenSource lifetime)
    {
        var ct=lifetime.Token;
        try
        {
            string dir=RunRoot(item.Id);
            Require(!Directory.Exists(dir),"执行目录已存在，停止以免重复启动。");
            string inputs=StationFiles.MakeDir(Path.Combine(dir,"inputs"));
            string output=StationFiles.MakeDir(Path.Combine(dir,"outputs"));
            StationFiles.SpaceFor(dir,item.Packet.Files.Sum(f=>f.Bytes));
            foreach(var f in item.Packet.Files)
            {
                var dest=StationFiles.Within(inputs,f.Name);
                StationFiles.MakeDir(Path.GetDirectoryName(dest)!);
                string src=Blob(item.Peer,f.Sha);
                await using(var input=File.OpenRead(src))
                await using(var copy=new FileStream(dest,FileMode.CreateNew,FileAccess.Write,FileShare.None,131072,true))
                    await input.CopyToAsync(copy,ct);
                if(await StationFiles.Sha(dest,ct)!=f.Sha)
                {
                    await uploads.WaitAsync(ct);
                    try { if(File.Exists(src) && await StationFiles.Sha(src,ct)!=f.Sha) File.Delete(src); }
                    finally { uploads.Release(); }
                    throw new InvalidOperationException("执行端缓存校验失败，已停止。");
                }
            }
            lock(gate)
            {
                ct.ThrowIfCancellationRequested();
                Permitted(item.Peer,item.Packet);
                Require(!studio.Store.Read(s=>s.Reserved) && !studio.Control.Busy && !studio.Queue.Active &&
                    !Vault.Read().Occupied(ResourceBook.Stock[0]),"本机占用已变化，未运行程序。");
                if(item.Packet.Operation=="file.sha256")
                    Journal.Update(item.Id,true,x=>x with { State="running",Note="正在计算文件校验值" });
            }
            var results=await StationPrograms.Execute(config,item,inputs,output,(pid,began)=>
                Journal.Update(item.Id,true,x=>x with { State="running",Note="程序执行中",Pid=pid,Began=began }),
                (done,note)=>Journal.Update(item.Id,true,x=>x.Cancel || done<x.Completed || done==x.Completed && note==x.Note ?
                    x : x with { Completed=done,Note=note }),ct);
            Journal.Update(item.Id,true,x=>x with { State="done",Note="输出已校验",Outputs=results,Completed=x.Total });
        }
        catch(Exception ex)
        {
            try
            {
                Journal.Update(item.Id,true,x=>Alive(x) ?
                    x with { State="hold",Note="进程结束状态待核对，仍保留占用。" } :
                    x with { State=x.Cancel?"cancelled":"failed",Note=x.Cancel?"已停止执行。":
                        ct.IsCancellationRequested?"执行超时或执行端已退出。":SafeReason(ex) });
            }
            catch { studio.Store.Note("执行状态无法落盘，请核对磁盘。"); }
        }
        finally
        {
            running.TryRemove(item.Id,out _);
            lifetime.Dispose();
        }
    }
    internal static string SafeReason(Exception e) => e is InvalidOperationException && e.Message.Length is > 0 and < 220 &&
        e.Message[0] is >= '\u4e00' and <= '\u9fff' && !e.Message.Contains('\\') ? e.Message :
        e is IOException or UnauthorizedAccessException ? "文件读写失败，请核对路径、版本和可用空间。" : "执行失败，请核对操作和程序。";
    static bool Alive(DirectWork x)
    {
        if(x.Pid==0) return false;
        try
        {
            using var process=Process.GetProcessById(x.Pid);
            return !process.HasExited && process.StartTime.ToUniversalTime().Ticks==x.Began;
        }
        catch(ArgumentException) {return false;}
        catch {return true;}
    }
    internal DirectWork Resolve(DirectWork x)
    {
        lock(gate)
        {
            Require(x.Receiving && x.State=="hold" && !Alive(x) && !running.ContainsKey(x.Id),"进程仍在运行或状态未知，不能释放。");
            return Journal.Update(x.Id,true,v=>v with {State="failed",Note="执行端已人工核对进程结束，未重发。"});
        }
    }
    internal DirectWork CancelHere(DirectWork item)
    {
        if (item.Terminal || item.State=="hold")return item;
        var saved=Journal.Update(item.Id,true,x=>x.State=="receiving"
            ? x with { Cancel=true, State="cancelled",Note="已停止接收。" }
            : x with { Cancel=true,Note="正在停止进程" });
        if(running.TryGetValue(item.Id,out var stop))
            try { stop.Cancel(); } catch(ObjectDisposedException) { }
        return saved;
    }
}
