using System.Windows;
using System.Windows.Controls;
using static BotHead.Ui;

namespace BotHead;

// Only the explicitly named installer can import a personal file. Dropping a
// sidecar alongside the regular app, updater or MCP client has no effect.
internal static class DesktopInstall
{
    internal const string Installer="安装 BotHead.exe";
    internal const string DesktopMutex=@"Local\BotHead-Desktop";
    static string Installed(string root)=>Path.Combine(root,"Desktop","BotHead.exe");
    internal static bool IsInstalled=>StationFiles.Ci.Equals(Exe,Installed(Home));
    internal static string Shortcut(Environment.SpecialFolder folder)
    {
        var path=Environment.GetFolderPath(folder);
        Require(Path.IsPathFullyQualified(path),"无法访问 Windows 开始菜单。");
        return Path.Combine(path,"BotHead.lnk");
    }
    internal static string Login=>Shortcut(Environment.SpecialFolder.Startup);
    // Reject links owned by another installation. Write only to a new name.
    internal static void Link(string file,string target,bool tray,bool enable)
    {
        var type=Type.GetTypeFromProgID("WScript.Shell") ?? throw new InvalidOperationException("本机不支持创建快捷方式。");
        string args=tray?"--tray":"";
        dynamic shell=Activator.CreateInstance(type)!;
        if(File.Exists(file))
        {
            dynamic previous=shell.CreateShortcut(file);
            Require(StationFiles.Ci.Equals((string)previous.TargetPath,target) &&
                (string)previous.Arguments==args && !File.GetAttributes(file).HasFlag(FileAttributes.ReparsePoint),
                "已有其他 BotHead 快捷方式，未做更改。");
            if(!enable)File.Delete(file);
            return;
        }
        if(!enable)return;
        var temp=Path.Combine(Path.GetDirectoryName(file)!,Id()+".lnk");
        try
        {
            dynamic shortcut=shell.CreateShortcut(temp);
            shortcut.TargetPath=target;
            shortcut.WorkingDirectory=Path.GetDirectoryName(target)!;
            shortcut.Arguments=args;
            shortcut.Save();
            File.Move(temp,file);
        }
        finally {if(File.Exists(temp))File.Delete(temp);}
    }
    internal static string Stage(string root,string source)
    {
        string file=Installed(root),folder=Path.GetDirectoryName(file)!;
        string station=Path.Combine(root,"station-v1");
        string key=Path.Combine(Path.GetDirectoryName(source)!,PersonalInstall.FileName);
        StationFiles.Plain(file);
        StationFiles.Plain(Path.Combine(station,"personal.dpapi"));
        Require(File.Exists(source) && File.Exists(key),"请完整解压个人安装包。");
        Require(!File.Exists(Path.Combine(station,"plan.json")) &&
            (!File.Exists(Path.Combine(root,"studio.json")) || new Store(root).Read(s=>
                s.Friends.Count==0 && s.Jobs.Count==0 && s.Sent.Count==0)),
            "本机已有配置，已全部保留。如需升级，请用原位更新包。");
        static string Digest(string path)
        {
            using var f=File.OpenRead(path);
            return Convert.ToHexString(SHA256.HashData(f));
        }
        bool exists=File.Exists(file);
        Require(!exists || Digest(file)==Digest(source),"已有其他版本，请用原位更新包。");
        Directory.CreateDirectory(folder);
        var temp=file+"."+Id()+".tmp";
        try
        {
            if(!exists)File.Copy(source,temp);
            PersonalInstall.Import(station,key);
            void Include(string path,byte[] bytes)
            {
                StationFiles.Plain(path);
                if(!File.Exists(path))Atomic(path,bytes,false);
                else Require(File.ReadAllBytes(path).SequenceEqual(bytes),"已有其他版本的组件，请用原位更新包。");
            }
            foreach(var entry in new[]{"adapters/Setup.ps1","adapters/colab/requirements.txt","Update-BotHead.ps1","Update.cmd"})
            {
                using var stream=typeof(DesktopInstall).Assembly.GetManifestResourceStream("LocalAdapters/"+Path.GetFileName(entry))!;
                using var content=new MemoryStream();
                stream.CopyTo(content);
                Include(Path.Combine(folder,entry=="Update.cmd"?"原位更新.cmd":entry),content.ToArray());
            }
            Include(file+".sha256",Utf(Digest(exists?file:temp).ToLowerInvariant()+"  BotHead.exe\r\n"));
            if(!exists)File.Move(temp,file);
            return file;
        }
        finally {if(File.Exists(temp))File.Delete(temp);}
    }
    static async Task Install(bool login)
    {
        using var mutex=new Mutex(true,DesktopMutex,out bool alone);
        Require(alone,"BotHead 正在运行。当前工作不会中断。请在工作结束后从托盘退出，再使用原位更新包。");
        var path=await Task.Run(()=>Stage(Home,Exe));
        try
        {
            Link(Shortcut(Environment.SpecialFolder.Programs),path,false,true);
            if(login)Link(Login,path,true,true);
        }
        catch(Exception e) {MessageBox.Show("程序已安装，快捷方式设置未完成。可直接打开 "+path+"\n"+Short(e.Message,100),"BotHead");}
        mutex.ReleaseMutex();
        mutex.Dispose();
        using var app=Process.Start(new ProcessStartInfo(path){WorkingDirectory=Path.GetDirectoryName(path)!,UseShellExecute=false});
        Require(app!=null,"请从开始菜单打开 BotHead。");
    }
    internal static Window Setup(bool pinned,Func<bool,Task> install)
    {
        var w=Dialog("安装",null,490);
        var login=new CheckBox {IsChecked=true,Content=Text("登录 Windows 后在托盘运行",14)};
        var cancel=Btn("取消",w.Close,"Quiet");
        bool busy=false;
        w.Closing+=(_,e)=>e.Cancel=busy;
        var start=AsyncBtn("安装并打开",async()=>
        {
            busy=true;login.IsEnabled=cancel.IsEnabled=false;
            try {await install(login.IsChecked==true);}
            finally {busy=false;login.IsEnabled=cancel.IsEnabled=true;}
            w.Close();
        },"Positive");
        start.IsDefault=true;cancel.IsCancel=true;
        var body=Stack(Text("安装 BotHead",23,"Ink",true),
            Text(pinned?"安装后，这台电脑将自动连接指定的主机。":
                "在自己的电脑上使用同一份安装包。只需在使用 AI 的那台电脑上点一次「设为主机」。",14,"Sub",false,true).Space(0,8),
            Box(Stack(Text("允许主机使用本机资源",15,"Ink",true),
                Text("主机可查看硬件占用，运行已识别的 Blender 渲染、媒体处理和文件校验。可以随时暂停共享。",14,"Sub",false,true).Space(0,6),
                Text("请只使用自己的个人安装包，切勿转发。",13,"Amber",true,true).Space(0,10)),16).Space(0,18),
            login.Space(0,20),
            Text("仅为当前用户安装，程序可从开始菜单打开。",13,"Sub",false,true).Space(0,6));
        var buttons=Row(cancel,start.Space(8));
        buttons.HorizontalAlignment=HorizontalAlignment.Right;
        body.Children.Add(buttons.Space(0,22));
        w.Content=Scroll(body.Space(26,23,26,22));
        return w;
    }
    internal static int Launch()
    {
        var key=new FileInfo(Path.Combine(Path.GetDirectoryName(Exe)!,PersonalInstall.FileName));
        Require(key.Exists && key.Length is 32 or 64,"请先将个人安装包完整解压到本机。");
        var app=new Application { ShutdownMode=ShutdownMode.OnMainWindowClose,
            Resources=new ResourceDictionary{Source=new Uri("Theme.xaml",UriKind.Relative)} };
        Appearance.Shared.Apply("light");
        return app.Run(Setup(key.Length==64,Install));
    }
}
