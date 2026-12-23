using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Microsoft.Win32;
using static BotHead.Ui;
using Path=System.IO.Path;
namespace BotHead;

internal sealed partial class ResourceWindow
{
    void WorkerPage()
    {
        var plan=Engine.Plan;
        var host=station!.Store.Find(plan.Controller);
        var seen=station.Observation(plan.Controller);
        bool paused=station.Store.Read(s=>s.Reserved);
        string connection=host==null?"原主机已断开":seen.Fresh(Now)?"已连接主机 "+host.Name:"等待主机 "+host.Name+" 上线";
        cards.Children.Add(PageTitle("本机资源",connection,
            Small(paused?"恢复共享":"暂停共享",PauseStation,"Take")));
        LocalDevice(false);
        if(paused)cards.Children.Add(Hint("共享已暂停。已启动的程序会继续运行。"));
        ConnectionIssue();
        cards.Children.Add(Heading("本机能力",LinkButton("选择程序",ProgramDialog)));
        var tools=StationPrograms.Tools(plan);
        var programs=Stack();
        foreach(var t in tools)
        {
            if(programs.Children.Count>0)programs.Children.Add(Rule().Space(0,10,0,10));
            programs.Children.Add(Docked(Tag(t.Device??LaneText(t.Lane)).DockAt(Dock.Right),
                Text(ToolText(t.Name),14,"Ink",true)));
        }
        if(tools.Length==0)programs.Children.Add(Hint("没有开放的程序。可以手动选择本机安装的软件。"));
        cards.Children.Add(Surface(programs));
        cards.Children.Add(Hint((plan.AutomaticPrograms?"自动识别已安装的程序。":"")+"关闭此窗口后仍在托盘运行。"));
        var latest=Engine.Journal.All().Where(x=>x.Receiving && (x.Peer==plan.Controller || !x.Terminal))
            .OrderBy(x=>x.Terminal).ThenByDescending(x=>x.Updated).Take(3).ToArray();
        if(latest.Length>0){cards.Children.Add(Heading("最近使用"));ListWork(latest);}
        if(latest.Length>0)cards.Children.Add(LinkButton("清理已取回的缓存",CacheDialog).Space(0,12));
    }
    static CheckBox CheckSetting(string label,bool value)
    {
        var b=new CheckBox{IsChecked=value,Content=Text(label,14,"Ink",true,true)};
        AutomationProperties.SetName(b,label);
        return b;
    }
    static FrameworkElement ProgramPicker(Window dialog,TextBox field,string name)
    {
        var choose=Small("浏览",()=>
        {
            var pick=new OpenFileDialog{Title="选择本机程序",Filter="可执行程序|*.exe",CheckFileExists=true};
            if(pick.ShowDialog(dialog)==true)field.Text=pick.FileName;
        },"Take");
        AutomationProperties.SetName(field,name);
        return Docked(choose.Space(8).DockAt(Dock.Right),field);
    }
    void ProgramDialog()
    {
        var hub=Engine;var p=hub.Plan; // Keep previously disabled programs unchecked.
        var d=Dialog("选择本机能力",this,575);
        var box=Stack(Text("允许哪些操作？",21,"Ink",true),
            Hint("已勾选的操作可在这台电脑上直接执行。请只处理来自可信主机的文件。"));
        var hash=CheckSetting("文件校验  ·  SHA-256",p.Fingerprint);
        box.Children.Add(hash.Space(0,17));
        Func<string> Pick(string name,string label,string existing)
        {
            var on=CheckSetting(label,existing!="");
            box.Children.Add(on.Space(0,16));
            var path=Input(existing!=""?existing:StationPrograms.Suggest(name),512);
            var entry=ProgramPicker(d,path,name);
            entry.IsEnabled=on.IsChecked==true;
            on.Checked+=(_,_)=>entry.IsEnabled=true;
            on.Unchecked+=(_,_)=>entry.IsEnabled=false;
            box.Children.Add(entry.Space(0,7));
            return ()=>on.IsChecked==true?(path.Text.Trim().Length>0?path.Text.Trim():
                throw new InvalidOperationException("请选择 "+name+" 或关闭该操作。")):"";
        }
        var blender=Pick("blender.exe","Blender  ·  Cycles 渲染",p.Blender);
        var device=new ComboBox {ItemsSource=new[]{"CPU","OPTIX","CUDA"},SelectedItem=p.RenderDevice,MinWidth=118,Padding=new(8,4,8,4)};
        AutomationProperties.SetName(device,"渲染设备");
        box.Children.Add(Docked(device.DockAt(Dock.Right),Text("渲染设备",13,"Sub")).Space(0,9));
        box.Children.Add(Hint("支持打包场景和列出的相对素材。使用 Cycles 输出 PNG，不运行内嵌脚本、合成或视频序列。"));
        var ff=Pick("ffmpeg.exe","FFmpeg  ·  封面和 H.264 转码",p.Ffmpeg);
        var probe=Pick("ffprobe.exe","ffprobe  ·  媒体检查",p.Ffprobe);
        // A pre-existing custom operation stays visible and removable. New
        // installations only offer the supported native program templates.
        var previous=p.Profiles.Select(item=>(item,check:CheckSetting(item.Name,true))).ToArray();
        if(previous.Length>0)
        {
            box.Children.Add(Hint("旧版已开放的操作，取消勾选并保存即可移除。").Space(0,18));
            foreach(var (item,check) in previous)
            {
                check.ToolTip=item.Program;
                box.Children.Add(check.Space(0,7));
            }
        }
        var meters=CheckSetting("向主机共享 CPU、GPU 和内存占用",p.ShareMeters);
        var disk=CheckSetting("同时显示系统盘剩余空间",p.ShareDisk);
        if(!p.Host){box.Children.Add(meters.Space(0,17));box.Children.Add(disk.Space(0,8));}
        box.Children.Add(Row(Primary("保存",()=>
        {
            hub.Configure(p with {Profiles=previous.Where(x=>x.check.IsChecked==true).Select(x=>x.item).ToArray(),
                AutomaticPrograms=false,Fingerprint=hash.IsChecked==true,Blender=blender(),Ffmpeg=ff(),Ffprobe=probe(),
                RenderDevice=(string)device.SelectedItem,ShareMeters=meters.IsChecked==true,ShareDisk=disk.IsChecked==true});
            d.Close();RenderStudio();
        }),Small("取消",d.Close).Space(10)).Space(0,20));
        d.Content=Scroll(box.Space(23,22,23,22));d.ShowDialog();
    }
}
