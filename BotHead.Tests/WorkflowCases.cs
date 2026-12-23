using BotHead;
using System.IO;
using System.Text.Json.Nodes;
using static BotHead.Util;

internal static partial class Tests
{
    static void WorkflowCases(string folder)
    {
        string dir=Path.Combine(folder,Id());
        Directory.CreateDirectory(dir);
        var owner=new ResourceVault(dir);
        var second=new ResourceVault(dir);
        int readings=0;
        Reading Balance(){readings++;return new("read","50 CU","fixture",Now,50m);}
        JsonObject Run(bool write,object args)=>ConnectionTool.Call(write?ConnectionTool.Name:ConnectionTool.ReadName,
            write?owner:second,Obj(args),Balance);
        JsonObject Read(object args)=>Run(false,args);
        JsonObject Write(object args)=>Run(true,args);
        bool Rejected(Action op){try{op();return false;}catch(InvalidOperationException){return true;}}
        JsonObject List()=>Read(new{action="list"});
        string Ticket(string id)=>List()["saved"]!.AsArray().Single(x=>x.Str("id")==id).Str("check");
        string Start(string id)=>Read(new{action="inspect",id}).Str("check");
        static object Flow(string id,string check,decimal amount=7,string account="owner@example.org")=>
            new {id,check,status="ok",account,matches=1,amount,plan="Ultra"};
        static object Drive(string check,string account="owner@example.org")=>
            new{id="drive",check,status="ok",account,matches=1};
        static JsonObject Act(string action,object item){var row=Obj(item);row["action"]=action;return row;}
        JsonObject One(object item)=>Read(Act("once",item));
        string FileBytes()=>Convert.ToBase64String(File.ReadAllBytes(Path.Combine(dir,"resources-v1.dat")));

        var app=new ResourceMcp(second,()=>MachineMeters.Empty,station:true);
        JsonObject Find(string name,string kind)=>Obj(app.Execute("resource_find",Obj(new{kind,label=name,allowOnline=true})));
        var old=Write(Act("remember",Flow("flow",Start("flow"))));
        Check(!old.Flag("workflow") && !One(Flow("flow",Ticket("flow"))).Flag("canUse") &&
            Find("Flow","image").Flag("requiresReview"),"legacy remember and verification never infer a grant");
        var seen=owner.Read();
        Check(!JsonNode.Parse("""{"enabled":true}""")!.As<Allowance>().Workflow,"0.9.3 records default to query-only");
        Check(Rejected(()=>Read(Act("add",Flow("flow",Ticket("flow"))))) &&
            Rejected(()=>Read(new{action="once",id="flow",workflow=true})) &&
            Rejected(()=>Write(new{action="remember",id="colab",workflow=true})),"read and refresh routes reject injected authority");
        Check(Write(new{action="add",id="colab"}).Str("state")=="verify" && readings==0,
            "adding even a direct CLI requires a fresh ticket");
        var recipe="""{"id":"frame-kit","name":"Frame Kit","for":"转码","paths":[{"via":"cli","target":"ffmpeg","read":"version"},{"via":"mcp","target":"media.info","read":"availability"}]}""";
        var rows=Read(new{action="inspect",items=new object[]{new{id="flow"},new{id="colab"},new{id="drive"},
            new{id="frame-kit",recipe,kind="video"}}})["results"]!.AsArray();
        string Next(int i)=>rows[i].Str("check");
        var grants=Write(new{action="add",items=new object[]{Flow("flow",Next(0)),new{id="colab",check=Next(1)},
            Drive(Next(2)),new{id="frame-kit",check=Next(3),recipe,kind="video",status="ok"}}})["results"]!.AsArray();
        Check(grants.Count==4 && grants.All(x=>x.Flag("workflow")&&x.Flag("canUse")) && readings==1,
            "one deliberate add covers browser, native CLI, Drive and a community tool");
        var links=List()["saved"]!.AsArray();
        Check(links.Count==4 && links.All(x=>x.Flag("workflow")) && !links.ToJsonString().Contains("owner@"),
            "another client sees the grants without private account details");
        var before=FileBytes();
        var batch=Read(new{action="once",items=new object[]{Flow("flow",Ticket("flow")),
            new{id="colab",check=Ticket("colab")},Drive(Ticket("drive")),
            new{id="frame-kit",check=Ticket("frame-kit"),status="ok"}}});
        var verified=batch["results"]!.AsArray();
        Check(batch.Str("note").Contains(ResourcePolicy.WorkflowScope) &&
            !verified.Any(x=>x.Str("scope").Contains(ResourcePolicy.WorkflowScope)),"one scope notice per batch");
        Check(verified.All(x=>x.Str("state")=="once" && x.Flag("canUse") && !x.Flag("changed")) &&
            before==FileBytes() && readings==2,"short film workflow rechecks four resources without writes");
        Check(verified[1].Str("scope").Contains("未验证邮箱") && verified[1]!["matched"]==null,
            "CLI use refers to this tool and makes no identity claim");
        var found=Find("Flow","image");
        Check(found.Str("status")=="verify" && found.Flag("workflow") && !found.Flag("requiresReview") &&
            !found.Flag("available") && One(Flow("flow",found["connection"].Str("check"))).Flag("canUse"),
            "a find receipt is enough for once without listing again");
        Check(!One(Flow("flow",Ticket("flow"),0)).Flag("canUse") &&
            !One(Flow("flow",Ticket("flow"),account:"second@example.org")).Flag("canUse") &&
            !One(Drive(Ticket("drive"),"elsewhere@example.org")).Flag("canUse") && FileBytes()==before,
            "empty balance and wrong identity fail without saving or extending permission");
        var alt=Read(new{action="inspect",id="frame-kit",via="mcp"});
        var tmp=One(new{id="frame-kit",via="mcp",check=alt.Str("check"),status="ok"});
        Check(tmp.Str("state")=="once" && !tmp.Flag("workflow") && !tmp.Flag("canUse"),"alternate paths do not inherit a grant");
        var exported=Read(new{action="template",id="frame-kit"}).ToJsonString();
        Check(!exported.Contains("workflow") && !exported.Contains("canUse") &&
            Read(new{action="inspect",id="other",recipe="""{"id":"other","name":"Test","for":"test","workflow":true,"paths":[{"via":"cli","target":"test","read":"version"}]}"""}).Str("state")=="invalid",
            "template exchange cannot carry permissions");
        Check(Rejected(()=>second.Change(b=>b.SetWorkflow(seen,seen.Find("flow")!,true))),
            "a click from the old query-only row cannot be replayed after another client changes it");
        var active=Ticket("flow");
        Check(Write(new{action="pause",id="flow"}).Flag("workflow")==false && One(Flow("flow",active)).Str("state")=="paused" &&
            !Find("Flow","video").Flag("eligible") && !List()["saved"]!.AsArray().Any(x=>x.Str("id")=="flow"),
            "pause hides every discovery path and blocks work in another thread");
        Check(Write(new{action="resume",id="flow"}).Flag("workflow") && One(Flow("flow",active)).Str("state")=="changed" &&
            One(Flow("flow",Ticket("flow"))).Flag("canUse"),"explicit resume requires a fresh receipt for the same scope");
        owner.Change(b=>b.Set(b.Find("flow")!,b.Rules["flow"] with{Busy=true}));
        Check(!One(Flow("flow",Ticket("flow"))).Flag("canUse") && !Find("Flow","image").Flag("eligible"),"busy resource is held back");
        owner.Change(b=>b.Set(b.Find("flow")!,b.Rules["flow"] with{Busy=false}));
        Check(Write(Act("remember",Flow("flow",Ticket("flow")))).Flag("workflow"),"same-account refresh preserves prior consent");
        var beforeSwitch=owner.Read();
        var changed=Write(Act("switch_account",Flow("flow",Ticket("flow"),account:"replacement@example.org")));
        Check(!changed.Flag("workflow") && !One(Flow("flow",Ticket("flow"),account:"replacement@example.org")).Flag("canUse") &&
            Rejected(()=>second.Change(b=>b.SetWorkflow(beforeSwitch,beforeSwitch.Find("flow")!,true))),
            "switching account does not carry over permission or accept stale UI");
        Check(Obj(app.Execute("resource_find",Obj(new{kind="video",allowOnline=true}))).Str("name")=="Frame Kit" &&
            !Find("Flow","video").Flag("workflow"),"prefer a granted resource over a higher-ranked query-only item but respect explicit names");
        var selection=owner.Read();
        var oldTicket=Ticket("flow");
        owner.Change(b=>b.SetWorkflow(selection,selection.Find("flow")!,true));
        Check(One(Flow("flow",oldTicket,account:"replacement@example.org")).Str("state")=="changed" &&
            One(Flow("flow",Ticket("flow"),account:"replacement@example.org")).Flag("canUse"),
            "enabling a prior selection invalidates pre-authorization checks");
        var known=owner.Read();
        owner.Change(b=>b.SetWorkflow(known,known.Find("drive")!,false));
        Check(!One(Drive(Ticket("drive"))).Flag("canUse") && Find("Google Drive","storage").Flag("requiresReview"),
            "return to query-only without losing a saved account");
        var deleted=Ticket("frame-kit");
        Write(new{action="forget",id="frame-kit"});
        Check(!Find("Frame Kit","video").Flag("eligible") &&
            !Write(new{action="add",id="frame-kit",check=deleted,recipe,kind="video",status="ok"}).Flag("workflow"),
            "deleted template and stale addition cannot grant a replacement");
        var original=Ticket("colab");
        Write(new{action="forget",id="colab"});
        Check(Write(new{action="add",id="colab",check=original}).Str("state")=="changed" && readings==2,
            "stale CLI request cannot recreate a removed resource");
        owner.Change(b=>{
            b.AddForWorkflow("音效工作台","music",false,site:"https://example.org/");
            b.Set(b.Find("workstation")!,new Allowance(Enabled:true,Workflow:true));
        });
        var local=Obj(new ResourceMcp(second,()=>MachineMeters.Empty,station:true,excludeCompute:true)
            .Execute("resource_check",Obj(new{action="list"})));
        Check(local["manual"]!.AsArray().Count==1 && Find("音效工作台","music").Flag("workflow") &&
            !Find("音效工作台","music").Flag("requiresReview"),"manual entry is active immediately, protected host remains hidden");
        owner.Change(b=>b.SetWebsite(b.Added.Single(),"https://example.com/"));
        Check(!Find("音效工作台","music").Flag("eligible") && !owner.Read().Rules[owner.Read().Added.Single().Key].Workflow,
            "changing the website drops manual authorization");
    }
}
