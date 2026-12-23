using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using static BotHead.Ui;

namespace BotHead;

internal sealed partial class ResourceWindow
{
    bool FirstComputer => !training && Engine.FirstStart;
    internal Func<Task<string>>? ConnectDefault {get;init;}
    bool connectingClient;
    async void ChooseHost()
    {
        try
        {
            Engine.SelectHost();
            connectingClient=ConnectDefault!=null;
            Go(0);
            if(ConnectDefault!=null)
            {
                var note=await ConnectDefault();
                if(!dead){await InspectClients();Toast(note);}
            }
        }
        catch(Exception error){if(!dead)Toast(Short(error.Message,140),true);}
        finally{connectingClient=false;if(!dead)RenderStudio();}
    }
    void FirstPage()
    {
        var s=station!;
        bool known=Engine.Installation!=null;
        bool resource=Engine.Installation?.Host is {Length:>0};
        bool conflict=s.Network.HostConflict, found=s.Network.HostSeen;
        bool pause=s.Store.Read(x=>x.Reserved);
        Title="BotHead   ·   我的资源";
        footer.Text="BotHead    ·    v"+Util.Version;
        string name=s.Store.Read(x=>x.Alias);
        cards.Children.Add(PageTitle(name,resource?"本机将自动连接原来的主机。":"只在日常使用 AI 的那台电脑上设置主机。"));
        if(!resource && !found)
        {
            var choose=Primary("设为主机",ChooseHost);
            var action=Stack(Text("在这台电脑上使用 AI",18,"Ink",true),
                Hint("在这里使用局域网设备和云端资源，重活优先交给其他电脑。"));
            cards.Children.Add(Surface(Docked(choose.Space(12).DockAt(Dock.Right),action),20,"AccentSoft"));
            if(ConnectDefault!=null)cards.Children.Add(Hint("设置时会连接已安装的 AI 客户端。保留现有入口和审批选项。"));
        }
        if(known)
        {
            var status=conflict?"检测到多个主机":pause?"已暂停共享":found?"正在连接主机":"正在查找主机";
            var note=conflict?"暂不共享。请在自己的局域网里只保留一台主机。":
                pause?"恢复后会自动识别主机。":
                "使用同一份个人安装包的电脑会自动连接。只共享支持的程序和硬件占用。可以关掉窗口。";
            var row=Stack(Row(Dot(conflict?"Amber":pause?"Sub":"Blue"),Text(status,16,"Ink",true).Space(10)),Hint(note));
            cards.Children.Add(Surface(Docked(Small(pause?"恢复共享":"暂停共享",PauseStation,"Take").Space(14).DockAt(Dock.Right),row)).Space(0,22));
        }
        else cards.Children.Add(Hint("其他电脑请使用主机「设置」里的个人安装包，打开后即可自动连接。").Space(0,22));
        ConnectionIssue();
    }
    void ConnectionIssue()
    {
        if(Engine.Journal.Warning is {} warning)cards.Children.Add(Text(warning,13,"Amber",false,true).Space(0,10));
        var network=station!.Network;
        string message=network.DiscoveryIssue!=""?"自动发现暂时不可用。请检查局域网和系统网络权限。":
            network.Issue!=""?"本机暂时无法接收连接。请核对其他版本是否在运行。":"";
        if(message!="")cards.Children.Add(Text(message,13,"Amber",false,true).Space(0,10));
    }
    async Task ExportPersonal()
    {
        var install=Engine.Installation;
        Require(Engine.HostSelected && install!=null,"请先设为主机。");
        var choose=new SaveFileDialog {Title="保存个人安装包 · 仅供自己的电脑使用", DefaultExt=".zip",
            FileName="BotHead-"+Util.Version+"-个人安装包.zip",Filter="ZIP 文件|*.zip",OverwritePrompt=true};
        if(choose.ShowDialog(this)!=true)return;
        string path=choose.FileName,owner=station!.Identity.Key;
        Require(!File.Exists(path),"同名文件已存在，请换一个文件名。");
        await Task.Run(()=>install!.Export(path,Exe,owner));
        Toast("已保存个人安装包。仅用于自己的电脑，请勿上传或转发。");
    }
}
