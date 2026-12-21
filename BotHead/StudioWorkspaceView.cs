using System.Windows;
using System.Windows.Controls;
using System.Windows.Automation;
using Microsoft.Win32;
using static BotHead.Ui;
namespace BotHead;
internal sealed partial class ResourceWindow
{
    static string[] Shares()
    {
        try { return DriveInfo.GetDrives().Where(d=>d.DriveType==DriveType.Network).Select(d=>d.Name).ToArray(); }
        catch {return [];}
    }
    void FolderSetup()
    {
        var previous=book.Folder;
        var dialog=Dialog(previous==null?"接入工作区":"工作区设置",this,588);
        var subject=Input(previous?.Title??"我的工作室",36);
        var alias=Input(previous?.Alias??Machine,36);
        var local=Input(previous?.Mine??StudioFolder.FirstProject,360);
        var shared=Input(previous?.Common??"",360);
        var body=Stack(Text("一个项目，每台电脑独立工作",21,"Ink",true,true),
            Hint("两台电脑分别设置。各自选本地副本，共享位置要指向同一个 NAS 或 Windows 共享文件夹。"));
        var names=Equal(Stack(Text("项目名",13,"Ink",true),subject.Space(0,5)),
            Stack(Text("这台电脑的名称",13,"Ink",true),alias.Space(0,5)));
        body.Children.Add(names.Space(0,17));
        void Picker(string caption,TextBox field)
        {
            var pick=Small("浏览…",()=>
            {
                var folder=new OpenFolderDialog{Title=caption,Multiselect=false};
                if(folder.ShowDialog(dialog)==true)field.Text=folder.FolderName;
            },"Take");
            field.ToolTip=caption; AutomationProperties.SetName(field,caption);
            body.Children.Add(Text(caption,13,"Ink",true).Space(0,15));
            body.Children.Add(Docked(pick.Space(8).DockAt(Dock.Right),field).Space(0,5));
        }
        Picker("本机工作副本",local);
        Picker("共享位置（NAS 或局域网）",shared);
        var drives=Shares();
        if(drives.Length>0)
        {
            var shortcuts=new WrapPanel();
            foreach(var drive in drives.Take(8))
                shortcuts.Children.Add(Small("使用 "+drive,()=>shared.Text=Path.Combine(drive,"BotHeadStudio",subject.Text.Trim())).Space(0,0,5));
            body.Children.Add(shortcuts.Space(0,6));
        }
        body.Children.Add(Hint("请用受信任的私有目录。能访问这个共享位置的人能看到文件历史、电脑别名和项目笔记。不要放入密钥、私人资料或自动同步到公网的目录。"));
        var auto=new CheckBox{Content="保存后自动双向同步，遇到冲突保留两份",IsChecked=previous?.Auto==true};
        var broadcast=new CheckBox{Content="让同一工作区看到本机在线状态和已开放的硬件", IsChecked=previous?.Broadcast==true};
        var media=new CheckBox{Content="允许伙伴用本机 FFmpeg 检查媒体或取一张封面",IsChecked=previous?.Media==true};
        media.IsEnabled=broadcast.IsChecked==true;
        broadcast.Checked+=(_,_)=>media.IsEnabled=true;
        broadcast.Unchecked+=(_,_)=>{media.IsChecked=false;media.IsEnabled=false;};
        body.Children.Add(broadcast.Space(0,18));body.Children.Add(media.Space(0,12));body.Children.Add(auto.Space(0,12));
        var info=Text("",12,"Amber",false,true);
        var tools=Row();
        if(!installed.Contains("ffprobe") || !installed.Contains("FFmpeg"))
        {
            tools.Children.Add(ActionButton("安装 FFmpeg",async()=>
            {
                PrintStatus(info,"正在下载并验证 FFmpeg，安装到当前用户…");
                await InstallAdapter("media");
                installed=await Task.Run(()=>StudioBoard.Apps(true));
                PrintStatus(info,"已安装。");
            }));
            tools.Children.Add(Text("可选，下载约 113 MB",12,"Sub").Space(10));
        }
        body.Children.Add(tools.Space(0,10));
        body.Children.Add(Hint("手动模式下先预览再同步。同步覆盖选定目录的普通文件，忽略私密文件名、隐藏项和构建缓存。删除不会传播。"));
        body.Children.Add(info.Space(0,6));
        var save=ActionButton(previous==null?"接入工作区":"保存设置",async()=>
        {
            try
            {
                var mine=local.Text.Trim(); var common=shared.Text.Trim();
                var title=subject.Text.Trim();var label=alias.Text.Trim();
                bool send=broadcast.IsChecked==true, images=media.IsChecked==true, automatic=auto.IsChecked==true;
                Require(mine!="" && common!="","请分别指定本机和共享目录。");
                Require(!images || send && installed.Contains("ffprobe") && installed.Contains("FFmpeg"),"启用媒体处理前请安装 FFmpeg 并开启在线状态。");
                if(automatic && (previous?.Auto!=true || common!=previous.Common || mine!=previous.Mine) &&
                    !Confirm("开启自动同步","将把选定工作副本中的文件及后续修改同步到共享位置。文件名过滤无法识别内容中的机密。确认只选了可共享的项目文件夹？"))return;
                PrintStatus(info,"正在检查目录和 Git 存储…");body.IsEnabled=false;
                var binding=await Task.Run(()=>StudioFolder.Connect(mine,common,title,label,previous));
                if(!dialog.IsVisible)return;
                binding=binding with {Broadcast=send,Media=images,Auto=automatic};
                Edit(b=>
                {
                    Require(b.Folder==previous,"工作区已由其他窗口变更，请刷新。");
                    Require(!b.Slots.Any(s=>s.Room!=null && s.Alive && s.Room!=binding.Room),"请先释放原工作区的预约。");
                    b.Folder=binding;
                });
                room=RoomState.Empty;inspected=0;
                dialog.Close();Go(2);
                await RefreshStudio(true);
                Toast(automatic?"已接入，自动同步已开启。":"已接入。可以先预览文件变化。");
            }
            catch(Exception e){PrintStatus(info,StudioFolder.Error(e),true);}
            finally{body.IsEnabled=true;}
        },"Positive");
        var buttons=Docked(Row(Small("取消",dialog.Close),save.Space(9)).DockAt(Dock.Right));
        if(previous!=null)
        {
            var disconnect=Small("断开工作区",()=>
            {
                if(!Confirm("断开工作区","停止新同步和状态共享。会保留本机文件、历史版本与已发布的笔记。"))return;
                Edit(b=>
                {
                    Require(b.Folder==previous && !b.Slots.Any(s=>s.Room!=null && s.Alive),"请刷新或先释放共享预约。");
                    b.Folder=null;
                });
                room=RoomState.Empty;dialog.Close();Go(2);
            });
            disconnect.Foreground=Brush("Red");disconnect.HorizontalAlignment=HorizontalAlignment.Left;
            buttons.Children.Add(disconnect);
        }
        body.Children.Add(buttons.Space(0,10));
        dialog.Content=Scroll(body.Space(22,22,17,22));dialog.ShowDialog();
    }
    void FolderView()
    {
        var f=book.Folder;
        cards.Children.Add(PageTitle("融合工作区",f==null?"每台电脑使用自己的本地副本。NAS 保存项目版本和简短结论。":
            "在原生应用里打开本地副本。同步只发送变化的文件，同一文件有分歧时保留两份。",
            f==null?Primary("接入工作区",FolderSetup):Small("工作区设置",FolderSetup,"Take")));
        if(f==null)
        {
            var steps=Stack();
            foreach(var spec in new[]{
                ("01","选本地项目","使用一个专用目录。两台电脑的本地路径可以不同。"),
                ("02","选同一个私有共享位置","两端指向同一个 NAS 子目录或 Windows 共享文件夹。无需额外服务器。"),
                ("03","按需交换改动","先预览，再同步。也可以让原生对话只同步一个文件，或写一条决定。")
            })
            {
                steps.Children.Add(Docked(Text(spec.Item1,17,"Blue",true).Space(0,0,20).DockAt(Dock.Left),
                    Stack(Text(spec.Item2,16,"Ink",true),Hint(spec.Item3))).Space(0,13,0,15));
                if(spec.Item1!="03")steps.Children.Add(Rule().Space(41));
            }
            cards.Children.Add(Surface(steps,21));
            var drives=Shares();
            if(drives.Length!=0)cards.Children.Add(Text("本机映射的网络盘    "+string.Join("    ",drives)+"     请核对两端实际共享路径。",13,"Sub",false,true).Space(0,17));
            return;
        }
        var state=room;
        var p=interactive?StudioWorker.Latest(vault,f):null;
        var current=state.Last;
        var name=Docked(Tag(f.Auto?"自动同步":"手动同步",f.Auto?"Green":"Sub",f.Auto?"SuccessSoft":"Tile")
            .DockAt(Dock.Right),Text(f.Title,19,"Ink",true,true));
        var folderCard=Stack(name);
        void Location(string kind,string directory,string tools,string note)
        {
            var line=Docked(Small(tools,()=>OpenDir(directory),"Take").Space(8).DockAt(Dock.Right),
                Stack(Text(kind,13,"Ink",true),CopyLine(directory,13).Space(0,3),CopyLine(note,12,"Sub").Space(0,2)));
            folderCard.Children.Add(line.Space(0,15));
        }
        Location("本机 · "+f.Alias,f.Mine,"打开副本",f.Broadcast?"已共享在线状态"+(f.Media?"   ·   已开放媒体处理":""):"本机未广播状态");
        Location("共享位置",f.Common,"打开位置",state.Error??(state.Free==null?"正在核对共享位置":"可用 "+MachineMeters.Space(state.Free)+
            $"   ·   {state.Members.Length} 台伙伴在线"));
        folderCard.Children.Add(Rule().Space(0,18));
        var progress=Text(p?.Issue??(p?.AutoSync==true?"正在同步…":current.Line),13,p?.Issue==null?"Sub":"Amber",false,true);
        async Task Run(string direction)
        {
            try
            {
                PrintStatus(progress,"正在核对文件…");
                var r=await Task.Run(()=>new StudioSync(vault,f).Run(direction));
                if(dead || book.Folder!=f)return;
                if (r.Preview) Changes(f,r);
                else
                {
                    room=room with {Last=r};RenderStudio();Toast(r.Line);
                }
            }
            catch(Exception e){Toast(StudioFolder.Error(e),true);PrintStatus(progress,StudioFolder.Error(e),true);}
        }
        var actions=Row(ActionButton("预览",()=>Run("preview")),ActionButton("立即同步",()=>Run("both"),"Positive").Space(8));
        folderCard.Children.Add(Docked(actions.DockAt(Dock.Right),Stack(progress,
            current.At>0?Text("上次同步  "+When(current.At,true),12,"Sub"):Text("不会传播删除",12,"Sub")).Space(0,0,12)).Space(0,15));
        cards.Children.Add(Surface(folderCard,19));
        if(current.Conflicts.Count>0)
        {
            cards.Children.Add(Heading("需要处理的冲突",LinkButton("查看全部",()=>Changes(f,current))));
            foreach(var item in current.Conflicts.Take(4))
                cards.Children.Add(Surface(Docked(Small("处理",()=>ResolveVersion(f,item),"Take").DockAt(Dock.Right),
                    Stack(CopyLine(item.Path,14,"Ink"),Hint(item.Reason))),14,"CautionSoft").Space(0,6));
        }
        else if(current.At>0)
            cards.Children.Add(Docked(Row(LinkButton("改动明细",()=>Changes(f,current)), LinkButton("版本历史",()=>ShowVersions(f)))
                .DockAt(Dock.Right),CopyLine(current.Changes.FirstOrDefault()??"没有待处理的冲突")).Space(0,9));
        cards.Children.Add(Heading(state.Editing is { Length: > 0 } edits ? $"正在编辑   {edits.Length}" : "文件占用",
            LinkButton("选择要编辑的文件",()=>PickEdit(f))));
        if (state.Editing is { Length: > 0 })
        {
            foreach(var item in state.Editing.Take(10))
            {
                var detail=Stack(CopyLine(item.File,14,"Ink"),Hint(item.By+"    ·    "+When(item.Until,true)+" 到期"));
                if(item.Member==f.Member)
                    cards.Children.Add(Docked(ActionButton("释放",async()=>
                    {
                        await Task.Run(()=>ProjectEdits.Change(f,item.File,Id(),true,desktop:true));
                        await InspectRoom(f,true);
                    }).DockAt(Dock.Right),detail).Space(0,3,0,9));
                else cards.Children.Add(detail.Space(0,3,0,9));
            }
        }
        else cards.Children.Add(Text("改模型或音视频前，先让其他电脑暂缓同步这个文件。默认保留 45 分钟。",13,"Sub",false,true));
        cards.Children.Add(Heading("项目笔记",Small("写一条",()=>WriteNote(f),"Take")));
        if(state.Notes.Length==0)
            cards.Children.Add(Surface(Stack(Text("让另一台电脑知道什么已经试过",14,"Ink",true),
                Hint("只记目标、决定和失败原因。另一条线程在需要时才读取。")),17,"MutedSoft"));
        else
        {
            var notes=Stack();
            foreach(var n in state.Notes.Take(8))
            {
                if(notes.Children.Count>0)notes.Children.Add(Rule().Space(0,14,0,14));
                notes.Children.Add(Docked(Text(When(n.At,true),12,"Sub").DockAt(Dock.Right),
                    CopyLine(StudioBoard.Caption(n.Kind)+"   ·   "+n.By,13,"Blue")));
                notes.Children.Add(Text(n.Text,14,"Ink",false,true).Space(0,7));
                if(n.Path!=null)notes.Children.Add(CopyLine(n.Path,12).Space(0,4));
            }
            cards.Children.Add(Surface(notes));
        }
    }
    async void PickEdit(StudioFolder f)
    {
        try
        {
            var dlg=new OpenFileDialog{InitialDirectory=f.Mine,Title="选择工作副本里的文件",CheckFileExists=true};
            if(dlg.ShowDialog(this)!=true)return;
            var rel=Path.GetRelativePath(f.Mine,dlg.FileName).Replace('\\','/');
            Require(StudioFolder.Allowed(rel),"请选择同步范围内的普通文件。");
            await Task.Run(()=>ProjectEdits.Change(f,rel,Id(),false));
            await InspectRoom(f,true);
        }
        catch(Exception ex){Toast(StudioFolder.Error(ex),true);}
    }
    void Changes(StudioFolder f,SyncReport report)
    {
        var dialog=Dialog(report.Preview?"预览同步":"同步明细",this,534);
        var list=Stack(Text(report.Preview?"预览同步":"同步明细",21,"Ink",true),Hint(report.Line),
            Hint($"未变 {report.Same}   ·   排除或跳过 {report.Ignored}   ·   显示前 32 个变化"));
        foreach(var name in report.Changes)list.Children.Add(Text(name,13,"Ink",false,true).Space(0,9));
        foreach(var c in report.Conflicts.Take(24))
        {
            var label=Text("冲突   "+c.Path,13,"Amber",true,true);
            if(!report.Preview)
                list.Children.Add(Docked(Small("处理",()=>{dialog.Close();ResolveVersion(f,c);},"Take").DockAt(Dock.Right),label).Space(0,10));
            else list.Children.Add(label.Space(0,10));
        }
        if(report.Missing>0)list.Children.Add(Hint("本机缺失的文件不会从共享位置删除。如需找回，可以在原生对话要求接收指定文件。"));
        if(report.Preview)list.Children.Add(Hint("此预览没有写入任何项目文件。同步时会重新检查两端。"));
        var done=Small("关闭",dialog.Close,"Take");done.HorizontalAlignment=HorizontalAlignment.Right;
        list.Children.Add(done.Space(0,14));
        dialog.Content=Scroll(list.Space(22,22,18,22));dialog.ShowDialog();
    }
    void ResolveVersion(StudioFolder f,Collision c)
    {
        var w=Dialog("选择保留的版本",this,536);
        var prompt=Stack(Text(c.Path,19,"Ink",true,true),Hint("已保留两份。也可在本机编辑合并后重新同步，再选择保留本机。"),
            Text("共享版副本",13,"Ink",true).Space(0,16),Text(c.Copy,13,"Sub",false,true).Space(0,5));
        prompt.Children.Add(Row(Small("打开冲突目录",()=>OpenDir(Path.Combine(f.Safety,"conflicts")),"Take"),
            Small("打开本机目录",()=>OpenDir(Path.GetDirectoryName(f.LocalPath(c.Path))!),"Take").Space(8)).Space(0,14));
        async Task Choose(bool take)
        {
            try
            {
                var engine=new StudioSync(vault,f);
                await Task.Run(()=>engine.Run(resolve:c,takeShared:take));
                room=room with { Last=engine.Last() };
                w.Close();RenderStudio();
                Toast(take?"已使用共享版，本机旧文件保存在本地备份目录。":"已将本机版本发布到共享位置。");
            }
            catch(Exception e){w.Close();Toast(StudioFolder.Error(e),true);}
        }
        var keep=ActionButton("保留本机并发布",()=>Choose(false));keep.IsEnabled=c.Local!="";
        prompt.Children.Add(Row(Small("稍后",w.Close),keep.Space(10),
            ActionButton("采用共享版",()=>Choose(true)).Space(9)).Space(0,22));
        w.Content=Scroll(prompt.Space(22,22,18,22));w.ShowDialog();
    }
    async void ShowVersions(StudioFolder f)
    {
        try
        {
            var data=await Task.Run(()=>JsonSerializer.SerializeToNode(new StudioSync(vault,f).History(),Json)!.AsArray());
            var body=Stack(Text("最近版本",20,"Ink",true),Hint("共享位置内的 project.git 记录每次发布。文件列表最多显示 12 项。"));
            foreach(var row in data)
            {
                body.Children.Add(Text(When(row!["at"]!.GetValue<long>(),true)+"    "+row.Str("author")+"    "+row.Str("revision")[..8],13,"Ink",true,true).Space(0,16));
                body.Children.Add(Hint(string.Join("\n",row["files"]!.As<string[]>())));
            }
            if(!dead)Sheet("版本历史",body,540);
        }
        catch(Exception e){Toast(StudioFolder.Error(e),true);}
    }
    void WriteNote(StudioFolder f)
    {
        var dialog=Dialog("写项目笔记",this,490);
        var input=Input("",640);input.MinHeight=115; input.AcceptsReturn=true;input.TextWrapping=TextWrapping.Wrap;
        string label="note";
        var pick=Small("笔记  ▾",()=>{},"Take");
        pick.Click+=(_,_)=>Popup(pick,StudioBoard.Types.Select(k=>(StudioBoard.Caption(k),label==k,
            (Action)(()=>{label=k;pick.Content=StudioBoard.Caption(k)+"  ▾";}))));
        string request=Id();
        var write=ActionButton("发布到工作区",async()=>
        {
            string value=input.Text;
            await Task.Run(()=>StudioBoard.Post(f,label,value,null,request));
            dialog.Close();await InspectRoom(f,true);
        },"Positive");
        dialog.Content=Stack(Text(f.Title,19,"Ink",true,true),Hint("所有接入该工作区的电脑可读。只写结论，不要包含账号或密钥。"),
            Row(pick).Space(0,14),input.Space(0,10),
            Docked(Row(Small("取消",dialog.Close),write.Space(9)).DockAt(Dock.Right)).Space(0,16)).Space(22,22,22,22);
        dialog.ShowDialog();
    }
}
