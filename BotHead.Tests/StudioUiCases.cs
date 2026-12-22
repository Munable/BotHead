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
    static void StudioUiCases(string folder)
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
                var vault=new ResourceVault(root);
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
                w.ShowStudio(0,local,RoomState.Empty,new() { ["codex"]=new("missing","尚未关联") },tools);
                var firstNav=Find<Button>(w).First(b=>AutomationProperties.GetName(b)=="资源与额度");
                Paint("first-run"); Click("资源与额度");
                Check(ReferenceEquals(firstNav,Find<Button>(w).First(b=>AutomationProperties.GetName(b)=="资源与额度")),
                    "navigation retains button identity when the page is redrawn");
                Paint("empty-resources");
                Click("本机算力，已关闭");
                Check(vault.Read().Rule(ResourceBook.Stock[0]).Enabled,"toggle writes real local policy");
                Click("本机算力，已开启");
                Check(!vault.Read().Rule(ResourceBook.Stock[0]).Enabled,"toggle revokes access");
                DialogShot("quota","连接 Colab");
                var webButtons=Find<Button>(w).Where(b=>AutomationProperties.GetName(b).StartsWith("用默认浏览器打开 ")).ToList();
                Check(webButtons.Count==3 && webButtons.All(b=>b.IsEnabled && b.Content as string=="打开官网  ↗"),
                    "Flow, music and developer benefits each have a single direct website button");
                DialogShot("flow","编辑 Flow");
                DialogShot("drive","连接 Google Drive");
                DialogShot("add","添加资源");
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
