using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using static BotHead.Ui;
namespace BotHead;
internal sealed partial class ResourceWindow
{
    string Prompt() => book.Folder!=null ?
        "用 BotHead 查一下当前工作区有哪些电脑在线、哪些任务在占用资源。只报告真实状态，不派活。" :
        book.All.Any(s=>book.Enabled(s)&&ResourceBook.IsUltra(s)) ?
        "用 BotHead 看看能用哪些已开放的资源，可以考虑在线服务。说明余额和依据。不要上传文件、扣费或启动实例。" :
        "用 BotHead 查一下可用的本机计算资源。现在适合开始一个长任务吗？只查状态。";
    void ClientsView()
    {
        cards.Children.Add(PageTitle("原生对话","在你习惯的应用里继续聊天。BotHead 按需要提供资源、工作区和结果。",
            Small("重新检测",()=>_=RefreshStudio(true),"Take")));
        var entry=Stack();
        foreach(var name in KnownClients)
        {
            var check=clients.GetValueOrDefault(name);
            bool current=check?.State=="current";
            var button=ActionButton(check?.State switch
            {
                "current"=>"已连接","moved"=>"更新入口","unavailable"=>"未安装","missing"=>"连接","disabled"=>"已停用",_=>"检测中"
            },async()=>
            {
                var now=await Integration.Check(name,true);
                Require(now.CanRegister,now.Message);
                if(now.State=="moved" && !Confirm("更新资源入口","把已存在的 bothead-resources 指向当前版本。原派活配置保持不变。"))return;
                Directory.CreateDirectory(Home);
                await Integration.Register(name,true);await InspectClients();
                Toast("已连接。请在原生应用刷新工具，或打开新对话。");
            },current?"Quiet":"Take");
            button.IsEnabled=check?.CanRegister==true && !current;
            AutomationProperties.SetName(button,AppName(name)+" 连接");
            var label=Stack(Row(Text(AppName(name),15,"Ink",true),Dot(current?"Green":"Outline").Space(9)),
                Text(current?"新对话可按需查询已开放资源":check?.Message??"正在核对本机配置…",13,"Sub",false,true).Space(0,2));
            if(entry.Children.Count>0)entry.Children.Add(Rule().Space(0,16,0,16));
            entry.Children.Add(Docked(button.DockAt(Dock.Right),RoundIcon(name=="codex"?"\uE943":"\uE950",current?"Green":"Sub",
                current?"SuccessSoft":"Tile",38).Space(0,0,14).DockAt(Dock.Left),label.Space(0,0,15)));
        }
        cards.Children.Add(Surface(entry,19));
        cards.Children.Add(Heading("回到对话里试一句"));
        var samples=Stack();
        void ExampleRow(string label,string text)
        {
            if(samples.Children.Count>0)samples.Children.Add(Rule().Space(0,14,0,14));
            var copy=Small("复制",()=>CopyPrompt(text),"Take");
            AutomationProperties.SetName(copy,"复制"+label);
            samples.Children.Add(Docked(copy.DockAt(Dock.Right),
                Stack(Text(label,14,"Ink",true),Text(text,13,"Sub",false,true).Space(0,4)).Space(0,0,16)));
        }
        ExampleRow("查状态",Prompt());
        ExampleRow("分开做两个方向","先查工作区和伙伴状态。保留正在进行的方案，我在本机做方向 B。只共享参考素材和确定的决定。");
        ExampleRow("记住一次失败","用 BotHead 在当前项目记一条踩坑经验。只写刚才失败的原因和下次的避坑办法，不复制整段对话。");
        cards.Children.Add(Surface(samples));
        cards.Children.Add(Heading("其他客户端",LinkButton("复制配置",()=>
        {
            Clipboard.SetText(JsonSerializer.Serialize(new {mcpServers=new Dictionary<string,object>
                { ["bothead-resources"]=new {command=Exe,args=new[]{"--resource-mcp"}} }},Json));
            Toast("已复制 MCP 配置。请合并到客户端配置，保留其他入口。");
        })));
        cards.Children.Add(Text("支持标准 MCP 的应用可使用同一个本机入口。跨机派活和观看桌面需另在「小屏与接管」配对。",13,"Sub",false,true));
    }
    void StudioGuide()
    {
        var w=Dialog("开始使用 BotHead",this,514);
        var body=Stack(Text("保留你的原生对话",21,"Ink",true),
            Hint("每次只要在原来的客户端说清任务。这里管理它可以看到和使用什么。"));
        void Step(string index,string label,string note,int dest)
        {
            var jump=Small("前往",()=>{w.Close();Go(dest);},"Take");
            body.Children.Add(Docked(jump.Space(12).DockAt(Dock.Right),Text(index,15,"Blue",true).Space(0,0,16).DockAt(Dock.Left),
                Stack(Text(label,15,"Ink",true),Hint(note))).Space(0,19));
        }
        Step("1","接入常用客户端","连接后刷新工具或开一个新线程。你原来的对话和工作目录保持不变。",3);
        Step("2","只开放要用的资源","网页用默认浏览器打开。Colab 可单独查余额，不会自动扣费。",1);
        Step("3","多机时选择共享位置","每台电脑各用一份项目副本。按需同步文件、结论和失败经验。",2);
        body.Children.Add(Rule().Space(0,18));
        body.Children.Add(Hint("要看伙伴的真实桌面或交还控制权，请进入「小屏与接管」。需要两台电脑单独配对。"));
        body.Children.Add(Row(Small("关闭",w.Close),Primary("复制第一句",()=>{CopyPrompt(Prompt());w.Close();}).Space(9)).Space(0,17));
        w.Content=Scroll(body.Space(22,22,18,22));w.ShowDialog();
    }
}
