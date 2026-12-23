using BotHead;
using System.IO;
using System.Net;
using System.Text.Json.Nodes;
using System.IO.Compression;
using static BotHead.Util;

internal static partial class Tests
{
    static async Task StationDiscovery(string folder)
    {
        string root=Path.Combine(folder,Id());
        Directory.CreateDirectory(root);
        var copy=Path.Combine(root,PersonalInstall.FileName);
        File.WriteAllBytes(copy,System.Security.Cryptography.RandomNumberGenerator.GetBytes(32));
        Studio Computer(string name,int port,string? setup=null)
        {
            var s=new Studio(Path.Combine(root,name),port,fixedHost:true);
            s.Hub!.Meters=()=>new MachineMeters("Demo RTX",3,7100,8192,20232,32768,9000,13000,5,Now,0);
            s.Hub.EnableResources(setup);
            return s;
        }
        static JsonNode Beacon(Studio s)=>JsonNode.Parse(s.Network.Advertisement()!)!;
        static bool Discover(Studio from,Studio to)=>to.Network.ReceiveMember(Beacon(from),IPAddress.Loopback);
        static async Task<bool> Refused(Func<Task> run)
        {
            try {await run();return false;}
            catch(Exception){return true;}
        }
        using var host=Computer("home",0,copy);
        var h=host.Hub!;
        string owner=host.Identity.Key;
        using var blank=Computer("public",0);
        Check(h.FirstStart && blank.Network.Advertisement()==null && !Discover(host,blank) &&
            Denied(()=>h.Call("task_targets",new())),"unconfigured and public copies grant nothing");
        blank.Hub!.SelectHost();
        h.SelectHost();
        Check(h.HostSelected && h.Plan.Protect && !Discover(blank,host) && !Discover(host,blank),
            "independently installed host has a different owner");
        int port=Free();
        using var one=Computer("worker",port,copy);
        var w=one.Hub!;
        var id=one.Identity.Key;
        var fake=Beacon(host);fake["key"]=blank.Identity.Key;
        Check(!one.Network.ReceiveMember(fake,IPAddress.Loopback) && !one.Network.HostSeen &&
            !Discover(blank,one) && w.FirstStart,"a claimed name or altered identity cannot grant access");
        Check(!Beacon(host).ToJsonString().Contains(Machine) && Beacon(host)["name"]==null &&
            !one.Network.ReceiveMember(Beacon(host),IPAddress.Parse("192.0.2.5")),"no device inventory broadcast and no out-of-scope discovery");
        one.Network.Start();
        await Until(()=>one.Network.Listening);
        Check(await Refused(()=>blank.Network.Join(IPAddress.Loopback,id,false,port)) &&
            one.Store.Find(blank.Identity.Key)==null && w.FirstStart,"foreign TLS identity is rejected with no profile mutation");
        Check(Discover(one,host) && Discover(host,one) && one.Network.HostSeen && Denied(w.SelectHost),
            "signed LAN discovery, only one computer needs the host switch");
        await host.Network.Join(IPAddress.Loopback,id,false,port);
        await Until(()=>h.Peers().SingleOrDefault()?.Offer?.Tools.Any(t=>t.Name=="file.sha256")==true,10000);
        Check(w.IsController(owner) && w.Plan.ShareMeters && w.Plan.AutomaticPrograms &&
            one.GrantFor(owner)==new Access() && h.Plan.Allows(id) && !w.Plan.Native &&
            !one.NeedsNative && !host.NeedsNative && !one.Network.PairingOpen,
            "automatic mutual TLS registration shares only fixed tools and readings, without review UI or AI");
        Check(h.Peers()[0].Offer is {Load:3,Cpu:5,FreeMiB:7100,MemoryMiB:20232} &&
            !File.ReadAllText(Path.Combine(one.Store.Root,"studio.json")).Contains(Convert.ToBase64String(File.ReadAllBytes(copy))),
            "host sees hardware, installation credential stays out of JSON");
        var api=new Bridge(host);
        Check(await Refused(()=>api.Call("bothead_dispatch",new())) &&
            await Refused(()=>host.Network.Get(id)!.Call("view",new{},2)) &&
            await Refused(()=>host.Network.Get(id)!.Call("service",new{},2)) &&
            await Refused(()=>new Bridge(one).Call("task_targets",new())),"remote desktop, maintenance, legacy delegation and local resource-client calls refused");
        await ResourceSnapshotCases(host,one,root);
        one.SetReserved(true);
        await Until(()=>h.Peers()[0].Offer?.Waiting?.ContainsKey("cpu")==true,7500);
        Check(w.Offer(owner)?.Block=="已暂停接单" &&
            Obj(h.Call("task_targets",new()))["targets"]![0].Str("state")=="paused","resource pause appears automatically");
        var paused=new WorkPacket(Id(),w.Plan.Revision,"file.sha256","paused",1,1,[new("file.txt",1,Hash([1]))]);
        var reply=await w.Handle(owner,"work.prepare",Obj(new{id=paused.Id,digest=paused.Digest(),packet=paused}));
        Check(reply is WorkReply {State:"queued",Missing:null} && w.Journal.Find(paused.Id,true)==null,
            "a paused machine rejects new transfers even before the host sees the next sample");
        one.SetReserved(false);
        h.SetTarget(id,false,50);
        host.Network.Get(id)!.Dispose();
        await Until(()=>one.Network.Get(owner)==null);
        await host.Network.Join(IPAddress.Loopback,id,false,port);
        await Until(()=>one.Network.Get(owner)!=null);
        Check(!h.CanSend(id) && !h.Plan.Allows(id),"reconnection leaves a disabled resource disabled");
        h.SetTarget(id,true,50);
        string package=Path.Combine(root,"test-install.zip");
        h.Installation!.Export(package,typeof(Tests).Assembly.Location,owner);
        var starter=Path.Combine(root,"starter.zip");
        PersonalInstall.NewOwner(starter,typeof(Tests).Assembly.Location);
        var starterRoot=Path.Combine(root,"starter");
        ZipFile.ExtractToDirectory(starter,starterRoot);
        var dataRoot=Path.Combine(root,"first");
        DesktopInstall.Stage(dataRoot,Path.Combine(starterRoot,DesktopInstall.Installer));
        using(var testApp=Computer("first",0))
        {
            Check(testApp.Hub!.FirstStart && testApp.Hub.Installation?.Host=="" && !Discover(host,testApp),
                "new personal installer has a fresh identity and permits one host selection");
            testApp.Hub.SelectHost();
        }
        using(var testApp=Computer("first",0))
            Check(testApp.Hub!.HostSelected && Denied(testApp.Hub.SelectHost),"the selected role survives a restart");
        string renamed=Path.Combine(root,"notes.txt");
        File.Copy(starter,renamed);
        Check(PersonalInstall.IsInstaller(package) && !PersonalInstall.IsInstaller(typeof(Tests).Assembly.Location) &&
            Denied(()=>h.SubmitFiles(new("file.sha256","cpu","file",".txt"),id,renamed,[],1,1)),
            "the personal archive cannot be sent as job input even after renaming");
        var pinned=Path.Combine(root,"only-resource");
        ZipFile.ExtractToDirectory(package,pinned);
        var scene=Path.Combine(root,"scene.blend");
        var asset=Path.Combine(root,"texture.png");
        var privateFile=Path.Combine(root,"mesh.bin");
        File.WriteAllBytes(scene,new byte[64]);
        File.Copy(starter,asset);
        File.Copy(copy,privateFile);
        bool PrivateInput(string path)
        {
            try {h.SubmitFiles(new("blender.render","gpu",".blend",".png","OPTIX"),id,scene,[path],1,1);}
            catch(Exception error) when(error.Message.Contains("设备凭据")){return true;}
            return false;
        }
        int before=h.Journal.All().Length;
        Check(PrivateInput(asset) && PrivateInput(privateFile) && h.Journal.All().Length==before,
            "renamed private archives and local identity files are refused even as secondary scene assets");
        var pinnedBytes=File.ReadAllBytes(Path.Combine(pinned,PersonalInstall.FileName));
        Check(PersonalInstall.IsInstaller(File.ReadAllBytes(asset),new FileInfo(asset).Length,h.Installation) &&
            PersonalInstall.IsInstaller(pinnedBytes,pinnedBytes.Length,h.Installation) &&
            !PersonalInstall.IsInstaller(scene,h.Installation) && !PersonalInstall.IsInstaller(new byte[32],32,h.Installation),
            "outgoing first chunks recognize a host-bound key and private archive without blocking ordinary small files");
        var setup=Path.Combine(pinned,DesktopInstall.Installer);
        Check(File.Exists(setup) && File.Exists(Path.Combine(pinned,"Terms","LICENSE")) &&
            !File.Exists(Path.Combine(pinned,"studio.json")) && !File.Exists(Path.Combine(pinned,"personal.dpapi")),
            "personal copy contains the installer and license only, no profile");
        string stage=Path.Combine(root,"installed");
        string staged=DesktopInstall.Stage(stage,setup);
        var protectedFile=Path.Combine(stage,"station-v1","personal.dpapi");
        var blob=File.ReadAllBytes(protectedFile);
        Check(File.Exists(staged) && DesktopInstall.Stage(stage,setup)==staged &&
            !blob.SequenceEqual(File.ReadAllBytes(Path.Combine(pinned,PersonalInstall.FileName))) &&
            Denied(()=>PersonalInstall.Import(Path.Combine(stage,"station-v1"),copy)) &&
            blob.SequenceEqual(File.ReadAllBytes(protectedFile)) &&
            PersonalInstall.Load(Path.Combine(stage,"station-v1"),null,false)!.Host==owner,
            "reinstall and foreign installation preserve the original encrypted host choice");
        using(var recovered=Computer("interrupted",0,copy))
        {
            recovered.Store.Change(s=>s.Friends[owner]=new Friend(owner,"主机","127.0.0.1",new(),Machine){PendingDiscovery=true});
        }
        using(var recovered=Computer("interrupted",0))
            Check(recovered.Hub!.FirstStart && !recovered.Hub.HostSelected && recovered.Store.Find(owner)==null &&
                recovered.Hub.AcceptsMember(owner,"host"),"interrupted initial write never promotes a resource to host");
        using(var old=Computer("legacy",0))
            old.Store.Change(s=>s.Friends[owner]=new Friend(owner,"主机","127.0.0.1",new(),Machine));
        using(var old=Computer("legacy",0,copy))
            Check(old.Hub!.FirstStart && old.Store.Find(owner)!=null && old.Hub.Installation==null &&
                !old.Hub.AcceptsMember(owner,"host") && Denied(()=>DesktopInstall.Stage(old.Store.Root,setup)),
                "an older ledger is not opted into automatic grants or overwritten by installation");
        Check(Denied(()=>DesktopInstall.Stage(host.Store.Root,setup)) && h.HostSelected && h.Plan.Allows(id),
            "installer does not change an existing installation");
        host.Network.PairMode(true);
        Check(!host.Network.PairingOpen && Denied(()=>host.Network.BeginPairing()),"pairing unavailable in production resource mode");
        int next=Free();
        using var second=Computer("other",next,Path.Combine(pinned,PersonalInstall.FileName));
        using var rival=Computer("rival",0,copy);
        rival.Hub!.SelectHost();
        Check(!Discover(rival,second) && Denied(second.Hub!.SelectHost) && !w.AcceptsMember(rival.Identity.Key,"host"),
            "export pins the host and an existing worker never changes host");
        Check(Discover(host,second) && Discover(second,host),"host-specific installer is recognized");
        second.Network.Start();
        await Until(()=>second.Network.Listening);
        await host.Network.Join(IPAddress.Loopback,second.Identity.Key,false,next);
        await Until(()=>h.Peers().Count(p=>p.Online && p.Offer!=null)==2,9000);
        Check(h.Peers().Length==2 && !w.IsController(second.Identity.Key),"late arrival joins without reopening a discovery window");
        using var third=Computer("conflict",0,copy);
        Discover(host,third); Discover(rival,third);
        Check(third.Network.HostConflict && !third.Network.Identified(owner,"127.0.0.1") &&
            third.Hub!.FirstStart,"ambiguous first host freezes admission instead of granting two owners");
        host.Network.Forget(id);
        Discover(one,host);
        Check(!host.Network.Identified(id,"127.0.0.1") && !h.CanSend(id) && h.Plan.Excluded.Contains(id),
            "forgetting a resource cannot be undone by the next broadcast");
        one.Network.SuspendLinks();one.Network.ResumeLinks();
        Check(!one.Network.HostSeen,"old observations expire on sleep");
        Console.WriteLine("Station discovery checks complete. "+count);
    }
}
