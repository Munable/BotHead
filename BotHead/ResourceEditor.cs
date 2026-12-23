using System.Windows;
using System.Windows.Controls;
using System.Windows.Automation;
using static BotHead.Ui;

namespace BotHead;

internal sealed partial class ResourceWindow
{
    static TextBlock Hint(string value) => Text(value,13,"Sub",false,true).Space(0,7);
    static TextBox Input(string value, int maximum) => new() { Text = value, MaxLength = maximum };
    bool Confirm(string title, string message) => MessageBox.Show(this,message,"BotHead  ·  "+title,MessageBoxButton.OKCancel,
        MessageBoxImage.Question,MessageBoxResult.Cancel) == MessageBoxResult.OK;

    void Sheet(string title, FrameworkElement body, int width = 490)
    {
        var dialog = Dialog(title,this,width);
        dialog.Content = Scroll(body.Space(22,22,22,22));
        dialog.ShowDialog();
    }
    static void Official(ResourceItem item)
    {
        ResourceWeb.Launch(ResourceWeb.Address(item));
    }
    static string SiteText(ResourceItem s) => s.Key switch
    {
        "cloud" => "查看官方权益", "agy" => "查看额度说明", _ when s.Custom => "打开网页", _ => "打开 "+s.Name
    };

    void Details(ResourceItem s)
    {
        var window = Dialog(s.Name,this,495);
        var a = book.Rule(s);
        var unit = ResourceBook.Unit(s);
        var initialTier = book.Tier;
        var title = Text(s.Key == "workstation" ? meter.Card : s.Name,21,"Ink",true,true);
        var info = Stack(title, Hint(ResourceBook.Describe(s)));
        if (s.Site != null && !vault.Practice)
        {
            var visit = Small(SiteText(s),()=>Official(s),"Take").WithIcon("\uE8A7","Blue",13);
            visit.ToolTip = s.Site;
            var site = modern ? Stack(CopyLine(new Uri(ResourceWeb.Address(s)).IdnHost,14,"Ink"), Text("在默认浏览器打开",12,"Sub")) :
                Stack(Text(book.Grant(s),14,"Ink",true), Text("仅为套餐参考",12,"Sub"));
            info.Children.Add(Box(Docked(visit.DockAt(Dock.Right),site),13,"MutedSoft").Space(0,16));
        }
        TextBox? website = null;
        if (s.Custom && !s.Local)
        {
            website = Input(s.Site ?? "",384);
            AutomationProperties.SetName(website,"网页地址（选填）");
            info.Children.Add(Text("网页地址（选填）",14,"Ink",true).Space(0,16));
            info.Children.Add(website.Space(0,6));
            info.Children.Add(Hint("请填公开的 HTTPS 网址。更改后清空旧余额，需重新打开资源开关。"));
        }
        bool busy = a.Busy;
        var number = Input(a.Left is decimal amount ? QuotaReading.Show(amount) : "",256);
        var rank = Input(book.Rank(s).ToString(),2);
        var clear = Small("清空",()=>number.Clear());
        AutomationProperties.SetName(number,"剩余额度");
        AutomationProperties.SetName(rank,"同类优先顺序");
        rank.Width = 62;
        rank.TextAlignment = TextAlignment.Center;
        bool hasBalance = unit.Length > 0;
        string source = a.Source;
        bool verified = false;
        if (hasBalance)
        {
            string last = a.Left == null ? "还没有余额记录" :
                (ResourceBook.Fresh(a,Now) ? "记录于 " : "旧记录 · ") + When(a.AsOf,true) + "  " + a.Source;
            string caption = s.Key == "drive" ? "可用空间" : "剩余额度";
            info.Children.Add(Docked(Text(last,12,"Sub").DockAt(Dock.Right),Text(caption,14,"Ink",true)).Space(0,18));
            var read = Small("粘贴数值",()=>
            {
                if (!Clipboard.ContainsText()) throw new InvalidOperationException("请先复制页面中显示的剩余数值。");
                var n = QuotaReading.Parse(Clipboard.GetText(),s);
                if (n == null) throw new InvalidOperationException("没有识别出唯一的剩余值。请只选中余额数字，再复制一次。");
                number.Text = QuotaReading.Show(n.Value);
                source = "手动粘贴";
                verified = true;
            });
            var tools = Row(Text(unit,13,"Sub").Space(9,0,8),read,clear);
            info.Children.Add(Docked(tools.DockAt(Dock.Right),number).Space(0,8));
            info.Children.Add(Hint(ResourceWeb.Direct(s) ? "可留空。旧余额只作参考，网页入口始终保留。" :
                "只填当前剩余数值。留空表示未知，超过 24 小时须重新核对。"));
            number.TextChanged += (_,_)=> { source = "手动填写"; verified = true; };
            if(a.Left != null)
            {
                Button verify = null!;
                verify = Small("刚核实，数值未变",()=>
                {
                    source = "人工核对";
                    verified = true;
                    verify.Content = "保存后更新时间";
                },"Take");
                verify.HorizontalAlignment = HorizontalAlignment.Left;
                info.Children.Add(verify.Space(0,8));
            }
        }
        if (s.Key == "workstation")
            info.Children.Add(Box(Stack(Text(meter.Gpu.Length > 0 ? meter.Gpu : "本机硬件",14,"Ink",true,true),
                Hint(meter.Line),Hint($"总显存 {MachineMeters.Space(meter.VideoTotal)}    总内存 {MachineMeters.Space(meter.RamTotal)}"),
                Hint(meter.ComputeStatus)),14,"MutedSoft").Space(0,15));
        var orderHint = Stack(Text("同类优先顺序",14,"Ink",true),Text("1 最优先，99 最后。同序沿用列表顺序。",12,"Sub",false,true));
        info.Children.Add(Docked(rank.DockAt(Dock.Right),orderHint).Space(0,19));
        var hold = new CheckBox { Content="这项资源正在另作他用，暂不推荐", IsChecked=busy };
        info.Children.Add(hold.Space(0,19));
        info.Children.Add(Hint("调整顺序或占用会使待确认申请失效。访问开关单独控制。"));
        var save = Small("保存",()=>
        {
            if (!int.TryParse(rank.Text.Trim(), out int index) || index is < 1 or > 99)
                throw new InvalidOperationException("顺序请填 1 到 99 的整数。");
            decimal? left = null;
            if (hasBalance && number.Text.Trim().Length > 0)
                left = QuotaReading.Parse(number.Text,s) ?? throw new InvalidOperationException("请输入非负数值，最多保留四位小数。");
            var holdNow = hold.IsChecked == true;
            Edit(b=>
            {
                Require(b.Rule(s)==a && b.Tier==initialTier, "资源已经更新，请重新打开。");
                b.Set(s,a with { Busy=holdNow, Priority=index == s.Order ? null : index, Left=left,
                    AsOf=left == null ? 0 : verified ? Now : a.AsOf, Source=left == null ? "" : source });
                if (website != null) b.SetWebsite(s,website.Text);
            });
            window.Close();
        },"Positive");
        var bottom = Docked(Row(Small("取消",window.Close),save.Space(10)).DockAt(Dock.Right));
        if (s.Custom)
        {
            var remove = Small("移除",()=>
            {
                if (!Confirm("移除资源", "删除此资源及其本机申请记录？")) return;
                Edit(b=>b.Remove(s));
                window.Close();
            },"Danger");
            remove.HorizontalAlignment = HorizontalAlignment.Left;
            bottom.Children.Add(remove);
        }
        info.Children.Add(bottom.Space(0,22));
        window.Content = Scroll(info.Space(23,22,23,22));
        window.ShowDialog();
    }

