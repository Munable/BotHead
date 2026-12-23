using System.Diagnostics;
using System.IO;
using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using BotHead;
using static BotHead.Util;

internal static partial class Tests
{
    static string[] ChildPrefix() => Path.GetFileNameWithoutExtension(Exe).Equals("dotnet",StringComparison.OrdinalIgnoreCase)
        ? [typeof(Tests).Assembly.Location] : [];

    // This test fixture only listens on loopback. It does not use the installed
    // desktop, user MCP pipe, native clients or shared application profile.
    static async Task StationLoopbackWorker(string owner,int port)
    {
        string folder=Environment.CurrentDirectory;
        Require(System.Text.RegularExpressions.Regex.IsMatch(Path.GetFileName(folder),@"^BotHead-Procs-[a-f0-9A-F]{32}\z"),"测试目录不符。");
        using var worker=new Studio(Path.Combine(folder,"worker"),port,fixedHost:true);
        var w=worker.Hub!;
        worker.Store.Change(s=>s.Alias="子进程执行端");
        worker.Network.Confirm=p=>Task.FromResult<Access?>(p.Key==owner?new():null);
        bool initial=worker.Store.Find(owner)==null;
        if(initial)worker.Network.PairMode(true);
        worker.Network.Start();
        Console.WriteLine(worker.Identity.Key);
        if(initial)
        {
            await Until(()=>worker.Store.Find(owner)!=null,12000);
            var slow=new StationProfile("custom.slow",Exe,".bin",".bin",
                [..ChildPrefix(),"--station-process","{input}","{output}"],"cpu");
            w.Configure(w.Plan with {Controller=owner,Fingerprint=true,Profiles=[slow]});
            worker.Network.PairMode(false);
        }
        Require(owner==w.Plan.Controller,"原主机身份已变化。");
        Console.WriteLine("ready");
        while(await Console.In.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(60)) is {} input)
        {
            if(input=="quit")break;
            var current=w.Journal.Pending().SingleOrDefault(j=>j.Receiving);
            if(input=="release" && current?.State=="hold")current=w.Resolve(current);
            Console.WriteLine(JsonSerializer.Serialize(new {state=current?.State,pid=current?.Pid??0,records=w.Journal.All().Length},Json));
        }
    }
    static async Task StationProcesses(string parent)
    {
        var root=Path.Combine(parent,"BotHead-Procs-"+Id());
        Directory.CreateDirectory(root);
        Console.WriteLine(root);
        using var host=new Studio(Path.Combine(root,"master"),0,fixedHost:true);
        var h=host.Hub!;
        using var stop=new CancellationTokenSource();
        string tag="BotHead.test."+Id();
        var listen=new Bridge(host).Listen(stop.Token,tag);
        using var client=Clients.Child(Exe,root,[..ChildPrefix(),"--mcp-probe-fixture",tag]);
        int number=0;
        async Task<JsonObject> Rpc(string method,object parameters)
        {
            var line=JsonSerializer.Serialize(new {jsonrpc="2.0",id=++number,method,@params=parameters},Json);
            await client.StandardInput.WriteLineAsync(line);
            var reply=await client.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(12));
            var packet=JsonNode.Parse(reply!)!.AsObject();
            Require(packet.Num("id")==number && packet["result"]!=null,"工具进程响应不匹配。");
            return packet["result"]!.AsObject();
        }
        async Task<JsonObject> Call(string name,object arguments)
        {
            var response=await Rpc("tools/call",new {name,arguments});
            var value=response["content"]![0].Str("text");
            if(response.Flag("isError"))throw new Exception("MCP "+name+" "+value);
            return JsonNode.Parse(value)!.AsObject();
        }
        Process? worker=null;
        int port=Free();
        string id="";
        async Task Start(bool initial)
        {
            worker=Clients.Child(Exe,root,[..ChildPrefix(),"--station-loopback-worker",host.Identity.Key,port.ToString()]);
            string device=await worker.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(10))??"";
            Require(StationFiles.ValidHash(device) && (initial || id==device),"子进程未返回原设备身份。");
            id=device;
            await Task.Delay(250);
            host.Network.Confirm=p=>Task.FromResult<Access?>(p.Key==id?new():null);
            await host.Network.Join(IPAddress.Loopback,id,initial,port);
            if(initial)h.SetTarget(id,true,10);
            Require(await worker.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(15))=="ready","执行端初始化失败。");
            await Until(()=>h.Peers().SingleOrDefault()?.Offer?.Tools.Length==2,12000);
        }
        async Task<JsonObject> WorkerState(string action="state")
        {
            await worker!.StandardInput.WriteLineAsync(action);
            var line=await worker.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(5));
            return JsonNode.Parse(line!)!.AsObject();
        }
        async Task<DirectWork> State(string task,string value)
        {
            var due=Environment.TickCount64+18000;
            while(true)
            {
                h.Tick();
                var x=h.Journal.Find(task)!;
                if(x.State==value)return x;
                if(x.Terminal || Environment.TickCount64>due)throw new Exception(x.State+" "+x.Note);
                await Task.Delay(80);
            }
        }
        try
        {
            await Start(true);
            var init=await Rpc("initialize",new {protocolVersion="2025-06-18",clientInfo=new {name="BotHeadLocalCheck",version="1"}});
            var targets=await Call("task_targets",new {});
            Check(init["serverInfo"].Str("version")==Util.Version && targets.Flag("protectHost") &&
                targets["targets"]![0].Str("id")==id && host.Dialogue.Latest("other")?.Action=="查询执行端",
                "isolated stdio client, named pipe master and separate TLS worker");
            var project=h.Projects()["lab"];
            var sample=Path.Combine(project,"文件.txt");
            await File.WriteAllTextAsync(sample,"isolated test");
            var request=new {requestId=Id(),project="lab",file="文件.txt",title="独立进程测试",operation="file.sha256",execute=true};
            var sent=await Call("task_submit",request);
            var job=await State(sent.Str("id"),"done");
            var result=await Call("task_status",new {job.Id});
            Check(result.Str("state")=="done" && result.Str("outputFolder")==job.OutputDir &&
                File.ReadAllText(Path.Combine(job.OutputDir!,"checksum.txt")).Trim()==Hash(File.ReadAllBytes(sample)),
                "real MCP submit, status, result checksum and local folder");
            Check((await Call("task_submit",request)).Str("id")==job.Id &&
                (await Call("task_status",new {project="lab"}))["tasks"]!.AsArray().Count==1,
                "replayed MCP request finds the existing receipt");
            var next=await Call("task_submit",request with{requestId=Id()});
            await Call("task_cancel",new {id=next.Str("id"),execute=true});
            await State(next.Str("id"),"cancelled");
            Check((await WorkerState()).Num("records")==1,"MCP cancellation before admission avoids remote work");
            await File.WriteAllBytesAsync(Path.Combine(project,"slow.bin"),new byte[1024]);
            var lost=await Call("task_submit",request with{requestId=Id(),operation="custom.slow",file="slow.bin",title="执行端重启"});
            string workId=lost.Str("id");
            await State(workId,"running");
            var observed=await WorkerState();
            Check(observed.Num("pid")>0 && observed.Num("records")==2,"child processor running before forced worker exit");
            // All processes below belong to this one isolated test hierarchy.
            worker!.Kill(entireProcessTree:true);
            await worker.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(8));
            worker.Dispose();worker=null;
            await Until(()=>host.Network.Get(id)==null,9000);
            await State(workId,"checking");
            port=Free();
            await Start(false);
            var review=await State(workId,"hold");
            var onWorker=await WorkerState();
            Check(review.Submitted && onWorker.Str("state")=="hold" && onWorker.Num("records")==2 &&
                onWorker.Num("pid")==observed.Num("pid"),"restart holds the original receipt without launching a replacement");
            var resolved=await WorkerState("release");
            h.Retry(workId);
            await State(workId,"failed");
            Check(resolved.Str("state")=="failed" && (await WorkerState()).Num("records")==2,
                "manual verification releases old process without replay");
            await worker!.StandardInput.WriteLineAsync("quit");
            await worker.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(8));
            client.StandardInput.Close();
            await client.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(8));
            Check(worker.ExitCode==0 && client.ExitCode==0,"test worker and stdio bridge exited cleanly");
            Console.WriteLine("Station subprocess checks complete. "+count);
        }
        finally
        {
            if(worker!=null)
            {
                if(!worker.HasExited)worker.Kill(true);
                worker.Dispose();
            }
            if(!client.HasExited)client.Kill(true);
            stop.Cancel();
            try {await listen;}catch(OperationCanceledException){}
        }
    }
}
