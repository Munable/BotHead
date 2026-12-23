namespace BotHead;

internal sealed partial class Station
{
    readonly ConcurrentDictionary<string,byte> working = new();
    readonly ConcurrentDictionary<string,long> retry = new();
    internal DirectWork Cancel(string id)
    {
        Require(StationFiles.ValidId(id) && Journal.Find(id)!=null,"找不到此任务。");
        var updated=Journal.Update(id,false,x=>x with {Cancel=true,Note="等待确认停止"});
        retry.TryRemove(id,out _);
        return updated;
    }
    internal void Retry(string id)
    {
        Require(Journal.Find(id) is { Terminal:false },"任务已结束。");
        retry.TryRemove(id,out _);
        Tick();
    }
    internal DirectWork CloseAfterReview(string id)
    {
        // A person at the host may close a lost receipt after checking the
        // device. No tool can force this or submit a new job in its place.
        Require(working.TryAdd(id,0),"正在核对任务，请稍后再试。");
        try
        {
            return Journal.Update(id,false,x=>
            {
                Require(Plan.Host && x.Peer!=studio.Identity.Key && x.Cancel && x.State is "hold" or "checking" && x.Outputs==null,
                    "请先请求停止并核对执行端。");
                return x with {State="failed",Note="主机已人工关闭。未收到执行端停止确认，没有重发。"};
            });
        }
        finally
        {
            if(Journal.Find(id)?.Terminal==true)confirmations.TryRemove(id,out _);
            retry.TryRemove(id,out _);working.TryRemove(id,out _);
        }
    }
    internal void Tick()
    {
        if(!Plan.Host || stopping.IsCancellationRequested) return;
        SendAcknowledgement();
        var list=Journal.Pending().Where(x=>!x.Receiving).ToList();
        foreach(var item in list)
        {
            if(working.ContainsKey(item.Id) || retry.GetValueOrDefault(item.Id)>Environment.TickCount64)continue;
            if(!item.Submitted && !item.Cancel && item.AbortReason==null)
            {
                var earlier=list.TakeWhile(x=>x.Id!=item.Id).FirstOrDefault(x=>x.Peer==item.Peer && Conflict(item.Lane,x.Lane)
                    && x.Outputs==null);
                if(earlier!=null)
                {
                    Change(item.Id,"queued","等待「"+Short(earlier.Title,34)+"」");
                    continue;
                }
            }
            if(working.Count>=8 || !working.TryAdd(item.Id,0))continue;
            _=Task.Run(async ()=>
            {
                try { await Advance(item.Id); }
                catch(OperationCanceledException) when(stopping.IsCancellationRequested) { }
                catch(Exception e)
                {
                    try
                    {
                        var x=Journal.Find(item.Id)!;
                        if(e is StationOfflineException)
                            Change(item.Id,"checking","连接中断，等待原设备恢复");
                        else if(x.Outputs!=null)
                            Change(item.Id,"hold","结果待取回。"+SafeReason(e));
                        else if(x.Submitted || x.AbortReason!=null || x.Cancel && x.Offered)
                            Change(item.Id,"checking",SafeReason(e));
                        else if(x.Offered)
                            Journal.Update(item.Id,false,j=>j with {AbortReason=SafeReason(e),State="checking",Note="输入异常，正在撤回未启动的工作。"});
                        else Change(item.Id,"failed",SafeReason(e));
                    }
                    catch { studio.Store.Note("任务状态无法保存，请检查磁盘。"); }
                }
                finally
                {
                    var current=Journal.Find(item.Id);
                    downloaded.TryRemove(item.Id,out _);
                    if(current?.Terminal==true)
                    {
                        confirmations.TryRemove(item.Id,out _);
                        retry.TryRemove(item.Id,out _);
                        Finished?.Invoke(current);
                    }
                    else retry[item.Id]=Environment.TickCount64+(current?.State switch { "checking"=>3200,"hold"=>15000,_=>1100 });
                    working.TryRemove(item.Id,out _);
                }
            });
        }
    }
    sealed class StationOfflineException : IOException;
    DirectWork Change(string id,string state,string message) =>
        Journal.Update(id,false,x=>x with { State=state,Note=message });
    async Task<(JsonObject Value,string Session)> Send(string peer,string op,object data)
    {
        stopping.ThrowIfCancellationRequested();
        if(peer==studio.Identity.Key)return (Obj(await Handle(peer,op,Obj(data))),"");
        var link=studio.Network.Get(peer);
        if(link==null || !link.Live)throw new StationOfflineException();
        try { return (await link.Call(op,data,op is "work.part" or "work.prepare" ? 180 : op=="work.received"?5:30),link.Session); }
        catch(IOException){ throw new StationOfflineException(); }
    }
    bool Bound(DirectWork item) => item.Request!=null && item.Root!=null &&
        (item.Picked?item.Origin=="manual" && item.Request.Project=="所选文件" :
            Projects().GetValueOrDefault(item.Request.Project)==item.Root);
    void CheckSource(DirectWork x,int index)
    {
        var file=x.Packet.Files[index];
        var info=StationFiles.Source(x.Root!,file.Name);
        Require(info.Length==file.Bytes && info.LastWriteTimeUtc.Ticks==x.Stamps![index],"输入文件已改变，未使用新版本。请重新提交。");
    }
    async Task<DirectWork> Prepare(DirectWork item)
    {
        if(item.Packet.Files.All(f=>StationFiles.ValidHash(f.Sha)))return item;
        Change(item.Id,"staging","核对输入版本");
        var files=item.Packet.Files.ToArray();
        for(int i=0; i<files.Length; i++)
        {
            if(Journal.Find(item.Id)!.Cancel)return Journal.Find(item.Id)!;
            CheckSource(item,i);
            string sha=await StationFiles.Sha(StationFiles.Within(item.Root!,files[i].Name),stopping);
            CheckSource(item,i);
            files[i]=files[i] with { Sha=sha };
        }
        return Journal.Update(item.Id,false,x=>x with { Packet=x.Packet with {Files=files} });
    }
    async Task Advance(string id)
    {
        var x=Journal.Find(id)!;
        if(x.Terminal)return;
        bool self=x.Peer==studio.Identity.Key;
        bool Allowed() => Bound(x) && (self ? CanUseLocal : CanSend(x.Peer));
        bool Stop() => x.AbortReason!=null || Journal.Find(id)!.Cancel || !Allowed();
        if(!x.Submitted && !x.Offered && Stop())
        {
            Change(id,"cancelled","任务已取消或项目授权已变更，未启动。");
            return;
        }
        // Save the result manifest before the first download. Recovery never
        // goes back across the submit boundary, even after local disk errors.
        if(x.Outputs!=null)
        {
            if(Stop()) { Change(id,"cancelled","已停止取回，执行端可能已生成结果。"); return; }
            await Collect(x);
            return;
        }
        string digest=x.Packet.Digest();
        async Task<WorkReply> Ask(string operation,object data)
        {
            long started=Stopwatch.GetTimestamp();
            var (result,session)=await Send(x.Peer,"work."+operation,data);
            var reply=result.As<WorkReply>();
            Require(reply.Id==id && reply.Digest==digest, "回执与提交版本不符。");
            if(reply.State is "starting" or "running" or "queued" or "done" or "hold")
                ConfirmWork(id,session,reply.State,started);
            return reply;
        }
        if(x.Submitted || x.Offered && Stop())
        {
            bool withdrawing=Stop();
            var status=await Ask(withdrawing ? "cancel" : "query",new{id,digest});
            if(withdrawing && (status.State=="cancelled" || status.State=="absent" && !x.Submitted))
            {
                if(x.AbortReason!=null)Change(id,"failed",x.AbortReason);
                else Change(id,"cancelled","已停止，未继续执行。");
                return;
            }
            if(status.State=="absent")
            {
                Change(id,"hold","执行端缺失原任务记录，无法排除已运行，未重发。");
                return;
            }
            if(status.State!="receiving") { await ObserveReply(x,status);return; }
            if(Stop()) return;
        }
        if(Journal.Warning!=null){Change(id,"hold",Journal.Warning);return;}
        var peer=Peers(self).FirstOrDefault(q=>q.Id==x.Peer);
        if(peer?.Online!=true) { Change(id,"queued","等待指定设备重新上线");return; }
        var offer=peer.Offer;
        if(offer==null || offer.Revision!=x.Packet.Revision || !offer.Tools.Contains(x.Tool!))
        {
            Change(id,"failed","设备能力或许可已经改变，没有改派。");return;
        }
        if(Block(offer,x.Tool!) is {} reason) { Change(id,"queued",reason);return; }
        x=await Prepare(x);
        if(Stop())return;
        digest=x.Packet.Digest();
        x=Journal.Update(id,false,j=>j with {Offered=true,State="sending",Note="同步本次输入"});
        if(Stop())return;
        var received=await Ask("prepare",new { id,digest, packet=x.Packet });
        long moved=x.Moved;
        long savedAt=Environment.TickCount64;
        while(received.Missing!=null)
        {
            if(Stop()) { await Ask("cancel",new{id,digest}); Change(id,"cancelled","传输已停止。");return; }
            var sha=received.Missing;
            int index=Array.FindIndex(x.Packet.Files,f=>f.Sha==sha);
            Require(index>=0,"执行端请求了任务外的内容。");
            var file=x.Packet.Files[index];
            CheckSource(x,index);
            long offset=received.Offset;
            var bytes=await StationFiles.Piece(StationFiles.Within(x.Root!,file.Name),file.Bytes,offset,stopping);
            if(offset==0)Require(!PersonalInstall.IsInstaller(bytes,file.Bytes,Installation),
                "个人安装包和设备凭据不能作为任务输入或依赖。");
            received=await Ask("part",new {id,digest,sha,offset,bytes});
            Require(received.Missing!=sha || received.Offset>offset,"文件偏移没有前进。");
            moved+=bytes.Length;
            if(Environment.TickCount64-savedAt>1500)
            {
                Journal.Update(id,false,v=>v with { Moved=moved,Note="已发送 "+TransferSize(moved) });
                savedAt=Environment.TickCount64;
            }
        }
        if(received.State!="ready") { await ObserveReply(x,received);return; }
        if(Stop()) { await Ask("cancel",new{id,digest}); Change(id,"cancelled","已停止发送。");return; }
        // Fsync the intent first. On an ambiguous disconnect we query this
        // exact worker, never a different machine or a fresh request number.
        x=Journal.Update(id,false,v=>v with { State="starting",Note="正在确认启动",Submitted=true,Moved=moved });
        var reply=await Ask(Stop()?"cancel":"commit",new {id,digest});
        await ObserveReply(x,reply);
    }
    async Task ObserveReply(DirectWork x,WorkReply reply)
    {
        string id=x.Id;
        Require(reply.State is "queued" or "starting" or "running" or "done" or "failed" or "cancelled" or "hold",
            "未知任务状态，等待核对。");
        if(reply.State=="done")
        {
            if(Journal.Find(id)!.Cancel || !Bound(x) || !(x.Peer==studio.Identity.Key?CanUseLocal:CanSend(x.Peer)))
            { Change(id,"cancelled","程序已完成，已停止取回。");return; }
            var files=reply.Outputs ?? throw new InvalidOperationException("结果清单缺失。");
            StationFiles.VerifyOutputs(x,files,x.Tool!);
            var work=Journal.Update(id,false,j=>j with { Outputs=files,State="fetching",Note="正在取回成果",Completed=j.Total });
            await Collect(work);
            return;
        }
        Journal.Update(id,false,j=>j with {State=reply.State,Note=Short(reply.Note,180),
            Completed=Math.Clamp(reply.Completed,0,j.Total),Submitted=reply.State!="queued"});
    }
    async Task Collect(DirectWork item)
    {
        string id=item.Id,digest=item.Packet.Digest();
        bool Allowed() => !Journal.Find(id)!.Cancel && Bound(item) &&
            (item.Peer==studio.Identity.Key?CanUseLocal:CanSend(item.Peer));
        Require(Allowed(),"取回位置或资源许可变化。");
        var dir=StationFiles.MakeDir(item.OutputDir!);
        var files=item.Outputs!;
        StationFiles.VerifyOutputs(item,files,item.Tool!);
        long received=0;
        for(int i=0;i<files.Length;i++)
        {
            var f=files[i];
            string path=StationFiles.Within(dir,f.Name);
            if(File.Exists(path))
            {
                Require(await StationFiles.Sha(path,stopping)==f.Sha,"结果位置已有不同文件，未覆盖。");
                continue;
            }
            var part=path+".part";
            StationFiles.Plain(part);
            long offset=File.Exists(part)?new FileInfo(part).Length:0;
            Require(offset<=f.Bytes,"临时文件大小不符。");
            Change(id,"fetching",$"取回文件 {i+1} / {files.Length}");
            while(offset<f.Bytes)
            {
                if(!Allowed())return;
                var (chunk,_)=await Send(item.Peer,"work.read",new {id,digest,index=i,offset});
                Require(chunk.Str("id")==id && chunk.Str("digest")==digest &&
                    chunk["offset"]!.GetValue<long>()==offset,"分块与结果清单不符。");
                var bytes=chunk["bytes"].As<byte[]>();
                offset=StationFiles.Append(part,f.Bytes,offset,bytes);
                downloaded[id]=received+=bytes.Length;
            }
            if(await StationFiles.Sha(part,stopping)!=f.Sha)
            {
                File.Delete(part);
                throw new InvalidOperationException("取回内容校验失败。");
            }
            if(!Allowed())return;
            StationFiles.Plain(path);
            File.Move(part,path,false);
        }
        Journal.Update(id,false,x=>x with { State="done",Note="已取回并核对 "+files.Length+" 个文件",AwaitingAck=true });
        pendingAcks[id]=0;
        SendAcknowledgement();
    }

