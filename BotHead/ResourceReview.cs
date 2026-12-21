using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using static BotHead.Ui;

namespace BotHead;

internal sealed partial class ResourceWindow
{
    Action? updateChoice;

    void RenderSide()
    {
        // Preserve the scroll position and keyboard focus while live counters change.
        side.Children.Clear();
        var pending = book.Work.Where(w => w.Active).OrderBy(w=>w.State == "opened").ToArray();
        var history = book.Work.Where(w => !w.Active).ToArray();
        bool blank = !book.All.Any(book.Enabled);
        if (vault.Practice)
        {
            var complete = history.Any(w=>w.State=="done");
            var guide = Stack(Text(complete ? "练习完成" : pending.Length > 0 ? "第二步  ·  接手并填回执" :
                "第一步  ·  试做一段配乐",16,"Ink",true),
                Hint(complete ? "原对话可用申请编号取回你填写的结果。退出练习后，按需开启真实资源。" :
                    pending.Length > 0 ? "打开申请，点「我来接手」。填一句结果，再点「确认完成」。" :
                    "已在练习环境开启音乐。看完推荐，点下方「试提一份申请」。"));
            if (complete) guide.Children.Add(Small("回到自己的资源",Close,"Positive").Space(0,12));
            side.Children.Add(Box(guide,16,"SuccessSoft").Space(0,0,0,14));
        }
        else if (blank && pending.Length == 0)
        {
            var tryIt = Small("试用演示", Practice, "Positive").WithIcon("\uE768","OnAccent",13);
            tryIt.HorizontalAlignment = HorizontalAlignment.Left;
            var guide = Stack(Text("第一次用 BotHead？",16,"Ink",true),
                Hint("用一段配乐体验申请和收回结果。无需登录，不改设置，不花积分。"), tryIt.Space(0,13));
            side.Children.Add(Box(guide,17,"AccentSoft").Space(0,0,0,14));
        }
        if (pending.Length > 0)
        {
            var inbox = Stack(Row(Text("需要你处理", 16, "Ink", true), Tag(pending.Length.ToString(),"Amber","CautionSoft").Space(8)));
            foreach (var w in pending.Take(3)) inbox.Children.Add(TaskRow(w).Space(0,8));
            if (pending.Length > 3) inbox.Children.Add(Small("全部申请", History).Space(0,8));
            side.Children.Add(Box(inbox,16).Space(0,0,0,14));
        }
        var view = Stack(Docked(Tag("只读预览", "Blue","AccentSoft").DockAt(Dock.Right),
            Text("AI 能看到什么",17,"Ink",true)));
        view.Children.Add(Text("选一个任务，预览对话能查到的首选资源。",13,"Sub",false,true).Space(0,7));
        var picker = Small("",()=>{ },"Take");
        picker.Content = Docked(Icon("\uE70D",12).DockAt(Dock.Right),
            Text(ResourceBook.Kinds[kind] + "  ·  " + Example(kind),13,"Ink",true));
        picker.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        picker.Padding = new(12,9,12,9);
        AutomationProperties.SetName(picker,"选择预览任务");
        picker.Click += (_,_) => Popup(picker, ResourceBook.Kinds.Select(pair =>
            (pair.Value + "   " + Example(pair.Key), pair.Key==kind, (Action)(()=>{ kind = pair.Key; RenderSide(); }))));
        view.Children.Add(picker.Space(0,15));
        view.Children.Add(Docked(Switch(includeOnline, "预览中考虑在线资源", ()=>
        {
            includeOnline = !includeOnline;
            RenderSide();
        }).DockAt(Dock.Right), Text("也考虑在线资源",13)).Space(0,3));
        var result = Text("",16,"Ink",true,true);
        var explanation = Text("",13,"Sub",false,true);
        var eyebrow = Text("",12,"Blue",true);
        var panel = Box(Stack(eyebrow, result.Space(0,5), explanation.Space(0,5)),14,"MutedSoft");
        panel.BorderThickness = new(0);
        var use = Small("试提一份申请", Trial, "Positive");
        use.ToolTip = "仅在练习窗口中模拟申请，不发送数据或打开网站";
        var linkState = Text("",12,"Sub");
        linkState.Visibility = Visibility.Collapsed;
        void CopySample(bool request)
        {
            Clipboard.SetText(Question(request));
            linkState.Text = (request ? "已复制申请示例" : "已复制问法") + "，回到原生对话粘贴后发送。";
            linkState.Visibility = Visibility.Visible;
        }
        var copy = Small("复制问法", ()=>CopySample(false), "Take");
        var request = Small("复制申请示例",()=>CopySample(true));
        request.ToolTip = "仅复制文字。粘贴并发送给已连接的原生对话后，需回到这里确认申请。";
        updateChoice = () =>
        {
            var c = ResourcePolicy.Recommend(book,kind,includeOnline,meter);
            use.IsEnabled = c.Found;
            request.IsEnabled = c.Found;
            var s = c.ResourceItem;
            if (s != null)
            {
                var a = book.Rule(s);
                result.Text = s.Key == "workstation" ? meter.Card : s.Name;
                eyebrow.Text = s.Local ? "本地优先" : "需你确认  /  " + s.Channel;
                eyebrow.Foreground = Brush(s.Local ? "Green":"Blue");
                panel.Background = Brush(s.Local ? "SuccessSoft":"AccentSoft");
                explanation.Text = s.Key switch
                {
                    "workstation" => meter.Line + "。开工前仍要核对。",
                    "drive-c" => "可用 " + MachineMeters.Space(meter.DiskFree) + "。未读取文件。",
                    _ => s.Fee + "。" + (ResourceBook.Fresh(a,Now)
                        ? "最近记录 " + QuotaReading.Show(a.Left!.Value) + " " + ResourceBook.Unit(s) + "，使用前再核对。"
                        : c.Explanation)
                };
            }
            else
            {
                bool busy = c.Status == "wait" || c.Status == "limit";
                result.Text = busy ? "暂时不能安排" : blank ? "尚未开放资源" : "暂无匹配资源";
                eyebrow.Text = blank ? "首次设置" : "查询结果";
                eyebrow.Foreground = Brush("Sub");
                explanation.Text = blank ? "开启左侧的一项开关，这里就会显示推荐结果。" : c.Explanation;
                panel.Background = Brush("MutedSoft");
            }
        };
        updateChoice();
        view.Children.Add(panel.Space(0,5));
        if (vault.Practice) view.Children.Add(use.Space(0,13));
        else if (!blank) view.Children.Add(Row(copy,request.Space(6)).Space(0,13));
        linkState.Text = "";
        linkState.TextWrapping = TextWrapping.Wrap;
        view.Children.Add(linkState);
        side.Children.Add(Box(view,18));
        if (pending.Length == 0)
        {
            var title = Docked(Small("记录", History).DockAt(Dock.Right), Text("任务申请",16,"Ink",true));
            var inbox = Stack(title);
            if (history.Length > 0)
                foreach (var w in history.Take(2)) inbox.Children.Add(TaskRow(w).Space(0,6));
            else inbox.Children.Add(Text("收到申请后，你可以先看要求和费用，再决定是否接手。",13,"Sub",false,true).Space(0,7));
            side.Children.Add(Box(inbox,18).Space(0,14));
        }
        else side.Children.Add(Small("查看全部工作记录", History).Space(0,8));
        if (!vault.Practice)
        {
            var tip = Docked(Icon("\uE72E",15,"Sub").Space(0,3,9).DockAt(Dock.Left),
                Text("关闭的资源不发给 AI。预览和申请都不会上传素材、生成内容或消耗积分。",12,"Sub",false,true));
            side.Children.Add(tip.Space(7,17,6,0));
            if (!blank || pending.Length>0) side.Children.Add(Small("试用演示",Practice).WithIcon("\uE768","Sub",13).Space(0,8));
        }
    }

