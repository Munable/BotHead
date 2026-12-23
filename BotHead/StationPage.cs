using System.Windows;
using System.Windows.Controls;
using System.Windows.Automation;
using static BotHead.Ui;
using Path=System.IO.Path;
namespace BotHead;

internal sealed partial class ResourceWindow
{
    Station Engine => station!.Hub!;
    string lastView="";
    bool showHistory;
    const string StationPrompt="用 BotHead 看一下当前有哪些电脑和云端资源，哪些可用。只查状态。";
    (string Label,string Glyph)[] StationSections() => Engine.Plan.Host ?
        [("我的资源","\uE74C"),("设置","\uE713")] : [("本机资源","\uE7F4")];
    bool StationChanged()
    {
        var hub=Engine;var plan=hub.Plan;var net=station!.Network;
        var sig=JsonSerializer.Serialize(new {plan.Revision,plan.Controller,plan.Protect,plan.ShareMeters,plan.Targets,
            first=FirstComputer,net.HostSeen,net.HostConflict,net.DiscoveryIssue,net.Issue,
            paused=station.Store.Read(s=>s.Reserved),
            peers=station.ReadPeers().Select(p=>new{p.Peer.Name,p.Peer.Id,link=p.Status.Link?.Live,live=p.Status.Fresh(Now),
                p.Status.Last?.Station?.Revision,tools=p.Status.Last?.Station?.Tools.Length}),
            jobs=page==0?hub.Journal.ListRevision:0},Json);
        if(sig==lastView)return false;
        lastView=sig;return true;
    }
    void RenderStation()
    {
        bool host=Engine.Plan.Host;
        if(FirstComputer){FirstPage();return;}
        Title=training?"BotHead   ·   本机体验":host?"BotHead   ·   我的资源":"BotHead   ·   本机资源";
        footer.Text=training?"本机体验    ·    v"+Util.Version:(host?"主机":"资源电脑")+"    ·    v"+Util.Version;
        if(training && page==1)
        {
            cards.Children.Add(PageTitle("设置","这是独立的临时配置。关闭窗口后体验结束。"));
            cards.Children.Add(Surface(Stack(Text("本机体验",16,"Ink",true),
                Hint("这里不连接原生客户端、真实设备或云端服务。"),
                Small("打开体验目录",()=>Reveal(Path.GetDirectoryName(station!.Store.Root)!),"Take").Space(0,16))));
            return;
        }
        if(!host){WorkerPage();return;}
        if(page==1){StationSettings();return;}
        if(showHistory){UsagePage();return;}
        ResourcesPage();
    }
    static string ToolText(string name)=>Station.OperationName(name);
    static string LaneText(string name)=>name switch {"cpu"=>"CPU","gpu"=>"GPU",_=>"整机独占"};
    int historyLimit=50;
    void ReturnHome(){showHistory=false;Go(0);}
    internal void ShowTasks(){showHistory=true;historyLimit=50;Go(0);}
    void ListWork(IEnumerable<DirectWork> work)
    {
        var rows=Stack();
        foreach(var item in work)
        {
            if(rows.Children.Count>0)rows.Children.Add(Rule().Space(0,10,0,10));
            rows.Children.Add(TaskLine(item));
        }
        if(rows.Children.Count!=0)cards.Children.Add(Surface(rows,15));
    }
    void UsagePage()
    {
        cards.Children.Add(PageTitle("使用记录","只显示 BotHead 经手的程序和资源。",LinkButton("返回我的资源",ReturnHome)));
        var all=Engine.Journal.All().Where(x=>!x.Receiving).OrderBy(t=>t.Terminal)
            .ThenByDescending(t=>t.Updated).ToArray();
        if(all.Length>0)ListWork(all.Take(historyLimit));
        else cards.Children.Add(Hint("还没有运行过程序。"));
        if(all.Length>historyLimit)cards.Children.Add(LinkButton("更多记录",()=>{historyLimit+=50;RenderStudio();}));
        if(book.Work.Count>0 || book.Slots.Any(s=>s.Alive))
            cards.Children.Add(LinkButton("查看云端使用记录",ActivityLog).Space(0,14));
    }
    static string MeterText(MachineMeters m)
    {
        if(!m.Fresh)return "正在读取本机状态…";
        var parts=new List<string>();
        if(m.Cpu!=null)parts.Add("CPU "+m.Cpu+"%");
        if(m.Load!=null)parts.Add("GPU "+m.Load+"%");
        if(m.VideoFree!=null)parts.Add("可用显存 "+MachineMeters.Space(m.VideoFree));
        if(m.RamFree!=null)parts.Add("可用内存 "+MachineMeters.Space(m.RamFree));
        if(m.DiskFree!=null)parts.Add("系统盘可用 "+MachineMeters.Space(m.DiskFree));
        return parts.Count==0?"占用未知":string.Join("   ·   ",parts);
    }
    void LocalDevice(bool host)
    {
        var name=station!.Store.Read(s=>s.Alias);
        var line=Text("",13,"Sub",false,true);
        var card=Text("",15,"Ink",true,true);
        void Show()
        {
            card.Text=name+(meter.Fresh && meter.Gpu!=""?"    ·    "+meter.Card:"");
            line.Text=MeterText(meter);
        }
        Show();readings.Add(Show);
        var title=Stack(card,line.Space(0,6));
        var label=host?(Engine.Plan.Protect?"主机保护":"主机"):station.Store.Read(s=>s.Reserved)?"共享已暂停":"本机";
        cards.Children.Add(Surface(Docked(Tag(label,"Blue","AccentSoft").Space(14).DockAt(Dock.Right),
            RoundIcon("\uE770","Blue","AccentSoft",39).Space(0,0,14).DockAt(Dock.Left),title),17));
    }
    void ResourcesPage()
    {
        string caption=training?"体验中的两台设备都在本机运行。关闭窗口即可退出。":
            connectingClient?"正在连接本机 AI 客户端…":
            HasClient?string.Join("、",clients.Where(c=>c.Value.State=="current").Select(c=>AppName(c.Key)))+" 已配置    ·    在主机对话中直接使用资源":
            clients.Count>0?"可在设置里连接常用的 AI 客户端。":"在主机对话中直接使用资源";
        var log=LinkButton("使用记录  →",ShowTasks);
        AutomationProperties.SetName(log,"使用记录");
        cards.Children.Add(PageTitle("我的资源",caption,log));
        LocalDevice(true);
        var work=Engine.Journal.Pending().Where(x=>!x.Receiving).ToArray();
        if(work.Length>0)
        {
            cards.Children.Add(Heading("正在使用",work.Length>2?LinkButton("全部  "+work.Length,ShowTasks):null));
            ListWork(work.Take(2));
        }
        cards.Children.Add(Heading("局域网设备"));
        StationInventory();
        if(training)
        {
            cards.Children.Add(Primary("开始体验",()=>TrialDialog()).Space(0,14));
            ListWork(Engine.Journal.All().Where(x=>!x.Receiving && x.Terminal).OrderByDescending(x=>x.Updated).Take(1));
            return;
        }
        ConnectionIssue();
        ConnectionView(null);
    }
    static FrameworkElement DeviceLine(string title,string state,string caption,bool live,FrameworkElement? control)
    {
        var status=Row(Dot(live?"Green":"Outline"),Text(state,13,live?"Green":"Sub",true).Space(7));
        if(control!=null)status.Children.Add(control.Space(12));
        var label=Stack(CopyLine(title,15,"Ink"),CopyLine(caption,12).Space(0,4));
        return Docked(status.Space(8).DockAt(Dock.Right),RoundIcon("\uE7F4","Sub","Back").Space(0,0,13).DockAt(Dock.Left),label);
    }
    FrameworkElement PeerLine(Friend p,PeerObservation seen,FrameworkElement? control)
    {
        // Keep controls stable during telemetry updates.
        var state=Text("",13,"Sub",true);
        var dot=Dot("Outline");
        var status=Row(dot,state.Space(7));
        if(control!=null)status.Children.Add(control.Space(12));
        var caption=Text("",12,"Sub",false,true);
        var title=CopyLine(p.Name,15,"Ink");
        void Update(PeerObservation observation)
        {
            var now=Now;
            bool live=observation.Fresh(now);
            var offer=live?observation.Last?.Station:null;
            var lines=new List<string>();
            string label,capabilities="",reasonLine="";
            title.Text=p.Name;
            if(!live)
            {
                label=observation.ConnectionLabel(now);
                lines.Add(observation.Confirmed>0?"上次确认 "+When(observation.Confirmed):"等待连接并确认状态");
            }
            else if(offer==null)
            {
                label="待确认";
                lines.Add("尚未收到可用程序");
            }
            else
            {
                offer=Engine.VisibleOffer(p.Id,offer);
                var tools=offer.Tools.Select(t=>ToolText(t.Name)+(t.Device==null?"":" · "+t.Device)).ToList();
                var waiting=offer.Waiting??new();
                bool occupied=offer.Occupied.Length>0;
                label=!Engine.Plan.Allows(p.Id)?"已停用":offer.Block=="已暂停接单"?"已暂停":occupied?
                    (offer.Occupied.Length==1?LaneText(offer.Occupied[0])+" 使用中":"使用中"):
                    tools.Count==0?"未开放":offer.Block!=null || offer.Tools.All(t=>waiting.ContainsKey(t.Lane))?"需等待":
                    waiting.Count>0?"部分可用":"在线";
                if(offer.Block!=null && waiting.Values.Distinct().Count()<=1)
                {
                    if(!occupied || offer.Block!="等待同类任务完成")lines.Add(offer.Block);
                }
                else foreach(var (lane,reason) in waiting)
                {
                    if(offer.Occupied is [var only] && only==lane && reason is "等待同类任务完成" or "执行环境占用中")continue;
                    lines.Add(reason.StartsWith(LaneText(lane),StringComparison.Ordinal)?reason:
                        reason=="等待同类任务完成"?LaneText(lane)+" 正在使用":LaneText(lane)+" · "+reason);
                }
                if(lines.Count>0){reasonLine=string.Join("  ·  ",lines)+"\n";lines.Clear();}
                if(offer.Gpu is {Length:>0} name)
                    title.Text+="   ·   "+name.Replace("NVIDIA GeForce ","").Replace(" Laptop GPU","");
                if(offer.Cpu!=null)lines.Add($"CPU {offer.Cpu}%");
                if(offer.Load!=null)lines.Add($"GPU {offer.Load}%");
                if(offer.FreeMiB!=null)lines.Add("显存可用 "+MachineMeters.Space(offer.FreeMiB));
                if(offer.MemoryMiB!=null)lines.Add("内存可用 "+MachineMeters.Space(offer.MemoryMiB));
                if(offer.DiskMiB!=null)lines.Add("系统盘可用 "+MachineMeters.Space(offer.DiskMiB));
                if(lines.Count==0 || control!=null || tools.Count==0)
                {
                    var text=tools.Count==0?"对方尚未开放操作":string.Join("  ·  ",tools);
                    if(lines.Count==0)lines.Add(text);else capabilities="\n"+text;
                }
            }
            var tone=!live || label is "已停用" or "未开放"?"Sub":label is "已暂停" or "需等待" or "待确认" or "部分可用"?"Amber":
                label.Contains("使用中")?"Blue":"Green";
            state.Text=label; state.Foreground=dot.Background=Brush(tone);
            if(!Engine.Plan.Allows(p.Id))label="已停用";
            title.ToolTip=title.Text;
            caption.Text=reasonLine+string.Join("   ·   ",lines)+capabilities;
        }
        Update(seen);
        readings.Add(()=>Update(station!.Observation(p.Id)));
        return Docked(status.Space(8).DockAt(Dock.Right),RoundIcon("\uE7F4","Sub","Back").Space(0,0,13).DockAt(Dock.Left),
            Stack(title,caption.Space(0,4)));
    }
}
