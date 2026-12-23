namespace BotHead;

// One coordinator per desktop, shared by every native conversation. The main
// machine owns scheduling, but admission is checked again by the actual PC.
internal sealed partial class Station
{
    readonly Studio studio;
    readonly object gate;
    readonly CancellationToken stopping;
    internal readonly StationJournal Journal;
    internal readonly ResourceVault Vault;
    internal StationPlan Plan => Journal.Plan;
    internal event Action<DirectWork>? Finished;
    internal Func<MachineMeters> Meters = MeterReader.Poll;
    internal Station(Studio owner, object gate, CancellationToken stop)
    {
        studio = owner;
        this.gate = gate;
        stopping = stop;
        Journal = new(owner.Store.Root);
        foreach(var x in Journal.All().Where(x=>!x.Receiving && x.State=="done" && x.AwaitingAck))pendingAcks[x.Id]=0;
        Vault = new(owner.Store.Root);
    }
    internal bool IsController(string key) => !Plan.Host && Plan.Controller == key && studio.Store.Find(key) != null;
    internal bool NativeFrom(string key) => !ResourceMode && IsController(key) && Plan.Native;
    internal Access Effective(string key, Access legacy)
    {
        if(ResourceMode || !IsController(key))return new();
        var allowed=Plan.Permissions;
        return new(allowed.Jobs && legacy.Jobs,allowed.View && legacy.View,
            allowed.View && legacy.View && allowed.Control && legacy.Control,
            allowed.Maintain && legacy.Maintain,allowed.Updates && legacy.Updates && allowed.Maintain && legacy.Maintain);
    }
    internal void Permissions(Friend friend,Access access)
    {
        lock(gate)
        {
            Require(IsController(friend.Id),"请先在执行端指定这台主机。");
            studio.Store.Change(s=>
            {
                Require(s.Friends.GetValueOrDefault(friend.Id)==friend,"设备关联已变更，请重新打开。");
                s.Friends[friend.Id]=friend with {Grant=access};
            });
            Journal.Configure(Plan with {Permissions=access});
            if(!access.Control || !access.View)studio.Control.Release();
        }
    }
    internal bool CanSend(string key) => Plan.Host && Plan.Allows(key) && studio.Store.Find(key) != null;
    internal bool Occupied => Journal.Pending().Any(x => x.Occupies);
    internal bool NativeBlocked => Occupied || Vault.Read().Occupied(ResourceBook.Stock[0]);
    internal bool Active => Journal.Pending().Any(x => !x.Terminal && (!x.Receiving || x.Occupies));
    internal Dictionary<string,string> Projects()
    {
        var dirs=new Dictionary<string,string>(Plan.Directories);
        string lab=Path.Combine(studio.Store.Root,"Projects","BotHead-Lab");
        if(Directory.Exists(lab))dirs.TryAdd("lab",lab);
        return dirs;
    }
    internal void Bind(string key,string? root)
    {
        Require(Regex.IsMatch(key,@"\A[\p{L}\p{N} _.-]{1,60}\z") && key!="lab","请用 1 至 60 字项目名，lab 留给练习目录。");
        if(root!=null)
        {
            Require(Path.IsPathFullyQualified(root) && Directory.Exists(root) && !root.StartsWith(@"\\?\") && !root.StartsWith(@"\\.\"),
                "请选择现有的项目子目录。");
            root=Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
            var folder=Path.TrimEndingDirectorySeparator(root);
            Require(folder!=Path.GetPathRoot(root) && !StationFiles.Ci.Equals(folder,Clients.Profile) &&
                !StationFiles.Ci.Equals(folder,studio.Store.Root) && !StationFiles.Ci.Equals(folder,Path.GetDirectoryName(Environment.SystemDirectory)) &&
                !folder.StartsWith(Journal.Base,StringComparison.OrdinalIgnoreCase) &&
                !StationFiles.Ci.Equals(folder,Path.TrimEndingDirectorySeparator(Path.GetPathRoot(root)!)),
                "请只选择项目子目录，不要绑定整盘、用户目录或程序配置。");
            StationFiles.Plain(root);
        }
        lock(gate)
        {
            Require(Plan.Host && !Journal.Pending().Any(x=>!x.Terminal && x.Request?.Project==key),"请先等该项目的任务结束。");
            var entries=new Dictionary<string,string>(Plan.Directories);
            if(root==null)entries.Remove(key);
            else
            {
                Require(!entries.Keys.Any(k=>StationFiles.Ci.Equals(key,k)) && entries.Count<128,"项目名已使用或项目数量已达上限。");
                entries[key]=root;
            }
            Configure(Plan with {Directories=entries});
        }
    }
    internal bool CanUseLocal => Plan.Host && !Plan.Protect && Vault.Read().Enabled(ResourceBook.Stock[0]);
    internal Outgoing[] OpenDelegations()=>studio.Store.Read(s=>s.Sent.Values
        .Where(x=>x.Snapshot!=null ? !x.Snapshot.Terminal : x.State is "unknown" or "running" or "queued" or "hold")
        .OrderByDescending(x=>x.Updated).ToArray());
    internal void Configure(StationPlan next, string[]? reviewedDelegations=null)
    {
        lock (gate)
        {
            var old = Plan;
            Require(next.Revision == old.Revision, "设置已经改变，请重新打开。");
            Require(next.Host || studio.Store.Find(next.Controller) != null,"主机身份已变更。");
            if (old.Controller != next.Controller)
            {
                Require(!Active && !studio.Control.Busy && !studio.Store.Read(s=>s.Jobs.Values.Any(j=>!j.Terminal)),
                    "请先在工作台处理未结束的直接任务，到「小屏与接管 → 记录」核对本机原生工作，并交还控制。");
                Require(OpenDelegations().All(x=>reviewedDelegations?.Contains(x.Id)==true),
                    "尚未结束的远端委派已变化，请重新核对后再切换角色。");
            }
            if(old.Blender!=next.Blender || old.Ffmpeg!=next.Ffmpeg || old.Ffprobe!=next.Ffprobe ||
                old.RenderDevice!=next.RenderDevice || !old.Profiles.SequenceEqual(next.Profiles))
                StationPrograms.Validate(next);
            bool revise = old.Controller != next.Controller || next.Protect != old.Protect ||
                next.Blender != old.Blender || next.Ffmpeg != old.Ffmpeg || next.Ffprobe != old.Ffprobe ||
                next.RenderDevice != old.RenderDevice || next.Fingerprint != old.Fingerprint ||
                !old.Profiles.SequenceEqual(next.Profiles);
            Journal.Configure(next with { Revision = revise ? Id() : old.Revision });
            if (revise)
                foreach(var rx in Journal.Pending().Where(x=>x.Receiving && x.State=="receiving"))
                    Journal.Update(rx.Id,true,j=>j with { State="cancelled", Note="执行权限已变更，未启动。" });
            foreach(var item in Journal.Pending().Where(x=>!x.Receiving && !x.Terminal))
                if (item.Peer == studio.Identity.Key ? !CanUseLocal : !CanSend(item.Peer))
                    Journal.Update(item.Id,false,j=>j with { Cancel=true, Note="授权已关闭，正在核对是否已经执行。" });
        }
    }
    internal void Detach(string key)
    {
        lock(gate)
        {
            var current=Plan;
            if(current.Controller==key)
            {
                // Keep this PC passive after loss of its controller. Even
                // pairing with the exact same identity cannot revive grants.
                Journal.Configure(new StationPlan{ Controller="unpaired",Directories=current.Directories });
                studio.Control.Release();
                foreach(var rx in Journal.Pending().Where(x=>x.Receiving && x.Peer==key && !x.Terminal))
                    CancelHere(rx);
            }
            if(current.Host && current.Targets.ContainsKey(key))
            {
                var targets=new Dictionary<string,StationTarget>(current.Targets);
                targets.Remove(key);
                Configure(current with {Targets=targets,Excluded=ResourceMode?current.Excluded.Append(key).Distinct().ToArray():current.Excluded});
            }
        }
    }
    internal bool NativeTarget(string id) => CanSend(id) && studio.IsFresh(id) &&
        studio.Remote.TryGetValue(id,out var status) && status.Station!=null && status.Allowed.Jobs;
    internal void SetTarget(string id, bool enabled, int priority)
    {
        lock (gate)
        {
            var plan = Plan;
            Require(plan.Host && studio.Store.Find(id)!=null && priority is >= 1 and <= 999,"仅主机可选择已配对的资源。");
            Configure(plan with { Targets = new(plan.Targets) { [id] = new(enabled,priority) } });
        }
    }

    internal static bool Conflict(string a, string b) =>
        a == b || a == "exclusive" || b == "exclusive";
    string? Blocked(string lane, MachineMeters meter, bool local)
    {
        if(Journal.Warning!=null)return Journal.Warning;
        if (studio.Store.Read(s=>s.Reserved)) return "已暂停接单";
        if (studio.Control.Busy || studio.ServiceBusy || studio.Service.Busy) return "正在接管或维护";
        if (studio.Queue.Active || !local && studio.NeedsNative && Availability.OtherWork(studio.Codex.Info,studio.Agy.Info))
            return "原生 AI 正在工作";
        if (Journal.Pending().Any(x=>x.Occupies && Conflict(lane,x.Lane))) return "等待同类任务完成";
        var book = Vault.Read();
        if (book.Occupied(ResourceBook.Stock[0])) return "本机已预约或标记占用";
        if (!meter.Fresh) return "等待硬件采样";
        if (meter.RamFree is < 384 || meter.Cpu >= 95) return "内存不足或 CPU 忙碌";
        if (lane=="gpu" && (meter.GpuClients==null || meter.Load==null || meter.VideoFree==null || meter.VideoTotal is null or <= 0))
            return "GPU 状态待核对";
        if (lane is "gpu" or "exclusive" && meter.GpuBusy)
            return meter.ClientsBusy ? meter.ComputeStatus : "GPU 负载较高或显存不足";
        return null;
    }
    internal StationOffer? Offer(string caller)
    {
        var plan = Plan;
        bool own = caller == studio.Identity.Key;
        if (own ? !CanUseLocal : !IsController(caller)) return null;
        var tools = StationPrograms.Tools(plan);
        var m = Meters();
        bool share = m.Fresh && (own || plan.ShareMeters);
        string[] occupied = Journal.Pending().Where(x=>x.Occupies).Select(x=>x.Lane).Distinct().ToArray();
        var blocked = tools.Select(x=>x.Lane).Distinct().ToDictionary(k=>k,k=>Blocked(k,m,own));
        return new(plan.Revision, tools, tools.Length > 0 && blocked.Values.All(v=>v!=null) ?
                blocked.Values.Distinct().Count()==1 ? blocked.Values.First() : "各类操作均需等待" : null,
            occupied, share ? m.Gpu : null, share ? m.VideoFree : null, share ? m.Load : null, share ? m.RamFree : null,
            blocked.Where(p=>p.Value!=null).ToDictionary(p=>p.Key,p=>p.Value!),share ? m.Cpu : null,share && (own || plan.ShareDisk) ? m.DiskFree : null);
    }
    internal StationPeer[] Peers(bool local = false)
    {
        if (!Plan.Host) return [];
        var list = studio.ReadPeers().Where(x=>CanSend(x.Peer.Id)).Select(x =>
        {
            bool online = x.Status.Fresh(Now);
            return new StationPeer(x.Peer.Id, x.Peer.Name, online, Plan.Rank(x.Peer.Id),
                online ? x.Status.Last?.Station : null,x.Status.Confirmed>0?x.Status.Confirmed:null,x.Status.Link?.Live==true);
        }).OrderBy(x=>x.Priority).ThenBy(x=>x.Id).ToList();
        if (local && Offer(studio.Identity.Key) is StationOffer localOffer)
            list.Add(new(studio.Identity.Key,"本机",true,1000,localOffer));
        return list.ToArray();
    }
    static string? Block(StationOffer offer, StationTool tool) => offer.Waiting?.GetValueOrDefault(tool.Lane) ??
        offer.Block ??
        (offer.Occupied.Any(l=>Conflict(l,tool.Lane)) ? "执行环境占用中" : null);
    // Only the local file picker calls this path. The chosen file list is
    // frozen in its own receipt and never registers the parent as an MCP root.
    internal DirectWork SubmitFiles(StationTool tool,string machine,string file,string[] assets,int first,int last)
    {
        Require(file.Length>3 && file[1]==':' && Path.IsPathFullyQualified(file) &&
            !file[2..].Contains(':') && !file.StartsWith(@"\\",StringComparison.Ordinal),"请在本机选择输入文件。");
        string path=Path.GetFullPath(file),dir=Path.GetDirectoryName(path)??"";
        Require(dir!="" && !StationFiles.Ci.Equals(dir,Path.GetPathRoot(path)) &&
            !StudioFolder.Inside(path,studio.Store.Root),"请在本机的工作文件夹中选择素材。");
        var source=Path.GetFileName(path);
        var extra=assets.Select(x=>Path.GetRelativePath(dir,x).Replace('\\','/')).ToArray();
        Require(StationFiles.ValidName(source) && extra.All(StationFiles.ValidName),"依赖文件应在输入文件所在文件夹内。");
        return SubmitCore(new(Id(),Short(OperationName(tool.Name)+" · "+source,75),
            "所选文件",tool.Name,source,extra,machine,first,last),"manual",dir);
    }
    internal static string OperationName(string name)=>name switch
    {
        "ffmpeg.poster"=>"取封面","ffmpeg.info"=>"媒体检查","ffmpeg.transcode"=>"视频转码",
        "blender.render"=>"Blender 渲染","file.sha256"=>"文件校验",_=>name
    };
    string RequestKey(string requestId) => WorkQueue.RequestId(studio.Identity.Key,"direct:"+requestId);
    internal DirectWork Submit(WorkSpec request, string origin="tool")=>SubmitCore(request,origin,null);
    DirectWork SubmitCore(WorkSpec request,string origin,string? selected)
    {
        Require(Plan.Host, "执行端只接收主机任务。");
        Require(StationFiles.ValidRequest(request.RequestId) && StationFiles.ValidOperation(request.Operation),
            "请核对任务编号和操作名称。");
        Require(request.Assets.Length < StationFiles.MaxFiles && request.Project.Length is > 0 and <= 64 &&
            request.Machine.Length is > 0 and <= 80,"请核对项目、设备和素材数量。");
        StationFiles.ValidateTitle(request.Title);
        string id = RequestKey(request.RequestId);
        DirectWork? Replay()
        {
            var item = Journal.Find(id);
            if (item != null)
                Require(JsonSerializer.Serialize(item.Request,Json)==JsonSerializer.Serialize(request,Json),
                    "同一请求编号已登记其他内容，请找回原任务。");
            return item;
        }
        if (Replay() is {} saved) return saved;
        if(Journal.Warning!=null)throw new InvalidOperationException(Journal.Warning);
        string root = selected ?? Projects().GetValueOrDefault(request.Project) ??
            throw new InvalidOperationException("请在主机设置中添加此项目的工作目录。");
        var names = new[]{request.File}.Concat(request.Assets).ToArray();
        var files = names.Select(name=>StationFiles.Source(root,name)).ToArray();
        Require(!files.Any(f=>PersonalInstall.IsInstaller(f.FullName,Installation)),
            "个人安装包和设备凭据不能作为任务输入或依赖。");
        var inputs = files.Select((f,i)=>new WorkFile(names[i],f.Length,"")).ToArray();
        var stamps = files.Select(f=>f.LastWriteTimeUtc.Ticks).ToArray();
        lock (gate)
        {
            if (Replay() is {} previous) return previous;
            Require(Plan.Host && (selected!=null || Projects().GetValueOrDefault(request.Project)==root),
                "项目设置已更改。");
            bool own = request.Machine == "local";
            Require(!own || CanUseLocal,"已保护主机或本机算力未开放。可改为远端执行。");
            var peers = Peers(own);
            if (own) peers = peers.Where(p=>p.Id==studio.Identity.Key).ToArray();
            else if (request.Machine!="auto")
            {
                peers = peers.Where(p=>p.Id==request.Machine || StationFiles.Ci.Equals(p.Name,request.Machine)).ToArray();
                Require(peers.Length==1,"无法唯一确认指定设备。请用资源列表中的设备 ID。");
            }
            var existing = Journal.Pending().Where(x=>!x.Receiving && !x.Terminal).ToArray();
            Require(existing.Length < 96,"排队任务已满。");
            var options = from peer in peers
                          where peer.Online && peer.Offer != null
                          from tool in peer.Offer!.Tools
                          where tool.Name==request.Operation && StationFiles.Accepts(tool,request.File)
                          let blocked=Block(peer.Offer!,tool)
                          let waiting=existing.Count(x=>x.Peer==peer.Id && Conflict(x.Lane,tool.Lane))
                          orderby blocked!=null || waiting>0, waiting, peer.Priority, peer.Id
                          select (peer,tool,blocked);
            var chosen = options.FirstOrDefault();
            var target = chosen.peer ?? throw new InvalidOperationException("没有在线且支持该操作和文件类型的设备。没有改用本机、其他 AI 或云服务。");
            var packet = new WorkPacket(id,target.Offer!.Revision,request.Operation,request.Title,request.First,request.Last,inputs);
            StationFiles.Validate(packet,chosen.tool,false);
            var task = new DirectWork(id,target.Id,target.Name,false,"queued",chosen.blocked ?? "已在主机登记",Now,Now,
                chosen.tool.Lane,packet,request,root,stamps,Tool:chosen.tool,Origin:origin,Picked:selected!=null);
            return Journal.Save(task);
        }
    }
}