    // Local verification is final, independent of this idempotent receipt.
    // A lost acknowledgement never goes back through Advance() or Collect().
    readonly ConcurrentDictionary<string,long> pendingAcks=new();
    int acknowledging;
    void SendAcknowledgement()
    {
        if(pendingAcks.IsEmpty || Volatile.Read(ref acknowledging)!=0)return;
        foreach(var (id,after) in pendingAcks)
        {
            if(after>Environment.TickCount64 || Journal.Find(id) is not {AwaitingAck:true} job)continue;
            if(job.Peer!=studio.Identity.Key && (!CanSend(job.Peer) || studio.Network.Get(job.Peer)==null))continue;
            if(Interlocked.CompareExchange(ref acknowledging,1,0)!=0)return;
            _=Task.Run(async()=>
            {
                try
                {
                    if(Journal.Find(id)?.AwaitingAck!=true)return;
                    var (reply,_)=await Send(job.Peer,"work.received",new {id,digest=job.Packet.Digest()});
                    Require(reply.Str("id")==id && reply.Flag("ok"),"取回确认不符。");
                    Journal.Retrieved(id,false);
                    pendingAcks.TryRemove(id,out _);
                }
                catch { pendingAcks[id]=Environment.TickCount64+15000; }
                finally { Volatile.Write(ref acknowledging,0); }
            });
            return;
        }
    }
}
