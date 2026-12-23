using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using static BotHead.Ui;
using Path=System.IO.Path;
namespace BotHead;

internal sealed partial class ResourceWindow
{
    static string TaskTone(string state)=>state switch
    {
        "done" or "resolved"=>"Green","cancelled" or "queued"=>"Sub",
        "failed" or "rejected"=>"Red","pending" or "checking" or "hold" or "unknown" or "waiting" or "paused"=>"Amber",_=>"Blue"
    };
    static void OpenResult(string folder)
    {
        Require(Directory.Exists(folder),"结果目录不可用。请在详情中核对原路径。");
        Reveal(folder);
    }
    FrameworkElement TaskLine(DirectWork work)
    {
        var glyph=work.Packet.Operation switch { "blender.render"=>"\uE809","ffmpeg.transcode"=>"\uE714",
            "ffmpeg.poster"=>"\uE91B",_=>"\uE8A5" };
        string info=work.Receiving ? work.PeerName :
            Station.OriginName(work.Origin)+"    ·    "+work.Request?.Project+"    /    "+work.PeerName;
        info+="    ·    "+ToolText(work.Packet.Operation);
        var detail=Small("详情",()=>TaskDialog(work),"Take");
        AutomationProperties.SetName(detail,"任务详情 "+work.Title);
        var buttons=Row(detail);
        if(!work.Receiving && work.State=="done" && work.OutputDir is {} dir)
        {
            var open=Small("打开结果",()=>OpenResult(dir),"Take");
            open.ToolTip=dir;
            AutomationProperties.SetName(open,"打开结果 "+work.Title);
            buttons.Children.Insert(0,open.Space(0,0,7));
        }
        return ActivityLine(work.Title,info,glyph,work.Terminal?work.Updated:0,buttons,()=>
        {
            var item=Engine.Journal.Find(work.Id,work.Receiving)!;
            return (Engine.ReadTask(item),item.Completed);
        },work.Packet.Operation=="blender.render"?work.Total:0);
    }
    FrameworkElement ActivityLine(string title,string info,string glyph,long ended,FrameworkElement actions,
        Func<(TaskReading Status,int Frames)> read,int total)
    {
        var label=Text("",13,"Sub",true);
        var dot=Dot("Outline",6);
        var labels=Row(dot,label.Space(6),actions.Space(13));
        var subtitle=CopyLine((ended>0?When(ended)+"    ·    ":"")+info,13);
        var body=Stack(CopyLine(title,15,"Ink"),subtitle.Space(0,3));
        var note=CopyLine("",12);
        body.Children.Add(note.Space(0,4));
        DockPanel? progress=null;
        TextBlock? numbers=null;
        Border? fill=null;
        int frames=0;
        if(total>1 && ended==0)
        {
            var bar=new Grid{Height=5};
            bar.Children.Add(new Border{Background=Brush("Tile"),CornerRadius=new(3)});
            fill=new Border {HorizontalAlignment=HorizontalAlignment.Left,Background=Brush("Accent"),CornerRadius=new(3)};
            bar.Children.Add(fill);
            bar.SizeChanged+=(_,_)=>fill.Width=bar.ActualWidth*frames/total;
            numbers=Text("",12,"Sub");
            progress=Docked(numbers.Space(10).DockAt(Dock.Right),bar);
            body.Children.Add(progress.Space(0,6));
        }
        void Update()
        {
            var (s,completed)=read();
            string tone=TaskTone(s.State);
            label.Text=s.Label;
            label.Foreground=dot.Background=Brush(tone);
            bool show=progress!=null && s.State=="running";
            if(progress!=null)
            {
                progress.Visibility=show?Visibility.Visible:Visibility.Collapsed;
                frames=completed;
                fill!.Width=((Grid)fill.Parent).ActualWidth*frames/total;
                numbers!.Text=$"{frames} / {total} 帧";
            }
            note.Text=s is {State:"running",Note:"程序执行中",ConfirmedAt:long at}
                ?"执行端确认 "+When(at):s.Note;
            note.ToolTip=note.Text;
            note.Foreground=Brush(tone is "Amber" or "Red"?tone:"Sub");
            note.Visibility=!show && s.Note!="" && (ended==0 || tone is "Amber" or "Red") ?
                Visibility.Visible:Visibility.Collapsed;
        }
        Update();
        if(ended==0)readings.Add(Update);
        FrameworkElement heading=RoundIcon(glyph,"Blue","AccentSoft");
        if(narrow && ended!=0)
            return Docked(heading.Space(0,0,12).DockAt(Dock.Left),Stack(body,labels.Space(0,7)));
        return Docked(labels.Space(10).DockAt(Dock.Right),heading.Space(0,0,13).DockAt(Dock.Left),body);
    }
    readonly Dictionary<(string Id,bool Receiving),Window> detailsOpen=new();
    void TaskDialog(DirectWork work)
    {
        var key=(work.Id,work.Receiving);
        if(detailsOpen.TryGetValue(key,out var visible))
        {
            if(visible.WindowState==WindowState.Minimized)visible.WindowState=WindowState.Normal;
            visible.Activate();
            return;
        }
        var dialog=Dialog("任务详情",this,548);
        var hub=Engine;
        var status=Text("",15,"Ink",true,true);
        var note=Hint("");
        var time=Text("",12,"Sub",false,true);
        var actions=Stack();
        var packet=work.Packet;
        var source=work.Receiving?"来自 "+work.PeerName:
            Station.OriginName(work.Origin)+"    ·    "+work.Request?.Project+"    /    "+work.PeerName;
        var body=Stack(Text(work.Title,21,"Ink",true,true),
            Hint(source+"    ·    "+ToolText(packet.Operation)+"    ·    "+LaneText(work.Lane)),
            Surface(Stack(status,note,time.Space(0,8)),15,"Back").Space(0,16),
            Text("输入",13,"Sub").Space(0,16),Text(packet.Files[0].Name+"    ·    共 "+packet.Files.Length+" 个文件",14,"Ink",false,true).Space(0,5),
            Text("任务编号",13,"Sub").Space(0,16),CopyLine(work.Id,14,"Ink").Space(0,5),actions);
        var buttons=new WrapPanel();
        string previous="";
        void Refresh()
        {
            var x=hub.Journal.Find(work.Id,work.Receiving)!;
            var reading=hub.ReadTask(x);
            status.Text=reading.Label;
            status.Foreground=Brush(TaskTone(reading.State));
            note.Text=reading.Note;
            time.Text=When(x.Created)+(x.Receiving?" 接收":" 发起")+"    ·    "+When(x.Updated)+" 更新"+
                (reading.ConfirmedAt is {} at?"    ·    执行端确认 "+When(at):"");
            var mode=x.State+"|"+x.Cancel+"|"+x.Retrieved;
            if(previous==mode)return;
            previous=mode;
            actions.Children.Clear();buttons.Children.Clear();
            if(x.State=="done")
            {
                string folder=x.Receiving?Path.Combine(hub.Journal.Base,"runs",x.Id,"outputs"):x.OutputDir!;
                actions.Children.Add(Text("输出目录",13,"Sub").Space(0,16));
                actions.Children.Add(Text(folder,13,"Ink",false,true).Space(0,5));
                buttons.Children.Add(Primary("打开文件夹",()=>OpenResult(folder)).Space(0,0,10));
                buttons.Children.Add(Small("复制路径",()=>Clipboard.SetText(folder),"Take").Space(0,0,10));
            }
            else if(x.State=="hold" && (x.Receiving || x.Peer==station!.Identity.Key && hub.Journal.Find(x.Id,true)?.State=="hold"))
                buttons.Children.Add(Small("核对后释放",()=>
                {
                    if(!Confirm("释放占用","已检查本机工作进程确实停止？本次记为失败，不会重跑。"))return;
                    hub.Resolve(hub.Journal.Find(x.Id,true)!);
                    if(!x.Receiving)hub.Retry(x.Id);
                    Refresh();
                },"Take").Space(0,0,10));
            else if(!x.Terminal && !x.Cancel)
                buttons.Children.Add(Small("停止任务",()=>
                {
                    if(!Confirm("停止任务","将请求停止此任务的处理进程，已写出的文件会保留。"))return;
                    if(x.Receiving)hub.CancelHere(x);else hub.Cancel(x.Id);
                    Refresh();
                },"Take").Space(0,0,10));
            if(!x.Receiving && !x.Terminal && x.State is "hold" or "checking")
            {
                buttons.Children.Add(Small(x.Outputs==null?"重新核对":"继续取回",()=>hub.Retry(x.Id),"Take").Space(0,0,10));
                if(x.Cancel && x.Outputs==null && x.Peer!=station!.Identity.Key)
                    buttons.Children.Add(Small("人工关闭",()=>
                    {
                        if(!Confirm("人工关闭","请先在执行端核对工作是否已停止。关闭后主机将不再等待回执，远端进程可能仍在运行。确认已核对？"))return;
                        hub.CloseAfterReview(x.Id); Refresh();
                    },"Take").Space(0,0,10));
            }
            buttons.Children.Add(Small("复制任务号",()=>Clipboard.SetText(x.Id)));
        }
        Refresh();body.Children.Add(buttons.Space(0,22));
        var timer=Timer(1000,Refresh);
        dialog.Content=Scroll(body.Space(23,21,21,23));
        detailsOpen[key]=dialog;
        dialog.Closed+=(_,_)=>{timer.Stop();detailsOpen.Remove(key);};
        dialog.PreviewKeyDown+=(_,e)=>{if(e.Key==Key.Escape)dialog.Close();};
        dialog.Show();
    }
}
