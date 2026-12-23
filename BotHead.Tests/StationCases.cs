using BotHead;
using System.Net;
using System.Text.Json.Nodes;
using static BotHead.Util;
using System.IO;

internal static partial class Tests
{
    static async Task StationCases(string parent)
    {
        var root=Path.Combine(parent,"pair-"+Id());
        Directory.CreateDirectory(root);
        Console.WriteLine(root);
        string sha="file.sha256";
        var port=Free();
        using var worker=new Studio(Path.Combine(root,"worker"),port,fixedHost:true);
        using var host=new Studio(Path.Combine(root,"master"),Free(),fixedHost:true);
        worker.Store.Change(s=>s.Alias="执行机");
        var h=host.Hub!; var w=worker.Hub!;
        var exec=worker.Identity.Key; var owner=host.Identity.Key;
        var ff=Quotas.Program("ffmpeg.exe")??"";
        var probe=Quotas.Program("ffprobe.exe")??"";
        string blender=Environment.GetEnvironmentVariable("BOTHEAD_TEST_BLENDER")??"";
        var m=new MachineMeters("Test GPU",0,10240,12288,4096,8192,9000,13000,10,Now,0);
        w.Meters=h.Meters=()=>m with {At=Now};
        worker.Network.PairMode(true);
        worker.Network.Confirm=host.Network.Confirm=_=>Task.FromResult<Access?>(new(true,true));
        worker.Network.Start();
        var bridge=new Bridge(host);
        var project=host.Store.Read(s=>s.Projects["lab"].Root);
        Directory.CreateDirectory(Path.Combine(project,"素材"));
        var file=Path.Combine(project,"素材","输入.bin");
        var data=new byte[StationFiles.Chunk*3+123];
        new Random(42).NextBytes(data);
        await File.WriteAllBytesAsync(file,data);
        WorkSpec TaskFor(string title,string op="file.sha256",string name="素材/输入.bin") =>
            new(Id(),title,"lab",op,name,[]);
        var job=TaskFor("主机任务");
        static bool Refused(Action operation)
        {
            try {operation();return false;} catch(InvalidOperationException){return true;}
        }
        async Task<DirectWork> Wait(string id,int timeout=16000)
        {
            var at=Environment.TickCount64;
            string previous="";
            while(true)
            {
                h.Tick();
                var x=h.Journal.Find(id)!;
                if(x.State+x.Note!=previous)
                {
                    previous=x.State+x.Note;
                    Console.WriteLine($"{x.Title} {x.State} {x.Note}");
                }
                if(x.Terminal)return x;
                if(Environment.TickCount64-at>timeout)throw new Exception($"Timeout {x.Title} {x.State} {x.Note}");
                await Task.Delay(80);
            }
        }
        await Task.Delay(250);
        await host.Network.Join(IPAddress.Loopback,exec,true,port);
        await Until(()=>host.IsFresh(exec));
        Check(h.Plan.Host && h.Plan.Protect && !host.GrantFor(exec).Jobs && !worker.GrantFor(owner).Jobs,
            "existing pair grants do not make either PC a worker");
        Check(Refused(()=>h.Submit(job)) && Refused(()=>h.Submit(job with{Machine="local"})),"no unapproved resource or local fallback");
        w.Configure(w.Plan with {Controller=owner,Fingerprint=true,Ffmpeg=ff,Ffprobe=probe,Blender=blender});
        Check(Refused(()=>w.Submit(job)) && !worker.GrantFor(owner).Jobs,"worker cannot originate work, AI independent");
        h.SetTarget(exec,true,10);
        await Until(()=>h.Peers().Single().Offer?.Tools.Any(t=>t.Name==sha)==true,9000);
        Check(!host.Remote[exec].Allowed.Jobs && host.Remote[exec].Projects.Length==0 &&
            host.Remote[exec].Station?.Gpu==null,"capabilities without revealing project or device inventory");
        var tools=Bridge.Tools().Select(t=>t.Str("name")).ToArray();
        Check(tools.Distinct().Count()==tools.Length && tools.Contains("task_submit") && tools.Contains("resource_find") &&
            tools.Contains("resource_check") && tools.Contains("resource_connect") &&
            tools.Contains("bothead_followup") && !tools.Contains("studio_media"),"unified catalog without a second media queue");
        var services=Obj(await bridge.Call("resource_check",Obj(new{action="inspect",items=new[]{new{id="flow"},new{id="colab"},new{id="drive"}}}),"codex"))["results"]!.AsArray();
        Check(services.Count==3 && services[1].Flag("direct") && !services[0].Flag("direct"),"host serves all three routes through its bridge");
        var linkReply=Obj(await bridge.Call("resource_connect",Obj(new{action="remember",items=new object[]{
            new{id="flow",status="ok",check=services[0].Str("check"),account="unit@example.org",matches=1,amount=77,plan="Ultra"},
            new{id="drive",status="ok",check=services[2].Str("check"),account="unit@example.org",matches=1}}}),"codex"));
        Check(linkReply["results"]!.AsArray().All(r=>r.Str("state")=="remembered") &&
            !linkReply.ToJsonString().Contains("unit@example.org"),"host accepts a batch without disclosing identifying input");
        var otherClient=Obj(await new Bridge(host).Call("resource_check",Obj(new{action="list"}),"antigravity"))["saved"]!.AsArray();
        Check(otherClient.Count==2 && otherClient.All(r=>r.Flag("accountBound")) &&
            !otherClient.ToJsonString().Contains("unit@example.org"),"a second client sees verified resources on the same host");
        Check(Refused(()=>w.Call("resource_check",Obj(new{action="list"}))) && w.Vault.Read().Connections.Count==0,
            "workers neither enumerate nor inherit a host's accounts");
        foreach(var it in otherClient)
            Check(Obj(await bridge.Call("resource_connect",Obj(new{action="forget",id=it.Str("id"),check=it.Str("check")}))).Flag("changed"),
                "host cleans up just the selected fixture");
        var summary=Obj(await bridge.Call("task_targets",new()));
        Check(summary.Flag("protectHost") && summary["targets"]!.AsArray().Count==1,"native tool sees only enabled worker");
        Check(Refused(()=>ToolArguments.Validate("task_submit",Obj(new{command="no"}))) &&
            Refused(()=>h.Submit(job with{File="../file.bin"})) && Refused(()=>h.Submit(job with{Operation="shell"})) &&
            new[]{"./a","//s/d","a\\b","C:/a","a/.env","a/CON.txt","a/b:secret","foo~/x","z./a"}.All(a=>!StationFiles.ValidName(a)),
            "reject unsupported tools, parameters, unsafe names and paths");
        var first=Obj(await bridge.Call("task_submit",Obj(new {job.RequestId,job.Title,job.Operation,job.File,job.Project,execute=true})));
        Check(first.Str("source")=="工具提交" && Refused(()=>ToolArguments.Validate("task_submit",
            Obj(new {job.RequestId,job.Title,job.Operation,job.File,job.Project,execute=true,origin="codex"}))),
            "source belongs to the client connection and cannot be overridden in task arguments");
        var futures=Enumerable.Range(0,8).Select(_=>Task.Run(()=>h.Submit(job))).ToArray();
        var all=await Task.WhenAll(futures);
        Check(all.All(x=>x.Id==first.Str("id")) && h.Journal.All().Length==1 && Refused(()=>h.Submit(job with{Title="冲突"})),
            "nine conversations share one durable id, reuse rejects new work");
        var second=h.Submit(TaskFor("竞争"));
        h.Tick();
        Check(h.Journal.Find(second.Id)!.Note.Contains("等待"),"same resource waits for first thread");
        var a=await Wait(all[0].Id);
        var b=await Wait(second.Id);
        Check(a.State=="done" && b.State=="done" && a.Moved==data.Length && b.Moved==0 &&
            (await File.ReadAllTextAsync(Path.Combine(a.OutputDir!,"checksum.txt"))).Trim()==Hash(data),
            "TLS chunk transfer, verified result, cached inputs transfer zero bytes");
        Check(w.Journal.All().Length==2 && w.Journal.All().All(x=>x.Receiving) && worker.Store.Read(s=>s.Jobs.Count)==0,
            "no model call or NAS for direct execution");
        Check(Obj(await bridge.Call("task_status",Obj(new{id=a.Id}))).Str("outputFolder")==a.OutputDir &&
            new StationJournal(host.Store.Root).Find(b.Id)?.State=="done","reopen persisted host receipt");
        var legacyRoot=Path.Combine(root,"legacy");
        var legacy=new StationJournal(legacyRoot);
        var previousReceipt=Obj(a);
        previousReceipt.Remove("origin");
        previousReceipt.Remove("awaitingAck");
        previousReceipt.Remove("outputs");
        previousReceipt["state"]="running";
        File.WriteAllText(Path.Combine(legacy.Base,"jobs","out-"+a.Id+".json"),previousReceipt.ToJsonString(Json));
        using(var reopened=new Studio(legacyRoot,Free(),fixedHost:true))
        {
            var past=reopened.Hub!.Journal.Find(a.Id)!;
            Check(past.State=="running" && !past.AwaitingAck && Station.OriginName(past.Origin)=="来源未记录" &&
                reopened.Hub.ReadTask(past) is { State:"checking",ConfirmedAt:null },
                "pre-upgrade journal without a source or a live receipt cannot imply a running process");
        }
        var cancel=h.Submit(TaskFor("撤回"));
        h.Cancel(cancel.Id);
        Check((await Wait(cancel.Id)).State=="cancelled" && w.Journal.Find(cancel.Id,true)==null,"cancel before transfer");
        var scope=h.Submit(TaskFor("版本改变"));
        await File.AppendAllTextAsync(file,"x");
        Check((await Wait(scope.Id)).State=="failed" && w.Journal.Find(scope.Id,true)==null,"reject source changed before start");
        var altered=h.Submit(TaskFor("独立成果保护"));
        Directory.CreateDirectory(altered.OutputDir!);
        var existing=Path.Combine(altered.OutputDir!,"checksum.txt");
        File.WriteAllText(existing,"原有文件");
        var until=Environment.TickCount64+12000;
        while(h.Journal.Find(altered.Id)?.State!="hold" && Environment.TickCount64<until) { h.Tick(); await Task.Delay(80); }
        Check(File.ReadAllText(existing)=="原有文件" && h.Journal.Find(altered.Id)!.State=="hold","never overwrite different local content");
        File.Move(existing,existing+".previous");
        await Task.Delay(200);
        h.Retry(altered.Id);
        Check((await Wait(altered.Id)).State=="done","recover result without launching again");
        await MediaTasks(h,TaskFor,Wait,root,project,ff,probe,blender);
        var mid=h.Submit(TaskFor("占用后撤回"));
        worker.SetReserved(true);
        await Until(()=>h.Peers()[0].Offer?.Block!=null,7000);
        h.Tick();await Task.Delay(300);
        Check(h.Journal.Find(mid.Id)!.State=="queued" && w.Journal.Find(mid.Id,true)==null,"worker pause wins before admission");
        h.SetTarget(exec,false,1);
        Check((await Wait(mid.Id)).State=="cancelled","disable invalidates pending work");
        Console.WriteLine("Station checks complete. "+count);
    }

