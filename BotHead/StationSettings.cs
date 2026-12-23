using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Microsoft.Win32;
using static BotHead.Ui;
using Path=System.IO.Path;

namespace BotHead;

internal sealed partial class ResourceWindow
{
    void StationGuide()
    {
        var panel=Stack(Text("从一台主机开始",21,"Ink",true),Hint("留在主机原来的对话里工作。其他电脑只需运行 BotHead，已安装的程序会自动识别。"));
        void Item(int n,string title,string info)
        {
            panel.Children.Add(Docked(Text(n.ToString(),16,"Blue",true).Space(0,0,16).DockAt(Dock.Left),
                Stack(Text(title,15,"Ink",true),Hint(info))).Space(0,20));
        }
        Item(1,"只选一次主机","用同一份个人安装包安装各台电脑。在日常使用 AI 的电脑上点「设为主机」。其他电脑开着就能自动连接。");
        Item(2,"在对话里添加云端资源","例如「用 BotHead 添加我的 Flow、Colab 和 Google 云盘」。添加后按已授权用途和已有额度使用。");
        Item(3,"直接开始工作","可直接选择文件，也可让 AI 使用临时收发目录。常用项目可以在设置里添加。结果见「我的资源 → 使用记录」。");
        panel.Children.Add(Rule().Space(0,16));
        panel.Children.Add(Hint("下面这句只测试查询。调用时间会显示在「设置 → 原生对话」。"));
        panel.Children.Add(Hint(StationPrompt));
        panel.Children.Add(Small("复制查询示例",()=>CopyPrompt(StationPrompt),"Take").Space(0,14));
        Sheet("使用指南",panel,510);
    }
    void StationInventory()
    {
        var peers=station!.ReadPeers().Where(p=>Engine.Plan.Targets.ContainsKey(p.Peer.Id))
            .OrderBy(p=>p.Peer.Name).ToArray();
        if(peers.Length==0)
        {
            cards.Children.Add(Surface(Stack(Text("正在查找自己的电脑",15,"Ink",true),
                Hint("同一局域网中使用个人安装包的电脑会自动出现。")),16,"Back"));
            return;
        }
        var rows=Stack();
        foreach(var (peer,seen) in peers)
        {
            if(rows.Children.Count>0)rows.Children.Add(Rule().Space(0,13,0,13));
            bool enabled=Engine.Plan.Allows(peer.Id);
            var toggle=Switch(enabled,peer.Name,()=>
            {
                if(enabled && Engine.Journal.Pending().Any(x=>!x.Receiving && x.Peer==peer.Id) &&
                    !Confirm("停用电脑","该电脑有任务正在进行。停用会请求停止这些任务。"))return;
                Engine.SetTarget(peer.Id,!enabled,Engine.Plan.Rank(peer.Id));
                RenderStudio();
            });
            toggle.ToolTip=enabled?"停止使用这台电脑":"允许使用这台电脑的资源";
            var controls=Row(toggle);
            if(!training && enabled && seen.Fresh(Now) && seen.Last?.Station?.Tools.Length>0)
            {
                var run=Small("运行",()=>TrialDialog(peer.Id),"Take");
                AutomationProperties.SetName(run,"运行程序 "+peer.Name);
                controls.Children.Insert(0,run.Space(0,0,10));
            }
            rows.Children.Add(PeerLine(peer,seen,controls));
        }
        cards.Children.Add(Surface(rows));
    }
    void StationSettings()
    {
        var hub=Engine;var plan=hub.Plan;
        cards.Children.Add(PageTitle("设置",station!.Store.Read(s=>s.Alias)+"    ·    主机"));
        if(hub.Installation!=null)
        {
            var export=ActionButton("保存个人安装包",ExportPersonal);
            cards.Children.Add(Surface(Docked(export.Space(10).DockAt(Dock.Right),Stack(
                Text("在其他电脑上安装",15,"Ink",true),Hint("仅给自己的电脑使用。安装后会自动连接到这台主机，请勿转发。")))));
        }
        var protect=Switch(plan.Protect,"优先保持本机流畅",()=>
        {
            if(!plan.Protect && hub.Journal.All().Any(x=>!x.Terminal && !x.Receiving && x.Peer==station.Identity.Key)
                && !Confirm("开启主机保护","正在运行的本机直接任务会收到停止请求。"))return;
            hub.Configure(plan with {Protect=!plan.Protect});
            RenderStudio();
        });
        protect.ToolTip="开启时拒绝用主机执行资源任务。自动选机始终只用远端。";
        cards.Children.Add(Surface(Docked(protect.Space(16).DockAt(Dock.Right),Stack(
            Text("优先保持本机流畅",15,"Ink",true),Hint(plan.Protect?"重活只交给资源电脑。忙时排队，不会自动使用付费服务。":
            "只有明确指定本机、开放本机算力并配置程序时才允许使用本机。")))).Space(0,12));
        if(!plan.Protect)cards.Children.Add(Small("设置本机可用程序",ProgramDialog,"Take").Space(0,10));
        cards.Children.Add(Heading("项目目录",Primary("添加项目",ProjectDialog)));
        var projects=Stack();
        foreach(var (key,path) in hub.Projects().OrderBy(p=>p.Key=="lab").ThenBy(p=>p.Key))
        {
            if(projects.Children.Count>0)projects.Children.Add(Rule().Space(0,11,0,11));
            var controls=Row(Small("打开",()=>Reveal(path),"Take"));
            if(key!="lab")controls.Children.Add(Small("移除",()=>
            {
                if(!Confirm("移除项目","解除目录关联，保留原始文件和已经取回的成果。"))return;
                hub.Bind(key,null);RenderStudio();
            }).Space(6));
            projects.Children.Add(Docked(controls.Space(10).DockAt(Dock.Right),Stack(CopyLine(key=="lab"?"临时收发目录":key,14,"Ink"),CopyLine(path,12).Space(0,4))));
        }
        cards.Children.Add(Surface(projects));
        cards.Children.Add(Hint("只传送指定的文件。主机将结果保存到项目内的 .bothead-local/results。"));
        ClientsView();
        CacheSection();
    }
    void PauseStation()
    {
        station!.SetReserved(!station.Store.Read(s=>s.Reserved));
        RenderStudio();
    }
    void CacheSection()
    {
        cards.Children.Add(Heading("任务缓存"));
        cards.Children.Add(Surface(Docked(Small("管理缓存",CacheDialog,"Take").DockAt(Dock.Right),
            Stack(Text("本机临时文件",14,"Ink",true),Hint("复用同一主机的相同素材。清理不会删除项目源文件。")))));
    }
    void CacheDialog()
    {
        var hub=Engine;
        if(!Confirm("清理缓存","仅清理执行端已暂存的输入副本和已验证且主机已确认取回的执行文件。后续需要重新传输输入。确定继续？"))return;
        int removed=hub.ClearCache();
        Toast($"已清理 {removed} 个缓存文件。");
    }
    void ProjectDialog()
    {
        var d=Dialog("添加项目",this,550);
        var name=Input("",60);var path=Input("",450);
        AutomationProperties.SetName(name,"项目名");AutomationProperties.SetName(path,"项目目录");
        var choose=Small("浏览",()=>
        {
            var picker=new OpenFolderDialog{Title="选择项目子目录",Multiselect=false};
            if(picker.ShowDialog(d)!=true)return;
            path.Text=picker.FolderName;
            if(name.Text=="")name.Text=Short(picker.SafeFolderName,59);
        },"Take");
        var body=Stack(Text("在主机上登记项目",21,"Ink",true),Hint("只选择可信项目子目录。对话可以请求将其中指定的输入和素材发送给已开放的执行端。"),
            Text("项目名",14,"Ink",true).Space(0,18),name.Space(0,6),Text("项目目录",14,"Ink",true).Space(0,15),
            Docked(choose.Space(10).DockAt(Dock.Right),path).Space(0,6),
            Primary("添加项目",()=>
            {
                Engine.Bind(name.Text.Trim(),path.Text.Trim());
                d.Close();RenderStudio();
            }).Space(0,20));
        d.Content=Scroll(body.Space(22,22,22,22));d.ShowDialog();
    }
}
