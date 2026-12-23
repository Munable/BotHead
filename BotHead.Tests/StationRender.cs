using BotHead;
using System.IO;
using System.Text.RegularExpressions;
using static BotHead.Util;

internal static partial class Tests
{
    sealed partial class StationScreen
    {
        // Optional live progress exercise. Only a generated factory cube is used.
        internal void Render(string root)
        {
            using var demo=new StationExperience(root);
            Task.Run(demo.Connect).GetAwaiter().GetResult();
            var host=demo.Host;var worker=demo.Worker;
            var h=host.Hub!;var w=worker.Hub!;
            var blender=Environment.GetEnvironmentVariable("BOTHEAD_TEST_BLENDER")!;
            w.Configure(w.Plan with{Blender=blender,RenderDevice="CPU"});
            h.Meters=()=>new("示例主机",null,null,null,12288,16384,9000,13000,5,Now,0);
            var dir=h.Projects()["lab"];
            var scene=Path.Combine(dir,"默认立方体.blend");
            var source="import bpy,sys; s=bpy.context.scene; s.render.resolution_x=480; s.render.resolution_y=270; "+
                "s.render.resolution_percentage=100; s.render.engine='CYCLES'; s.cycles.samples=16; s.cycles.use_adaptive_sampling=False; s.cycles.use_denoising=False; "+
                "bpy.ops.wm.save_as_mainfile(filepath=sys.argv[-1])";
            Task.Run(async()=>
            {
                using var child=Clients.Child(blender,dir,["--background","--factory-startup","--disable-autoexec","--offline-mode",
                    "--python-exit-code","8","--python-expr",source,"--",scene]);
                try
                {
                    child.StandardInput.Close();
                    var stdout=child.StandardOutput.ReadToEndAsync();
                    var stderr=child.StandardError.ReadToEndAsync();
                    await child.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(45));
                    if(child.ExitCode!=0)throw new Exception(Short(await stdout+await stderr,1000));
                }
                finally{if(!child.HasExited)child.Kill(true);}
                await Until(()=>h.Peers().Single().Offer?.Tools.Any(t=>t.Name=="blender.render")==true,10000);
            }).GetAwaiter().GetResult();
            using var stop=new CancellationTokenSource();
            string pipe="BotHead.test."+Id();
            var listener=new Bridge(host).Listen(stop.Token,pipe);
            host.StartQueues();
            var win=Open(host,automatic:true);
            try
            {
                const int total=32;
                var render=Issue(root,pipe,"Codex CLI","task_submit",new {requestId=Id(),title="立方体 · 渲染测试",
                    project="lab",file=Path.GetFileName(scene),operation="blender.render",first=1,last=total,execute=true});
                var hash=Issue(root,pipe,"Codex CLI","task_submit",new {requestId=Id(),title="检查场景文件",
                    project="lab",file=Path.GetFileName(scene),operation="file.sha256",execute=true});
                string a=render.Str("id"),b=hash.Str("id");
                DirectWork FrameJob()=>h.Journal.Find(a)!;
                var observed=new List<int>();
                var frames=new Regex(@"\b(\d+) / "+total+@" 帧");
                void Observe()
                {
                    var screen=Words(win);
                    var m=frames.Match(screen);
                    if(m.Success && screen.Contains("执行中"))
                    {
                        int n=int.Parse(m.Groups[1].Value);
                        if(n>0 && n<total && observed.LastOrDefault()!=n)
                        {
                            observed.Add(n);
                            Console.WriteLine($"WPF Blender progress · {n} / {total}");
                        }
                    }
                }
                PumpUntil(()=>{ Observe();return observed.Count>0 || FrameJob().Terminal; },95000);
                if(observed.Count>0)
                {
                    Snap(win,"11-frames");
                    Check(Words(win).Contains("等待「立方体") && w.Journal.Find(b,true)==null,
                        "second Codex submission queues on the same CPU without a second process");
                }
                win.ShowTasks();
                PumpUntil(()=>
                {
                    Observe();
                    return FrameJob().State=="failed" || FrameJob().Terminal && h.Journal.Find(b)?.Terminal==true &&
                        Named(win,"打开结果 立方体")!=null && Named(win,"打开结果 检查场景")!=null;
                },95000);
                var result=FrameJob();
                Check(result.State=="done" && result.Outputs?.Length==total && result.Outputs.All(x=>
                    Hash(File.ReadAllBytes(Path.Combine(result.OutputDir!,x.Name)))==x.Sha),
                    "all 32 Blender frames were retrieved and verified · "+result.Note);
                var checksum=h.Journal.Find(b)!;
                Check(checksum.State=="done" && File.ReadAllText(Path.Combine(checksum.OutputDir!,"checksum.txt")).Trim()==
                    Hash(File.ReadAllBytes(scene)) && w.Journal.All().Length==2,"same scene in two tasks, both clients closed, no duplicate execution");
                Snap(win,"12-render-result");
                Check(observed.Count>0 && observed.SequenceEqual(observed.Distinct().Order()),
                    "workbench captured monotonically increasing, actual Blender frame counts");
                Console.WriteLine("Observed partial frame counts: "+string.Join(", ",observed));
            }
            finally
            {
                win.Close();stop.Cancel();
                try{listener.GetAwaiter().GetResult();}catch(OperationCanceledException){}
            }
        }
    }
}
