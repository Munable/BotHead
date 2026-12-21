using System.Windows;
using System.Windows.Controls;
using System.Windows.Automation;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using static BotHead.Ui;
using Path = System.IO.Path;
namespace BotHead;

internal sealed partial class ResourceWindow
{
    readonly bool modern;
    bool interactive, tryingRoom;
    int page;
    readonly StackPanel navigation = Stack();
    readonly TextBlock footer = Text("",12,"Sub"), notification = Text("",13,"Sub",false,true);
    readonly Dictionary<string,Registration> clients = new();
    RoomState room = RoomState.Empty;
    string? seenPartnersIn;
    long inspected, checkedClients;
    string[] installed = [];
    string? colabPath;
    bool connectedFlow;
    bool narrow;
    bool HasClient => clients.Values.Any(x => x.State=="current");
    static readonly string[] KnownClients = ["codex","antigravity"];
    static readonly (string Label,string Glyph)[] Sections =
        [("工作室", "\uE80F"), ("资源与额度","\uE74C"), ("融合工作区","\uE8B7"), ("原生对话","\uE8BD")];

    static Button Primary(string label, Action act) => Small(label,act,"Positive");
    static TextBlock CopyLine(string text, int size=13, string tone="Sub")
    {
        var line = Text(text,size,tone);
        line.TextTrimming = TextTrimming.CharacterEllipsis;
        line.ToolTip = text;
        return line;
    }
    static Border Dot(string color,int size=7) => new()
    {
        Width=size, Height=size, CornerRadius=new(size), Background=Brush(color),
        VerticalAlignment=VerticalAlignment.Center
    };
    static FrameworkElement LinkButton(string label,Action action)
    {
        var b=Small(label,action);
        b.Foreground=Brush("Blue");
        b.Padding = new(6,6,6,6);
        return b;
    }
    static Border Surface(UIElement item,int pad=18, string background="Pane")
    {
        var card=Box(item,pad,background);
        card.CornerRadius=new CornerRadius(11);
        return card;
    }
    static FrameworkElement Heading(string text, FrameworkElement? control=null)
    {
        var label=Text(text,16,"Ink",true);
        if(control==null)return label.Space(0,24,0,10);
        return Docked(control.DockAt(Dock.Right),label).Space(0,20,0,8);
    }
    static FrameworkElement PageTitle(string heading,string caption, FrameworkElement? cta=null)
    {
        var title=Text(heading,26,"Ink",true);
        return Stack(cta==null ? title : Docked(cta.DockAt(Dock.Right), title),
            Text(caption,13,"Sub",false,true).Space(0,5)).Space(0,0,0,21);
    }
    void Toast(string message, bool problem=false)
    {
        notification.Text = message;
        notification.Foreground=Brush(problem?"Amber":"Green");
        notification.Visibility=message.Length>0?Visibility.Visible:Visibility.Collapsed;
    }
    void CopyPrompt(string phrase)
    {
        Clipboard.SetText(phrase);
        Toast("已复制。在原生对话中粘贴即可。");
    }
    void StudioLayout(bool automatic)
    {
        Title = "BotHead   ·   工作室";
        Width = Math.Min(1056, SystemParameters.WorkArea.Width * .94);
        Height = Math.Min(782, SystemParameters.WorkArea.Height * .94);
        MinWidth = 740; MinHeight = 538;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Dark(this);
        interactive = automatic;
        narrow = Width < 900;
        var mark = new Viewbox { Child=Dashboard.Mark(), Width=31, Height=31 };
        var brand=Row(mark, Text("BotHead",20,"Ink",true).Space(10)).Space(8,0,0,29);
        var open=Small("小屏与接管",LaunchLan).WithIcon("\uE7F4","Sub");
        var guide=Small("使用指南",StudioGuide).WithIcon("\uE897","Sub");
        foreach(var b in new[]{open,guide})
        {
            b.HorizontalContentAlignment=HorizontalAlignment.Left;
            b.Padding=new(11,10,3,10);
            b.Height=41;
        }
        footer.Text = "v"+Util.Version+"    Windows";
        var foot=Stack(open,guide,footer.Space(11,12)).DockAt(Dock.Bottom);
        var rail = new Border { Background=Brush("Back"), BorderBrush=Brush("BorderLine"), BorderThickness=new(0,0,1,0),
            Child=Docked(brand.DockAt(Dock.Top),foot,navigation) };
        var body = new Border { Background=Brush("Pane"), Child=Docked(
            notification.Space(24,6,20,8).DockAt(Dock.Bottom),left) };
        notification.Visibility=Visibility.Collapsed;
        left.CanContentScroll=false;
        left.Focusable=false;
        void Fit(bool compact)
        {
            rail.Width=compact?158:190;
            rail.Padding=compact?new Thickness(10,23,10,21):new Thickness(15,29,15,23);
            cards.Margin=compact?new Thickness(22,22,13,32):new Thickness(35,29,25,36);
        }
        Fit(narrow);
        Content=Docked(rail.DockAt(Dock.Left),body);
        SizeChanged+=(_,e)=>
        {
            if (!e.WidthChanged || narrow == (e.NewSize.Width < 900)) return;
            narrow=!narrow; Fit(narrow); RenderStudio();
        };
        heartbeat.Tick += async (_,_)=>await RefreshStudio();
        if(automatic)
        {
            Loaded += async (_,_)=> { heartbeat.Start(); await RefreshStudio(true); };
            Activated += async (_,_)=>await RefreshStudio();
        }
        Closed+=(_,_)=>{ dead=true; heartbeat.Stop(); };
        PreviewKeyDown+=(_,e)=>
        {
            if(Keyboard.Modifiers!=ModifierKeys.None || e.IsRepeat)return;
            if(e.Key==Key.F1){e.Handled=true;StudioGuide();}
            if(e.Key==Key.F5){e.Handled=true;_=RefreshStudio(true);}
        };
        RenderStudio();
    }
    void LaunchLan()
    {
        if (Owner is Dashboard d) { d.Show(); d.WindowState=WindowState.Normal; d.Activate(); Close(); return; }
        Process.Start(new ProcessStartInfo(Exe){ UseShellExecute=false, Arguments="--lan" });
    }
    void Go(int target)
    {
        page=target; Toast("");
        RenderStudio();left.ScrollToTop();
        if (interactive) _=RefreshStudio(target==3);
    }
    internal void ShowStudio(int target,MachineMeters sample,RoomState state,
        Dictionary<string,Registration> connections,string[] tools,bool hasColab=false,bool hasFlow=false)
    {
        Require(!interactive && modern,"仅供界面快照使用。");
        meter=sample;room=state;book=vault.Read();page=target;
        clients.Clear();foreach(var c in connections)clients[c.Key]=c.Value;
        installed=tools; colabPath=hasColab?"colab.exe":null;connectedFlow=hasFlow;
        RenderStudio();
    }
    async Task RefreshStudio(bool force=false)
    {
        if(isReading || dead || !interactive || WindowState==WindowState.Minimized && !force)return;
        isReading=true;
        try
        {
            var sample=await Task.Run(()=>
            {
                var b=vault.Read();
                if (b.Work.Any(w=>ResourcePolicy.Expired(w,Now))) {vault.Change(ResourcePolicy.Expire);b=vault.Read();}
                return (b,m:MeterReader.Poll());
            });
            if(dead)return;
            bool rebuild=force || sample.b.Sequence!=book.Sequence || !meter.Fresh || !cards.IsEnabled;
            if(sample.b.Folder!=book.Folder) {room=RoomState.Empty;inspected=0;}
            book=sample.b; meter=sample.m; cards.IsEnabled=true;
            if(rebuild)RenderStudio(); else foreach (var read in readings.ToArray())read();
            if ((force || Now-checkedClients>90_000) && !checking)
                _=InspectClients();
            if(book.Folder is StudioFolder f && !tryingRoom && (force || Now-inspected>6500))
                _=InspectRoom(f,force);
        }
        catch { if (!dead) {cards.IsEnabled=false;Toast("本机设置暂不可读。已暂停操作，按 F5 重试。",true);} }
        finally {isReading=false;}
    }
    bool checking;
    async Task InspectClients()
    {
        checking=true;checkedClients=Now;
        try
        {
            var tools=await Task.Run(()=> (StudioBoard.Apps(true), Quotas.Program("colab.exe"), FlowProvider.Installed));
            var entries=await Task.WhenAll(KnownClients.Select(name=>Integration.Check(name,true)));
            if (dead)return;
            (installed,colabPath,connectedFlow)=tools;
            for(int i=0;i<KnownClients.Length;i++)clients[KnownClients[i]]=entries[i];
            RenderStudio();
        }
        catch {Toast("客户端核对未完成。可以继续查看本机资源。",true);}
        finally {checking=false;}
    }
    async Task InspectRoom(StudioFolder f,bool force)
    {
        tryingRoom=true;inspected=Now;
        try
        {
            RoomState next;
            try { next = await Task.Run(()=>StudioBoard.Inspect(vault,f)).WaitAsync(TimeSpan.FromSeconds(5)); }
            catch {next=room with {Error="共享目录响应较慢，本机文件仍可使用。",Members=[]};}
            if(dead || book.Folder!=f)return;
            var changed=room.Last.At!=next.Last.At || room.Error!=next.Error || room.Notes.FirstOrDefault()?.Id!=next.Notes.FirstOrDefault()?.Id
                || !(room.Editing??[]).SequenceEqual(next.Editing??[]) || !room.Members.Select(m=>(m.Member,m.Load,m.FreeMiB,m.Busy,m.Media,m.MediaTask,m.GPU,m.Alias))
                    .SequenceEqual(next.Members.Select(m=>(m.Member,m.Load,m.FreeMiB,m.Busy,m.Media,m.MediaTask,m.GPU,m.Alias))) || room.Free!=next.Free;
            if(next.Members.Length>0)seenPartnersIn=f.Room;
            room=next;
            if(force || changed && page is 0 or 2)RenderStudio();
        }
        finally {tryingRoom=false;}
    }
    void RenderStudio()
    {
        if(dead)return;
        readings.Clear();
        // Keep the navigation controls alive across background samples so
        // keyboard focus and an in-progress pointer click survive refreshes.
        if (navigation.Children.Count>Sections.Length)
            navigation.Children.RemoveRange(Sections.Length,navigation.Children.Count-Sections.Length);
        for(int i=0;i<Sections.Length;i++)
        {
            var index=i; var item=Sections[index]; bool active=page==i;
            var style=active?"Blue":"Ink";
            var b=i<navigation.Children.Count ? (Button)navigation.Children[i] : Small(item.Label,()=>Go(index));
            b.Content=Row(Icon(item.Glyph,16,active?"Blue":"Sub").Space(0,0,11),Text(item.Label,14,style,active));
            b.Background=Brush(active?"AccentSoft":"Back");
            b.HorizontalContentAlignment=HorizontalAlignment.Left;
            b.Padding=new Thickness(12,9,4,9);
            b.Height=43;
            AutomationProperties.SetName(b,item.Label);
            if (i>=navigation.Children.Count) navigation.Children.Add(b.Space(0,1,0,3));
        }
        var count=book.Work.Count(w=>w.Active)+book.Slots.Count(x=>x.Alive);
        if(count>0)
        {
            navigation.Children.Add(Rule().Space(7,14,7,12));
            navigation.Children.Add(Small($"占用与记录   {count}",ActivityLog,"Take"));
        }
        cards.Children.Clear();
        switch(page)
        {
            case 1: InventoryView(); break;
            case 2: FolderView(); break;
            case 3: ClientsView(); break;
            default: HomeView(); break;
        }
    }
    static FrameworkElement Metric(string caption, string value, double? fraction, string tone="Blue")
    {
        var grid=new Grid { Height=5 };
        grid.Children.Add(new Border {Background=Brush("Tile"),CornerRadius=new(3)});
        if(fraction!=null)
        {
            var bar = new Border { Background=Brush(tone),CornerRadius=new(3),HorizontalAlignment=HorizontalAlignment.Left };
            grid.Children.Add(bar);
            grid.SizeChanged+=(_,_)=>bar.Width=Math.Clamp(fraction.Value,0,1)*grid.ActualWidth;
        }
        return Stack(Text(caption,12,"Sub"), CopyLine(value,15,"Ink").Space(0,4,0,8),grid);
    }
    static Grid Equal(params FrameworkElement[] cells)
    {
        var grid=new Grid();
        for(int i=0;i<cells.Length;i++)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            Grid.SetColumn(cells[i],i);
            cells[i].Margin=new Thickness(i==0?0:10,0,i==cells.Length-1?0:10,0);
            grid.Children.Add(cells[i]);
        }
        return grid;
    }
    static FrameworkElement ComputerLine(string name, string chip,string? text, bool notice, bool own, bool remoteMedia=false)
    {
        var status = Row(Dot(notice?"Amber":"Green"),Text(notice?"暂缓派活":"在线",12,notice?"Amber":"Green",true).Space(6))
            .DockAt(Dock.Right);
        var label = Row(Text(Short(name,18),15,"Ink",true));
        if (own)label.Children.Add(Text("本机",12,"Sub").Space(9));
        if (remoteMedia)label.Children.Add(Text("可处理媒体",12,"Blue").Space(9));
        return Docked(status,RoundIcon(own?"\uE7F4":"\uE977","Blue","AccentSoft",39).Space(0,0,13).DockAt(Dock.Left),
            Stack(label,CopyLine(string.IsNullOrEmpty(text)?chip:chip+"   ·   "+text,12).Space(0,2)));
    }
    void HomeView()
    {
        int enabled=book.All.Count(book.Enabled);
        string native=string.Join("、",KnownClients.Where(k=>clients.GetValueOrDefault(k)?.State=="current").Select(AppName));
        cards.Children.Add(PageTitle("工作室",HasClient?$"已连接 {native}。在原生对话里派活，AI 只能查到你开放的资源。":
            "连接原生对话，再选择 AI 可以使用的资源。",Small("刷新",()=>_=RefreshStudio(true),"Take").WithIcon("\uE72C","Sub",14)));
        var next = !HasClient ? 3 : enabled==0 ? 1 : book.Folder==null ? 2 : 3;
        var message = !HasClient ? "从你常用的 AI 开始" : enabled==0 ? "选择要开放的资源" :
            book.Folder==null ? "让第二台电脑加入" : "现在有哪些电脑可以帮忙？";
        var sub = !HasClient ? "接入 Codex 或 Antigravity，无需更换聊天窗口。" :
            enabled==0 ? "开关由你控制。关闭的项目不会发给 AI。" :
            book.Folder==null ? "选择同一个 NAS 文件夹，项目和简短结论就能互通。" : "复制问法，在 "+native+" 里查看可用算力和占用情况。";
        var cta = next==3 && HasClient ? "复制问法" : next==3 ? "连接对话" : next==1 ? "选择资源" : "接入工作区";
        var act=Primary(cta,()=>{if(next==3 && HasClient)CopyPrompt(Prompt());else Go(next);});
        var strip = Surface(Docked(act.Space(13).DockAt(Dock.Right),
            Stack(Text(message,17,"Ink",true),Text(sub,13,"Sub",false,true).Space(0,4))),18,"AccentSoft");
        strip.BorderThickness=new Thickness(0);
        cards.Children.Add(strip);
        cards.Children.Add(Heading("电脑", LinkButton("查看资源  →",()=>Go(1))));
        var rows=Stack();
        var current=new ContentControl {HorizontalContentAlignment=HorizontalAlignment.Stretch};
        void Update()
        {
            double? Percent(long? free,long? total)=>free.HasValue && total>0 ? 1-free.Value/(double)total.Value : null;
            string Pair(long? free,long? total) => free==null || total==null?"未读取":$"{MachineMeters.Space(total-free)} / {MachineMeters.Space(total)}";
            var load=meter.Load ?? meter.Cpu;
            bool held = book.Occupied(ResourceBook.Stock[0]);
            current.Content=Stack(ComputerLine(book.Folder?.Alias??"当前设备",meter.Card,
                held?"已预约或标记占用":meter.GpuClients>0?$"{meter.GpuClients} 个显卡计算进程":meter.Fresh?"实时采样":"读取中",meter.Heavy || held,true),
                Equal(Metric(meter.Load==null?"CPU 负载":"GPU 负载",load.HasValue?$"{load}%":"读取中", load / 100d),
                    Metric("显存已用",Pair(meter.VideoFree,meter.VideoTotal),Percent(meter.VideoFree,meter.VideoTotal)),
                    Metric("内存已用",Pair(meter.RamFree,meter.RamTotal), Percent(meter.RamFree,meter.RamTotal),"Green")).Space(0,18,0,3));
        }
        Update();readings.Add(Update);rows.Children.Add(current);
        foreach(var peer in room.Members.Take(4))
        {
            rows.Children.Add(Rule().Space(0,17,0,15));
            rows.Children.Add(ComputerLine(peer.Alias,peer.GPU??(peer.StorageMiB==null && !peer.Media?"仅共享在线状态":"已接入工作区"),
                peer.Load==null ? null : $"GPU {peer.Load}%    可用显存 {MachineMeters.Space(peer.FreeMiB)}",
                peer.Busy==true || peer.MediaTask!=null,false,peer.Media));
        }
        if(room.Members.Length==0 && room.Error==null && book.Folder is { } active && seenPartnersIn==active.Room)
        {
            rows.Children.Add(Rule().Space(0,17,0,15));
            rows.Children.Add(Text("暂未收到伙伴状态，正在自动刷新。请确认对方仍在共享在线状态。",13,"Sub",false,true));
        }
        cards.Children.Add(Surface(rows));
        cards.Children.Add(Heading("融合工作区",LinkButton("管理工作区  →",()=>Go(2))));
        var f=book.Folder;
        string status=room.Error??(room.Last.Conflicts.Count>0?$"{room.Last.Conflicts.Count} 处冲突，双方版本都已保留":
            room.Last.At>0 ? When(room.Last.At,true)+" 同步   ·   "+room.Last.Line : "工作副本只写入你选定的文件夹。");
        var folderLabel=Stack(CopyLine(f?.Title??"尚未接入",15,"Ink"), Text(f==null ?
            "同一项目，每台电脑独立修改。需要时只交换改动和结论。" : status,13,room.Error==null?"Sub":"Amber",false,true).Space(0,3));
        var folderAction=f==null?Small("接入",FolderSetup,"Take"):Small("打开副本",()=>OpenDir(f.Mine),"Take");
        cards.Children.Add(Surface(Docked(folderAction.Space(14).DockAt(Dock.Right),
            RoundIcon("\uE8B7","Green","SuccessSoft",39).Space(0,0,13).DockAt(Dock.Left),folderLabel)));
        if(book.Slots.Any(x=>x.Alive) || book.Work.Any(w=>w.Active))
            cards.Children.Add(Heading("正在使用",LinkButton("占用与记录  →",ActivityLog)));
        else
            cards.Children.Add(Text(enabled>0?$"{enabled} 项资源已开放    ·    AI 会按优先级和占用情况选择。":
                "你可以只开放本机或单项订阅。选择资源后，不会自动启动工作。",12,"Sub",false,true).Space(1,19));
    }
}
