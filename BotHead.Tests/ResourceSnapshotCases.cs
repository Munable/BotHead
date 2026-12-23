using BotHead;
using System.IO;
using System.Text.Json.Nodes;
using static BotHead.Util;

internal static partial class Tests
{
    static async Task ResourceSnapshotCases(Studio host,Studio worker,string folder)
    {
        var h=host.Hub!;var w=worker.Hub!;string device=worker.Identity.Key;
        var vault=h.Vault;
        string Inspect(string id)=>ConnectionTool.Execute(vault,Obj(new{action="inspect",id})).Str("check");
        JsonObject Read(string? op=null)=>Obj(h.Call("task_targets",op==null?new():Obj(new{operation=op})));
        const string user="hidden-test@example.org";
        var balance=Obj(new{action="add",id="flow",account=user,matches=1,plan="Ultra",status="ok",amount=276,check=Inspect("flow")});
        var drive=Obj(new{action="remember",id="drive",account=user,matches=1,status="ok",check=Inspect("drive")});
        ConnectionTool.Execute(vault,balance);
        ConnectionTool.Execute(vault,drive);
        ConnectionTool.Execute(vault,Obj(new{action="add",id="colab",check=Inspect("colab")}),
            ()=>new("read","演练","Colab CLI",Now,90,0,0));
        var overview=Read();var services=overview["services"]!.AsArray();
        var compact=Obj(CompactMcp.Reply("task_targets",overview,new()));
        var model=compact.ToJsonString();
        Check(services.Count==3 && services[0].Str("id")=="flow" && services[0].Str("occupancy")=="unknown" &&
            services[2].Str("access")=="query" && services[2].Str("check")=="profile" && services[2]!["amount"]==null,
            "cloud data separates a balance and identity check from occupancy, capacity and workflow permission");
        Check(!model.Contains("hidden-test") && !model.Contains("accountKey") && !model.Contains("salt") &&
            !model.Contains("://") && !model.Contains("C:") && !model.Contains("recipe") &&
            !model.Contains("BotHead.personal") && compact["targets"]![0]!.Num("diskMiB")==9000 &&
            compact["inbox"].Str("project")=="lab" && Read("blender.render")["services"]==null,
            "compact overview omits identity material, app paths, recipes and redundant service lists");
        Check(h.Journal.All().Length==0 && worker.Status(host.Identity.Key).Station!=null &&
            !Obj(worker.Status(host.Identity.Key)).ToJsonString().Contains("flow") &&
            !Obj(host.Status(device)).ToJsonString().Contains("flow"),"inventory is passive; cloud credentials and preferences stay on the host");
        var book=vault.Read(); var old=book.Sequence;
        var run=Obj(ConnectionTool.Execute(vault,Obj(new{action="once",id="colab",check=Inspect("colab")}),
            ()=>new("read","演练","Colab CLI",Now,79,2.3m,1)));
        var next=Read()["services"]![1]!;
        Check(run.Num("instances")==1 && next.Num("instances")==1 && next.Str("occupancy")=="running" &&
            next["perHour"]!.GetValue<decimal>()==2.3m && vault.Read().Sequence==old &&
            vault.Read().Observed["colab"].Running==0,"reuse actual usage read in memory, no hidden change to saved preferences");
        var flow=book.Find("flow")!;
        JsonObject FindFlow()=>Obj(h.Call("resource_find",Obj(new{kind="image",label=flow.Name,allowOnline=true})));
        var selected=Obj(h.Call("resource_find",Obj(new{kind="compute",label=book.Find("colab")!.Name,allowOnline=true})));
        Check(selected.Num("balance")==79 && selected["measurement"].Num("running")==1 && selected["executable"]==null,
            "purpose lookup uses the same current instance and balance without leaking a local executable");
        var check=Obj(new{action="once",id="flow",check=Inspect("flow"),status="ok",account=user,amount=241,plan="Ultra",matches=1});
        ConnectionTool.Execute(vault,check);
        Check(ServiceSnapshot.Read(book,flow,vault) is {Amount:241,Plan:"Ultra",Occupancy:"unknown"} &&
            vault.Read().Sequence==old && vault.Read().Observed["flow"].Left==276 && !Read().ToJsonString().Contains(user),
            "the authorized browser reading refreshes the overview without saving or leaking the account");
        var found=FindFlow();
        check["check"]=found["connection"].Str("check");
        check["amount"]=0m;
        Check(found.Num("balance")==241 && !ConnectionTool.Execute(vault,check).Flag("canUse") &&
            FindFlow().Str("status")=="limit" && Read()["services"]![0].Str("state")=="depleted" &&
            Denied(()=>ResourceSlots.Reserve(vault,found.Str("route"),Id(),1,MachineMeters.Empty,true)),
            "a newly depleted allowance blocks discovery and reservation without changing the stored generation");
        check["amount"]=241m;
        check["matches"]=2;
        Check(ConnectionTool.Execute(vault,check).Str("state")=="ambiguous" && FindFlow()["balance"]==null &&
            Read()["services"]![0]!["amount"]==null,"an ambiguous account cannot revive a saved balance");
        check["matches"]=1;
        check["account"]="other@example.org";
        Check(!ConnectionTool.Execute(vault,check).Flag("canUse") &&
            ServiceSnapshot.Read(book,flow,vault) is {Amount:null,Plan:null,State:"unchecked"} &&
            vault.Read().Sequence==old && FindFlow()["balance"]==null,"an account mismatch hides the previous balance without transferring consent");
        check["account"]=user;
        ConnectionTool.Execute(vault,check);
        var mock=new ResourceVault(vault.Root);
        var colab=book.Find("colab")!;
        vault.Observe(book,colab,new("read","更早的结果","Colab CLI",Now-44000,40,0,0));
        Check(ServiceSnapshot.Read(book,colab,vault) is {Instances:1,Amount:79,PerHour:2.3m} live &&
            live.Text().Contains("2.3 CU/时"),"a late reply cannot overwrite a more recent service reading or its rate");
        book.Observed["colab"]=new("read","演练","Colab CLI",Now-65_000,72,2.3m,1);
        var stale=ServiceSnapshot.Read(book,colab,mock);
        Check(mock.Current(book,"colab") is {Left:72,Running:null,Rate:null,Text:""},
            "out-of-date instance counts and rates do not survive inside nested measurement fields");
        Check(stale.Occupancy=="unknown" && stale.Instances==null && stale.Amount==72,
            "a stale assignment count is not reused as availability");
        book.Observed["colab"]=book.Observed["colab"] with {At=Now-920_000};
        Check(ServiceSnapshot.Read(book,colab,mock) is {State:"stale",Amount:null,Instances:null},"expired quota is neither current nor zero");
        book.Observed["colab"]=book.Observed["colab"] with {At=Now+60000};
        Check(ServiceSnapshot.Read(book,colab,mock) is {State:"stale",Amount:null,Instances:null,Occupancy:"unknown"},
            "future timestamps never suggest a free instance");
        vault.Change(b=>b.Slots.Add(new(Id(),"demo","flow",Id(),Now+90000,null,null,Now)));
        Check(Read()["services"]![0].Str("occupancy")=="held" &&
            !ConnectionTool.Execute(vault,Obj(new{action="once",id="flow",check=Inspect("flow"),status="ok",account=user,
                amount=276,plan="Ultra",matches=1})).Flag("canUse"),"a held service is busy in both the overview and action check");
        vault.Change(b=>b.Slots.Clear());
        Check(Read()["services"]![0].Str("occupancy")=="unknown","release does not claim the provider is idle");

        string file=Path.Combine(folder,"clip.txt");
        File.WriteAllText(file,"BotHead test");
        var test=w.Offer(host.Identity.Key)!.Tools.Single(x=>x.Name=="file.sha256");
        var item=h.SubmitFiles(test,device,file,[],1,1);
        var queued=Read()["targets"]![0]!;
        var capacity=Obj(h.Call("resource_find",Obj(new{kind="compute"})))["execution"]![0]!;
        Check(item.Picked && h.Plan.Directories.Count==0 && queued["waiting"].Str("cpu").Length>0 &&
            capacity["waiting"].Str("cpu")==queued["waiting"].Str("cpu") &&
            !capacity["ready"]!.AsArray().Any(t=>t!.GetValue<string>()=="file.sha256"),
            "one chosen file immediately occupies its lane without adding a shared project");
        Check(Denied(()=>h.Submit(new(Id(),"Denied","所选文件","file.sha256","clip.txt",[],device))) &&
            Denied(()=>h.Submit(new(Id(),"Denied","lab","file.sha256",file,[],device))) &&
            Denied(()=>h.Submit(new(Id(),"Denied","lab","file.sha256","../clip.txt",[],device))) &&
            Denied(()=>h.SubmitFiles(test,device,Path.Combine(folder,PersonalInstall.FileName),[],1,1)),
            "a different thread cannot reuse the chosen directory, escape staging or submit a private installer key");
        host.StartQueues();worker.StartQueues();
        await Until(()=>h.Journal.Find(item.Id)!.Terminal,20000);
        var done=h.Journal.Find(item.Id)!;
        Check(done.State=="done" && File.ReadAllText(Path.Combine(done.OutputDir!,"checksum.txt")).Trim()==Hash(File.ReadAllBytes(file)),
            "manual single-file result verified inside its original directory");
        string input=Path.Combine(h.Projects()["lab"],"native.txt");
        File.WriteAllText(input,"native workflow");
        var scheduled=Obj(await new Bridge(host).Call("task_submit",Obj(new{requestId=Id(),project="lab",title="无需登记项目",
            file="native.txt",operation="file.sha256",execute=true}),"codex"));
        await Until(()=>h.Journal.Find(scheduled.Str("id"))!.Terminal,20000);
        var later=h.Journal.Find(scheduled.Str("id"))!;
        Check(later.State=="done" && !later.Picked && later.Origin=="codex" && later.Peer==device &&
            h.Plan.Directories.Count==0 && File.Exists(Path.Combine(later.OutputDir!,"checksum.txt")),
            "native client uses a one-off input with no project setup, local fallback or AI delegation");
        int registrations=0;
        async Task<int> RegistrationCase(string status,string legacy)
        {
            registrations=0;
            await Integration.ConnectMissing((_,oldName)=>Task.FromResult(new Registration(oldName?legacy:status,"")),
                _=>{registrations++;return Task.CompletedTask;});
            return registrations;
        }
        Check(await RegistrationCase("missing","missing")==1 && await RegistrationCase("missing","current")==0 &&
            await RegistrationCase("disabled","missing")==0 && await RegistrationCase("moved","missing")==0 &&
            await RegistrationCase("current","missing")==0 && await RegistrationCase("conflict","missing")==0,
            "selecting the host registers only a missing client and never replaces or duplicates an existing entry");
    }
}