    void Plan()
    {
        var w = Dialog("Google AI Ultra",this,492);
        int tier = book.Tier;
        bool hide = book.UltraHidden;
        var picker = Small("Ultra  " + tier + "×   ▾",()=>{},"Take");
        picker.Click += (_,_)=>Popup(picker,new[]{5,20}.Select(n=>("Ultra "+n+"×",tier==n,(Action)(()=>
        {
            tier = n; picker.Content = "Ultra  "+n+"×   ▾";
        }))));
        var conceal = new CheckBox { Content="对工作 AI 关闭整个 Google AI Ultra 订阅",IsChecked=hide };
        var save = Small("保存",()=>
        {
            bool next = conceal.IsChecked == true;
            if(next != book.UltraHidden || tier != book.Tier)
            {
                string why = next ? "本机将停用整个订阅，保留记住的账号。恢复订阅后仍需逐项启用。已打开的网站不会关闭。" :
                    hide ? "恢复显示后，按需启用各项资源。" :
                    "已接入的账号和实查结果不变。其余套餐项目会清空旧余额并关闭。";
                if(!Confirm("更新套餐",why)) return;
                Edit(b=>b.SetPlan(tier,next));
            }
            w.Close();
        },"Positive");
        var compare = Small("核对 Google 官方权益",()=> Process.Start(new ProcessStartInfo("https://one.google.com/about/google-ai-plans/"){UseShellExecute=true}),"Take");
        compare.HorizontalAlignment = HorizontalAlignment.Left;
        var controls = Row(Small("取消", w.Close),save.Space(10));
        controls.HorizontalAlignment = HorizontalAlignment.Right;
        w.Content = Scroll(Stack(Text("Google AI Ultra",21,"Ink",true),
            Hint("套餐仅供参考。各服务单独授权，密码只在 Google 官方界面输入。"),
            Docked(picker.DockAt(Dock.Right),Text("我的套餐",14,"Ink",true)).Space(0,20),
            compare.Space(0,8),Rule().Space(0,20),conceal.Space(0,17),
            Hint("各项额度独立核对。Cloud 赠金默认关闭，不会作为其他服务的备用付款方式。"),
            controls.Space(0,22)).Space(22,22,22,22));
        w.ShowDialog();
    }

