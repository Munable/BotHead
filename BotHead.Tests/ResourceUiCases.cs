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
    static void ResourceUiCases(string folder)
    {
        Exception? error = null;
        var thread = new Thread(() =>
        {
            var root = Path.Combine(Path.GetTempPath(),"BotHead-Tests","resource-ui-"+Id());
            try
            {
                Directory.CreateDirectory(folder);
                var app = new Application { ShutdownMode=ShutdownMode.OnExplicitShutdown,
                    Resources = new ResourceDictionary { Source = new Uri("/BotHead;component/Theme.xaml", UriKind.Relative) } };
                var vault = new ResourceVault(root);
                var w = new ResourceWindow(vault,false, priorLayout:true) { WindowStartupLocation=WindowStartupLocation.Manual,
                    Top=-5000, Left=-5000, ShowInTaskbar=false, ShowActivated=false, WindowStyle=WindowStyle.None,
                    Width=1160, Height=830 };
                w.Show();
                var live=MeterReader.Poll();
                static IEnumerable<T> Elements<T>(DependencyObject parent) where T:DependencyObject
                {
                    for (int i=0;i<VisualTreeHelper.GetChildrenCount(parent);i++)
                    {
                        var c=VisualTreeHelper.GetChild(parent,i);
                        if (c is T t) yield return t;
                        foreach(var child in Elements<T>(c)) yield return child;
                    }
                }
                void Paint(string name, Window? owner=null)
                {
                    var surface=owner??w;
                    surface.Dispatcher.Invoke(()=>{},DispatcherPriority.Background);
                    surface.UpdateLayout();
                    var page=(FrameworkElement)surface.Content;
                    int width=(int)Math.Ceiling(page.ActualWidth), height=(int)Math.Ceiling(page.ActualHeight);
                    var img=new RenderTargetBitmap(width,height,96,96,PixelFormats.Pbgra32);
                    var backdrop=new DrawingVisual();
                    using(var dc=backdrop.RenderOpen())
                        dc.DrawRectangle(surface.Background ?? Ui.Brush("Back"),null,new Rect(0,0,width,height));
                    img.Render(backdrop);
                    img.Render(page);
                    var encoder=new PngBitmapEncoder();
                    encoder.Frames.Add(BitmapFrame.Create(img));
                    using var output=File.Create(Path.Combine(folder,name+".png"));
                    encoder.Save(output);
                    Console.WriteLine(name+" "+width+"x"+height);
                    foreach(var panel in Elements<ScrollViewer>(page))
                        Check(panel.ScrollableWidth<2,"no horizontal scrolling "+name);
                }
                void Click(string label,Window? surface=null)
                {
                    var target = surface ?? w;
                    target.UpdateLayout();
                    var b=Elements<Button>(target).First(x=>AutomationProperties.GetName(x).Contains(label) || x.Content as string==label);
                    Check(b.IsEnabled,"enabled " + label);
                    b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                }
                void Then(Action<Window> inspect)
                {
                    w.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,()=>
                    {
                        var dialog=app.Windows.OfType<Window>().LastOrDefault(v=>v!=w);
                        if(dialog==null) { error ??= new Exception("Expected a modal window"); return; }
                        try { dialog.UpdateLayout(); inspect(dialog); }
                        catch (Exception ex) {error ??= ex;}
                        finally {if(dialog.IsVisible) dialog.Close();}
                    });
                }
                void DialogShot(string label,string file)
                {
                    Then(dialog=>Paint(file,dialog));
                    Click(label);
                    if(error!=null) throw error;
                }
                void Complete(Window surface,string label,bool demo)
                {
                    Then(review=>
                    {
                        Paint(demo?"09-practice-request":"12-request",review);
                        Then(opened=>
                        {
                            var boxes=Elements<TextBox>(opened).ToArray();
                            var summary=boxes.Single(x=>AutomationProperties.GetName(x)=="回执摘要");
                            summary.Text=demo?"配乐初稿已完成。":"第一版已保存，等待试听。";
                            var balance=boxes.SingleOrDefault(x=>AutomationProperties.GetName(x)=="完成后余额");
                            Check((balance==null)==demo,"only a real approval accepts a balance");
                            Check(Elements<Button>(opened).Any(x=>x.Content as string=="打开 Flow Music")!=demo,
                                "explicit website access only for the real approval, regardless of request id");
                            if(balance!=null) balance.Text="剩余 123 积分";
                            Paint(demo?"10-practice-result":"13-result",opened);
                            Click("确认完成",opened);
                        });
                        Click("我来接手",review);
                    });
                    Click(label,surface);
                    if(error!=null) throw error;
                }
                w.ShowSample(live,"compute",false);
                Paint("01-first");
                Click("允许 AI 使用本机算力");
                Check(vault.Read().Rules["workstation"].Enabled,"toggled from visible UI");
                Click("允许 AI 使用Flow Music");
                Click("允许 AI 使用Colab");
                w.ShowSample(live,"music",true);
                Paint("02-music");
                DialogShot("Flow Music，资源设置","03-credit");
                DialogShot("怎么用","04-guide");
                DialogShot("管理","14-plan");
                DialogShot("添加资源","15-custom");
                Then(demo=>
                {
                    Paint("05-test",demo);
                    Complete(demo,"试提一份申请",true);
                    Paint("11-practice-complete",demo);
                    Check(Elements<TextBlock>(demo).Any(x=>x.Text=="练习完成"),"completed rehearsal");
                });
                Click("试用演示");
                if(error!=null) throw error;
                Check(vault.Read().Work.Count==0,"demo never touches real ledger");
                var endpoint = new ResourceMcp(vault,()=>live);
                var route = vault.Read().Rules["music"].Revision;
                endpoint.Execute("resource_prepare",Obj(new { route, kind="music", title="为片段制作一段配乐",
                    brief="先核对积分，再决定是否创作。",requestId="trial-from-client" }));
                Check(vault.Read().Work.Single().State=="review","review created by native channel");
                w.ShowSample(live,"compute",false);
                Paint("06-inbox");
                Appearance.Shared.Apply("dark");
                w.Width=920;
                w.Height=630;
                Paint("07-dark");
                w.Width=880;
                w.Height=558;
                Paint("08-compact");
                Appearance.Shared.Apply("light");
                w.Width=1160;
                w.Height=830;
                Complete(w,"为片段制作一段配乐",false);
                var receipt=vault.Read().Work.Single().Id;
                var result=Obj(endpoint.Execute("resource_receipt",Obj(new{receipt})));
                Check(result.Str("status")=="done" && result.Str("result")=="第一版已保存，等待试听。",
                    "MCP received approved result from UI");
                var updated=Obj(endpoint.Execute("resource_find",Obj(new{kind="music",allowOnline=true})));
                Check(updated.Num("balance")==123 && updated.Str("source")=="完成时核对","confirmed balance returned, estimate never charged");
                w.ShowSample(MeterReader.Poll(),"music",true);
                Paint("16-finished");
                endpoint.Execute("resource_propose",Obj(new{route,kind="music",requestId="balance-ui",remaining=77,unit="积分"}));
                w.ShowSample(MeterReader.Poll(),"music",true);
                Then(update =>
                {
                    Paint("17-confirm",update);
                    Click("已核对，更新余额",update);
                });
                Click("核对剩余量");
                if(error!=null) throw error;
                Check(vault.Read().Rules["music"].Left==77,"new amount only recorded through trusted user approval");
                Click("允许 AI 使用Colab");
                Check(!vault.Read().Rules["colab"].Enabled,"disable from visible UI");
                w.Close();
                app.Shutdown();
            }
            catch (Exception e) {error=e;}
            finally
            {
                if(Directory.Exists(root))
                {
                    File.Delete(Path.Combine(root,"resources-v1.dat"));
                    Directory.Delete(root);
                }
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        if(!thread.Join(TimeSpan.FromSeconds(45))) throw new TimeoutException("UI inspection");
        if(error!=null) throw new Exception("Resource UI",error);
    }
}
