using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using BotHead;
using static BotHead.Util;

internal static partial class Tests
{
    // Use the production resource policy and the stdio wire contract.
    // No client account or model is needed.
    static async Task StationMcp(string folder)
    {
        string root=Path.Combine(folder,"session-"+Id()), pipe="BotHead.test."+Id();
        Directory.CreateDirectory(root);
        using var demo=new StationExperience(root);
        var host=demo.Host; var worker=demo.Worker; var h=host.Hub!; var w=worker.Hub!;
        int launches=0,queries=0,commits=0,blocked=0;
        host.Queue.Launch=worker.Queue.Launch=_=>{Interlocked.Increment(ref launches);return Task.CompletedTask;};
        var resume=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var handle=worker.Network.Handle;
        worker.Network.Handle=async(link,op,data)=>
        {
            if(op=="work.commit") Interlocked.Increment(ref commits);
            if(op=="work.query")
            {
                Interlocked.Increment(ref queries);
                if(Volatile.Read(ref blocked)!=0) await resume.Task.WaitAsync(TimeSpan.FromSeconds(24));
            }
            return await handle(link,op,data);
        };
        h.Meters=w.Meters=()=>new MachineMeters("Test GPU",6,6820,8192,21145,32768,9000,13000,5,Now,0);
        await demo.Connect();
        h.EnableResources();worker.Hub!.EnableResources();
        var copy=new StationProfile("custom.copy",Exe,".bin",".bin",
            [..ChildPrefix(),"--station-copy-fixture","{input}","{output}"],"cpu");
        w.Configure(w.Plan with {Profiles=[copy],ShareMeters=true,RenderDevice="CPU",
            Blender=Environment.GetEnvironmentVariable("BOTHEAD_TEST_BLENDER")??"",
            Ffmpeg=Quotas.Program("ffmpeg.exe")??"",Ffprobe=Quotas.Program("ffprobe.exe")??""});
        await Until(()=>h.Peers().SingleOrDefault()?.Offer?.Tools.Any(t=>t.Name=="custom.copy")==true,12000);
        string sample=Path.Combine(h.Projects()["lab"],"片段.bin");
        File.WriteAllBytes(sample,[0,1,2,3,5,7,9]);
        using var stop=new CancellationTokenSource();
        var listener=new Bridge(host).Listen(stop.Token,pipe);
        host.StartQueues(); worker.StartQueues();

        using var client=Clients.Child(Exe,root,[..ChildPrefix(),"--mcp-probe-fixture",pipe]);
        var pending=client.StandardOutput.ReadLineAsync();
        int sent=0;
        var calls=new Dictionary<string,object>();
        async Task<JsonObject> Rpc(string method,object parameters)
        {
            Require(!pending.IsCompleted,"Unexpected message or process exit");
            int number=++sent;
            await client.StandardInput.WriteLineAsync(JsonSerializer.Serialize(new {jsonrpc="2.0",id=number,method,@params=parameters},Json));
            string? line=await pending.WaitAsync(TimeSpan.FromSeconds(12));
            pending=client.StandardOutput.ReadLineAsync();
            var reply=JsonNode.Parse(line!)!;
            Require(reply.Num("id")==number && reply["result"]!=null,"MCP response mismatch");
            return reply["result"]!.AsObject();
        }
        async Task<JsonObject> Call(string label,string name,object arguments)
        {
            var response=await Rpc("tools/call",new {name,arguments});
            string text=response["content"]![0].Str("text");
            Require(!response.Flag("isError"),name+" "+text);
            calls.Add(label,new {name,arguments,text});
            return JsonNode.Parse(text)!.AsObject();
        }
        try
        {
            var init=await Rpc("initialize",new {protocolVersion="2025-06-18",capabilities=new {},clientInfo=new {name="Codex CLI",version="fixture"}});
            await client.StandardInput.WriteLineAsync("""{"jsonrpc":"2.0","method":"notifications/initialized"}""");
            var tools=(await Rpc("tools/list",new {}))["tools"]!.AsArray();
            bool compact=tools.Any(t=>t.Str("name")=="bothead_read");
            Task<JsonObject> Read(string label,string tool,object args)=>compact
                ? Call(label,"bothead_read",new {tool,args}):Call(label,tool,args);
            await Task.Delay(1800);
            Check(!pending.IsCompleted && launches==0 && host.Dialogue.Latest("codex")==null && h.Journal.All().Length==0,
                "initialization and idle period have no calls, unsolicited messages, tasks or AI launches");
            if(compact)
            {
                var help=await Call("help","bothead_read",new {tool="resource_connect"});
                Check(help.Str("call")=="bothead_action" && help["fields"]?["items"]!=null &&
                    host.Dialogue.Latest("codex")==null,"parameter lookup is local and cannot execute an action");
            }
            var targets=await Call("targets","task_targets",new {});
            var filtered=await Call("target","task_targets",new {operation="custom.copy"});
            var compute=await Read("compute","resource_find",new {kind="compute"});
            Check(targets["inbox"].Str("project")=="lab" && targets.Flag("protectHost") && filtered["targets"]![0]!["tools"]!.AsArray().Count==1 &&
                compute.Flag("eligible") && (!compact || compute["projects"]![0]!.GetValue<string>()=="lab") &&
                h.Journal.All().Length==0,"resource queries do not register tasks and a known operation needs no extra discovery");
            if(compact)
            {
                var detail=await Call("hardware","task_targets",new {detail=true});
                Check(targets["targets"]![0].Str("gpu")=="Test GPU" && targets["host"]!.Num("cpu")==5 && targets["targets"]![0]!.Num("cpu")==5 &&
                    targets["targets"]![0]!.Num("load")==6 && targets["targets"]![0]!["occupied"] is JsonArray &&
                    detail["targets"]![0].Str("gpu")=="Test GPU" && detail["targets"]![0]!["confirmedAt"]!=null &&
                    filtered["targets"]![0].Str("state")=="ready" && targets["targets"]![0]!["confirmedAt"]==null,
                    "hardware details are available on demand");
            }
            var request=new {requestId="copy-example-001",project="lab",file="片段.bin",operation="custom.copy",title="复制片段",execute=true};
            string id=(await Call("submit","task_submit",request)).Str("id");
            var recovered=await Call("byRequest","task_status",new {request.requestId});
            Check(recovered.Str("id")==id && h.Journal.All().Length==1,"recover a lost submission reply with only the original request id");
            var missing=await Rpc("tools/call",new {name="task_status",arguments=new {requestId="missing-request-01"}});
            Check(missing.Flag("isError") && missing["content"]![0].Str("text").Contains("不要换号") &&
                h.Journal.All().Length==1,"an unknown request does not list another job, submit or start one");
            DirectWork Work()=>h.Journal.Find(id)!;
            TaskReading ReadTask()=>h.ReadTask(Work());
            await Until(()=>ReadTask().State=="running",18000);
            long? initial=ReadTask().ConfirmedAt;
            int before=queries;
            var recorded=host.Dialogue.Latest("codex");
            await Task.Delay(6100);
            int background=queries-before;
            Check(background>0 && initial<ReadTask().ConfirmedAt && recorded==host.Dialogue.Latest("codex") &&
                !pending.IsCompleted && launches==0,"fresh worker confirmations for 6.1 seconds with no MCP traffic or AI");
            var running=await Call("running","task_status",new {id});
            Check(running.Str("state")=="running" && running["confirmedAt"]!=null && running["outputFolder"]==null,
                "active work has confirmation, no unverified result path");
            Volatile.Write(ref blocked,1);
            await Until(()=>ReadTask().State=="checking",16000);
            long? last=ReadTask().ConfirmedAt;
            await Read("busy","resource_find",new {kind="compute"});
            var stale=await Call("checking","task_status",new {id});
            var waiting=await Call("pendingTargets","task_targets",new {operation="custom.copy"});
            Check(waiting["targets"]![0].Str("state")=="waiting" &&
                waiting["targets"]![0]!["waiting"].Str("cpu")!="","unconfirmed work is not free capacity");
            Check(host.IsFresh(worker.Identity.Key) && stale.Str("state")=="checking" &&
                stale["confirmedAt"]?.GetValue<long>()==last && stale.Str("note")!="" && ReadTask().ConfirmedAt==last,
                "live device, resource lookup and status read cannot refresh a missing task confirmation");
            resume.TrySetResult();
            await Until(()=>ReadTask().State=="running",12000);
            File.WriteAllText(Path.Combine(w.Journal.Base,"runs",id,"outputs","result.bin.ready"),"ok");
            await Until(()=>Work().State=="done" && w.Journal.Find(id,true)!.Retrieved,18000);
            var done=await Call("done","task_status",new {id});
            var byKey=await Call("byRequestDone","task_status",new {request.requestId,detail=true});
            Check(byKey.Str("id")==id && byKey.Str("requestId")==request.requestId && byKey.Str("state")=="done" &&
                byKey["files"]![0].Str("sha")==Hash(File.ReadAllBytes(sample)) && commits==1,
                "a read-only request lookup also returns the verified manifest without another commit");
            Check(Denied(()=>ToolArguments.CheckReply("task_submit",Obj(request),Obj(new{id,requestId="other",state="done"}))) &&
                Denied(()=>ToolArguments.CheckReply("task_status",Obj(new{id}),Obj(new{id=Id(),state="done"}))) &&
                Bridge.McpError("task_submit",new IOException(@"C:\private\scene.blend")).Contains("原 requestId") &&
                !Bridge.McpError("bothead_read",new InvalidOperationException("读取错误 C:\\private\\secret")).Contains("private"),
                "foreign receipts and raw local paths are rejected at the MCP boundary");
            Check(done.Str("state")=="done" && done.Num("count")==1 && done.Str("outputFolder")==Work().OutputDir &&
                File.ReadAllBytes(Path.Combine(Work().OutputDir!,"result.bin")).SequenceEqual(File.ReadAllBytes(sample)) &&
                (!compact || done["files"]==null),"verified output is available without a file manifest in the compact reply");
            if(compact)
            {
                var detail=await Call("detail","task_status",new {id,detail=true});
                Check(detail["files"]![0].Str("sha")==Hash(File.ReadAllBytes(sample)) && detail.Str("requestId")==request.requestId,
                    "full receipt with checksum and stable request id remains available");
            }
            Check((await Call("retry","task_submit",request)).Str("id")==id && commits==1,"retry preserves the original job");
            for(int i=1;i<=9;i++)
            {
                var item=h.Submit(new WorkSpec("sample-hash-"+i,"校验样例 "+i,"lab","file.sha256","片段.bin",[]));
                await Until(()=>h.Journal.Find(item.Id)!.State=="done",18000);
            }
            string history=compact?"task_status":"task_history";
            var recent=await Call("recent",history,new {});
            var all=await Call("ten",history,new {project="lab",limit=10});
            Check(recent["tasks"]!.AsArray().Count==(compact?3:10) && all["tasks"]!.AsArray().Count==10 &&
                all["tasks"]![0].Str("title")=="校验样例 9" && (!compact || all["tasks"]!.AsArray().All(t=>t!["outputFolder"]==null)),
                "default recent list and ten real receipts, newest first");
            if(Util.Version=="0.9.7")
            {
                async Task<JsonObject> FromOldClient(string operation,object data,string version="0.9.4")
                {
                    using var link=new System.IO.Pipes.NamedPipeClientStream(".",pipe,System.IO.Pipes.PipeDirection.InOut,
                        System.IO.Pipes.PipeOptions.Asynchronous|System.IO.Pipes.PipeOptions.CurrentUserOnly);
                    await link.ConnectAsync(3000);
                    using var output=new StreamWriter(link,new System.Text.UTF8Encoding(false),4096,true){AutoFlush=true};
                    using var input=new StreamReader(link,System.Text.Encoding.UTF8,false,4096,true);
                    await output.WriteLineAsync(JsonSerializer.Serialize(new {tool="station.mcp",operation,
                        bridgeVersion=version,mcpSource="codex",args=data},Json));
                    return JsonNode.Parse((await input.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(10)))!)!.AsObject();
                }
                var prior=await FromOldClient("task_history",new {limit=3});
                Check(prior["value"]!["tasks"]!.AsArray().Count==3 &&
                    prior["value"]!["delegated"]!.AsArray().Count==0 &&
                    (await FromOldClient("task_status",new {id}))["value"].Str("state")=="done",
                    "an existing 0.9.4 client can read current program receipts without an AI history");
                Check((await FromOldClient("task_submit",request))["value"].Str("id")==id && commits==10 &&
                    (await FromOldClient("task_submit",new {execute=true,command="invalid"})).Str("error")!="" &&
                    (await FromOldClient("bothead_dispatch",new {execute=true})).Str("error")!="" &&
                    (await FromOldClient("showStation",new {})).Str("error")!="" &&
                    (await FromOldClient("task_targets",new {},"0.8.3")).Str("error")!="" &&
                    (await FromOldClient("task_targets",new {},"0.9.8")).Str("error")!="" && launches==0,
                    "old protocol preserves validation and deduplication without admitting other operations or versions");
            }
            var inspect=await Read("inspect","resource_check",new {action="inspect",id="drive"});
            var save=new {action="remember",id="drive",check=inspect.Str("check"),account="fixture@example.org",matches=1,status="ok"};
            var saved=compact?await Call("save","bothead_action",new {tool="resource_connect",args=save,execute=true}):
                await Call("save","resource_connect",save);
            var list=await Read("list","resource_check",new {action="list"});
            Check(saved.Str("state")=="remembered" && list["saved"]!.AsArray().Count==1 &&
                !list.ToJsonString().Contains("fixture@example.org"),"synthetic resource preference stored in the test profile only");
            var batch=await Read("batch","resource_check",new {action="inspect",items=new[]{new{id="flow"},new{id="drive"},new{id="colab"}}});
            Check(batch["results"]!.AsArray().Count==3 && batch["results"]!.AsArray().All(t=>t.Str("state")=="verify" && t.Str("check")!=""),
                "three service checks share one read request without a separate schema lookup");
            string cancelId=(await Call("stopSubmit","task_submit",request with{requestId="copy-stop-001"})).Str("id");
            await Until(()=>h.ReadTask(h.Journal.Find(cancelId)!).State=="running",18000);
            var cancel=await Call("cancel","task_cancel",new {id=cancelId,execute=true});
            await Until(()=>h.Journal.Find(cancelId)?.State=="cancelled",18000);
            Check((cancel.Flag("cancelling") || cancel.Str("state")=="cancelled") && commits==11 && launches==0,
                "an explicit stop gets a receipt, eleven real program jobs, no AI launches");
            client.StandardInput.Close();
            await client.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(8));
            Check(await pending==null && client.ExitCode==0,"no trailing notifications on exit");
            var recording=new {version=Util.Version,tools,instructions=init.Str("instructions"),calls,background,commits,launches,
                operations=targets["targets"]![0]!["tools"]!.AsArray().Count};
            File.WriteAllText(Path.Combine(folder,"mcp.json"),JsonSerializer.Serialize(recording,Json));
            Console.WriteLine($"Station MCP checks complete. {tools.Count} tools, {background} worker checks in 6.1s, {launches} AI launches, {sent} test requests");
        }
        finally
        {
            resume.TrySetResult();
            if(!client.HasExited)client.Kill(true);
            stop.Cancel();
            try { await listener.WaitAsync(TimeSpan.FromSeconds(8)); } catch(OperationCanceledException) { }
        }
    }
}
