namespace BotHead;

// UI and MCP consume exactly the same already-observed facts. This projection
// never opens a browser, starts a CLI, calls a provider or allocates an instance.
internal sealed record ServiceSnapshot(string Id,string Name,string[] Kinds,string? Via,string Access,
    string State,string Occupancy,string? Check=null,decimal? Amount=null,string? Unit=null,
    int? Instances=null,decimal? PerHour=null,long? CheckedAt=null,string? Plan=null)
{
    internal static IEnumerable<ResourceItem> Items(ResourceBook b) =>
        b.All.Where(item=>item.Key is not ("workstation" or "drive-c") &&
            !(b.UltraHidden && ResourceBook.IsUltra(item)) && (b.Enabled(item) || b.Connections.ContainsKey(item.Key)))
            .OrderBy(item=>item.Key switch{"flow"=>0,"colab"=>1,"drive"=>2,_=>3}).ThenBy(item=>item.Name);
    internal static ServiceSnapshot Read(ResourceBook b,ResourceItem item,ResourceVault vault)
    {
        string key=item.Key;
        var binding=b.Connections.GetValueOrDefault(key);
        var reading=vault.Current(b,key);
        bool on=b.Enabled(item);
        bool fresh=on && binding?.Issue==null && reading?.Fresh==true;
        // Assignment counts describe an instant, not the lifetime of a CU balance.
        int? instances=fresh && key=="colab" && reading!.UsageFresh ? reading.Running:null;
        string use=b.Occupied(item)?"held":instances switch {>0=>"running",0=>"none",_=>"unknown"};
        string state=!on?"disabled":binding?.Issue??(fresh?(reading!.Depleted?"depleted":"checked"):
            reading?.Status!="read"?"unchecked":"stale");
        return new(binding?.Recipe.Id??key,item.Name,item.Kinds,binding?.Path.Via,
            !on?"disabled":b.Workflow(item)?"workflow":"query",state,use,binding?.Path.Read,
            fresh?reading!.Left:null,fresh && reading!.Left.HasValue?binding?.Path.Unit??ResourceBook.Unit(item):null,
            instances,instances!=null?reading!.Rate:null,
            reading is {Status:"read"} && reading.At<=Now?reading.At:null,fresh?binding?.Plan:null);
    }
    internal string Text()
    {
        if(State=="disabled")return "已停用";
        if(Occupancy=="held")return "本机占用中";
        if(State=="depleted")return "额度已用完";
        if(State=="stale")return "待更新";
        if(State=="unchecked")return "待核对";
        if(State!="checked")return ConnectionCatalog.ShortIssue(State);
        string balance=Amount?.ToString("#,##0.######",CultureInfo.InvariantCulture)+" "+Unit;
        if(Instances!=null)return Instances+" 个实例"+
            (Instances>0 && PerHour!=null?"  ·  "+PerHour.Value.ToString("0.###",CultureInfo.InvariantCulture)+" CU/时":"")+
            (Amount!=null?"  ·  "+balance:"");
        if(Amount!=null)return balance;
        return Check switch{"profile"=>"账号已核对","version"=>"版本已核对","availability"=>"能力已核对",_=>"已核对"};
    }
}

internal sealed partial class Station
{
    // Only for the UI and model. The scheduler must never treat the request
    // it is about to start as another pending occupant of its own lane.
    internal StationOffer VisibleOffer(string id,StationOffer raw,Func<StationTool,bool>? matches=null)
    {
        var tools=matches==null?raw.Tools:raw.Tools.Where(matches).ToArray();
        var assigned=Journal.Pending().Where(x=>x.Peer==id && !x.Receiving && x.Outputs==null && !x.Terminal).ToArray();
        var active=assigned.Where(x=>x.State=="running" && ReadTask(x).State=="running").Select(x=>x.Lane);
        var occupied=raw.Occupied.Concat(active).Distinct().ToArray();
        var waiting=new Dictionary<string,string>();
        foreach(var t in tools)
        {
            string? reason=Journal.Warning??Block(raw,t);
            if(reason==null && occupied.Any(l=>Conflict(l,t.Lane)))reason="等待同类任务完成";
            if(reason==null && assigned.Any(x=>Conflict(t.Lane,x.Lane)))reason="主机已安排同类工作";
            if(reason!=null)waiting[t.Lane]=reason;
        }
        return raw with {Tools=tools,Occupied=occupied,Waiting=waiting.Count>0?waiting:null};
    }
    // Scope readiness to the requested operations. A free CPU doesn't make
    // a filtered GPU request ready. No usable observation means no offer.
    internal static string AvailabilityOf(StationPeer peer,StationOffer? offer)
    {
        if(!peer.Online)return peer.Connected?"checking":"offline";
        if(offer==null)return "checking";
        if(offer.Block=="已暂停接单")return "paused";
        if(offer.Tools.Length==0)return "empty";
        int ready=offer.Tools.Count(t=>Block(offer,t)==null);
        return ready==0?"waiting":ready<offer.Tools.Length?"partial":"ready";
    }
    object ResourcesForModel(string operation)
    {
        var book=Vault.Read();
        var m=Meters();
        var plan=Plan;
        var targets=Peers(true).Where(p=>operation=="" || p.Offer?.Tools.Any(t=>t.Name==operation)==true)
            .Select(p=>
            {
                var o=p.Offer==null?null:VisibleOffer(p.Id,p.Offer,t=>operation=="" || t.Name==operation);
                return new {id=p.Id==studio.Identity.Key?"local":p.Id,p.Name,p.Online,
                    state=AvailabilityOf(p,o),p.ConfirmedAt,
                    o?.Tools,o?.Occupied,o?.Waiting,o?.Gpu,o?.Cpu,o?.Load,o?.FreeMiB,
                    o?.MemoryMiB,o?.DiskMiB};
            }).ToArray();
        var services=operation!=""?null:ServiceSnapshot.Items(book).Select(item=>ServiceSnapshot.Read(book,item,Vault)).ToArray();
        var projects=Projects();
        // A native client can stage one-off inputs using its own file tools.
        // No absolute path from a tool argument can widen this scope.
        var inbox=ResourceMode && projects.ContainsKey("lab") && plan.Directories.Count==0 ?
            new {project="lab",folder=@"%LOCALAPPDATA%\BotHead\Projects\BotHead-Lab"}:null;
        return new {protectHost=plan.Protect,warning=Journal.Warning,projects=projects.Keys.ToArray(),inbox,
            local=new {machineName=Machine,build=Util.Version,observedAt=m.Fresh?m.At:(long?)null},
            host=operation==""?new {name=studio.Store.Read(s=>s.Alias),gpu=m.Fresh?m.Gpu:null,
                cpu=m.Fresh?m.Cpu:null,load=m.Fresh?m.Load:null,freeMiB=m.Fresh?m.VideoFree:null,
                memoryMiB=m.Fresh?m.RamFree:null,diskMiB=m.Fresh?m.DiskFree:null}:null,
            targets,services=services?.Length>0?services:null,
            note="auto 只用远端。partial 表示部分可用，waiting 按 CPU、GPU 或独占操作区分。confirmedAt 是主机上次收到设备状态的时间。云端按 resource_check once 的 canUse 使用。"};
    }
}