    void Add()
    {
        var w = Dialog("添加资源",this,452);
        var title = Input("",42);
        var website = Input("",384);
        AutomationProperties.SetName(website,"网页地址（选填）");
        var details = Input("",360);
        details.AcceptsReturn=true;details.MinHeight=76;details.TextWrapping=TextWrapping.Wrap;
        string key = "other";
        var choose = Small("其他  ▾",()=>{},"Take");
        choose.Click += (_,_)=>Popup(choose,ResourceBook.Kinds.Select(p=>(p.Value,p.Key==key,
            (Action)(()=>{key=p.Key; choose.Content=p.Value+"  ▾";}))));
        var local = new CheckBox { Content="只在本机使用，不需要在线服务" };
        local.Checked+=(_,_)=>website.IsEnabled=false;
        local.Unchecked+=(_,_)=>website.IsEnabled=true;
        var save = Small("添加", () =>
        {
            Edit(b=>b.AddForWorkflow(title.Text,key,local.IsChecked==true,details.Text,local.IsChecked==true?null:website.Text));
            w.Close();
            left.Dispatcher.BeginInvoke(()=>left.ScrollToEnd());
        },"Positive");
        save.IsDefault = true;
        var controls = Row(Small("取消",w.Close),save.Space(10));
        controls.HorizontalAlignment = HorizontalAlignment.Right;
        var body = Stack(Text("添加自己的资源",20,"Ink",true),
            Hint("添加即允许本机工作流按用途使用现有额度。请勿填写登录链接、密钥或密码。"),
            Text("资源名称",14,"Ink",true).Space(0,19),title.Space(0,6),
            Text("网页地址（选填）",14,"Ink",true).Space(0,14),website.Space(0,6),
            Hint("填公开的 HTTPS 网址即可在默认浏览器打开。"),
            Text("使用条件（选填）",14,"Ink",true).Space(0,14),details.Space(0,6),
            Docked(choose.DockAt(Dock.Right),Text("主要用途",14,"Ink",true)).Space(0,14),
            local.Space(0,16),controls.Space(0,20));
        w.Content = Scroll(body.Space(22,22,22,22));
        w.Loaded += (_,_)=>title.Focus();
        w.ShowDialog();
    }

