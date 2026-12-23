using BotHead;
using System.IO;
using System.Net;
using static BotHead.Util;

internal static partial class Tests
{
    static async Task FreshConnections(string parent)
    {
        var path=Path.Combine(parent,"first-"+Id());
        int one=Free(),two=Free();
        while(two==one)two=Free();
        using var host=new Studio(Path.Combine(path,"host"),Free(),fixedHost:true);
        using var first=new Studio(Path.Combine(path,"one"),one,fixedHost:true);
        using var second=new Studio(Path.Combine(path,"two"),two,fixedHost:true);
        string kit=Path.Combine(path,PersonalInstall.FileName);
        File.WriteAllBytes(kit,System.Security.Cryptography.RandomNumberGenerator.GetBytes(32));
        foreach(var pc in new[]{host,first,second})pc.Hub!.EnableResources(kit);
        var h=host.Hub!;
        var id=host.Identity.Key;
        h.SelectHost();
        second.SetReserved(true);
        first.Network.Start();
        second.Network.Start();
        await Until(()=>first.Network.Listening && second.Network.Listening);
        void See(Studio target,Studio origin)=>target.Network.ReceiveMember(
            System.Text.Json.Nodes.JsonNode.Parse(origin.Network.Advertisement()!),IPAddress.Loopback);
        foreach(var pc in new[]{first,second}){See(host,pc);See(pc,host);}
        await host.Network.Join(IPAddress.Loopback,first.Identity.Key,false,one);
        await Until(()=>h.Peers().SingleOrDefault()?.Offer!=null);
        Check(!host.Network.PairingOpen && first.Hub!.IsController(id) && first.Store.Find(id)!.Grant==new Access(),
            "first resource auto-enabled without a pairing window, native or desktop permissions");
        bool failed=false;
        try{await host.Network.Join(IPAddress.Loopback,second.Identity.Key,false,two);}
        catch(Exception){failed=true;}
        Check(failed && second.Store.Find(id)==null && host.Store.Find(second.Identity.Key)==null &&
            !h.Plan.Allows(second.Identity.Key) && h.Plan.Allows(first.Identity.Key) && !second.Hub!.Journal.Configured,
            "pausing before enrollment leaves both profiles unchanged and keeps the first resource");
        second.SetReserved(false);
        See(host,second);See(second,host);
        await host.Network.Join(IPAddress.Loopback,second.Identity.Key,false,two);
        await Until(()=>h.Peers().Count(x=>x.Online && x.Offer!=null)==2);
        foreach(var pc in new[]{first,second})
        {
            var service=pc.Hub!;
            service.Configure(service.Plan with {ShareMeters=false,ShareDisk=false});
        }
        await Until(()=>h.Peers().All(p=>p.Offer is {Cpu:null,Gpu:null,MemoryMiB:null,Load:null,FreeMiB:null,DiskMiB:null}),8000);
        Check(first.Hub!.IsController(id) && second.Hub!.IsController(id) &&
            !first.Hub.IsController(second.Identity.Key),"one host, two independent resources, telemetry opt-out");
    }

