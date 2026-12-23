using BotHead;
using System.IO;
using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using static BotHead.Util;

internal static partial class Tests
{
    sealed partial class StationScreen
    {
        // One short-lived MCP process per call. Only the protocol and client
        // names are simulated. No connection to an installed AI or user pipe.
        static JsonObject Issue(string folder,string pipe,string client,string tool,object arguments)
        {
            return Task.Run(async()=>
            {
                using var child=Clients.Child(Exe,folder,[..ChildPrefix(),"--mcp-probe-fixture",pipe]);
                try
                {
                    async Task<JsonObject> Request(int id,string method,object parameters)
                    {
                        await child.StandardInput.WriteLineAsync(JsonSerializer.Serialize(new {jsonrpc="2.0",id,method,@params=parameters},Json));
                        var line=await child.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(10));
                        var packet=JsonNode.Parse(line!)!.AsObject();
                        Require(packet.Num("id")==id && packet["result"]!=null,"工具进程未响应。");
                        return packet["result"]!.AsObject();
                    }
                    var init=await Request(1,"initialize",new {protocolVersion="2025-06-18",clientInfo=new {name=client,version="test"}});
                    Require(init["serverInfo"].Str("version")==Util.Version,"测试入口版本不符。");
                    var reply=await Request(2,"tools/call",new {name=tool,arguments});
                    string body=reply["content"]![0].Str("text");
                    Require(!reply.Flag("isError"),body);
                    child.StandardInput.Close();
                    await child.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(8));
                    Require(child.ExitCode==0,"测试入口未正常关闭。");
                    return JsonNode.Parse(body)!.AsObject();
                }
                finally {if(!child.HasExited)child.Kill(true);}
            }).GetAwaiter().GetResult();
        }
        static string Words(Window win)=>string.Join("\n",Find<TextBlock>(win).Where(t=>t.IsVisible).Select(t=>t.Text));
        static Button? Named(Window win,string name)=>Find<Button>(win)
            .FirstOrDefault(b=>b.IsVisible && AutomationProperties.GetName(b).Contains(name));
        internal void Journey(Application app,string root)
        {
            int port=Free();
            using var host=new Studio(Path.Combine(root,"host"),0,fixedHost:true);
            using var worker=new Studio(Path.Combine(root,"worker"),port,fixedHost:true);
            host.Store.Change(s=>s.Alias="主力电脑");
            worker.Store.Change(s=>s.Alias="工作电脑");
            var h=host.Hub!;var w=worker.Hub!;
            string id=worker.Identity.Key;
            var meter=new MachineMeters("RTX 4070",6,10680,12288,21145,32768,9000,13000,5,Now,0);
            h.Meters=()=>meter with {At=Now};
            int load=92;
            w.Meters=()=>meter with {At=Now,Gpu="RTX 4060",Load=Volatile.Read(ref load),VideoTotal=8192,VideoFree=6820};
            var copy=new StationProfile("custom.copy",Exe,".bin",".bin",
                [..ChildPrefix(),"--station-copy-fixture","{input}","{output}"],"cpu");
            var gpu=copy with {Name="custom.gpu",Lane="gpu"};
            var normal=worker.Network.Handle;
            int commits=0;
            var release=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            int wait=0;
            worker.Network.Handle=async(link,op,data)=>
            {
                if(op=="work.commit")Interlocked.Increment(ref commits);
                if(op=="work.query" && Volatile.Read(ref wait)!=0)
                    await release.Task.WaitAsync(TimeSpan.FromSeconds(22));
                return await normal(link,op,data);
            };
            host.Network.Confirm=p=>Task.FromResult<Access?>(p.Key==id?new():null);
            worker.Network.Confirm=p=>Task.FromResult<Access?>(p.Key==host.Identity.Key?new():null);
            worker.Network.PairMode(true);
            worker.Network.Start();
            void Join(bool first)=>Task.Run(async()=>
            {
                if(first)await Task.Delay(280);
                await host.Network.Join(IPAddress.Loopback,id,first,port);
                if(first)
                {
                    worker.Network.PairMode(false);
                    w.Configure(w.Plan with {Controller=host.Identity.Key,Fingerprint=true,ShareMeters=true,Profiles=[copy,gpu]});
                    h.SetTarget(id,true,1);
                }
                await Until(()=>h.Peers().SingleOrDefault()?.Offer?.Tools.Length==3,12000);
            }).GetAwaiter().GetResult();
            Join(true);
            var project=h.Projects()["lab"];
            File.WriteAllBytes(Path.Combine(project,"片段.bin"),[0,23,54,188]);
            File.WriteAllBytes(Path.Combine(project,"附录.bin"),[1,5,6,77]);
            File.WriteAllBytes(Path.Combine(project,"错误.bin"),[2,3,55,40]);
            using var stop=new CancellationTokenSource();
            string pipe="BotHead.test."+Id();
            var listener=new Bridge(host).Listen(stop.Token,pipe);
            host.StartQueues();
            var win=Open(host,automatic:true);
            bool Has(string text)=>Words(win).Contains(text);
            JsonObject Ask(string client,string tool,object args)=>Issue(root,pipe,client,tool,args);
            try
            {
                PumpUntil(()=>Has("局域网设备") && Has("GPU 92%") && Has("部分可用") && Named(win,"配置对话")==null);
                Check(!Has("原生对话已连接") && h.Journal.All().Length==0 && !host.NeedsNative && !worker.NeedsNative,
                    "registration and external GPU load do not imply a conversation or a task");
                Snap(win,"01-empty");
                Click(win,"设置");
                PumpUntil(()=>Has("本次启动后还没有调用"));
                var targets=Ask("Codex CLI","task_targets",new {});
                PumpUntil(()=>Has("最近调用") && Has("查询执行端"));
                var clientCard=Find<Border>(win).Single(element=>element.CornerRadius.TopLeft==11 &&
                    Find<TextBlock>(element).Any(t=>t.Text=="Codex") && Find<TextBlock>(element).Any(t=>t.Text=="Antigravity"));
                clientCard.BringIntoView();
                Snap(win,"00-clients",clientCard);
                Check(h.Journal.All().Length==0 && targets["targets"]![0]!["waiting"].Str("gpu").Contains("负载"),
                    "tool query updates settings only; device can accept CPU work during unrelated GPU activity");
                Click(win,"我的资源");
                Volatile.Write(ref load,17);
                PumpUntil(()=>Has("GPU 17%") && !Has("部分可用"));
                Check(!Has("92%") && Has("局域网设备"),"hardware refresh clears a stale lane reason without adding a task");
                var request=new{requestId=Id(),project="lab",file="片段.bin",operation="custom.copy",title="复制片段",execute=true};
                var first=Ask("Codex CLI","task_submit",request);
                var second=Ask("Antigravity","task_submit",request with{requestId=Id(),operation="file.sha256",title="校验附录",file="附录.bin"});
                string a=first.Str("id"),b=second.Str("id");
                DirectWork Work()=>h.Journal.Find(a)!;
                TaskReading Reading()=>h.ReadTask(Work());
                PumpUntil(()=>Reading().State=="running" && Has("执行中") && Has("等待「复制片段」") && Has("Antigravity"));
                Check(first.Str("source")=="Codex" && second.Str("source")=="Antigravity" && Work().Origin=="codex" &&
                    h.Journal.Find(b)?.Origin=="antigravity" && w.Journal.All().Single().Origin=="" && commits==1,
                    "both stdio clients have exited; one real worker process, one queued task, client labels stay local");
                PumpUntil(()=>Has("CPU 使用中"));
                var visible=Obj(h.Call("task_targets",new()))["targets"]![0]!;
                Check(visible["occupied"]!.AsArray().Any(l=>l!.GetValue<string>()=="cpu") &&
                    visible["waiting"].Str("cpu")!="","one active lane is visible in the workbench and MCP");
                Snap(win,"02-running");
                Click(win,"任务详情 复制片段");
                var details=app.Windows.OfType<Window>().Single(x=>x!=win && x.IsVisible);
                PumpUntil(()=>Words(details).Contains("执行端确认"));
                var before=Reading();
                long changed=Work().Updated;
                var button=Named(win,"任务详情 复制片段");
                Volatile.Write(ref load,23);
                PumpUntil(()=>Has("GPU 23%") && Reading().ConfirmedAt>before.ConfirmedAt);
                Check(Work().Updated==changed && button!=null && ReferenceEquals(button,Named(win,"任务详情 复制片段")) &&
                    details.IsVisible && win.IsEnabled,"heartbeats update freshness without rewriting the job or replacing its button");
                Snap(details,"03-detail");
                Volatile.Write(ref wait,1);
                PumpUntil(()=>Has("等待确认") && Words(details).Contains("等待确认"),18000);
                var stale=Obj(h.Call("task_status",Obj(new{id=a})));
                Check(host.IsFresh(id) && Work().State=="running" && stale.Str("state")=="checking" &&
                    !Has("执行中") && !Words(details).Contains("程序执行中") && commits==1,
                    "device heartbeats cannot prove task progress or refresh a stale tool reply");
                Snap(win,"04-unconfirmed");
                Volatile.Write(ref wait,0);release.SetResult();
                PumpUntil(()=>Reading().State=="running" && Has("执行中") && Words(details).Contains("执行中"));
                var last=Reading().ConfirmedAt;
                host.Network.Get(id)!.Dispose();
                var disconnected=Reading();
                Check(disconnected.State=="checking" && disconnected.Label=="等待重连",
                    "loss of connection invalidates running status before the scheduler can retry");
                PumpUntil(()=>Has("离线") && Has("等待重连") && Words(details).Contains("等待重连"));
                Check(!Has("GPU 23%") && !Has("执行中") && w.Journal.Find(a,true) is {Pid:>0,State:"running"},
                    "both screens suppress live claims while the isolated worker keeps running");
                Snap(win,"05-disconnected");
                Join(false);
                PumpUntil(()=>Reading().State=="running" && Has("执行中") && Words(details).Contains("执行中"));
                Check(Reading().ConfirmedAt>last && commits==1 && w.Journal.All().Length==1,
                    "reconnect confirms the same work without repeating submission");
                details.Close();
                win.Close();
                // No active MCP process, no window, no manual Tick or task_status.
                // Only the desktop queue and the worker can finish these jobs.
                var path=Path.Combine(w.Journal.Base,"runs",a,"outputs","result.bin.ready");
                File.WriteAllText(path,"ok");
                Task.Run(()=>Until(()=>h.Journal.Find(b)?.Terminal==true && w.Journal.Find(b,true)?.Retrieved==true,22000))
                    .GetAwaiter().GetResult();
                string resultA=Path.Combine(Work().OutputDir!,"result.bin");
                string resultB=Path.Combine(h.Journal.Find(b)!.OutputDir!,"checksum.txt");
                Check(File.ReadAllBytes(resultA).SequenceEqual(File.ReadAllBytes(Path.Combine(project,"片段.bin"))) &&
                    File.ReadAllText(resultB).Trim()==Hash(File.ReadAllBytes(Path.Combine(project,"附录.bin"))) &&
                    w.Journal.All().All(j=>j.Retrieved) && commits==2,"both results verified and acknowledged with all clients and windows closed");
                var workerView=Open(worker,automatic:true);
                PumpUntil(()=>Words(workerView).Contains("主机已取回"));
                Snap(workerView,"06-retrieved");
                workerView.Close();
                win=Open(host,automatic:true);
                Click(win,"使用记录");
                PumpUntil(()=>Named(win,"打开结果 复制片段")!=null && Named(win,"打开结果 校验附录")!=null);
                Check(Named(win,"打开结果 复制片段")!.ToolTip as string==Work().OutputDir &&
                    Words(win).IndexOf("校验附录",StringComparison.Ordinal)<Words(win).IndexOf("复制片段",StringComparison.Ordinal),
                    "reopened workbench goes directly to the right result path, newest finished work first");
                Snap(win,"07-results");
                var repeat=Ask("Antigravity","task_submit",request);
                Check(repeat.Str("id")==a && repeat.Str("source")=="Codex" && h.Journal.All().Length==2,
                    "a different client retry cannot replace the original source");
                var bad=Ask("Codex","task_submit",request with{requestId=Id(),title="复制失败示例",file="错误.bin"});
                PumpUntil(()=>Has("程序退出码 7") && Has("失败"),16000);
                Check(h.Journal.Find(bad.Str("id"))?.State=="failed" && Named(win,"打开结果 复制失败")==null &&
                    Words(win).IndexOf("复制失败示例",StringComparison.Ordinal)<Words(win).IndexOf("校验附录",StringComparison.Ordinal),
                    "a later failure is visible above earlier successes and has no result button");
                Snap(win,"08-failed");
                var history=Ask("Codex","task_status",new {project="lab"});
                Check(Has("使用记录") && Has("复制失败示例") && history["tasks"]![0].Str("id")==bad.Str("id") &&
                    history["tasks"]![1].Str("source")=="Antigravity" && commits==3,
                    "UI and recent tasks show the same latest completed receipt and source");
                Snap(win,"09-history");
                Click(win,"设置");win.ShowTasks();
                Check(Has("使用记录") && Has("复制失败示例"),"tray task shortcut returns to the current workbench");
                Click(win,"我的资源");
                w.Configure(w.Plan with{ShareMeters=false});
                PumpUntil(()=>!Has("RTX 4060") && !Has("GPU 23%"));
                Check(!Has("RTX 4060") && h.Peers().Single().Offer is {Load:null,Gpu:null,MemoryMiB:null},
                    "revoking telemetry removes readings from the open window");

                // Exercise real delivery, queue receipts, revocation and withdrawal.
                // The test worker never starts its native queue or real AI clients.
                worker.Queue.Launch=_=>throw new InvalidOperationException("测试不得启动原生客户端。");
                var peer=worker.Store.Find(host.Identity.Key)!;
                w.Permissions(peer,new Access(Jobs:true));
                PumpUntil(()=>h.NativeTarget(id));
                // Exercise recovery of a pre-upgrade receipt through the legacy internal path.
                // Neither public MCP entry may offer or accept this operation.
                var previousBridge=new Bridge(host);
                var delegated=Obj(Task.Run(()=>previousBridge.Call("bothead_dispatch",Obj(new {machine=id,project="lab",
                    requestId=Id(),client="codex",title="排队委派示例",goal="仅用于隔离接单和撤回测试",execute=true}),"antigravity")).GetAwaiter().GetResult());
                string task=delegated["job"].Str("id");
                Outgoing Native()=>host.Store.Read(s=>s.Sent[task]);
                PumpUntil(()=>h.ReadDelegation(Native()).State=="queued");
                Check(Native().Origin=="antigravity" && Native().Snapshot?.Request.Client=="codex" &&
                    !Has("排队委派示例") && worker.Store.FindJob(task)?.State=="queued","native submission source and selected AI are distinct");
                var inbox=Open(worker,automatic:true);
                Check(!Words(inbox).Contains("排队委派示例") && Named(inbox,"委派详情 排队委派示例")==null,
                    "old native receipts are not exposed as a worker feature");
                inbox.Close();
                w.Permissions(worker.Store.Find(host.Identity.Key)!,new Access());
                PumpUntil(()=>host.IsFresh(id) && !h.NativeTarget(id) && h.ReadDelegation(Native()).State=="checking");
                var recent=Ask("Codex","task_status",new {project="lab"});
                Check(recent["tasks"]!.AsArray().Count==3 && !recent.ContainsKey("delegated"),
                    "MCP only lists program tasks");
                Check(h.ReadDelegation(Native()).State=="checking" && Native().State=="queued",
                    "healthy device without matching native receipt cannot refresh a delegated task");
                w.Permissions(worker.Store.Find(host.Identity.Key)!,new Access(Jobs:true));
                PumpUntil(()=>h.NativeTarget(id) && h.ReadDelegation(Native()).State=="queued");
                var withdrawal=Obj(Task.Run(()=>previousBridge.Call("bothead_withdraw",Obj(new {machine=id,id=task}),"antigravity")).GetAwaiter().GetResult());
                PumpUntil(()=>Native().Snapshot!.Terminal);
                Click(win,"使用记录");
                Check(withdrawal.Str("state")=="cancelled" && !Has("排队委派示例") && Has("复制失败示例"),
                    "previous internal receipt remains readable without returning AI delegation to product UI");
                Snap(win,"10-programs");
                Click(win,"我的资源");
                var disk=ResourceBook.Stock.Single(x=>x.Key=="drive-c");
                h.Vault.Change(book=>book.Set(disk,new(true)));
                var route=h.Vault.Read().Rule(disk).Revision;
                var reservation=ResourceSlots.Reserve(h.Vault,route,Id(),1,h.Meters(),station:true);
                PumpUntil(()=>Has("占用与记录  1"));
                Check(h.Journal.All().Length==3,"a reservation stays separate from program and AI tasks");
                Exception? problem=null;
                win.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.ApplicationIdle,()=>
                {
                    var dialog=app.Windows.OfType<Window>().Single(x=>x!=win && x.IsVisible);
                    try
                    {
                        Check(Words(dialog).Contains("本机磁盘"),"resource log shows reserved disk");
                        // Shorten just this fixture's lease. Leave the window
                        // open, with no further vault changes after this write.
                        h.Vault.Change(book=>book.Slots[0]=reservation with {Until=Now+3400});
                        PumpUntil(()=>Words(dialog).Contains("当前没有线程预约") && !Has("占用与记录  1"));
                        Check(!h.Vault.Read().Occupied(disk),"expired reservation clears in the open log, inventory and navigation");
                    }
                    catch(Exception ex){problem=ex;}finally{dialog.Close();}
                });
                Click(win,"占用与记录");
                if(problem!=null)throw problem;
                win.Close();
            }
            finally
            {
                release.TrySetResult();
                stop.Cancel();
                try{listener.GetAwaiter().GetResult();}catch(OperationCanceledException){}
            }
        }
    }
}