    void Connect()
    {
        var dialog = Dialog("连接原生对话",this,512);
        var body = Stack(Text("连接原生对话",21,"Ink",true),
            Hint("为这台电脑单独添加 bothead-resources。本机入口不需要开启局域网，不会替换原有的派活连接。"));
        foreach (var name in new[]{"codex","antigravity"})
        {
            var status = Text("正在核对…",12,"Sub",false,true);
            Button button = null!;
            button = AsyncBtn("连接",async ()=>
            {
                var current = await Integration.Check(name,true);
                if (current.State == "moved" && !Confirm("更换入口", "旧的资源入口将改指向这个安装位置。")) return;
                if (current.State == "current") {status.Text=current.Message; button.Content="已连接"; return;}
                Require(current.CanRegister,current.Message);
                Directory.CreateDirectory(Home);
                await Integration.Register(name,true);
                button.Content = "已连接";
                _ = button.Dispatcher.BeginInvoke(()=>button.IsEnabled=false);
                status.Text = "已关联。新建对话或刷新工具后使用。";
            },"Take");
            body.Children.Add(Box(Docked(button.DockAt(Dock.Right),Stack(Text(AppName(name),15,"Ink",true),status).Space(0,0,10)),13).Space(0,12));
            button.IsEnabled = false;
            async Task Load()
            {
                var r = await Integration.Check(name,true);
                status.Text = r.Message;
                button.IsEnabled = r.CanRegister && r.State != "current";
                button.Content = r.State switch { "current"=>"已连接", "moved"=>"更换", _=>"连接" };
            }
            _ = Load();
        }
        var copy = Small("复制这句试试",()=>Clipboard.SetText(Question()),"Positive");
        body.Children.Add(Text("回到原生对话",15,"Ink",true).Space(0,20));
        body.Children.Add(Box(Text(Question(),13,"Ink",false,true),12,"MutedSoft").Space(0,9));
        body.Children.Add(copy.Space(0,10));
        body.Children.Add(Hint("支持标准 MCP 的客户端也可使用当前程序和参数 --resource-mcp。原生客户端的连接授权由你确认。"));
        dialog.Content = Scroll(body.Space(22,22,22,22));
        dialog.ShowDialog();
    }

    void Guide()
    {
        var body = Stack(Text("三步试用，不花积分",20,"Ink",true));
        void Step(string n,string title,string how) =>
            body.Children.Add(Docked(Tag(n,"Blue","AccentSoft").Space(0,0,12).DockAt(Dock.Left),
                Stack(Text(title,15,"Ink",true),Hint(how))).Space(0,19));
        Step("1","先练习一次","点右侧「试用演示」，申请一份配乐任务，接手、填写结果再确认完成。练习不会开通真实资源。");
        Step("2","决定 AI 能看见什么","只打开愿意给 AI 用的资源。点名称设置优先顺序或标记占用。在线服务的剩余额度需单独核对。");
        Step("3","在自己的对话里用","允许的工作流可按用途直接使用资源。手工申请会出现在任务区，留给你处理。");
        body.Children.Add(Rule().Space(0,20));
        body.Children.Add(Hint("准备好后点「连接对话」。开关管的是 BotHead 提供的入口，无法清除原对话记忆，也不会更改其他插件的权限。"));
        Sheet("怎么用",body);
    }
}
