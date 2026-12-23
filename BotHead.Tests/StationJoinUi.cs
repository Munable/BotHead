using BotHead;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using static BotHead.Util;

internal static partial class Tests
{
    // Fresh, isolated WPF acceptance on two PCs. No normal profile, native AI
    // registration, pairing fixture, pre-set role, or direct scheduler calls.
    static void JoinUi(string side,string folder,int port,string counterpart)
    {
        Console.OutputEncoding=System.Text.Encoding.UTF8;
        Require(side is "host" or "resource" or "outbound" && port is > 1024 and < 65536 && port!=Port,"isolated port required");
        Exception? error=null;
        var thread=new Thread(()=>
        {
            try
            {
                Directory.CreateDirectory(folder);
                var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown,
                    Resources=new ResourceDictionary{Source=new Uri("/BotHead;component/Theme.xaml",UriKind.Relative)}};
                RenderOptions.ProcessRenderMode=System.Windows.Interop.RenderMode.SoftwareOnly;
                Appearance.Shared.Apply("light");
                app.Dispatcher.BeginInvoke(new Action(async ()=>
                {
                    try { await new StationScreen(folder).JoinFromScratch(app,side!="resource",port,counterpart,side=="outbound"); }
                    catch(Exception ex){error=ex;}
                    finally{app.Shutdown();}
                }));
                app.Run();
            }
            catch(Exception ex){error=ex;}
        }){IsBackground=true};
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        if(!thread.Join(TimeSpan.FromMinutes(8)))throw new TimeoutException("new user UI timeout");
        if(error!=null)throw new Exception("first-run UI",error);
    }
    sealed partial class StationScreen
    {
        internal async Task JoinFromScratch(Application app,bool main,int port,string other,bool outbound)
        {
            var profile=Path.Combine(path,"profile");
            Require(!Directory.Exists(profile),"choose a fresh directory");
            var folder=Path.GetDirectoryName(path)!;
            Require(File.Exists(Path.Combine(folder,PersonalInstall.FileName)),"Missing isolated personal package");
            Installation(profile,typeof(Studio).Assembly.Location);
            using var computer=new Studio(profile,lanPort:port);
            computer.Hub!.EnableResources();
            computer.Network.Start(outbound);
            computer.StartQueues();
            var win=new ResourceWindow(computer.Hub!.Vault,station:computer)
            {
                Left=-5000,Top=-5000,WindowStartupLocation=WindowStartupLocation.Manual,ShowActivated=false,
                WindowStyle=WindowStyle.None,Width=1060,Height=798,ShowInTaskbar=false,
                CheckRegistration=(_,_)=>Task.FromResult(new Registration("missing","隔离测试"))
            };
            win.Show();
            async Task Wait(Func<bool> ready,int timeout=15000)
            {
                long end=Environment.TickCount64+timeout;
                while(!ready() && Environment.TickCount64<end)await Task.Delay(90);
                Require(ready(),"Timed out waiting for the UI");
            }
            string Label(Button b)=>AutomationProperties.GetName(b) is {Length:>0} text?text:b.Content as string??"";
            Button? ButtonFor(Window w,string name)=>Find<Button>(w).FirstOrDefault(b=>b.IsVisible && Label(b)==name);
            void Press(Window w,string name)
            {
                var button=ButtonFor(w,name)??throw new Exception("Missing "+name);
                Check(button.IsEnabled,"Click "+name);
                w.Dispatcher.BeginInvoke(()=>button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)));
            }
            void Fill(Window w,string name,string text)
            {
                var box=Find<TextBox>(w).Single(t=>t.IsVisible && AutomationProperties.GetName(t)==name);
                Check(box.IsEnabled && !box.IsReadOnly,"Fill "+name);
                box.Text=text;
            }
            async Task<Window> DialogFor(string action)
            {
                Window? Match()=>app.Windows.OfType<Window>().FirstOrDefault(w=>w!=win && w.IsVisible && ButtonFor(w,action)!=null);
                await Wait(()=>Match()!=null,65000);
                return Match()!;
            }
            Task WaitFor(string label,int time=16000)=>Wait(()=>ButtonFor(win,label)!=null,time);
            try
            {
                string run="运行程序 "+other;
                Snap(win,"01-new");
                Check(!Words(win).Contains("邀请") && !Words(win).Contains("验证码"),"no pairing screen");
                if(main)
                {
                    await WaitFor("设为主机");
                    Press(win,"设为主机");
                    await WaitFor("设置");
                    Snap(win,"02-host");
                    await WaitFor(run,90000);
                    await Wait(()=>Words(win).Contains("Blender"));
                    Check(Words(win).Contains("OPTIX"),"Blender OptiX recognized");
                    if(outbound)Check(!computer.Network.Listening && computer.Network.Discovering,
                        "outbound host discovered and authenticated a resource without a TCP listener");
                    Snap(win,"04-connected");
                    Press(win,run);
                    var trial=await DialogFor("开始运行");
                    var list=Find<ComboBox>(trial).Single(c=>AutomationProperties.GetName(c)=="执行端与操作");
                    list.SelectedItem=list.Items.Cast<string>().Single(x=>x.Contains("Blender"));
                    trial.UpdateLayout();
                    Fill(trial,"输入文件",Path.Combine(path,"demo","shot.blend"));
                    Fill(trial,"结束帧","3");
                    Snap(trial,"05-render");
                    Press(trial,"开始运行");
                    await Wait(()=>!trial.IsVisible);
                    await Wait(()=>Find<Button>(win).Any(b=>Label(b).Contains("shot.blend")));
                    Snap(win,"06-submitted");
                    await Wait(()=>Find<Button>(win).Any(b=>b.IsVisible && Label(b).StartsWith("打开结果")),165000);
                    Check(computer.Hub.Plan.Directories.Count==0,"selecting one file did not grant access to its directory");
                }
                else
                {
                    await Wait(()=>Words(win).Contains("已连接主机 "+other),110000);
                    await WaitFor("暂停共享");
                    Check(Words(win).Contains("Blender") && Words(win).Contains("OPTIX"),
                        "no resource-side interactions; automatic Blender detection");
                    Snap(win,"04-connected");
                    await Wait(()=>Find<Button>(win).Any(b=>Label(b).Contains("shot.blend")),75000);
                    Snap(win,"05-receiving");
                    await Wait(()=>Words(win).Contains("主机已取回"),150000);
                }
                Snap(win,"07-finished");
                Console.WriteLine("PASS UI complete");
            }
            catch
            {
                foreach(var w in app.Windows.OfType<Window>().Where(w=>w.IsVisible).ToArray())
                {
                    Console.WriteLine("Visible "+w.Title+" "+string.Join(" ",Find<Button>(w).Where(b=>b.IsVisible).Select(Label)));
                    try{Snap(w,w==win?"error":"error-dialog");}catch{}
                }
                throw;
            }
            finally{win.Close();}
        }
    }
}
