using BotHead;
using System.IO;
using System.Net;
using System.Text.Json.Nodes;
using System.Collections.Concurrent;
using static BotHead.Util;

internal static partial class Tests
{
    static async Task StationRecovery(string parent)
    {
        string root=Path.Combine(parent,"recovery-"+Id()),master=Path.Combine(root,"master");
        Directory.CreateDirectory(root);
        Console.WriteLine(root);
        int port=Free();
        using var worker=new Studio(Path.Combine(root,"worker"),port,fixedHost:true);
        Studio host=new Studio(master,Free(),fixedHost:true);
        var w=worker.Hub!;
        var owner=host.Identity.Key; var exec=worker.Identity.Key;
        var meter=new MachineMeters("Test device",0,11000,12000,4096,8192,9000,13000,11,Now,0);
        w.Meters=()=>meter with {At=Now};
        string program=Environment.ProcessPath!;
        string[] args=Path.GetFileName(program).Equals("dotnet.exe",StringComparison.OrdinalIgnoreCase)
            ? [typeof(Tests).Assembly.Location] : [];
        var echo=new StationProfile("custom.echo",program,".bin",".bin",
            [..args,"--station-process","{input}","{output}"],"exclusive");
        string fail="",pause="";
        int delivered=0;
        var offsets=new ConcurrentQueue<long>();
        var downloads=new ConcurrentQueue<long>();
        var normal=worker.Network.Handle;
        worker.Network.Handle=async(link,operation,data)=>
        {
            if(operation=="work.part")offsets.Enqueue(data["offset"]!.GetValue<long>());
            if(operation=="work.read")downloads.Enqueue(data["offset"]!.GetValue<long>());
            if(operation=="work.commit")Interlocked.Increment(ref delivered);
            if(operation==pause) {pause="";worker.SetReserved(true);}
            if(fail=="before-ack" && operation=="work.received")
            {
                fail="";
                link.Dispose();
                throw new IOException("test disconnect before result acknowledgement");
            }
            var response=await normal(link,operation,data);
            if(operation==fail && (operation!="work.read" || downloads.Count==2))
            {
                fail="";
                link.Dispose(); // response was computed but never delivered
            }
            return response;
        };
        worker.Network.Confirm=host.Network.Confirm=_=>Task.FromResult<Access?>(new());
        worker.Network.PairMode(true);
        worker.Network.Start();
        var h=host.Hub!;
        string project=Path.Combine(root,"示例项目");
        Directory.CreateDirectory(project);
        byte[] Bytes(int seed)
        {
            var data=new byte[StationFiles.Chunk*3+102];
            new Random(seed).NextBytes(data);
            data[0]=(byte)seed;
            return data;
        }
        WorkSpec Make(string title,int seed)
        {
            string file="input-"+seed+".bin";
            File.WriteAllBytes(Path.Combine(project,file),Bytes(seed));
            return new(Id(),title,"demo","custom.echo",file,[]);
        }
        async Task Resume(bool restart=false)
        {
            await Until(()=>worker.Network.Get(owner)==null && host.Network.Get(exec)==null,9000);
            if(restart)
            {
                host.Dispose();
                host=new Studio(master,Free(),fixedHost:true);
                h=host.Hub!;
                Check(host.Identity.Key==owner && h.Plan.Host && h.Plan.Allows(exec) &&
                    h.Projects()["demo"]==project,"restart recovers identity, project and target authorization");
            }
            await host.Network.Join(IPAddress.Loopback,exec,false,port);
            await Until(()=>h.Peers().SingleOrDefault()?.Offer!=null,9000);
        }
        async Task<DirectWork> WaitState(string id,params string[] states)
        {
            long end=Environment.TickCount64+18000;
            string previous="";
            while(true)
            {
                h.Tick();
                var rec=h.Journal.Find(id)!;
                if(rec.State+rec.Note!=previous)
                {
                    previous=rec.State+rec.Note;
                    Console.WriteLine($"{rec.Title} {rec.State} {rec.Note}");
                }
                if(states.Contains(rec.State))return rec;
                if(rec.Terminal || Environment.TickCount64>end)
                    throw new Exception($"Unexpected state {rec.State} {rec.Note}");
                await Task.Delay(60);
            }
        }
        try
        {
            await Task.Delay(210);
            await host.Network.Join(IPAddress.Loopback,exec,true,port);
            await Until(()=>host.IsFresh(exec));
            w.Configure(w.Plan with {Controller=owner,Profiles=[echo],Fingerprint=true});
            h.SetTarget(exec,true,15);
            h.Bind("demo",project);
            await Until(()=>h.Peers().Single().Offer?.Tools.Length==2,9000);
            Check(!worker.GrantFor(owner).Jobs && w.Plan.Permissions==new Access(),"file processor has no native AI or desktop grants");
            var spec=Make("断点续传",1);
            var tag="BotHead.Station."+Id();
            using(var cts=new CancellationTokenSource())
            {
                var listener=new Bridge(host).Listen(cts.Token,tag);
                try
                {
                    var ask=Obj(new {spec.RequestId,spec.Title,spec.Project,spec.Operation,spec.File,execute=true});
                    var jobs=await Task.WhenAll(Enumerable.Range(0,5).Select(_=>Bridge.Send("task_submit",ask,tag,"codex")));
                    Check(jobs.All(x=>x.Str("id")==jobs[0].Str("id")) && h.Journal.All().Length==1,
                        "five independent named pipe clients share one durable request");
                }
                finally { cts.Cancel();try { await listener; }catch(OperationCanceledException){} }
            }
            var transfer=h.Submit(spec);
            fail="work.part";
            await WaitState(transfer.Id,"checking");
            Check(offsets.Count==1 && w.Journal.Find(transfer.Id,true)?.State=="receiving" &&
                h.Journal.Find(transfer.Id) is {Offered:true,Submitted:false},"disconnect before upload acknowledgement");
            Check(h.ReadTask(transfer with { State="sending" }).State=="checking" &&
                h.ReadTask(transfer with { State="fetching" }).State=="checking",
                "an interrupted transport never looks like an active transfer while disconnected");
            await Resume();
            fail="work.commit";
            h.Retry(transfer.Id);
            await Task.Delay(240);
            await Until(()=>host.Network.Get(exec)==null && h.Journal.Find(transfer.Id)!.Submitted,10000);
            await WaitState(transfer.Id,"checking");
            Check(offsets.SequenceEqual(new long[]{0,StationFiles.Chunk,StationFiles.Chunk*2,StationFiles.Chunk*3}),
                "worker resumes upload at first missing byte with no duplicate chunk");
            await Until(()=>w.Journal.Find(transfer.Id,true)?.State=="done",8000);
            Check(delivered==1 && !w.Journal.Find(transfer.Id,true)!.Retrieved,
                "lost commit response still produces only one output on original worker");
            Check(w.ClearCache()>0 && File.Exists(Path.Combine(w.Journal.Base,"runs",transfer.Id,"outputs","result.bin")),
                "unacknowledged result survives worker cache cleanup");
            await Resume(true);
            var lookup=Obj(h.Call("task_status",Obj(new {spec.RequestId})));
            Check(lookup.Str("id")==transfer.Id && lookup.Str("state")=="checking" && delivered==1,
                "read-only lookup survives a host restart and a lost commit response");
            fail="work.read";
            await WaitState(transfer.Id,"checking","fetching");
            await Until(()=>host.Network.Get(exec)==null && h.Journal.Find(transfer.Id)?.State=="checking",12000);
            Check(downloads.Count==2 && h.Journal.Find(transfer.Id)?.Outputs?.Length==1,
                "download interruption keeps result manifest");
            await Resume(true);
            fail="before-ack";
            var complete=await WaitState(transfer.Id,"done");
            await Until(()=>host.Network.Get(exec)==null);
            var finished=w.Journal.Find(transfer.Id,true)!;
            Check(complete.AwaitingAck && !finished.Retrieved && w.ReadTask(finished).Label=="待主机确认" &&
                h.ReadTask(complete).State=="done","failed receipt delivery does not undo a verified result");
            int chunks=downloads.Count;
            await Resume(true);
            await Until(()=>{h.Tick();return w.Journal.Find(transfer.Id,true)!.Retrieved && !h.Journal.Find(transfer.Id)!.AwaitingAck;});
            Check(downloads.Count==chunks && delivered==1 && h.Journal.Find(transfer.Id)!.Updated==complete.Updated &&
                h.Journal.Find(transfer.Id)!.Origin=="codex" && w.ReadTask(w.Journal.Find(transfer.Id,true)!).Label=="主机已取回",
                "only the missing acknowledgement is replayed after restart, preserving origin and result order");
            Check(delivered==1 && downloads.Skip(2).First()==StationFiles.Chunk &&
                File.ReadAllBytes(Path.Combine(complete.OutputDir!,"result.bin")).SequenceEqual(Bytes(1)),
                "host restart resumes output, exact bytes, no repeat execution");
            Check(w.ClearCache()>0 && !File.Exists(Path.Combine(w.Journal.Base,"runs",transfer.Id,"outputs","result.bin")) &&
                File.Exists(Path.Combine(complete.OutputDir!,"result.bin")),"worker cleanup cannot delete host results");
            var mid=h.Submit(Make("部分传输撤回",2));
            fail="work.part";
            await WaitState(mid.Id,"checking");
            h.Cancel(mid.Id);
            await Resume();
            await WaitState(mid.Id,"cancelled");
            Check(w.Journal.Find(mid.Id,true)?.State=="cancelled" && delivered==1,"cancel partial transfer after reconnect frees worker admission");
            var blocked=h.Submit(Make("提交前占用",3));
            pause="work.commit";
            await Until(()=>{h.Tick();return h.Journal.Find(blocked.Id)!.Note.Contains("暂停");},10000);
            h.Cancel(blocked.Id);
            await WaitState(blocked.Id,"cancelled");
            Check(w.Journal.Find(blocked.Id,true)?.State=="cancelled" && !w.Occupied,
                "cancel confirmed when admission became busy at commit");
            worker.SetReserved(false);
            await Until(()=>h.Peers().Single().Offer?.Block==null,9000);
            var longJob=h.Submit(Make("停止程序",0));
            await Until(()=>{h.Tick();return w.Journal.Find(longJob.Id,true)?.Pid>0;},11000);
            int pid=w.Journal.Find(longJob.Id,true)!.Pid;
            Check(w.Occupied && worker.Queue.Controlled(),"direct work reserves capacity against incoming native AI");
            var stopping=h.Cancel(longJob.Id);
            Check(h.ReadTask(stopping) is {State:"checking",Label:"请求停止"} && !stopping.Terminal,
                "a cancellation request is not a confirmed stop");
            await WaitState(longJob.Id,"cancelled");
            bool alive;
            try { using var p=System.Diagnostics.Process.GetProcessById(pid);alive=!p.HasExited; }
            catch(ArgumentException) { alive=false; }
            Check(!alive && !w.Occupied && w.Journal.Find(longJob.Id,true)?.State=="cancelled","running child terminates before capacity is released");
            h.Meters=()=>meter with {At=Now};
            h.Vault.Change(b=>b.Set(b.Find("workstation")!,new Allowance(true)));
            var local=Make("本机许可",4) with {Machine="local",Operation="file.sha256"};
            Check(Denied(()=>h.Submit(local)),"local switch cannot defeat host protection");
            h.Configure(h.Plan with {Protect=false,Fingerprint=true});
            var localTask=h.Submit(local);
            var done=await WaitState(localTask.Id,"done");
            Check(done.Peer==owner && done.PeerName=="本机" && !worker.Queue.Controlled(),
                "explicit local route only when both host permissions allow");
            await DamagedReceipts(root,complete,finished);
            host.Network.Forget(exec);
            worker.Network.Forget(owner);
            Check(!h.Plan.Targets.ContainsKey(exec) && !w.Plan.Host && w.Plan.Controller!=owner &&
                StationPrograms.Tools(w.Plan).Length==0,"forgetting peer drops grants and leaves unassigned worker passive");
            Check(Denied(()=>h.Submit(local with{Machine="auto",RequestId=Id()})),"auto never falls back to available local program");
            Console.WriteLine("Station recovery checks complete. "+count);
        }
        finally { host.Dispose(); }
    }
    static async Task DamagedReceipts(string root,DirectWork completed,DirectWork received)
    {
        string badRoot=Path.Combine(root,"damaged");
        var journal=new StationJournal(badRoot);
        journal.Configure(journal.Plan);
        journal.Save(completed with {AwaitingAck=false});
        string key=Id(),file=Path.Combine(journal.Base,"jobs","out-"+key+".json");
        File.WriteAllText(file,"{\"state\":");
        var intact=File.ReadAllBytes(file);
        using(var pc=new Studio(badRoot,0,fixedHost:true))
        {
            var hub=pc.Hub!;hub.EnableResources();
            var history=Obj(hub.Call("task_history",new()));
            var list=Obj(CompactMcp.Reply("task_history",history,new()));
            var inventory=Obj(CompactMcp.Reply("task_targets",Obj(hub.Call("task_targets",new())),new()));
            Check(list.Str("warning")!="" && inventory.Str("warning")==list.Str("warning") &&
                list["tasks"]![0].Str("id")==completed.Id && Obj(hub.Call("task_status",Obj(new {completed.Id}))).Str("state")=="done",
                "one unreadable record preserves access to the inventory and unrelated verified receipts");
            Check(Denied(()=>hub.Journal.Save(received)) && Denied(()=>hub.ClearCache()) &&
                Denied(()=>hub.Call("task_status",Obj(new{id=key}))) && File.ReadAllBytes(file).SequenceEqual(intact),
                "no silent overwrite, new work or cache cleanup during damaged receipt review");
        }
        var restored=completed with {Id=key,Packet=completed.Packet with {Id=key},AwaitingAck=false};
        File.WriteAllBytes(file,System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(restored,Json));
        Check(new StationJournal(badRoot) is {Warning:null} repaired && repaired.All().Length==2,
            "restoring the record releases the protection on reopen");
        string workerRoot=Path.Combine(root,"missing-write");
        using(var pc=new Studio(workerRoot,0,fixedHost:true))
        {
            var hub=pc.Hub!;
            pc.Store.Change(s=>s.Friends[received.Peer]=new Friend(received.Peer,"主机","127.0.0.1",new(),Machine));
            hub.Configure(hub.Plan with {Controller=received.Peer,Fingerprint=true});
            hub.Journal.Save(received with {State="running",Retrieved=false,Pid=0,Outputs=null});
            var reply=await hub.Handle(received.Peer,"work.query",Obj(new{received.Id,digest=received.Packet.Digest()}));
            Check(reply is WorkReply {State:"hold"} && hub.Occupied &&
                hub.Journal.Find(received.Id,true)!.State=="hold",
                "missing terminal persistence cannot keep confirming an orphaned executor as running");
        }
        var issue=new StationJournal(workerRoot);
        File.WriteAllText(Path.Combine(issue.Base,"jobs","in-"+key+".json"),"{}");
        using(var pc=new Studio(workerRoot,0,fixedHost:true))
        {
            var hub=pc.Hub!;
            var missing=Obj(new{id=key,digest=received.Packet.Digest()});
            var reply=await hub.Handle(received.Peer,"work.query",missing);
            var cancelled=await hub.Handle(received.Peer,"work.cancel",missing);
            Check(reply is WorkReply {State:"hold"} && cancelled is WorkReply {State:"hold"} &&
                hub.Offer(received.Peer)?.Block==hub.Journal.Warning && hub.Journal.Warning!=null,
                "unreadable worker records are neither proof of cancellation nor a free slot");
        }
    }
}
