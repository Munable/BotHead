using System.IO;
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
    // WPF draws its normal controls into a bitmap. Fixed fictional names, no
    // chat, IP, actual account, or real directory is used for public images.
    static void StudioUiCases(string folder,bool myConnections=false)
    {
        Exception? failure=null;
        var thread=new Thread(()=>
        {
            string root=Path.Combine(Path.GetTempPath(),"BotHead-Tests","art-"+Id());
            try
            {
                Directory.CreateDirectory(folder);
                var app=new Application {ShutdownMode=ShutdownMode.OnExplicitShutdown,
                    Resources=new ResourceDictionary{Source=new Uri("/BotHead;component/Theme.xaml",UriKind.Relative)}};
                Appearance.Shared.Apply("light");
                var vault=myConnections?ResourceVault.Local():new ResourceVault(root);
                var w=new ResourceWindow(vault,false)
                {
                    Left=-5000,Top=-5000,WindowStartupLocation=WindowStartupLocation.Manual,ShowActivated=false,
                    WindowStyle=WindowStyle.None,Width=1056,Height=768,ShowInTaskbar=false
                };
                w.Show();
                IEnumerable<T> Find<T>(DependencyObject o) where T:DependencyObject
                {
                    for(int i=0;i<VisualTreeHelper.GetChildrenCount(o);i++)
                    {
                        var x=VisualTreeHelper.GetChild(o,i);
                        if(x is T v)yield return v;
                        foreach(var node in Find<T>(x))yield return node;
                    }
                }
                void Paint(string label,Window? surface=null)
                {
                    var current=surface??w;
                    current.Dispatcher.Invoke(()=>{},DispatcherPriority.Background);
                    current.UpdateLayout();
                    var page=(FrameworkElement)current.Content;
                    int width=(int)Math.Ceiling(page.ActualWidth),height=(int)Math.Ceiling(page.ActualHeight);
                    var img=new RenderTargetBitmap(width,height,96,96,PixelFormats.Pbgra32);
                    var bg=new DrawingVisual();
                    using(var dc=bg.RenderOpen())dc.DrawRectangle(current.Background??Ui.Brush("Pane"),null,new Rect(0,0,width,height));
                    img.Render(bg);img.Render(page);
                    var png=new PngBitmapEncoder();
                    png.Frames.Add(BitmapFrame.Create(img));
                    using var stream=File.Create(Path.Combine(folder,label+".png"));
                    png.Save(stream);
                    var clips=Find<Button>(page).Where(b=>b.IsVisible && (b.ActualWidth<=0 || b.ActualHeight<15)).Count();
                    Check(Find<ScrollViewer>(page).All(s=>s.ScrollableWidth<2) && clips==0, $"{label} {width}x{height} · buttons and horizontal layout");
                }
                void Click(string button)
                {
                    w.UpdateLayout();
                    var it=Find<Button>(w).First(b=>AutomationProperties.GetName(b).Contains(button) || b.Content as string==button);
                    Check(it.IsEnabled,button);
                    it.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                }
                void DialogShot(string label, string trigger)
                {
                    w.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,()=>
                    {
                        var d=app.Windows.OfType<Window>().LastOrDefault(x=>x!=w);
                        if(d==null){failure=new Exception("dialog "+label);return;}
                        try{ Paint(label,d); }catch(Exception e){failure=e;}finally{d.Close();}
                    });
                    Click(trigger);
                }
                var local=new MachineMeters("NVIDIA GeForce RTX 4060",12,5700,8192,17500,32768,192000,480000,19,Now,0);
                var online=new Dictionary<string,Registration>
                {
                    ["codex"]=new("current","已连接"),
                    ["antigravity"]=new("missing","尚未关联")
                };
                string[] tools=["Codex","Antigravity","FFmpeg","ffprobe"];
                if(myConnections)
                {
                    // Explicit local-only preview. No demo records, no input
                    // actions, no stored email, device name or workspace.
                    var saved=vault.Read();
                    Check(saved.Connections.Count==3 && saved.All.Where(saved.Enabled)
                        .Select(x=>x.Key).Order().SequenceEqual(["colab","drive","flow"]) &&
                        saved.Connections.All(x=>ConnectionCatalog.BuiltIn.ContainsKey(x.Key)),
                        "private preview has only the three enabled stock services");
                    w.ShowStudio(1,MachineMeters.Empty,RoomState.Empty,new(),[]);
                    w.UpdateLayout();
                    Check(!Find<TextBlock>(w).Any(t=>t.Text.Contains('@')),"no email in preview");
                    Paint("我的资源");
                    Check(vault.Read().Sequence==saved.Sequence,"local preview changes no settings");
                    w.Close();app.Shutdown();return;
                }
                w.ShowStudio(0,local,RoomState.Empty,new() { ["codex"]=new("missing","尚未关联") },tools);
                var firstNav=Find<Button>(w).First(b=>AutomationProperties.GetName(b)=="我的资源");
                Paint("first-run"); Click("我的资源");
                Check(ReferenceEquals(firstNav,Find<Button>(w).First(b=>AutomationProperties.GetName(b)=="我的资源")),
                    "navigation retains button identity when the page is redrawn");
                Paint("empty-resources");
                Check(!Find<TextBox>(w).Any() && !Find<Button>(w).Any(b=>AutomationProperties.GetName(b)=="添加资源"),
                    "primary inventory has no manual setup form");
                Check(Find<Button>(w).Any(b=>b.Content as string=="连接原生对话"),"an unconnected client has a direct next step");
                void ShowSaved()=>w.ShowStudio(1,local,RoomState.Empty,online,tools);
                void Register(string name)
                {
                    string token=ConnectionTool.Execute(vault,Obj(new{action="inspect",id=name})).Str("check");
                    var row=Obj(new{action="remember",id=name,check=token});
                    if(name!="colab"){row["account"]="fiction@example.org";row["status"]="ok";row["matches"]=1;}
                    if(name=="flow"){row["plan"]="Ultra";row["amount"]=23456m;}
                    ConnectionTool.Execute(vault,row,()=>new("read","236 CU","Colab CLI",Now,236.25m));
                }
                foreach(string id in new[]{"flow","colab","drive"})Register(id);
                ShowSaved();Paint("connected");
                Check(Find<Button>(w).Count(b=>AutomationProperties.GetName(b).StartsWith("查看 "))==3 &&
                    !Find<TextBox>(w).Any() && !Find<TextBlock>(w).Any(t=>t.Text.Contains('@') || t.Text=="移除"),
                    "three saved rows without personal info, forms or visible destructive actions");
                vault.Change(b=>{
                    foreach(string id in new[]{"flow","drive"})b.Observed[id]=b.Observed[id] with {At=Now-3600000};
                });
                ShowSaved();Paint("last-known");
                Check(Find<TextBlock>(w).Any(t=>t.Text=="上次 23,456 积分") &&
                    Find<TextBlock>(w).Any(t=>t.Text=="已记住账号") &&
                    !Find<TextBlock>(w).Any(t=>t.Text=="需要登录"),"aged balances and saved identities are distinct from failed logins");
                ConnectionTool.Manage(vault,"drive","pause");ConnectionTool.Manage(vault,"colab","pause");
                ConnectionTool.Manage(vault,"flow","pause");
                ShowSaved();Paint("all-paused");
                Check(!Find<TextBlock>(w).Any(t=>t.Text=="试着对 AI 说") &&
                    Find<Button>(w).Any(b=>AutomationProperties.GetName(b)=="已停用" && b.HorizontalAlignment==HorizontalAlignment.Left),
                    "a paused list offers aligned recovery instead of a first-use setup");
                foreach(string id in new[]{"flow","colab","drive"}){ConnectionTool.Manage(vault,id,"resume");Register(id);}
                ShowSaved();
                Click("查看 Flow");Paint("expanded");Click("允许工作流");Paint("workflow");
                Check(vault.Read().Rules["flow"].Workflow,"existing connection can be enabled for workflows in one click");
                Click("改为仅查询");
                Check(!vault.Read().Rules["flow"].Workflow && vault.Read().Connections.ContainsKey("flow"),
                    "switching to read-only preserves the selected account");
                Click("移除");Paint("confirm");Click("取消");
                Check(vault.Read().Connections.Count==3,"cancel leaves all three connected");
                Click("移除");Register("flow");ShowSaved();Click("确认移除");
                Check(vault.Read().Connections.Count==3,"render never renews a pending removal after a different thread has updated the account");
                Click("停用");Paint("paused");
                Check(!vault.Read().Enabled(ResourceBook.Stock.Single(x=>x.Key=="flow")),"paused preference survives a redraw");
                Click("查看 Flow");Click("恢复");
                Check(vault.Read().Enabled(ResourceBook.Stock.Single(x=>x.Key=="flow")),"enable again explicitly");
                Click("查看 Flow");Click("移除");Click("确认移除");
                Check(vault.Read().Connections.Count==2 && !vault.Read().Connections.ContainsKey("flow"),"only the confirmed service was removed");
                Register("flow");
                w.Width=745;w.Height=552;Appearance.Shared.Apply("dark");ShowSaved();Paint("connected-small-dark");
                Click("查看 Google Drive");Paint("drive-small-dark");
                Click("我的资源");Click("工作室");
                w.Width=1056;w.Height=768;Appearance.Shared.Apply("light");
                foreach(string id in new[]{"flow","colab","drive"})ConnectionTool.Manage(vault,id,"forget");
                ShowSaved();
                Click("其他资源");
                Click("本机算力，已关闭");
                Check(vault.Read().Workflow(ResourceBook.Stock[0]),"toggle grants the registered resource to workflows");
                Click("查看 本机算力");
                Click("停用");
                Check(!vault.Read().Rule(ResourceBook.Stock[0]).Enabled,"toggle revokes access");
                DialogShot("quota","连接 Colab");
                var webButtons=Find<Button>(w).Where(b=>AutomationProperties.GetName(b).StartsWith("用默认浏览器打开 ")).ToList();
                Check(webButtons.Count==3 && webButtons.All(b=>b.IsEnabled && b.Content as string=="打开官网  ↗"),
                    "Flow, music and developer benefits each have a single direct website button");
                DialogShot("flow","编辑 Flow");
                DialogShot("drive","连接 Google Drive");
                Click("融合工作区");
                Paint("new-workspace");
                DialogShot("pair","接入工作区");
                DialogShot("guide","使用指南");
                var f=new StudioFolder(Id(),Id(),"主力电脑","短片项目", @"C:\Studio\Film", @"S:\Film",true,true,false);
                vault.Change(b=>
                {
                    b.Folder=f;
                    foreach(var id in new[] {"workstation","drive-c","colab","flow","music"})
                        b.Set(b.Find(id)!,new Allowance(true));
                    b.Observed["colab"]=new("read","余 236 CU · 0 CU/h · 0 个实例","Colab CLI",Now,236);
                });
                var peer=new MemberPulse(Id(),"剪辑电脑",Now,Util.Version,true,"RTX 4070",91,2400,9600,true,9,null,["FFmpeg","ffprobe"]);
                var notes=new[] {
                    new BriefNote(Id(),"剪辑电脑",Now-120000,"result","两个镜头的封面已生成，可以在本机对比。","封面/镜头-02.jpg",Id()),
                    new BriefNote(Id(),"主力电脑",Now-1600000,"decision","保留第一版声音。只测试窗外的光线变化。",null,Id())};
                var changes=new SyncReport(Now-28000,Id(),1,2,24,3,0,[],["收到 · 封面/镜头-02.jpg"]);
                var state=new RoomState([peer],notes,changes,718000);
                foreach(string mode in new[]{"light","dark"})
                {
                    Appearance.Shared.Apply(mode);
                    for(int i=0;i<4;i++)
                    {
                        w.ShowStudio(i,local with {At=Now},state,online,tools,true);
                        Paint(new[]{"overview","resources","workspace","native"}[i]+"-"+mode);
                    }
                }
                Appearance.Shared.Apply("light");
                w.Width=763;w.Height=550;
                for(int i=0;i<4;i++)
                {
                    w.ShowStudio(i,local with {At=Now},state,online,tools,true);
                    Paint("small-"+i);
                }
                w.Close();app.Shutdown();
            }
            catch(Exception e){failure=e;}
            finally{if(Directory.Exists(root))Directory.Delete(root,true);}
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        if(!thread.Join(TimeSpan.FromSeconds(50)))throw new TimeoutException("WPF test timed out");
        if(failure!=null)throw new Exception("Studio UI",failure);
        Console.WriteLine(count+" WPF checks");
    }
}
