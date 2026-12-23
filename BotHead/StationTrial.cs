using System.Windows;
using System.Windows.Controls;
using System.Windows.Automation;
using Microsoft.Win32;
using static BotHead.Ui;
using Path=System.IO.Path;
namespace BotHead;

internal sealed partial class ResourceWindow
{
    // Use the regular queue even for the first, harmless end-to-end check.
    // An existing file in the practice folder is never silently submitted.
    internal static WorkSpec TrialSample(Station hub,string target)
    {
        const string key="lab";
        string dir=hub.Projects().GetValueOrDefault(key)??throw new InvalidOperationException("练习目录不可用。");
        string number=Id(),name="BotHead-"+number+".txt";
        string path=StationFiles.Within(dir,name);
        Atomic(path,Utf("BotHead\n"+number+"\n"),false);
        return new(number,"文件校验",key,"file.sha256",name,[],target);
    }
    void TrialDialog(string? target=null)
    {
        var hub=Engine;
        var peers=hub.Peers().Where(p=>(target==null || p.Id==target) && p.Online && p.Offer?.Tools.Length>0).ToArray();
        var choices=(from p in peers from t in p.Offer!.Tools
            orderby training?t.Name!="file.sha256":t.Name!="blender.render",p.Name,t.Name select (peer:p,tool:t)).ToArray();
        var d=Dialog(training?"试跑任务":"运行程序",this,520);
        var body=Stack(Text(training?"试跑一项任务":"运行程序",21,"Ink",true,true),
            Hint(training?"本机内的两个独立实例将传输一份小文件、执行校验并取回结果。":"只使用所选电脑的本机程序。完成后会自动取回文件。"));
        if(choices.Length==0)
        {
            body.Children.Add(Surface(Stack(Text("当前没有可用的资源电脑",15,"Ink",true),
                Hint("请检查设备是否在线，或者稍后重试。")),16,"Back").Space(0,18));
            body.Children.Add(Small("查看资源",()=>{d.Close();ReturnHome();},"Take").Space(0,18));
        }
        else
        {
            var list=new ComboBox {ItemsSource=choices.Select(c=>c.peer.Name+"    ·    "+ToolText(c.tool.Name)
                +"    ·    "+(c.tool.Device??LaneText(c.tool.Lane))).ToArray(),SelectedIndex=0,Padding=new(10,7,8,7)};
            AutomationProperties.SetName(list,"执行端与操作");
            body.Children.Add(Text("电脑和操作",13,"Sub").Space(0,18));
            body.Children.Add(list.Space(0,7));
            var form=Stack();
            body.Children.Add(form);
            void ShowSelection()
            {
                form.Children.Clear();
                var (peer,tool)=choices[list.SelectedIndex];
                bool check=training && tool.Name=="file.sha256",render=tool.Name=="blender.render";
                var label=Hint("");
                var entry=Input("",640);
                entry.TextWrapping=TextWrapping.Wrap;
                entry.MaxLines=5;
                entry.VerticalScrollBarVisibility=ScrollBarVisibility.Auto;
                entry.HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled;
                AutomationProperties.SetName(entry,"输入文件");
                string[] assets=[];
                var first=Input("1",6);var last=Input("1",6);
                first.Width=78;last.Width=78;
                AutomationProperties.SetName(first,"起始帧");AutomationProperties.SetName(last,"结束帧");
                if(check)
                {
                    form.Children.Add(Surface(Stack(Text("自动生成一个小文本文件",15,"Ink",true,true),
                        Hint("只发送这份示例。完成后可在使用记录里查看 checksum.txt。")),16,"Back").Space(0,18));
                }
                else
                {
                    void Select(bool extra)
                    {
                        var picker=new OpenFileDialog{Title=extra?"选择依赖素材":"选择输入文件",Multiselect=extra,
                            CheckFileExists=true,DereferenceLinks=false};
                        if(extra)
                        {
                            Require(Path.IsPathFullyQualified(entry.Text),"请先选择场景。");
                            picker.InitialDirectory=Path.GetDirectoryName(entry.Text);
                        }
                        else if(render)picker.Filter="Blender 场景|*.blend";
                        if(picker.ShowDialog(d)!=true)return;
                        if(extra)assets=picker.FileNames;
                        else entry.Text=picker.FileName;
                        label.Text=assets.Length>0?"附带 "+assets.Length+" 份素材":"";
                    }
                    entry.TextChanged+=(_,_)=>{assets=[];label.Text="";entry.ToolTip=entry.Text;};
                    form.Children.Add(Text("输入文件",13,"Sub").Space(0,16));
                    form.Children.Add(Docked(Small("选择文件",()=>Select(false),"Take").Space(9).DockAt(Dock.Right),entry).Space(0,6));
                    if(render)form.Children.Add(Row(Small("添加依赖",()=>Select(true),"Take"),label.Space(9)).Space(0,8));
                    form.Children.Add(Hint("只发送选中的文件，结果保存到同目录下的 .bothead-local/results。"));
                    if(render)
                    {
                        form.Children.Add(Row(Text("从",13,"Sub"),first.Space(9),Text("到",13,"Sub").Space(9),last.Space(9),Text("帧",13,"Sub").Space(9)).Space(0,14));
                        form.Children.Add(Hint("请使用可信场景。Cycles 输出 PNG，不含合成和视频序列。"));
                    }
                }
                if(peer.Offer?.Waiting?.GetValueOrDefault(tool.Lane) is {} reason)
                    form.Children.Add(Hint("提交后将排队 · "+reason));
                form.Children.Add(Row(Primary(training?"提交试跑":"开始运行",()=>
                {
                    if(check)hub.Submit(TrialSample(hub,peer.Id),"experience");
                    else
                    {
                        Require(!string.IsNullOrWhiteSpace(entry.Text),"请先选择本次输入。");
                        Require(int.TryParse(first.Text,out int a),"请核对起始帧。");
                        Require(int.TryParse(last.Text,out int b),"请核对结束帧。");
                        hub.SubmitFiles(tool,peer.Id,entry.Text.Trim().Trim('"'),assets,a,b);
                    }
                    d.Close();
                    if(training)ReturnHome();else ShowTasks();
                }),Small("取消",d.Close).Space(9)).Space(0,21));
            }
            list.SelectionChanged+=(_,_)=>ShowSelection();
            ShowSelection();
        }
        d.Content=Scroll(body.Space(23,22,23,22));d.ShowDialog();
    }
}
