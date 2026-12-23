using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using BotHead;
using static BotHead.Util;

internal static partial class Tests
{
    // Test-only loopback workstation. No installed configuration, personal
    // resource vault, real Drive, browser, Colab CLI or desktop IPC.
    static async Task WorkflowHost()
    {
        Console.InputEncoding=Console.OutputEncoding=new UTF8Encoding(false);
        string root=Path.Combine(Path.GetTempPath(),"BotHead-Workflow-"+Id());
        string pipe="BotHead.test."+Id();
        using var demo=new StationExperience(root);
        await demo.Connect();
        var host=demo.Host;
        var h=host.Hub!;
        var w=demo.Worker.Hub!;
        h.EnableResources();
        w.EnableResources();
        var blender=Environment.GetEnvironmentVariable("BOTHEAD_TEST_BLENDER");
        if(!string.IsNullOrEmpty(blender))
        {
            w.Configure(w.Plan with{Blender=blender,RenderDevice="CPU"});
            await Until(()=>h.Peers().Single().Offer?.Tools.Any(t=>t.Name=="blender.render")==true,12000);
        }
        var lab=h.Projects()["lab"];
        File.WriteAllText(Path.Combine(lab,"shot.txt"),"Synthetic short-film test shot");
        var bridge=new Bridge(host);
        using var stop=new CancellationTokenSource();
        var listener=bridge.Listen(stop.Token,pipe);
        host.StartQueues();demo.Worker.StartQueues();
        static void Report(object data)=>Console.WriteLine(JsonSerializer.Serialize(data,Json));
        try
        {
            const string recipe="""{"id":"ffmpeg","name":"FFmpeg","for":"合成短片","paths":[{"via":"cli","target":"ffmpeg","read":"version"}]}""";
            var seen=Obj(await bridge.Call("resource_check",Obj(new{action="inspect",items=new object[]{
                new{id="flow"},new{id="drive"},new{id="colab",via="mcp"},new{id="ffmpeg",recipe,kind="video"}}})))["results"]!.AsArray();
            string Receipt(int i)=>seen[i].Str("check");
            const string user="fixture@example.org";
            var result=Obj(await bridge.Call("resource_connect",Obj(new{action="add",items=new object[]{
                new{id="flow",check=Receipt(0),account=user,status="ok",matches=1,amount=271,plan="Ultra"},
                new{id="drive",check=Receipt(1),account=user,status="ok",matches=1},
                new{id="colab",via="mcp",check=Receipt(2),status="ok"},
                new{id="ffmpeg",recipe,kind="video",check=Receipt(3),status="ok"}}})))["results"]!.AsArray();
            Require(result.Count==4 && result.All(x=>x.Flag("workflow")),"Could not create synthetic workflow");
            var vault=h.Vault;
            object Snapshot()=>new{sequence=vault.Read().Sequence,host=h.Journal.All().Length,worker=w.Journal.All().Length,
                jobs=h.Journal.All().Select(x=>new {x.Id,x.State,x.Note,x.OutputDir,files=x.Outputs?.Length})};
            Report(new{pipe,lab,snapshot=Snapshot()});
            // Commands only control this fixture. Never accept a path or a
            // shell command from the test client.
            while(await Console.In.ReadLineAsync().WaitAsync(TimeSpan.FromMinutes(12)) is { } line && line!="stop")
            {
                switch(line)
                {
                    case "pause": case "resume":
                        Require(ConnectionTool.Manage(vault,"flow",line).Flag("changed"),"No change");
                        break;
                    case "finish":
                        await Until(()=>h.Journal.All() is [{Terminal:true}],360000);
                        var job=h.Journal.All().Single();
                        Require(job.State=="done" && job.Outputs is {Length:>0} &&
                            job.Outputs.All(f=>Hash(File.ReadAllBytes(Path.Combine(job.OutputDir!,f.Name)))==f.Sha),
                            "Output verification failed: "+job.Note);
                        break;
                    case "status": break;
                    default: throw new InvalidOperationException("Unknown test command");
                }
                Report(Snapshot());
            }
        }
        finally
        {
            stop.Cancel();
            try{await listener;}catch(OperationCanceledException){}
        }
    }
}