    internal static string Example(string purpose) => purpose switch
    {
        "compute"=>"计算一批数据", "image"=>"制作一张海报", "video"=>"制作视频样片", "music"=>"给片段配乐",
        "code"=>"开发新功能", "api"=>"检查 API 预算", "storage"=>"存放项目素材", _=>"查其他资源"
    };
    string Question(bool request = false) => $"我要{Example(kind)}。用 BotHead 的 resource_find 查询 {kind}，" +
        (includeOnline ? "可以考虑已允许的在线资源" : "只考虑本机") + (request ?
        "。有合适的首选就用 resource_prepare 提交一份待我确认的申请，告诉我费用来源和回执编号。只登记一次，不执行、不上传、不轮询。没有就说明原因。" :
        "。只告诉我首选和费用来源，暂不申请，不执行。");

    void Practice()
    {
        var demo = new ResourceWindow(ResourceVault.Rehearsal())
        {
            Owner = this, Width = ActualWidth, Height = ActualHeight,
            WindowStartupLocation = WindowStartupLocation.CenterOwner
        };
        demo.ShowDialog();
    }
    void Trial()
    {
        Require(vault.Practice, "请先进入练习模式。");
        var candidate = ResourcePolicy.Recommend(book,kind,includeOnline,meter);
        if (candidate.ResourceItem is not { } s) return;
        string route = book.Rule(s).Revision;
        var api = new ResourceMcp(vault, MeterReader.Poll);
        var w = Obj(api.Execute("resource_prepare",Obj(new { route, kind, title="练习 · " + Example(kind),
            brief="本机练习单。只用于熟悉申请、接手和回执，不需要打开网页或花费额度。",requestId="trial-"+Id() })));
        book = vault.Read();
        Render();
        right.ScrollToTop();
        Review(book.Work.Single(x=>x.Id == w.Str("receipt")));
    }
    static string Phase(ResourceSlip w) => w.State switch
    {
        "review"=>"待确认", "opened"=>"已接手", "done"=>"已完成", "expired"=>"已失效", _=>"已关闭"
    };
    Button TaskRow(ResourceSlip w)
    {
        var b = Small("", () => Review(w));
        b.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        b.Padding = new(7);
        var s = w.SuggestedName ?? book.Find(w.Route)?.Name ?? "已移除";
        var text = Text(w.Title,13,"Ink",true);
        text.ToolTip = w.Title;
        b.Content = Docked(Tag(Phase(w), w.Active ? "Amber" : "Sub", w.Active ? "CautionSoft" : "Tile").DockAt(Dock.Right),
            Stack(text,Text(s+"   ·   "+When(w.Created),12,"Sub")).Space(0,0,6));
        AutomationProperties.SetName(b,w.Title+"，"+Phase(w));
        return b;
    }

