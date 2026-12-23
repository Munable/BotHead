using System.IO;
using System.Net;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using BotHead;
using static BotHead.Util;

internal static partial class Tests
{
    static void PumpUntil(Func<bool> ready, int timeout=12000)
    {
        var frame=new DispatcherFrame();
        long end=Environment.TickCount64+timeout;
        var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(65)};
        timer.Tick+=(_,_)=>{if(ready() || Environment.TickCount64>=end)frame.Continue=false;};
        timer.Start();
        try {Dispatcher.PushFrame(frame);}finally{timer.Stop();}
        Require(ready(),"Timed out waiting for WPF update");
    }
    static void StationUiCases(string path,bool journey=false,bool render=false)
    {
        Directory.CreateDirectory(path);
        var root=Path.Combine(path,"data-"+Id());
        Exception? error=null;
        var thread=new Thread(()=>
        {
            try
            {
                var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown,
                    Resources=new ResourceDictionary{Source=new Uri("/BotHead;component/Theme.xaml",UriKind.Relative)}};
                RenderOptions.ProcessRenderMode=System.Windows.Interop.RenderMode.SoftwareOnly;
                Appearance.Shared.Apply("light");
                var test=new StationScreen(path);
                if(render)test.Render(root);else if(journey)test.Journey(app,root);else test.Layout(app,root);
                app.Shutdown();
            }
            catch(Exception e){error=e;}
        });
        thread.IsBackground=true;
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        if(!thread.Join(TimeSpan.FromSeconds(render?210:journey?125:65)))throw new TimeoutException("station WPF timeout");
        if(error!=null)throw new Exception("Station UI",error);
        Console.WriteLine($"PASS {count} station {(render?"render":journey?"journey":"UI")} checks");
    }

    sealed partial class StationScreen(string path)
    {
        ResourceWindow Open(Studio studio,bool training=false,bool automatic=false)
        {
            var win=new ResourceWindow(studio.Hub!.Vault,automatic,station:studio,training:training)
            {
                Left=-5000,Top=-5000,WindowStartupLocation=WindowStartupLocation.Manual,ShowActivated=false,
                WindowStyle=WindowStyle.None,Width=1060,Height=798,ShowInTaskbar=false,
                CheckRegistration=(_,_)=>Task.FromResult(new Registration("current","已配置"))
            };
            win.Show();
            return win;
        }
        static IEnumerable<T> Find<T>(DependencyObject o) where T:DependencyObject
        {
            for(int i=0;i<VisualTreeHelper.GetChildrenCount(o);i++)
            {
                var x=VisualTreeHelper.GetChild(o,i);
                if(x is T v)yield return v;
                foreach(var child in Find<T>(x))yield return child;
            }
        }
        void Snap(Window win,string name,FrameworkElement? region=null)
        {
            win.Dispatcher.Invoke(()=>{},DispatcherPriority.Background);
            win.UpdateLayout();
            var page=region??(FrameworkElement)win.Content;
            var image=new RenderTargetBitmap((int)Math.Ceiling(page.ActualWidth),(int)Math.Ceiling(page.ActualHeight),96,96,PixelFormats.Pbgra32);
            var background=new DrawingVisual();
            using(var dc=background.RenderOpen())dc.DrawRectangle(win.Background??Ui.Brush("Pane"),null,new Rect(new Point(),page.RenderSize));
            image.Render(background);
            if(region==null)image.Render(page);
            else
            {
                // A child has its own offset inside its parent. Draw only the
                // selected card so the snapshot never includes profile paths.
                var card=new DrawingVisual();
                using(var dc=card.RenderOpen())dc.DrawRectangle(new VisualBrush(page),null,new Rect(new Point(),page.RenderSize));
                image.Render(card);
            }
            var pixels=new int[image.PixelWidth*image.PixelHeight];
            image.CopyPixels(pixels,image.PixelWidth*4,0);
            if(pixels.Count(p=>p!=pixels[0])<100)throw new InvalidDataException(name+" rendered blank");
            var png=new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(image));
            using var stream=File.Create(Path.Combine(path,name+".png"));
            png.Save(stream);
            Check(!Find<ScrollViewer>(page).Any(s=>s.ScrollableWidth>2) && !Find<Button>(page).Any(b=>b.IsVisible && b.ActualHeight<15),
                name+" · WPF layout");
        }
        static void Click(Window win,string name)
        {
            win.UpdateLayout();
            var button=Find<Button>(win).FirstOrDefault(b=>AutomationProperties.GetName(b).Contains(name) || b.Content as string==name)
                ?? throw new Exception("Did not find "+name);
            Check(button.IsEnabled,name);
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }

        void Installation(string folder,string source)
        {
            bool? selected=null;
            Exception? issue=null;
            var setup=DesktopInstall.Setup(false,login=>
            {
                try
                {
                selected=login;
                string exe=DesktopInstall.Stage(folder,source);
                Check(File.Exists(exe) && !File.Exists(Path.Combine(Path.GetDirectoryName(exe)!,PersonalInstall.FileName)) &&
                    File.Exists(Path.Combine(folder,"station-v1","personal.dpapi")) &&
                    File.Exists(Path.Combine(folder,"Desktop","adapters","Setup.ps1")),"installed without loose credentials");
                string link=Path.Combine(folder,"startup.lnk");
                DesktopInstall.Link(link,exe,true,true);
                Check(File.Exists(link) && Denied(()=>DesktopInstall.Link(link,source,true,false)),
                    "unrelated login shortcuts are left alone");
                DesktopInstall.Link(link,exe,true,false);
                Check(!File.Exists(link),"login setting is reversible in the isolated installation");
                }
                catch(Exception e){issue=e;}
                return Task.CompletedTask;
            });
            setup.WindowStartupLocation=WindowStartupLocation.Manual;
            setup.Left=setup.Top=-5000;setup.ShowInTaskbar=false;setup.ShowActivated=false;
            setup.Show();
            Snap(setup,"00-install");
            Click(setup,"安装并打开");
            if(issue!=null)throw issue;
            Check(!setup.IsVisible && selected==true,"first installation through UI");
        }
        internal void Layout(Application app,string root)
        {
            Exception? error=null;
            int port=Free();
            Directory.CreateDirectory(root);
            string kit=Path.Combine(root,PersonalInstall.FileName);
            string exe=Path.Combine(root,DesktopInstall.Installer);
            File.WriteAllBytes(kit,System.Security.Cryptography.RandomNumberGenerator.GetBytes(32));
            File.Copy(typeof(Studio).Assembly.Location,exe);
            Installation(Path.Combine(root,"home"),exe);
            using var host=new Studio(Path.Combine(root,"home"),Free(),fixedHost:true);
            host.Hub!.EnableResources();
            using var worker=new Studio(Path.Combine(root,"worker"),port,fixedHost:true);
            var h=host.Hub!;var w=worker.Hub!;
            var local=new MachineMeters("NVIDIA GeForce RTX 4070",8,9570,12288,18344,32768,9000,13000,5,Now,0);
            h.Meters=()=>local with { At=Now };
            w.Meters=()=>local with { At=Now, Gpu="NVIDIA GeForce RTX 4060",VideoTotal=8192,VideoFree=5970,Load=87,Cpu=15 };
            host.Store.Change(s=>s.Alias="主力电脑");
            worker.Store.Change(s=>s.Alias="渲染电脑");
            var apps=new Dictionary<string,Registration>{{"codex",new("current","已连接")},{"antigravity",new("missing","未连接")}};
            string[] tools=["Codex","FFmpeg","ffprobe"];
            void DialogShot(ResourceWindow parent,string name,string trigger)
            {
                void Capture()
                {
                    var d=app.Windows.OfType<Window>().LastOrDefault(x=>x!=parent && x.IsVisible);
                    if(d==null){error=new Exception("dialog "+name);return;}
                    try
                    {
                        if(name=="trial")
                        {
                            var pathBox=Find<TextBox>(d).Single(t=>AutomationProperties.GetName(t)=="输入文件");
                            pathBox.Text=@"D:\短片\音乐盒\场景\木琴与弹珠\分镜一\镜头一\渲染用打包文件\shot-001.blend";
                            d.UpdateLayout();
                            Check(pathBox.LineCount>1,"a long scene path wraps with its filename visible");
                        }
                        Snap(d,name);
                    }
                    catch(Exception e){error=e;}finally{d.Close();}
                }
                bool modeless=trigger.StartsWith("任务详情 ");
                if(!modeless)parent.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,Capture);
                Click(parent,trigger);
                if(modeless)Capture();
                if(error!=null)throw error;
            }
            var primary=Open(host);
            primary.ShowStudio(0,local,RoomState.Empty,new(){{"codex",new("missing","未连接")}},tools);
            Check(!Words(primary).Contains("邀请") && !Words(primary).Contains("验证码"),"no manual join or pairing step");
            Snap(primary,"welcome");
            Click(primary,"设为主机");
            Snap(primary,"first-role");
            Click(primary,"设置");
            DialogShot(primary,"project","添加项目");
            Check(!Words(primary).Contains("更改角色") && !Words(primary).Contains("添加电脑"),"no manual role management");
            Click(primary,"优先保持本机流畅，已开启");
            Check(!h.Plan.Protect,"protection turned off by user");
            Click(primary,"优先保持本机流畅，已关闭");
            Check(h.Plan.Protect,"protection restored");
            h.Vault.Change(b=>
            {
                foreach(var k in new[]{"workstation"}) b.Set(b.Find(k)!,new(true,Workflow:true));
            });
            string Ticket(string id)=>ConnectionTool.Execute(h.Vault,Obj(new{action="inspect",id})).Str("check");
            ConnectionTool.Execute(h.Vault,Obj(new{action="add",id="flow",check=Ticket("flow"),
                account="fixture@example.org",matches=1,status="ok",amount=7230,plan="Ultra"}));
            ConnectionTool.Execute(h.Vault,Obj(new{action="add",id="colab",check=Ticket("colab")}),
                ()=>new("read","236 CU","演示数据",Now,236,1.7m,1));
            ConnectionTool.Execute(h.Vault,Obj(new{action="remember",id="drive",check=Ticket("drive"),
                account="fixture@example.org",matches=1,status="ok"}));
            w.EnableResources(kit);
            // Only these two screenshot samples have a simulated executor.
            // The actual connection still has to return a matching receipt.
            var samples=new System.Collections.Concurrent.ConcurrentDictionary<string,DirectWork>();
            var handle=worker.Network.Handle;
            worker.Network.Handle=(link,op,data)=>
            {
                if(op=="work.query" && samples.TryGetValue(data.Str("id"),out var sample) &&
                    sample.Packet.Digest()==data.Str("digest"))
                    return Task.FromResult<object>(new WorkReply(sample.Id,sample.Packet.Digest(),
                        sample.State,sample.Note,sample.Completed));
                return handle(link,op,data);
            };
            worker.Network.ReceiveMember(System.Text.Json.Nodes.JsonNode.Parse(host.Network.Advertisement()!),IPAddress.Loopback);
            host.Network.ReceiveMember(System.Text.Json.Nodes.JsonNode.Parse(worker.Network.Advertisement()!),IPAddress.Loopback);
            worker.Network.Start();
            Task.Run(async()=>
            {
                await Task.Delay(250);
                await host.Network.Join(IPAddress.Loopback,worker.Identity.Key,false,port);
                // The two desktops commit their local grants independently.
                // Wait for the same readiness evidence as the actual UI.
                await Until(()=>w.IsController(host.Identity.Key) &&
                    h.Peers().SingleOrDefault()?.Offer?.Revision==w.Plan.Revision,10000);
                w.Configure(w.Plan with{Controller=host.Identity.Key,Fingerprint=true,
                    Ffmpeg=Quotas.Program("ffmpeg.exe")??"",Ffprobe=Quotas.Program("ffprobe.exe")??"",ShareMeters=true,
                    Blender=Environment.GetEnvironmentVariable("BOTHEAD_TEST_BLENDER")??"",RenderDevice="OPTIX"});
                await Until(()=>h.Peers().First().Offer!=null,8000);
            }).GetAwaiter().GetResult();
            void Sample(string name,string operation,string project,string state,string note,int n,int total,int age)
            {
                var file=operation=="blender.render"?"scene.blend":"video.mp4";
                var spec=new WorkSpec(Id(),name,project,operation,file,[]);
                var packet=new WorkPacket(Id(),Id(),operation,name,1,total,[new(file,512,"")]);
                var folder=h.Projects()["lab"];
                if(!h.Projects().ContainsKey(project))h.Bind(project,folder);
                var job=new DirectWork(packet.Id,worker.Identity.Key,"渲染电脑",false,state,note,Now-age,Now,operation=="blender.render"?"gpu":"cpu",
                    packet,spec,folder,Completed:n,Submitted:state=="running",Offered:state=="running",
                    Origin:operation=="ffmpeg.transcode"?"antigravity":"codex");
                h.Journal.Save(job);
                if(state=="running")
                {
                    samples[job.Id]=job;
                    w.Journal.Save(job with{Receiving=true,Peer=host.Identity.Key,PeerName="主力电脑",Root=null,Request=null,Origin=""});
                }
            }
            primary.Height=851;
            primary.ShowStudio(0,local with{At=Now},RoomState.Empty,apps,tools);
            Snap(primary,"resources-light");
            Check(Words(primary).Contains("云端与其他资源") && Words(primary).Contains("渲染电脑") &&
                Words(primary).Contains("Google Drive") && Words(primary).Contains("1 个实例") &&
                !Words(primary).Contains("当前任务"),"one page shows native devices, cloud balances and observed instance count");
            Sample("窗边镜头 · 晨光版","blender.render","窗边短片","running","已写出 86 / 120 帧",86,120,920000);
            Sample("工作室预告片","ffmpeg.transcode","宣传素材","running","已转码至 00:01:23",0,1,280000);
            Sample("灯塔夜景 · 第二版","blender.render","灯塔关卡","queued","等待「窗边镜头 · 晨光版」",0,64,140000);
            Sample("窗边镜头 · 预览封面","ffmpeg.poster","窗边短片","done","取回 1 个文件",1,1,1750000);
            Task.Run(()=>Until(()=>h.Peers().Single().Offer?.Occupied.Length==2,6000)).GetAwaiter().GetResult();
            h.Tick();
            Task.Run(()=>Until(()=>h.Journal.Pending().Where(x=>x.State=="running").Count(x=>h.ReadTask(x).ConfirmedAt!=null)==2,6000))
                .GetAwaiter().GetResult();
            samples.Clear();
            foreach(var theme in new[]{"light","dark"})
            {
                Appearance.Shared.Apply(theme);
                for(int i=0;i<2;i++)
                {
                    primary.Height=i==1?1040:995;
                    primary.ShowStudio(i,local with{At=Now},RoomState.Empty,apps,tools);
                    Snap(primary,new[]{"overview","settings"}[i]+"-"+theme);
                    if(i==0 && theme=="light")
                    {
                        Click(primary,"查看 Flow");
                        Snap(primary,"workflow");
                        Check(Find<Button>(primary).Any(b=>b.Content as string=="改为仅查询") &&
                            !Find<TextBlock>(primary).Any(t=>t.Text.Contains('@')),"workflow controls without account addresses");
                        Click(primary,"查看 Flow");
                    }
                    if(i==1)Check(Find<Button>(primary).Any(b=>b.Content as string=="程序任务审批"),
                        "optional task submission preference for the active Codex host only");
                }
            }
            Appearance.Shared.Apply("light");
            primary.ShowStudio(0,local with{At=Now},RoomState.Empty,apps,tools);
            DialogShot(primary,"trial","运行程序 渲染电脑");
            DialogShot(primary,"task","任务详情 窗边镜头");
            Click(primary,"使用记录");
            Snap(primary,"history");
            Click(primary,"返回我的资源");
            primary.Width=760;primary.Height=548;
            for(int i=0;i<2;i++)
            {
                primary.ShowStudio(i,local with{At=Now},RoomState.Empty,apps,tools);
                Snap(primary,"compact-"+i);
            }
            primary.Close();
            var pc=Open(worker);
            pc.Height=880;
            pc.ShowStudio(0,w.Meters(),RoomState.Empty,new(),[]);
            Snap(pc,"worker");
            var observation=worker.Observation(host.Identity.Key);
            var last=observation.Confirmed;
            Check(Words(pc).Contains("已连接") && !Words(pc).Contains("主机暂时离线") &&
                observation.ConnectionLabel(last+PeerObservation.ValidMs-1)=="已连接" &&
                observation.ConnectionLabel(last+PeerObservation.ValidMs)=="等待确认" &&
                (observation with {Link=null}).ConnectionLabel(last)=="离线",
                "worker distinguishes live, stale and disconnected controllers without contradicting its status");
            Click(pc,"暂停共享");Check(worker.Store.Read(b=>b.Reserved),"pause worker");
            Click(pc,"恢复共享");Check(!worker.Store.Read(b=>b.Reserved),"resume worker");
            Check(!Words(pc).Contains("委派") && Words(pc).Contains("本机能力"),"worker has a single resources view");
            DialogShot(pc,"capabilities","选择程序");
            pc.Width=760;Snap(pc,"compact-worker");
            pc.Close();
            using var demo=new StationExperience(Path.Combine(root,"experience"));
            Task.Run(demo.Connect).GetAwaiter().GetResult();
            demo.Host.StartQueues();
            var trial=Open(demo.Host,true,true);
            Check(!Find<Button>(trial).Any(b=>b.IsVisible && AutomationProperties.GetName(b).Contains("接管")),
                "trial has no live desktop entry");
            var demoHub=demo.Host.Hub!;
            Snap(trial,"try-start");
            trial.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,()=>
            {
                var form=app.Windows.OfType<Window>().LastOrDefault(x=>x!=trial && x.IsVisible);
                try
                {
                    if(form==null)throw new Exception("missing trial form");
                    Click(form,"提交试跑");
                }
                catch(Exception ex){error=ex;form?.Close();}
            });
            Click(trial,"开始体验");
            if(error!=null)throw error;
            Check(trial.IsEnabled && !app.Windows.OfType<Window>().Any(x=>x!=trial && x.IsVisible),
                "trial submission returns to the list without a blocking modal");
            PumpUntil(()=>Find<Button>(trial).Any(b=>b.IsVisible && AutomationProperties.GetName(b).StartsWith("打开结果 ")),22000);
            var job0=demoHub.Journal.All().Single();
            Check(job0.State=="done" && job0.Origin=="experience" && File.Exists(Path.Combine(job0.OutputDir!,"checksum.txt")) &&
                demo.Worker.Hub!.Journal.All().Length==1,"WPF trial button to verified result in independent profiles");
            Snap(trial,"try-result");
            Click(trial,"任务详情 文件校验");
            var result=app.Windows.OfType<Window>().Single(x=>x!=trial && x.IsVisible);
            Check(trial.IsEnabled && Find<TextBlock>(result).Any(t=>t.Text==job0.OutputDir),"details keep workbench usable and show actual local result directory");
            result.Close();
            Click(trial,"我的资源");Snap(trial,"try-resources");
            Click(trial,"设置");Snap(trial,"try-settings");
            trial.Close();
        }
    }
}
