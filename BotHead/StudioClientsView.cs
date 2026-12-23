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
    async Task SubmissionSettings()
    {
        using var rpc=new CodexRpc(Home);
        bool? changed=await SubmissionApproval.Change(rpc,Exe,allow=>!dead && Confirm("Codex 程序任务审批",
            allow?"允许此 Windows 用户的 Codex 对话直接提交 BotHead 程序任务？\n\n"+
                "所有已登记项目都适用。任务可把指定文件发到已启用的执行端并运行已开放的程序。"+
                "只设置 task_submit，不改变其他工具或网站权限。可在此恢复默认。":
                "当前已允许 Codex 直接提交程序任务。恢复跟随 Codex 的默认审批规则？"));
        if(changed!=null && !dead)Toast((changed.Value?"已允许直接提交。":"已恢复默认。")+"请在新对话中使用。");
    }
    void ClientsView()
    {
        if(IsStation)cards.Children.Add(Heading("原生对话",Small("重新检测",()=>_=RefreshStudio(true),"Take")));
        else cards.Children.Add(PageTitle("原生对话","在你习惯的应用里继续聊天。BotHead 按需要提供资源、工作区和结果。",
            Small("重新检测",()=>_=RefreshStudio(true),"Take")));
        var entry=Stack();
        foreach(var name in KnownClients)
        {
            var check=clients.GetValueOrDefault(name);
            bool current=check?.State=="current";
            var button=ActionButton(check?.State switch
            {
                "current"=>IsStation?"已配置":"已连接","moved"=>"更新入口","unavailable"=>"未安装","missing"=>"连接","disabled"=>"已停用",_=>"检测中"
            },async()=>
            {
                var now=await Integration.Check(name,!IsStation);
                Require(now.CanRegister,now.Message);
                if(now.State=="moved" && !Confirm("更新入口",IsStation ?
                    "将 bothead 切换到本版的 6 项工具。请核对客户端审批。旧脚本或逐项授权需要完整清单时，请取消并在客户端使用 --mcp-full。" : "更新原有资源入口。"))return;
                Directory.CreateDirectory(Home);
                await Integration.Register(name,!IsStation);await InspectClients();
                Toast(IsStation?"已配置。请在原生应用刷新工具，或打开新对话。":"已连接。请在原生应用刷新工具，或打开新对话。");
            },current?"Quiet":"Take");
            button.IsEnabled=check?.CanRegister==true && !current;
            AutomationProperties.SetName(button,AppName(name)+" 连接");
            var hint=Text(current?"新对话可按需查询已开放资源":check?.Message??"正在核对本机配置…",13,"Sub",false,true);
            if(IsStation)
            {
                var setup=current?"已配置，本次启动后还没有调用":hint.Text;
                void Update()
                {
                    var use=station!.Dialogue.Latest(name);
                    hint.Text=use==null ? setup : (current?"":setup+"    ·    ")+"最近调用 "+When(use.At)+
                        "    ·    "+use.Action+(use.Returned?"":"（未成功）");
                }
                Update();readings.Add(Update);
            }
            var label=Stack(Row(Text(AppName(name),15,"Ink",true),Dot(current?"Green":"Outline").Space(9)),
                hint.Space(0,2));
            if(entry.Children.Count>0)entry.Children.Add(Rule().Space(0,16,0,16));
            FrameworkElement setupActions=IsStation && !training && current && name=="codex" && check?.Full==false
                ? Row(ActionButton("程序任务审批",SubmissionSettings).Space(0,0,8),button) : button;
            entry.Children.Add(Docked(setupActions.DockAt(Dock.Right),RoundIcon(name=="codex"?"\uE943":"\uE950",current?"Green":"Sub",
                current?"SuccessSoft":"Tile",38).Space(0,0,14).DockAt(Dock.Left),label.Space(0,0,15)));
        }
        cards.Children.Add(Surface(entry,19));
        if(IsStation)
        {
            cards.Children.Add(Hint("主机只需 bothead，已含资源操作。重复启用 bothead-resources 会增加对话开销。这里只显示本次启动后的调用，不读取聊天。查询不会创建任务。"));
            cards.Children.Add(Row(Small("复制 MCP 配置",()=>CopyPrompt(JsonSerializer.Serialize(new {mcpServers=new Dictionary<string,object>
                { ["bothead"]=new {command=Exe,args=new[]{"--mcp"}} }},Json)),"Take"),Small("复制查询示例",()=>CopyPrompt(StationPrompt)).Space(9)).Space(0,12));
            return;
        }
        cards.Children.Add(Heading("在原对话里试一句"));
        cards.Children.Add(Text("“用 BotHead 接上我的 Flow、Colab 和 Google 云盘。”",15,"Ink",false,true));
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
        if(IsStation){StationGuide();return;}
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
        Step("2","直接告诉 AI 想用什么","说「接上我的 Flow 和云盘」。只问余额不会保存，换线程后仍会核对原账号。",1);
        Step("3","多机时选择共享位置","每台电脑各用一份项目副本。按需同步文件、结论和失败经验。",2);
        body.Children.Add(Rule().Space(0,18));
        body.Children.Add(Hint("要看伙伴的真实桌面或交还控制权，请进入「小屏与接管」。需要两台电脑单独配对。"));
        body.Children.Add(Row(Small("关闭",w.Close),Primary("复制第一句",()=>{CopyPrompt(Prompt());w.Close();}).Space(9)).Space(0,17));
        w.Content=Scroll(body.Space(22,22,18,22));w.ShowDialog();
    }
}