    void History()
    {
        var list = Stack(Text("本机申请",20,"Ink",true),
            Hint("最多保留最近 160 条。只在你确认完成后，回执才会带上填写的结果。"));
        foreach(var w in book.Work) list.Children.Add(TaskRow(w).Space(0,7));
        if (book.Work.Count == 0) list.Children.Add(Text("还没有资源申请。",14,"Sub").Space(0,20));
        Sheet("本机申请",list);
    }

    void Review(ResourceSlip w)
    {
        var s = book.Find(w.Route);
        var trial = vault.Practice;
        var window = Dialog("任务申请", this, 510);
        var body = Stack(Row(Tag((trial ? "练习  ·  " : "来自对话  ·  ")+Phase(w)), Text(When(w.Created,true),12,"Sub").Space(12)),
            Text(w.Title,20,"Ink",true,true).Space(0,12),
            Text((s?.Name ?? w.SuggestedName ?? "")+"    ·    "+ ResourceBook.Kinds[w.Kind],14,"Blue",true,true).Space(0,5));
        if (s != null && w.Reported is decimal proposed)
        {
            string unit = ResourceBook.Unit(s);
            var prior = w.PreviousLeft is decimal was ? QuotaReading.Show(was)+" "+unit : "未知";
            body.Children.Add(Box(Stack(Text("原记录   "+prior,13,"Sub"),
                Text("提议更新为  "+QuotaReading.Show(proposed)+" "+unit,17,"Ink",true,true).Space(0,5)),14,"MutedSoft").Space(0,14));
            if (s.Site!=null && !trial && w.Active)
                body.Children.Add(Small(SiteText(s),()=>Official(s),"Take").Space(0,12));
        }
        else if (s != null)
        {
            var spend = w.Expected is decimal n ? "预计用量 " + QuotaReading.Show(n) + " " + ResourceBook.Unit(s) : "用量未估算";
            body.Children.Add(Hint(s.Local ? s.Fee : s.Fee+"。"+spend+"。请以服务页面为准。"));
        }
        if (w.Brief != "")
            body.Children.Add(Box(Text(w.Brief,14,"Ink",false,true),13,"MutedSoft").Space(0,14));
        if (w.Result != null) body.Children.Add(Text(w.Result,13,"Sub",false,true).Space(0,10));
        if (!w.Active)
        {
            if (!trial && ResourcePolicy.Current(book,w))
            {
                var get = Small("复制回执问法", () => Clipboard.SetText(
                    "请用 BotHead 的 resource_receipt 查询回执 " + w.Id + "，只告诉我状态和结果，不要重复申请。"),"Take");
                get.HorizontalAlignment = HorizontalAlignment.Left;
                body.Children.Add(get.Space(0,17));
            }
            window.Content = Scroll(body.Space(22,22,22,22));
            window.ShowDialog();
            return;
        }
        var buttons = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right };
        var observed = s == null ? null : book.Rule(s);
        var remaining = Input("",256);
        AutomationProperties.SetName(remaining,"完成后余额");
        void Finish(bool done,string? result=null)
        {
            decimal? left = null;
            if(done && remaining.Text.Trim().Length>0 && s!=null)
                left = QuotaReading.Parse(remaining.Text,s) ?? throw new InvalidOperationException("请仅填剩余数值，也可以留空。");
            Edit(b=>ResourcePolicy.Finish(b,w.Id,done,result,left,observed));
            window.Close();
        }
        if (w.State == "review")
        {
            if (w.Reported!=null) body.Children.Add(Hint("数字来自对话。请先对照官方页面，只确认当前剩余量。确认后允许该资源的对话可查到这笔记录。"));
            else if (w.Suggestion) body.Children.Add(Hint("确认后只登记名称和用途。默认关闭，需要你另行开启。"));
            else body.Children.Add(Hint(trial ? "这次只练习。接手后可填一份回执。" :
                "以上是来自对话的文字。接手只登记占用，不会替你提交内容或打开网页。待确认申请 30 分钟后失效。"));
            buttons.Children.Add(Small("拒绝",()=>Finish(false)).Space(0,0,10));
            buttons.Children.Add(Small(w.Reported!=null ? "已核对，更新余额" : w.Suggestion ? "登记并保持关闭" : "我来接手",()=>
            {
                if(!w.Booking) { Finish(true); return; }
                Edit(b=>ResourcePolicy.Open(b,w.Id,meter));
                window.Close();
                Review(book.Work.Single(x=>x.Id==w.Id));
            },"Positive"));
        }
        else
        {
            bool visible = ResourcePolicy.Current(book,w);
            var options = new WrapPanel();
            if (!trial && visible && s?.Site != null)
                options.Children.Add(Small(SiteText(s), ()=>
                {
                    Require(ResourcePolicy.Current(vault.Read(),w), "权限已变更。");
                    Official(s);
                },"Take").Space(0,12,12));
            if (!trial && visible) options.Children.Add(Small("复制任务要求",()=>Clipboard.SetText(w.Brief)).Space(0,12));
            body.Children.Add(options);
            var result = Input("",512);
            AutomationProperties.SetName(result,"回执摘要");
            result.AcceptsReturn = true;
            result.TextWrapping = TextWrapping.Wrap;
            result.Height = 76;
            body.Children.Add(Hint(trial ? "试填一句结果，例如「配乐初稿已完成」。这里只会生成练习回执。" :
                visible ? "写给原对话的结果（可留空）。只写摘要或文件位置，避免粘贴登录链接或密钥。" :
                "许可已变化，本次结果不会再发给 AI。请在原服务自行确认是否停止。"));
            if (visible) body.Children.Add(result.Space(0,8));
            if(!trial && visible && s != null && ResourceBook.Unit(s) != "")
            {
                remaining.Width = 118;
                var field = Row(remaining,Text(ResourceBook.Unit(s),13,"Sub").Space(8));
                body.Children.Add(Docked(field.DockAt(Dock.Right),Text("最新剩余量（可选）",13,"Ink",true)).Space(0,15));
                body.Children.Add(Hint("填官方页面显示的剩余量。留空会让任务前的旧余额失效，不按预计用量扣减。"));
            }
            buttons.Children.Add(Small("结束并释放",()=>Finish(false)).Space(0,0,8));
            if(visible) buttons.Children.Add(Small("确认完成",()=>Finish(true,result.Text),"Positive"));
        }
        body.Children.Add(buttons.Space(0,20));
        window.Content = Scroll(body.Space(22,22,22,22));
        window.ShowDialog();
        book = vault.Read();
        Render();
    }
}