    static async Task StationRouting(string parent)
    {
        await FreshConnections(parent);
        var root=Path.Combine(parent,"routing-"+Id());
        using var host=new Studio(Path.Combine(root,"host"),0,fixedHost:true);
        int port1=Free(),port2=Free();
        while(port2==port1)port2=Free();
        using var first=new Studio(Path.Combine(root,"one"),port1,fixedHost:true);
        using var second=new Studio(Path.Combine(root,"two"),port2,fixedHost:true);
        first.Store.Change(s=>s.Alias="一号机");
        second.Store.Change(s=>s.Alias="二号机");
        var id1=first.Identity.Key;var id2=second.Identity.Key;
        var owner=host.Identity.Key;
        var h=host.Hub!;var a=first.Hub!;var b=second.Hub!;
        var m=new MachineMeters("示例",0,9000,12000,4096,8192,9000,13000,12,Now,0);
        h.Meters=a.Meters=b.Meters=()=>m with {At=Now};
        first.Network.Confirm=second.Network.Confirm=host.Network.Confirm=_=>Task.FromResult<Access?>(new());
        first.Network.PairMode(true);second.Network.PairMode(true);
        first.Network.Start();second.Network.Start();
        await Task.Delay(260);
        await host.Network.Join(IPAddress.Loopback,id1,true,port1);
        host.Network.PairMode(false);
        await host.Network.Join(IPAddress.Loopback,id2,true,port2);
        await Until(()=>host.IsFresh(id1) && host.IsFresh(id2));
        Check(!host.NeedsNative && !first.NeedsNative && !second.NeedsNative,"no native account or thread checks needed for direct work");
        h.SetTarget(id1,true,80);
        h.SetTarget(id2,true,5);
        var gpu=new StationProfile("custom.gpu",Exe,".bin",".bin",
            [..ChildPrefix(),"--station-copy-fixture","{input}","{output}"],"gpu");
        a.Configure(a.Plan with {Controller=owner,Fingerprint=true,Profiles=[gpu]});
        var idle=m with {GpuClients=1,At=Now};
        var continuous=idle.After(idle with {At=idle.At-2000});
        bool GpuWaiting(MachineMeters sample)
        {
            a.Meters=()=>sample;
            var offer=a.Offer(owner)!;
            Check(offer.Waiting?.ContainsKey("cpu")==false,"GPU activity alone does not block CPU jobs");
            return offer.Waiting!.ContainsKey("gpu");
        }
        Check(GpuWaiting(idle) && !GpuWaiting(continuous) && GpuWaiting(continuous with {Load=42}) &&
            GpuWaiting(continuous with {VideoFree=1200}) && GpuWaiting(continuous with {GpuClients=null}) &&
            GpuWaiting(continuous with {Load=null}) && GpuWaiting(m with {Load=80}) &&
            GpuWaiting(m with {VideoFree=1199}),"GPU offer tolerates a quiet remote desktop and still guards real work");
        a.Meters=()=>m with {Load=98,At=Now};
        await Until(()=>h.Peers().Single(p=>p.Id==id1).Offer?.Waiting?.ContainsKey("gpu")==true,8500);
        string StateOf(string operation)=>Obj(h.Call("task_targets",Obj(new {operation})))["targets"]!
            .AsArray().Single(t=>t.Str("id")==id1).Str("state");
        Check(StateOf("")=="partial" && StateOf("custom.gpu")=="waiting" && StateOf("file.sha256")=="ready",
            "availability follows the selected operation instead of a whole-machine busy flag");
        Check(Station.AvailabilityOf(new(id1,"isolated",false,1,null,null,true),null)=="checking" &&
            Station.AvailabilityOf(new(id1,"isolated",false,1,null),null)=="offline",
            "a connected but unconfirmed device is distinguishable from an offline one");
        a.Meters=h.Meters;
        a.Configure(a.Plan with {Controller=owner,Fingerprint=true,ShareMeters=true,Profiles=[]});
        b.Configure(b.Plan with {Controller=owner,Fingerprint=true});
        await Until(()=>h.Peers().Count(p=>p.Offer?.Tools.Length==1)==2,10000);
        Check(h.Peers()[0].Id==id2 && h.Peers()[1].Offer?.Gpu=="示例" && h.Peers()[0].Offer?.Gpu==null,
            "priority is owned by host, sharing hardware remains per worker");
        Check(a.Offer(id2)==null && b.Offer(id1)==null && !a.NativeFrom(id2) && !a.NativeFrom(owner),
            "no worker can inspect or delegate to a sibling");
        h.Vault.Change(book=>book.Set(book.Find("workstation")!,new(true)));
        var api=new Bridge(host);
        var compute=Obj(await api.Call("resource_find",Obj(new {kind="compute"})));
        Check(compute.Flag("available") && compute.Flag("protectHost") && compute["execution"]!.AsArray().Count==2 &&
            compute["route"]==null && compute["hardware"]==null,"resource_find indicates remote capacity without suggesting protected PC");
        Check(Obj(await api.Call("resource_find",Obj(new{kind="video"})))["execution"]==null,
            "a checksum capability is not reported as a video processor");
        var local=h.Vault.Read().Rules["workstation"].Revision;
        Check(Denied(()=>h.Call("resource_use",Obj(new {action="reserve",minutes=5,requestId=Id(),route=local}))),
            "even a previously issued local resource route respects host protection");
        File.WriteAllText(Path.Combine(h.Projects()["lab"],"one.txt"),"Example");
        WorkSpec New(string title,string pc="auto")=>new(Id(),title,"lab","file.sha256","one.txt",[],pc);
        var spec=New("优先级");
        var top=h.Submit(spec);
        var other=h.Submit(New("另一个线程"));
        Check(top.Peer==id2 && other.Peer==id1,"two native conversations use priority and the remaining idle worker");
        var fixedJob=h.Submit(New("指定目标","二号机"));
        Check(fixedJob.Peer==id2 && h.Journal.All()[0].Id==top.Id,"named target and stable FIFO order");
        await Until(()=>{h.Tick();return h.Journal.All().All(t=>t.Terminal);},15000);
        Check(h.Journal.All().All(j=>j.State=="done") && a.Journal.All().Length==1 && b.Journal.All().Length==2,
            "both independent execution queues deliver one copy per request");
        second.SetReserved(true);
        await Until(()=>h.Peers()[0].Offer?.Block!=null,8000);
        var reserve=h.Submit(New("避开暂停"));
        var exact=h.Submit(New("指定等待",id2));
        Check(reserve.Peer==id1 && exact.Peer==id2 && exact.Note.Contains("暂停"),"idle worker preferred, explicit paused target stays named");
        h.Tick();
        await Until(()=>{h.Tick();return h.Journal.Find(reserve.Id)!.Terminal;},9000);
        Check(b.Journal.Find(exact.Id,true)==null && h.Journal.Find(exact.Id)!.State=="queued","queued job is not uploaded to a paused machine");
        second.SetReserved(false);
        await Until(()=>{h.Tick();return h.Journal.Find(exact.Id)!.Terminal;},12000);
        Check(h.Journal.Find(exact.Id)?.State=="done" && h.Journal.Find(exact.Id)?.Peer==id2,"resume on original target");
        h.SetTarget(id2,false,5);
        var next=h.Submit(New("唯一开放"));
        h.Cancel(next.Id);
        await Until(()=>{h.Tick();return h.Journal.Find(next.Id)!.Terminal;});
        Check(next.Peer==id1 && h.Peers().Length==1 && h.Submit(spec).Id==top.Id,"disable blocks future scheduling and preserves prior receipts");
        var friend=first.Store.Find(owner)!;
        a.Permissions(friend,new(true));
        await Until(()=>h.NativeTarget(id1),9000);
        Check(first.NeedsNative && !host.NeedsNative && !second.NeedsNative && !first.GrantFor(owner).View,
            "native AI opt-in independent of screen and limited to one computer");
        a.Permissions(first.Store.Find(owner)!,new());
        await Until(()=>!h.NativeTarget(id1),9000);
        Check(!first.NeedsNative && h.Peers().Single().Offer?.Tools.Length==1,"revoking native access keeps direct processing");
        var revision=h.Submit(New("执行权限改变"));
        a.Configure(a.Plan with {Fingerprint=false});
        await Until(()=>h.Peers().Single().Offer?.Tools.Length==0,9000);
        await Until(()=>{h.Tick();return h.Journal.Find(revision.Id)!.Terminal;},7000);
        Check(h.Journal.Find(revision.Id)?.State=="failed" && a.Journal.Find(revision.Id,true)==null,
            "worker capabilities changed before admission, no unauthorized retry");
        Check(Denied(()=>h.Submit(New("禁止回落"))),"all eligible workers unavailable never overrides host protection");
        var legacy=new Job(Id(),owner,new("old-receipt","lab","旧委派","测试"),"unknown","等待回执",Now,Now);
        host.Store.Change(s=>s.Sent[legacy.Id]=new(id1,legacy.Id,"","unknown",legacy.Request.Title,Now,legacy));
        var change=new StationPlan {Controller=id1,Revision=h.Plan.Revision};
        Check(Denied(()=>h.Configure(change)) && h.OpenDelegations().Single().Id==legacy.Id,
            "unresolved outgoing native receipt is surfaced before role change");
        h.Configure(change,[legacy.Id]);
        Check(!h.Plan.Host && h.OpenDelegations().Single().Id==legacy.Id && !h.Plan.Native &&
            !host.GrantFor(id1).Jobs && !h.Plan.Allows(id2),"reviewed stale receipt neither blocks migration nor transfers grants");
        Console.WriteLine("Station routing checks complete. "+count);
    }
}
