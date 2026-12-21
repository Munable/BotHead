using System.Windows;
using System.Windows.Controls;
using System.Windows.Automation;
using Microsoft.Win32;
using static BotHead.Ui;
namespace BotHead;
internal sealed partial class ResourceWindow
{
    void InventoryView()
    {
        cards.Children.Add(PageTitle("资源与额度","打开后，AI 才能查询这一项。可调整优先级，数值越小越优先。",
            Primary("添加资源",Add).WithIcon("\uE710","OnAccent",13)));
        void GroupRows(IEnumerable<ResourceItem> entries)
        {
            var list=Stack();
            foreach(var s in entries)
            {
                if(list.Children.Count>0)list.Children.Add(Rule().Space(51));
                list.Children.Add(Line(s));
            }
            var box=Surface(list,0);
            box.Padding=new Thickness(narrow?12:16,1,narrow?12:16,1);
            cards.Children.Add(box);
        }
        cards.Children.Add(Docked(LinkButton("占用与记录",ActivityLog).DockAt(Dock.Right),Text("这台电脑",16,"Ink",true)).Space(0,0,0,8));
        GroupRows(ResourceBook.Stock.Where(x=>x.Local));
        cards.Children.Add(Heading("Google AI Ultra",LinkButton(book.UltraHidden?"恢复显示":"管理订阅",Plan)));
        if(!book.UltraHidden) GroupRows(ResourceBook.Stock.Where(ResourceBook.IsUltra));
        else cards.Children.Add(Text("已全部关闭。恢复后仍需逐项选择。",13,"Sub"));
        if(book.Added.Count>0)
        {
            cards.Children.Add(Heading("我的资源"));
            GroupRows(book.Added.OrderBy(book.Rank));
        }
        cards.Children.Add(Text("余额显示查询来源和时间。开启查询不会生成内容、创建云端实例或消耗 API 额度。",12,"Sub",false,true).Space(0,16,0,6));
    }
    FrameworkElement Line(ResourceItem s)
    {
        bool on=book.Enabled(s), online=ResourceBook.IsUltra(s);
        string symbol=s.Key switch
        {
            "workstation"=>"\uE7F4","drive-c"=>"\uEDA2","colab"=>"\uE950","flow"=>"\uE8B2",
            "music"=>"\uE8D6","drive"=>"\uE753","agy"=>"\uE943","cloud"=>"\uE945",_=>"\uE74C"
        };
        var icon=RoundIcon(symbol,on?"Blue":"Sub",on?"AccentSoft":"Back",35);
        var item=Small("",()=>Details(s));
        item.HorizontalContentAlignment=HorizontalAlignment.Stretch;item.Padding=new(4,3,4,3);
        var subtitle=CopyLine("",12);
        var title=CopyLine(s.Name,14,"Ink"); title.FontWeight=FontWeights.SemiBold;
        void RefreshLine()
        {
            var a=book.Rule(s);
            string reading=SourceLabel(s);
            if (s.Key=="workstation") reading=meter.Fresh ? meter.Card+"   ·   "+meter.Thermal : "正在读取处理器和显卡";
            if (s.Key=="drive-c") reading=meter.Fresh ? "系统盘可用 "+MachineMeters.Space(meter.DiskFree) : "读取容量";
            if (s.Custom) reading=s.Guidance??s.Fee;
            var text=(book.Occupied(s)?"已占用   ·   ":"")+reading;
            subtitle.Text=text;subtitle.ToolTip=text;
            subtitle.Foreground=Brush(book.Occupied(s)?"Amber":"Sub");
            title.Text=s.Name;
        }
        RefreshLine();
        if(s.Local)readings.Add(RefreshLine);
        item.Content=Stack(title,subtitle.Space(0,2));
        item.ToolTip="查看详情、优先级与使用条件";
        AutomationProperties.SetName(item,"编辑 "+s.Name);
        var sw=Switch(on,s.Name,()=>Toggle(s,on));
        sw.ToolTip=on?"关闭后 AI 看不到这项资源":"允许本机 AI 按需查询，不会启动任务或付款";
        var actions=Row();
        if(on) actions.Children.Add(Text("优先 "+book.Rank(s),12,"Sub").Space(0,0,9));
        var linked = s.Key=="flow" && book.Flow?.Active==true || book.Observed.GetValueOrDefault(s.Key)?.Fresh==true;
        var detail=online?Small(s.Key is "music" or "cloud"?"核对":linked?"查看":"接入",
            ()=>Connector(s),"Take"):Small("设置",()=>Details(s),"Take");
        AutomationProperties.SetName(detail,(online?"连接 ":"设置 ")+s.Name);
        actions.Children.Add(detail);
        actions.Children.Add(sw.Space(12));
        var line=Docked(actions.DockAt(Dock.Right),icon.Space(0,0,10).DockAt(Dock.Left),item.Space(0,0,5));
        line.MinHeight=61;
        return line.Space(0,1,0,1);
    }
    string SourceLabel(ResourceItem s)
    {
        var a=book.Rule(s);
        if(book.Observed.GetValueOrDefault(s.Key) is Reading r && r.At>=a.AsOf)
            return r.Fresh ? $"{r.Text}   ·   {r.Source} {Clock(r.At)}" : r.Status=="read"?"上次查询已过期   ·   "+r.Source:r.Text;
        if(a.Left!=null && ResourceBook.Unit(s)!="")
            return (ResourceBook.Fresh(a,Now)?"余 ":"过期记录 ")+QuotaReading.Show(a.Left.Value)+" "+ResourceBook.Unit(s)+"   ·   手动 "+When(a.AsOf);
        return s.Key switch
        {
            "colab"=>colabPath!=null?"云端计算   ·   已发现 Colab CLI，待查余额":"云端计算   ·   连接官方 API 或 CLI",
            "flow"=>book.Flow?.Active==true?"图片、视频   ·   可在网页填草稿":connectedFlow?"图片、视频   ·   浏览器组件已安装":"图片、视频   ·   可连接浏览器",
            "music"=>"音乐   ·   独立积分，在官网核对",
            "drive"=>"共享存储   ·   授权后查看可用容量",
            "agy"=>installed.Contains("Antigravity")?"原生开发   ·   可检查 CLI 版本":"原生开发   ·   本机未发现客户端",
            "cloud"=>"开发者赠金   ·   只核对，不调用付费 API",_=>s.Fee
        };
    }
    static void OpenDir(string path)
    {
        Require(Directory.Exists(path),"目录暂时不可用。");
        Process.Start(new ProcessStartInfo("explorer.exe"){UseShellExecute=false,ArgumentList={path}});
    }
    static void Web(string address) => Process.Start(new ProcessStartInfo(address){UseShellExecute=true});
    static Button ActionButton(string label, Func<Task> work, string style="Take")
    {
        var b=AsyncBtn(label,work,style);
        b.FontSize=13;b.Padding=new(11,7,11,7);
        return b;
    }
    static async Task InstallAdapter(string name)
    {
        string script=Path.Combine(AppContext.BaseDirectory,"adapters","Setup.ps1");
        Require(File.Exists(script) && name is "colab" or "flow" or "media", "请解压整个安装包，保留 adapters 目录。");
        string console=Quotas.Program("pwsh.exe") ?? Path.Combine(Environment.SystemDirectory,@"WindowsPowerShell\v1.0\powershell.exe");
        using var p=Clients.Child(console,Path.GetDirectoryName(script)!,"-NoProfile","-NonInteractive","-File",script,"-Adapter",name);
        p.StandardInput.Close();
        var error=p.StandardError.ReadToEndAsync();var output=p.StandardOutput.ReadToEndAsync();
        await p.WaitForExitAsync();
        await Task.WhenAll(output,error);
        Require(p.ExitCode==0,"组件安装未完成。请检查网络、脚本运行权限或所需的 npm。");
    }
    static void PrintStatus(TextBlock info,string value,bool problem=false)
    { info.Text=value;info.Foreground=Brush(problem?"Amber":"Green"); }
    void Connector(ResourceItem item)
    {
        var w=Dialog(item.Name+" 接入",this,546);
        string id=item.Key;
        var content=Stack();
        var message=Text("",13,"Sub",false,true);
        var cts=new CancellationTokenSource();
        w.Closed+=(_,_)=>cts.Cancel();
        void Redraw()
        {
            book=vault.Read(); RenderStudio();
            var b=content;
            b.Children.Clear();
            b.Children.Add(Docked(Small("官方页面  ↗",()=>Official(item),"Take").DockAt(Dock.Right),Text(item.Name,22,"Ink",true)));
            b.Children.Add(Hint(ResourceBook.Describe(item)));
            var state=Stack(Text(SourceLabel(item),14,"Ink",true,true));
            if(book.Observed.GetValueOrDefault(id) is Reading observation)
            {
                state.Children.Add(Hint("上次核对  "+When(observation.At,true)+"    "+observation.Source));
                foreach(var r in observation.Windows??[])
                {
                    var detail=(r.Percent.HasValue?$"余 {r.Percent}%":"未报告")+(r.Reset.HasValue?"   ·   "+When(r.Reset.Value,true)+" 重置":"");
                    state.Children.Add(Docked(Text(detail,12,"Ink",true).DockAt(Dock.Right),CopyLine(r.Group+"  "+r.Limit,12)).Space(0,6));
                }
            }
            b.Children.Add(Surface(state,14,"MutedSoft").Space(0,15));
            void HeadingLine(string text,string explain)
            {
                b.Children.Add(Text(text,15,"Ink",true).Space(0,20));
                b.Children.Add(Hint(explain));
            }
            async Task Guard(Func<Task<string>> fn)
            {
                if(!w.IsVisible || cts.IsCancellationRequested)return;
                try
                {
                    PrintStatus(message,"正在连接…");
                    content.IsEnabled=false;
                    var result=await fn();
                    if(!w.IsVisible)return;
                    PrintStatus(message,result);Redraw();
                }
                catch(OperationCanceledException){ }
                catch(Exception e)
                {
                    PrintStatus(message,e is InvalidOperationException && e.Message.Length>0 && e.Message[0]>=0x4e00?
                        e.Message:"未连接。请检查官方应用的登录状态、客户端版本和网络。",true);
                }
                finally {content.IsEnabled=true;}
            }
            Button Op(string text, Func<Task<string>> fn,string style="Take")=>ActionButton(text,()=>Guard(fn),style);
            Button Install(string name,string text) => Op(text,async()=>
            {
                PrintStatus(message,"正在安装至当前用户的 BotHead 目录，不修改全局环境…");
                await InstallAdapter(name);
                colabPath=Quotas.Program("colab.exe");connectedFlow=FlowProvider.Installed;
                return "组件已安装。请继续登录或核对。";
            });
            if(id is "drive" or "colab" or "agy")
            {
                if(id=="colab")
                {
                    HeadingLine("查看计算单元","Google 的 CLI 能读余额、消耗速度和实例数。Windows 兼容性有限。首次登录在自己的终端完成，授权码不要发给 AI。");
                    if(colabPath==null) b.Children.Add(Row(Install("colab","安装官方 CLI（含独立 Python）")).Space(0,10));
                    else b.Children.Add(Row(Op("用 Colab 登录并读余额",async()=>
                    {
                        var cli=Quotas.Program("colab.exe")??throw new InvalidOperationException("未找到 CLI。");
                        PrintStatus(message,"请在 Colab 的终端和浏览器完成登录。无需向对话发送凭据。");
                        using var login=Process.Start(new ProcessStartInfo(cli)
                        { UseShellExecute=true, WorkingDirectory=Path.GetDirectoryName(cli)!,ArgumentList={"usage"} });
                        if(login==null)throw new InvalidOperationException("无法启动 Colab。");
                        await login.WaitForExitAsync(cts.Token);
                        Require(login.ExitCode==0,"登录或查询尚未完成。可打开官方页面核对。");
                        return (await Quotas.Refresh(vault,id)).Text;
                    },"Positive")).Space(0,10));
                }
                if(id is "drive" or "colab")
                {
                    var advanced=Stack();
                    int before=b.Children.Count;
                    bool connected=GoogleLink.Linked(vault,id);
                    HeadingLine(id=="drive"?"连接 Google Drive":"只查订阅等级（可选）",id=="drive"?
                        "用自己的桌面 OAuth 客户端开启 Drive API。Google 的 drive.file 许可可管理授权给应用的文件。本版本只查存储容量，不列文件。":
                        "在自己的 Google Cloud 项目启用 Colab API。只读授权可查等级，无法代替 CU 查询。");
                    b.Children.Add(Hint("在浏览器授权。桌面客户端配置和令牌由 Windows 加密保存在当前用户下。"));
                    var links=Row(Op(connected?"更换授权":"选择桌面 JSON 并登录",async()=>
                    {
                        var browse=new OpenFileDialog{Title="Google 桌面应用 OAuth 客户端",Filter="Google OAuth 的 JSON|*.json"};
                        if (browse.ShowDialog(w)!=true) return "已取消。";
                        await GoogleLink.Connect(vault,id,browse.FileName,cts.Token);
                        var r=await Quotas.Refresh(vault,id);
                        return r.Text;
                    }),LinkButton("配置指南  ↗",()=>Web("https://developers.google.com/identity/protocols/oauth2/native-app")).Space(8));
                    if(connected)links.Children.Add(Small("移除",()=>
                    {
                        if(!Confirm("移除本机授权","删除本机保存的客户端配置和令牌。Google 账号中的授权可在账户页撤回。"))return;
                        GoogleLink.Forget(vault,id);Redraw();
                    }));
                    b.Children.Add(links.Space(0,10));
                    if(id=="colab" && !connected)
                    {
                        while (b.Children.Count>before)
                        {
                            var element=b.Children[before];b.Children.RemoveAt(before);advanced.Children.Add(element);
                        }
                        b.Children.Add(new Expander {Header="其他方式 · 只查 Colab 等级",Foreground=Brush("Sub"),
                            Content=advanced,FontSize=13,IsExpanded=false}.Space(0,15));
                    }
                }
                if(id=="agy")
                {
                    HeadingLine("使用现有登录","使用已登录的 Antigravity CLI 1.5.22 或更高版本。只运行版本检查和 usage --json，不启动模型对话。");
                    b.Children.Add(Row(LinkButton("查看官方用法  ↗",()=>Web("https://antigravity.google/docs/cli/commands/usage/"))).Space(0,6));
                }
                bool automatic=book.AutoRead.Contains(id);
                var timer=Small(automatic?"停止自动查询":"每 8 分钟更新",()=>
                {
                    Edit(bk=>
                    {
                        if(automatic)bk.AutoRead.Remove(id);
                        else
                        {
                            Require(bk.Enabled(item),"请先在资源列表开启这一项。");
                            Require(bk.Observed.GetValueOrDefault(id)?.Fresh==true,"请先成功查询一次。");
                            bk.AutoRead.Add(id);
                        }
                    });
                    Redraw();
                });
                b.Children.Add(Row(Op("立即查询",async()=>(await Quotas.Refresh(vault,id)).Text,
                    id=="colab" && colabPath!=null?"Take":"Positive"),timer.Space(8)).Space(0,17));
            }
            else if(id=="flow")
            {
                HeadingLine("可选的浏览器连接","使用社区项目 google-flow-browser-mcp，需已安装 npm。登录使用单独的浏览器目录。准备草稿会把文字交给 Google，不点击生成。");
                if(!FlowProvider.Installed) b.Children.Add(Row(Install("flow","安装浏览器组件")).Space(0,10));
                else
                {
                    b.Children.Add(Row(Op("检查组件",async()=>
                    {
                        await using var provider=new FlowProvider(vault);
                        return await provider.Health();
                    }),Op("在专用窗口登录",async()=>
                    {
                        Require(vault.Read().Enabled(item),"请先在列表中开放 Flow。");
                        await using var provider=new FlowProvider(vault);
                        var binding=await provider.StartLogin();
                        vault.Change(x=> {Require(x.Enabled(item),"已关闭。");x.Flow=binding;});
                        return "本人登录后，复制项目链接并关闭专用浏览器。";
                    },"Positive").Space(9)).Space(0,10));
                    if(book.Flow is FlowBinding info)
                    {
                        var url=Input(info.ProjectUrl??"",256);
                        b.Children.Add(Hint("填写 labs.google 的 Flow 项目链接。请先核对会员和余额，并关闭专用浏览器。"));
                        b.Children.Add(url.Space(0,8));
                        var consent=new CheckBox{Content="我已登录、核实会员和积分，允许填写草稿，24 小时内有效"};
                        b.Children.Add(consent.Space(0,10));
                        b.Children.Add(Row(Op("连接项目",async()=>
                        {
                            Require(consent.IsChecked==true,"请先完成官网核对。");
                            await using var provider=new FlowProvider(vault);
                            var next=await provider.Confirm(info,url.Text.Trim());
                            vault.Change(x=>{ Require(x.Enabled(item) && x.Flow==info,"已关闭或变更。"); x.Flow=next; });
                            return "项目已连接。未生成内容。";
                        }),Small("断开",()=>{Edit(x=>x.Flow=null);Redraw();}).Space(8)).Space(0,10));
                    }
                }
            }
            else HeadingLine("保留官方入口",id=="music"?
                "在 Flow Music 账户页核对剩余积分。暂未接入可验证的自动查额接口，核对后可自行记录。":
                "赠金与订阅分开，不设自动计费后备。请在官方权益和账单中核对。");
            var bottom=Row(Small("额度记录与优先级",()=>{w.Close();Details(item);},"Take"),
                Small("完成",w.Close).Space(8));
            b.Children.Add(Rule().Space(0,19));
            b.Children.Add(message.Space(0,10));
            b.Children.Add(bottom.Space(0,10));
        }
        Redraw();
        w.Content=Scroll(content.Space(23,21,17,20));w.ShowDialog();
    }

    void ActivityLog()
    {
        var w=Dialog("占用与记录",this,520);
        var list=Stack(Text("占用与记录",20,"Ink",true),
            Hint("预约只记录占用。它会到期释放，提前释放不会停止正在运行的程序。"));
        var slots=book.Slots.Where(x=>x.Alive).ToArray();
        if (slots.Length==0)list.Children.Add(Text("当前没有线程预约。",14,"Sub").Space(0,17));
        foreach (var slot in slots)
        {
            var end=ActionButton("释放",async()=>
            {
                await Task.Run(()=>ResourceSlots.Release(vault,slot.Id));w.Close();await RefreshStudio(true);
            });
            list.Children.Add(Surface(Docked(end.DockAt(Dock.Right),
                Stack(Text(book.Find(slot.Key)?.Name??"资源",14,"Ink",true),Hint(When(slot.Until,true)+" 到期"))),12).Space(0,10));
        }
        foreach(var slip in book.Work.Take(24))list.Children.Add(TaskRow(slip).Space(0,8));
        if(book.Work.Count>24)list.Children.Add(Small("全部记录",History,"Take").Space(0,10));
        w.Content=Scroll(list.Space(21,21,21,21));w.ShowDialog();
    }
}