    static async Task MediaTasks(Station host,Func<string,string,string,WorkSpec> make,
        Func<string,int,Task<DirectWork>> wait,string root,string project,string ff,string probe,string blender)
    {
        async Task Program(string path,params string[] args)
        {
            using var app=Clients.Child(path,root,args);
            app.StandardInput.Close();
            var stdout=app.StandardOutput.ReadToEndAsync();
            var stderr=app.StandardError.ReadToEndAsync();
            await app.WaitForExitAsync().WaitAsync(TimeSpan.FromMinutes(2));
            if(app.ExitCode!=0)throw new Exception(Short(await stdout+await stderr,1200));
        }
        if(ff!="")
        {
            await Program(ff,"-nostdin","-v","error","-f","lavfi","-i","testsrc2=size=512x288:rate=12","-t","1",
                "-threads","2","-c:v","libx264","-pix_fmt","yuv420p",Path.Combine(project,"测试.mp4"));
            Check(StationPrograms.TranscodePosition("out_time_us=3723000123")=="已转码至 01:02:03" &&
                StationPrograms.TranscodePosition("out_time_us=N/A")==null && StationPrograms.TranscodePosition("out_time_us=-25")==null &&
                StationPrograms.TranscodePosition("frame=333")==null,"only valid FFmpeg output timestamps count as progress");
            foreach(string op in new[]{"ffmpeg.poster","ffmpeg.transcode","ffmpeg.info"})
            {
                if(op=="ffmpeg.info" && probe=="")continue;
                var spec=make(op,op,"测试.mp4");
                var item=await wait(host.Submit(spec).Id,30000);
                Check(item.State=="done" && item.Outputs?.Length==1 && File.Exists(Path.Combine(item.OutputDir!,item.Outputs[0].Name)),op+" real binary output");
                if(op=="ffmpeg.transcode")
                {
                    var folder=Directory.CreateDirectory(Path.Combine(root,"ffmpeg-progress")).FullName;
                    var samples=new List<string>();
                    await StationPrograms.Execute(new(){Ffmpeg=ff},item,project,folder,(_,_)=>{},
                        (_,text)=>samples.Add(text),CancellationToken.None);
                    Check(samples.Any(x=>x.StartsWith("已转码至 ")) && samples.All(x=>!x.Contains('%')),
                        "installed FFmpeg emits real media position without an estimated percentage");
                }
            }
        }
        else Console.WriteLine("SKIP ffmpeg");
        if(blender!="")
        {
            var scene=Path.Combine(project,"样例.blend");
            await Program(blender,"--background","--factory-startup","--disable-autoexec","--python-exit-code","8","--python-expr",
                "import bpy,sys; s=bpy.context.scene; s.render.resolution_x=240; s.render.resolution_y=160; s.render.resolution_percentage=100; s.render.engine='CYCLES'; s.cycles.samples=2; s.cycles.use_denoising=False; bpy.ops.wm.save_as_mainfile(filepath=sys.argv[-1])","--",scene);
            var render=make("样例出图","blender.render","样例.blend") with {First=2,Last=3};
            var r=await wait(host.Submit(render).Id,90000);
            Check(r.State=="done" && r.Outputs?.Length==2 && r.Outputs[0].Name=="frame-000002.png" &&
                r.Outputs[1].Name=="frame-000003.png","Blender CPU multi-frame through actual worker");
        }
        else Console.WriteLine("SKIP blender, set BOTHEAD_TEST_BLENDER to include it.");
    }
}
