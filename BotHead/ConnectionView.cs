using System.Windows;
using System.Windows.Controls;
using System.Windows.Automation;
using System.Windows.Threading;
using static BotHead.Ui;
namespace BotHead;

// Shared by the native workbench and the older workspace window. The normal
// view shows real choices and last checks, never a catalog of subscriptions.
internal sealed partial class ResourceWindow
{
    bool otherShown,pausedShown;
    string openLink="",confirmRemoval="",removalCheck="",returnFocus="";
    void ResetConnectionView()
    {
        otherShown=pausedShown=false;
        openLink=confirmRemoval=removalCheck=returnFocus="";
    }
    bool BackFromConnection()
    {
        if(confirmRemoval!=""){confirmRemoval=removalCheck="";returnFocus=openLink;}
        else if(openLink!=""){returnFocus=openLink;openLink="";}
        else if(otherShown){otherShown=false;returnFocus="other";}
        else if(pausedShown){pausedShown=false;returnFocus="stopped";}
        else return false;
        Toast("");RenderStudio();return true;
    }
    static string LastRead(long at)
    {
        if(at<=0 || at>253402300799999)return "待核对";
        var t=DateTimeOffset.FromUnixTimeMilliseconds(at).LocalDateTime;
        return t.ToString(t.Date==DateTime.Today?"HH:mm":"M 月 d 日 HH:mm",CultureInfo.InvariantCulture)+" 核对";
    }
    static FrameworkElement ResourceMark(string key)
    {
        var (symbol,fg,bg)=key switch{
            "flow"=>("\uE8B2","Blue","AccentSoft"),
            "drive"=>("\uE753","Green","SuccessSoft"),
            "colab"=>("\uE950","Amber","CautionSoft"),
            "workstation"=>("\uE7F4","Blue","AccentSoft"),
            "drive-c"=>("\uEDA2","Sub","Tile"),
            _=>("\uE74C","Sub","Tile")};
        return RoundIcon(symbol,fg,bg,39);
    }
    void ConnectionView(Action? devices)
    {
        var all=IsStation?ServiceSnapshot.Items(book).ToArray():book.All.Where(x=>!(book.UltraHidden && ResourceBook.IsUltra(x)) &&
            (book.Connections.ContainsKey(x.Key) || book.Enabled(x))).ToArray();
        var current=all.Where(book.Enabled).OrderBy(x=>x.Key switch{"flow"=>0,"colab"=>1,"drive"=>2,_=>3})
            .ThenBy(book.Rank).ToArray();
        var paused=all.Where(x=>!book.Enabled(x)).ToArray();
        if(openLink!="" && !all.Any(x=>x.Key==openLink))openLink=confirmRemoval="";
        var count=book.Work.Count(w=>w.Active)+book.Slots.Count(s=>s.Alive);
        var activity=LinkButton(count>0?"占用与记录  "+count:"占用与记录",ActivityLog);
        AutomationProperties.SetName(activity,"占用与记录");
        bool needClient=clients.Count>0 && !HasClient;
        string caption=needClient?"先连接你常用的 AI，再回到对话里添加资源。":
            current.Length==0 && paused.Length>0?"已停用的资源可以随时恢复。添加新资源，直接告诉 AI。":
            current.Length==0?"在对话里告诉 AI 想用什么。":
            "添加后，本机工作流可按用途使用现有额度。展开资源可更改或停用。";
        if(IsStation)
            cards.Children.Add(Heading("云端与其他资源",count>0?activity:null));
        else cards.Children.Add(PageTitle("我的资源",caption,activity));
        if(needClient && !IsStation)
        {
            var connect=Primary("连接原生对话",()=>Go(devices==null?3:2));
            connect.HorizontalAlignment=HorizontalAlignment.Left;
            cards.Children.Add(connect.Space(0,0,0,12));
        }
        var list=Stack();
        Button? focus=null;
        FrameworkElement? reveal=null;
        void AddRow(ResourceItem item)
        {
            if(list.Children.Count>0)list.Children.Add(Rule().Space(61));
            bool expanded=openLink==item.Key, on=book.Enabled(item), workflow=book.Workflow(item);
            var shown=book;
            var binding=book.Connections.GetValueOrDefault(item.Key);
            var observation=IsStation?Engine.Vault.Current(book,item.Key):book.Observed.GetValueOrDefault(item.Key);
            var title=Text(item.Name,16,"Ink",true);title.TextTrimming=TextTrimming.CharacterEllipsis;
            string use=binding?.Recipe.Purpose??string.Join("和",item.Kinds.Select(k=>ResourceBook.Kinds.GetValueOrDefault(k,"其他")));
            string sub=binding!=null?use+(binding.Plan!=null?"  ·  "+binding.Plan:"")+
                (observation==null?"":"  ·  "+LastRead(observation.At)):use;
            if(on && !workflow)sub="仅查询  ·  "+sub;
            var desc=CopyLine(sub,13,"Sub");
            var amount=Text("",14,"Ink",true);
            amount.TextTrimming=TextTrimming.CharacterEllipsis;
            amount.MaxWidth=narrow?162:225;
            var next=Small("",()=>{
                Toast("");openLink=expanded?"":item.Key;confirmRemoval=removalCheck="";returnFocus=item.Key;RenderStudio();
            });
            void UpdateLabel()
            {
                if(IsStation)
                {
                    var snapshot=ServiceSnapshot.Read(book,item,Engine.Vault);
                    string state=snapshot.Text();
                    amount.Text=state;
                    amount.ToolTip=state+(snapshot.Occupancy=="unknown"?" · 实际占用未知":"");
                    amount.Foreground=Brush(snapshot.State=="disabled"?"Sub":
                        snapshot.Occupancy is "held" or "running"?"Blue":snapshot.State=="checked"?"Ink":"Amber");
                    desc.Text=(!on || workflow?"":"仅查询  ·  ")+use+(snapshot.Plan!=null?"  ·  "+snapshot.Plan:"")+
                        (snapshot.CheckedAt is {} at?"  ·  "+LastRead(at):"");
                    desc.ToolTip=desc.Text;
                    AutomationProperties.SetHelpText(next,desc.Text+"，"+state);
                    return;
                }
                string status=!on?"已停用":book.Occupied(item)?"占用中":
                    binding!=null?binding.Issue==null && observation==null?"待核对":binding.Result(observation):
                    item.Key=="drive-c"?MachineMeters.Space(meter.DiskFree):
                    item.Key=="workstation"?meter.Fresh?meter.Card:"正在读取":
                    observation?.Fresh==true?observation.Left is decimal n?
                        n.ToString("#,##0.######",CultureInfo.InvariantCulture)+" "+ResourceBook.Unit(item):observation.Text:"待核对";
                if(binding!=null && on && binding.Issue==null && !book.Occupied(item) &&
                    observation!=null && (Now-observation.At is >=900000 or <0 || !observation.Fresh) && status!="待核对")
                    status=binding.Path.Read=="balance"?"上次 "+status:
                        binding.AccountKey!=null?"已记住账号":"已记住用法";
                amount.Text=status;amount.ToolTip=status;
                amount.Foreground=Brush(!on?"Sub":binding?.Issue!=null || status=="待核对"?"Amber":
                    status.StartsWith("已记住",StringComparison.Ordinal)?"Sub":"Ink");
                AutomationProperties.SetHelpText(next,sub+"，"+status+(expanded?"，收起":"，展开"));
            }
            UpdateLabel();readings.Add(UpdateLabel);
            AutomationProperties.SetName(next,"查看 "+item.Name);
            next.Padding=new(8,15,10,15);next.HorizontalContentAlignment=HorizontalAlignment.Stretch;
            var tail=Row(amount,Icon(expanded?"\uE70E":"\uE70D",13).Space(17));
            tail.VerticalAlignment=VerticalAlignment.Center;
            next.Content=Docked(tail.DockAt(Dock.Right),ResourceMark(item.Key).Space(0,0,14).DockAt(Dock.Left),
                Stack(title,desc.Space(0,3)).Space(0,0,9));
            list.Children.Add(next);
            if(returnFocus==item.Key)focus=next;
            if(!expanded)return;
            var controls=new WrapPanel();
            bool removing=confirmRemoval==item.Key;
            string detail=removing?"只移除本机用法。原服务账号、授权和文件都会保留。":
                binding==null?item.Guidance??"使用前核对当前入口和用量。":
                binding.Issue!=null?ConnectionCatalog.ShortIssue(binding.Issue)+"。在原对话核对后继续，原来的选择仍保留。":
                binding.Channel+"  ·  "+(binding.AccountKey!=null?"下次使用时核对同一账号。":
                    item.Key=="colab"?"余额来自当前 CLI，无法确认邮箱。":"已核对"+binding.Scope+"。");
            if(on && !removing)
            {
                detail+="\n"+(workflow?"工作流可按用途使用现有额度，无需逐次确认。":"仅查询。允许后，本机工作流可按用途使用现有额度。");
                var access=Small(workflow?"改为仅查询":"允许工作流",()=>{
                    returnFocus=item.Key;
                    Edit(b=>b.SetWorkflow(shown,item,!workflow));
                    Toast(workflow?"已改为仅查询。":"已允许工作流使用 "+item.Name+"。");
                },"Take");
                controls.Children.Add(access.Space(0,0,9));
            }
            if(binding!=null)
            {
                // Pin confirmation to what was visible when the user pressed
                // Remove. A render or a receipt from a second thread can't
                // transfer that consent to a different binding.
                void Act(string op)
                {
                    JsonObject reply;
                    try
                    {
                        var check=removing?removalCheck:ConnectionTool.ControlTicket(shown,item);
                        reply=ConnectionTool.Manage(vault,binding.Recipe.Id,op,check);
                        book=vault.Read();
                    }
                    catch(InvalidOperationException ex){Toast(ex.Message,true);return;}
                    confirmRemoval=removalCheck="";
                    if(!reply.Flag("changed")){returnFocus=item.Key;RenderStudio();Toast(reply.Str("message"),true);return;}
                    openLink="";
                    if(op=="pause"){pausedShown=true;returnFocus=item.Key;}
                    else if(op=="forget")returnFocus="other";
                    else returnFocus=item.Key;
                    RenderStudio();Toast(reply.Str("message"));
                }
                if(removing)
                {
                    var cancel=Small("取消",()=>{confirmRemoval=removalCheck="";returnFocus=item.Key;RenderStudio();},"Take");
                    controls.Children.Add(cancel);focus=cancel;
                    controls.Children.Add(Small("确认移除",()=>Act("forget"),"Danger").Space(8));
                }
                else
                {
                    if(on && item.Key=="colab" && binding.Path.Read=="balance" && interactive)
                    {
                        controls.Children.Add(ActionButton("更新余额",async()=>{
                            var readingCheck=ConnectionTool.ReadingTicket(shown,item);
                            var answer=await Task.Run(()=>ConnectionTool.Execute(vault,Obj(new{action="remember",id="colab",check=readingCheck})));
                            if(dead)return;
                            book=vault.Read();RenderStudio();
                            Toast(answer.Str("message"),answer.Str("state")!="updated");
                        },"Take").Space(0,0,9));
                    }
                    controls.Children.Add(Small(on?"停用":"恢复",()=>Act(on?"pause":"resume"),"Take"));
                    var remove=Small("移除",()=>{
                        confirmRemoval=item.Key;removalCheck=ConnectionTool.ControlTicket(shown,item);RenderStudio();
                    });
                    remove.Foreground=Brush("Red");controls.Children.Add(remove.Space(7));
                }
            }
            else
            {
                controls.Children.Add(Small("设置",()=>Details(item),"Take"));
                controls.Children.Add(Small("停用",()=>Toggle(item,true)).Space(7));
            }
            reveal=Surface(Stack(Text(detail,13,"Sub",false,true),controls.Space(0,12)),15,"Back").Space(8,0,8,10);
            list.Children.Add(reveal);
        }
        if(current.Length==0 && paused.Length==0)
        {
            var example=Stack(Text("试着对 AI 说",15,"Sub",true),
                Text("“用 BotHead 接上我的 Flow、Colab 和 Google 云盘。”",18,"Ink",true,true).Space(0,12),
                Text("添加后，主机上的对话可以按用途使用已有额度。",13,"Sub",false,true).Space(0,14));
            list.Children.Add(Surface(example,22,"Back").Space(0,5,0,9));
        }
        foreach(var s in current)AddRow(s);
        if(IsStation && current.Length>0)cards.Children.Add(Surface(list,10));
        else cards.Children.Add(list);
        if(paused.Length>0)
        {
            var stopped=Small((pausedShown?"收起已停用":"已停用")+"  "+paused.Length,()=>{
                pausedShown=!pausedShown;openLink=confirmRemoval="";returnFocus="stopped";RenderStudio();
            }).WithIcon(pausedShown?"\uE70E":"\uE70D","Sub",12);
            AutomationProperties.SetName(stopped,"已停用");
            stopped.HorizontalAlignment=HorizontalAlignment.Left;
            if(returnFocus=="stopped")focus=stopped;
            cards.Children.Add(stopped.Space(0,12));
            if(pausedShown)
            {
                list=Stack();cards.Children.Add(list);
                foreach(var s in paused)AddRow(s);
            }
        }
        if(devices!=null)devices();
        if(!IsStation)
        {
        var more=Small(otherShown?"收起其他资源":"其他资源",()=>{
            otherShown=!otherShown;returnFocus="other";openLink=confirmRemoval="";RenderStudio();
        }).WithIcon(otherShown?"\uE70E":"\uE70D","Sub",12);
        AutomationProperties.SetName(more,"其他资源");more.Foreground=Brush("Sub");
        more.HorizontalAlignment=HorizontalAlignment.Left;
        if(returnFocus=="other")focus=more;
        cards.Children.Add(more.Space(0,19));
        if(otherShown)OtherResources();
        }
        returnFocus="";
        if(focus!=null || reveal!=null)Dispatcher.BeginInvoke(DispatcherPriority.Loaded,new Action(()=>{
            if(dead || !IsVisible || page!=(IsStation?0:1))return;
            if(focus?.IsVisible==true && IsActive)focus.Focus();
            if(reveal?.IsVisible==true && focus!=null)reveal.BringIntoView();
        }));
    }
}
