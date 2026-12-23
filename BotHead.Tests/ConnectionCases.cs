using System.IO;
using BotHead;
using System.Text.Json.Nodes;
using static BotHead.Util;
internal static partial class Tests
{
    static async Task ConnectionCases(string folder)
    {
        var dir=Path.Combine(folder,Id());
        Directory.CreateDirectory(dir);
        var one=new ResourceVault(dir);
        var next=new ResourceVault(dir);
        int calls=0;
        Reading Units(){calls++;return new("read","311.5 CU","Colab CLI",Now,311.5m);}
        JsonObject Ask(object args,ResourceVault? target=null)=>ConnectionTool.Execute(target??one,Obj(args),Units);
        string Start(string id)=>Ask(new{action="inspect",id}).Str("check");
        JsonObject Flow(string check,string who="work@example.org",decimal amount=72,string action="remember",int matches=1,string plan="Ultra")=>
            Ask(new{action,id="flow",check,status="ok",matches,plan,account=who,amount});
        JsonObject Drive(string check,string action="remember",string who="cloud@example.org")=>
            Ask(new{action,id="drive",check,status="ok",matches=1,account=who});
        string FileName()=>Path.Combine(dir,"resources-v1.dat");
        string Bytes()=>File.Exists(FileName())?Convert.ToBase64String(File.ReadAllBytes(FileName())):"";
        bool Reject(Action fn){try{fn();return false;}catch(InvalidOperationException){return true;}}
        int Saved()=>Ask(new{action="list"},next)["saved"]!.AsArray().Count;
        Check(Bridge.Tools().Count(x=>x.Str("name")==ConnectionTool.Name)==1 && Station.ResourceTool(ConnectionTool.Name),
            "one native tool in current and compatibility endpoints");
        var mcp=new ResourceMcp(one,()=>MachineMeters.Empty);
        var begin=Obj(mcp.Execute(ConnectionTool.Name,Obj(new{action="remember",id="Google Flow"})));
        Check(begin.Str("state")=="verify" && begin["path"].Str("via")=="browser","Flow gives a browser check, never opens a URL");
        Check(Flow(begin.Str("check"),action:"once").Str("state")=="once" && Bytes()=="" && Saved()==0,"one-off is not a preference");
        Check(Flow(Start("flow"),matches:2).Str("state")=="ambiguous" && Bytes()=="","multiple memberships do not bind");
        Check(Ask(new{action="remember",id="flow",check=Start("flow"),account="x@example.org",status="ok",matches=1,plan="Ultra"}).Str("state")=="unreadable" && Saved()==0,
            "missing is not zero");
        Check(Reject(()=>Flow(Start("flow"),"unsafe raw token")) && Reject(()=>Flow(Start("flow"),amount:-1)) &&
            Reject(()=>Ask(new{action="remember",id="flow",cookie="secret"})),"reject identity, negative balance and unknown field errors");
        var first=Start("flow");
        Check(Flow(first,amount:0)["amount"]!.GetValue<decimal>()==0 && Saved()==1,"valid zero accepted");
        Check(Flow(first).Str("state")=="changed","late success cannot replace newer record");
        Check(Flow(Start("flow")).Str("state")=="updated","verified balance updated");
        var before=Bytes();
        Check(Flow(Start("flow"),"WORK@example.org",95,"once").Flag("matched") && Bytes()==before,"case normalized, one-off leaves bytes unchanged");
        Check(Flow(Start("flow"),"other@example.org",95,"once").Str("state")=="account" && Bytes()==before,
            "wrong account in second context cannot replace first");
        Check(Flow(Start("flow"),matches:2).Str("state")=="ambiguous" && Bytes()==before,"cancelling a choice preserves the current binding");
        Check(Flow(Start("flow"),plan:"Free").Str("state")=="account","subscription mismatches block");
        Check(Flow(Start("flow"),"two@example.org",3,"switch_account").Str("state")=="updated","explicit switch");
        Check(Flow(Start("flow"),"work@example.org",3,"once").Str("state")=="account","old account refused");
        Check(Drive(Start("Google Drive")).Str("state")=="remembered","profile-only MCP binding");
        Check(Drive(Start("drive"),"once").Flag("matched") && Drive(Start("drive"),"once","other@example.org").Str("state")=="account",
            "cloud identity matched independently across clients");
        Check(Reject(()=>Ask(new{action="once",id="drive",account="person@example.org",check=Start("drive"),matches=99})),
            "bounded identities");
        Check(Ask(new{action="remember",id="colab",amount=17}).Str("state")=="invalid" && calls==0,"cannot fake a native CLI reading");
        Check(Ask(new{action="remember",id="colab"})["amount"]!.GetValue<decimal>()==311.5m && calls==1 && Saved()==3,"CLI direct path");
        var snapshot=Bytes();
        Check(Ask(new{action="once",id="colab"},next).Str("state")=="once" && calls==2 && snapshot==Bytes(),"second client reads directly");
        var three=next.Read();
        Check(!Obj(three).ToJsonString().Contains("example.org") && three.Connections.Count==3,"no raw identity in the deserialized local vault");
        var entry=three.Connections["flow"];
        var listing=Ask(new{action="list"},next).ToJsonString();
        Check(!listing.Contains(entry.AccountKey!) && !listing.Contains(entry.Salt!) && !listing.Contains("example.org") && !listing.Contains("\"amount\":"),
            "no addresses, hashes or balances in discovery");
        JsonObject Find(string kind,string label)=>Obj(mcp.Execute("resource_find",Obj(new{kind,label,allowOnline=true})));
        var video=Find("video","Flow");var storage=Find("storage","Google Drive");
        Check(video["balance"]?.GetValue<decimal>()==3 && video["connection"].Str("via")=="browser" && !video.Flag("available"),
            "legacy find sees the check but never permission to spend");
        Check(storage["balance"]==null && storage["connection"].Str("read")=="profile" && storage["site"]==null,"profile is not capacity");
        var template=Ask(new{action="template",id="flow"}).ToJsonString();
        Check(!template.Contains("example.org") && !template.Contains("Ultra") && !template.Contains(entry.AccountKey!) && !template.Contains("checkedAt"),
            "share only public recipe");
        var old=Start("flow");
        Check(Ask(new{action="pause",id="flow"},next).Str("state")=="paused" && Saved()==2 && !Find("video","Flow").Flag("eligible"),
            "pause removes both discovery paths");
        Check(Flow(old).Str("state")=="paused" && Ask(new{action="template",id="flow"}).Str("state")=="paused","no paused fallback");
        Check(Ask(new{action="resume",id="flow"}).Str("state")=="resumed" && Flow(old).Str("state")=="changed","pause/resume invalidates old observation");
        old=Start("drive");
        Check(Ask(new{action="forget",id="drive"}).Str("state")=="forgotten" && Drive(old).Str("state")=="changed" && Saved()==2,
            "late receipt after removal cannot recreate entry");
        Check(!next.Read().Observed.ContainsKey("drive") && next.Read().Find("drive")!=null,"forget removes binding, not provider");
        var stage=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release=new ManualResetEventSlim(false);
        var request=Task.Run(()=>ConnectionTool.Execute(one,Obj(new{action="remember",id="colab"}),()=>{
            stage.SetResult();release.Wait(5000);return Units();}));
        await stage.Task.WaitAsync(TimeSpan.FromSeconds(4));
        Ask(new{action="pause",id="colab"},next);release.Set();
        Check((await request).Str("state")=="changed" && !next.Read().Observed.ContainsKey("colab"),"another process can pause while CLI is running");
        var recipe="""{"id":"ffmpeg","name":"FFmpeg","for":"转码","paths":[{"via":"cli","target":"ffmpeg","read":"version"}]}""";
        var plan=Ask(new{action="remember",id="ffmpeg",recipe,kind="video"});
        Check(plan.Str("state")=="verify" && !plan.Flag("direct"),"unlisted program needs proof");
        var result=Ask(new{action="remember",id="ffmpeg",recipe,kind="video",check=plan.Str("check"),status="ok"});
        Check(result.Str("state")=="remembered" && Saved()==2 && calls==3,"new declarative program added without execution");
        Check(Ask(new{action="template",id="ffmpeg"})["template"].Str("id")=="ffmpeg","community recipe returned");
        var cliList=Ask(new{action="list"})["saved"]!.AsArray().Single(x=>x.Str("id")=="ffmpeg");
        Check(cliList.Str("target")=="ffmpeg" && cliList.Str("next").Contains("status=ok") &&
            !cliList.Str("next").Contains("account"),"community discovery supplies target and correct proof fields");
        Check(Ask(new{action="forget",id="ffmpeg"}).Str("state")=="forgotten" && !next.Read().Added.Any(),"custom resource can be removed");
        Check(!Obj(next.Read()).ToJsonString().Contains("ffmpeg",StringComparison.OrdinalIgnoreCase) &&
            Ask(new{action="remember",id="ffmpeg",recipe,kind="video",check=plan.Str("check"),status="ok"}).Str("state")=="changed",
            "forgotten recipe leaves no named tombstone and an old receipt cannot recreate it");
        foreach(var bad in new[]{recipe.Replace("ffmpeg","../ffmpeg"),recipe.Replace("version","command"),
                 recipe.Replace("ffmpeg\"","ffmpeg --run\""),recipe.Replace("FFmpeg","Google Drive"),
                 recipe.Replace("转码","foo\nbar"),recipe.Replace("转码\"","转码\",\"password\":\"no\"")})
            Check(Ask(new{action="remember",id="ffmpeg",recipe=bad}).Str("state")=="invalid","untrusted templates never become executable");
        var lines="""
        {"id":1,"method":"tools/call","params":{"name":"resource_check","arguments":{"action":"list"}}}
        {"id":2,"method":"tools/call","params":{"name":"resource_connect","arguments":{"action":"remember","id":"drive","account":"RAW_SECRET"}}}
        """;
        var writer=new StringWriter();await mcp.Run(new StringReader(lines),writer);
        Check(writer.ToString().Contains("saved") && !writer.ToString().Contains("RAW_SECRET") && writer.ToString().Contains("isError"),
            "stdio validation errors never echo raw observations");
        var malformed=new StringWriter();
        await mcp.Run(new StringReader("{\"id\":3,\"method\":\"unknown\"}\n{not-json\n"),malformed);
        Check(malformed.ToString().Contains("-32601") && malformed.ToString().Contains("-32700"),
            "protocol distinguishes unsupported methods from malformed input");
        var shared=new ResourceVault(Path.Combine(folder,Id()));
        Directory.CreateDirectory(shared.Root);
        JsonObject Batch(object a,bool save=false)=>ConnectionTool.Call(save?ConnectionTool.Name:ConnectionTool.ReadName,shared,Obj(a),Units);
        var scope=new[]{new{id="flow"},new{id="colab"},new{id="drive"}};
        var inspect=Batch(new{action="inspect",items=scope})["results"]!.AsArray();
        Check(inspect.Count==3 && inspect.All(x=>x.Str("state")=="verify") && shared.Read().Sequence==0,"one discovery round for all three");
        Check(Reject(()=>Batch(new{action="remember",items=scope})) && Reject(()=>Batch(new{action="pause",id="colab"})) &&
            Reject(()=>Batch(new{action="forget",id="drive"})) && Reject(()=>Batch(new{action="inspect",items=scope},true)),
            "read-only interface cannot be used for edits and vice versa");
        Check(Reject(()=>Batch(new{action="inspect",items=new[]{new{id="drive"},new{id="google drive"}}})) &&
            Reject(()=>Batch(new{action="remember",items=new object[]{new{id="colab"},new{id="drive",action="forget"}}},true)) &&
            shared.Read().Sequence==0,"validate whole batch shape before acting");
        var commit=new object[]{
            new {id="flow",check=inspect[0].Str("check"),status="ambiguous",matches=2},
            new {id="colab"},
            new {id="drive",check=inspect[2].Str("check"),status="ok",matches=1,account="owner@example.org"}};
        var results=Batch(new{action="remember",items=commit},true)["results"]!.AsArray();
        Check(results.Select(r=>r.Str("state")).SequenceEqual(["ambiguous","remembered","remembered"]) &&
            shared.Read().Connections.Count==2,"uncertain Flow does not block Colab and Drive");
        var stamp=shared.Read().Sequence;
        var live=Batch(new{action="list"})["saved"]!.AsArray().Single(n=>n.Str("id")=="drive")!;
        var verify=Batch(new{action="once",items=new object[]{new{id="colab"},
            new{id="drive",check=live.Str("check"),status="ok",matches=1,account="owner@example.org"}}})["results"]!.AsArray();
        Check(verify.All(r=>r.Str("state")=="once") && verify[1].Flag("matched") && shared.Read().Sequence==stamp,
            "new dialogue uses the compact list ticket, no preference mutation");
        var again=Batch(new{action="remember",items=commit},true)["results"]!.AsArray();
        Check(again[2].Str("state")=="changed","cannot replay Drive receipt after it was committed");
        Check(ConnectionTool.Schema(true)["annotations"].Flag("readOnlyHint") && !ConnectionTool.Schema()["annotations"].Flag("readOnlyHint"),
            "read-only and stateful tools have separate annotations");
        var beforeTier=shared.Read();
        shared.Change(b=>b.SetPlan(20,false));
        var afterTier=shared.Read();
        Check(afterTier.Connections.Count==2 && afterTier.Connections["drive"].AccountKey==beforeTier.Connections["drive"].AccountKey &&
            afterTier.Observed["colab"].Left==beforeTier.Observed["colab"].Left &&
            afterTier.Enabled(afterTier.Find("drive")!),"reference tier changes preserve direct readings and verified links");
        var useCheck=Batch(new{action="list"})["saved"]!.AsArray().Single(x=>x.Str("id")=="drive").Str("check");
        Check(Batch(new{action="pause",id="drive",check=useCheck},true).Flag("changed") &&
            Batch(new{action="forget",id="drive",check=useCheck},true).Str("state")=="changed","honor list receipts for controls and reject stale reuse");
        shared.Change(b=>b.SetPlan(5,true));
        Check(shared.Read().Connections.Count==2 && Batch(new{action="list"})["saved"]!.AsArray().Count==0 &&
            Batch(new{action="resume",id="colab"},true).Str("state")=="paused","global pause is enforced but does not unlink");
        shared.Change(b=>b.SetPlan(5,false));
        Check(Batch(new{action="list"})["saved"]!.AsArray().Count==0 && shared.Read().Observed.Count==0 &&
            Batch(new{action="resume",id="drive"},true).Str("state")=="resumed","reopening a plan never restores access without a deliberate choice");
        WorkflowCases(folder);
        Console.WriteLine("PASS "+count+" connection tests");
    }
}
