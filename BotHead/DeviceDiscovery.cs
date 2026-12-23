namespace BotHead;

internal sealed partial class Station
{
    internal bool ResourceMode => studio.Network.Resources==this;
    internal volatile PersonalInstall? Installation;
    internal bool FirstStart => Plan.Host && !Journal.Configured;
    internal bool HostSelected => Plan.Host && Journal.Configured;
    bool CleanStart => FirstStart && studio.Store.Read(s=>s.Friends.Count==0 && s.Sent.Count==0 && s.Jobs.Count==0)
        && Journal.Warning==null && Journal.All().Length==0;
    internal string LocalRole => HostSelected?"host":"resource";

    // Run before the listener, independently of the lifetime of any window.
    // Previously configured desktops retain their pins, pause state and grants.
    internal void EnableResources(string? installer=null)
    {
        lock(gate)
        {
            // A crash between recording the TLS peer and committing the plan must
            // not turn this machine into a host or strand an unfinished registration.
            if(studio.Store.Read(s=>s.Friends.Values.Any(f=>f.PendingDiscovery)))
                studio.Store.Change(s=>
                {
                    foreach(var f in s.Friends.Values.Where(f=>f.PendingDiscovery).ToArray())
                        if(Plan.Controller==f.Id || Plan.Targets.ContainsKey(f.Id))
                            s.Friends[f.Id]=f with {PendingDiscovery=false};
                        else s.Friends.Remove(f.Id);
                });
            Installation=PersonalInstall.Load(Journal.Base,CleanStart?installer:null,HostSelected);
            studio.Network.Resources=this;
        }
    }
    internal void RefreshPrograms()
    {
        _=Task.Run(()=>Fire(async()=>
        {
            while(!stopping.IsCancellationRequested)
            {
                var current=Plan;
                if(!current.Host && current.AutomaticPrograms && !Active)
                {
                    try
                    {
                        var tools=StationPrograms.Automatic(current,Meters());
                        lock(gate)
                        {
                            if(Plan==current && !Active && (tools.Blender!=current.Blender ||
                                tools.Ffmpeg!=current.Ffmpeg || tools.Ffprobe!=current.Ffprobe ||
                                tools.RenderDevice!=current.RenderDevice))
                                Configure(current with {Blender=tools.Blender,RenderDevice=tools.RenderDevice,
                                    Ffmpeg=tools.Ffmpeg,Ffprobe=tools.Ffprobe});
                        }
                    }
                    catch(Exception e) {studio.Store.Note("程序识别 · "+Short(e.Message));}
                }
                await Task.Delay(120000,stopping);
            }
        },_=>{}));
    }
    internal void SelectHost()
    {
        lock(gate)
        {
            Require(FirstStart && Installation?.Host is null or "","这台电脑已指定主机。");
            Require(!studio.Network.HostSeen,"已有主机在线，这台电脑将自动共享可用程序。");
            Installation??=PersonalInstall.Load(Journal.Base,null,true);
            Configure(Plan with { Protect=true });
        }
    }
    internal bool AcceptsMember(string key,string role)
    {
        var install=Installation;
        if (install==null || studio.Store.Find(key)!=null || Plan.Excluded.Contains(key))return false;
        if(role=="resource")return HostSelected && install.Host=="" && Plan.Targets.Count<128;
        return role=="host" && CleanStart && (install.Host=="" || install.Host==key) &&
            !studio.Store.Read(s=>s.Reserved);
    }
    // Called only after authenticated discovery AND the matching TLS handshake.
    // Serialize registration against choosing the host, pausing and another LAN connection.
    internal Friend AddMember(string key,string role,string name,string machine,string ip,Func<bool> live)
    {
        var offer=role=="host"?StationPrograms.Automatic(Plan,Meters()):null;
        lock(gate)
        {
            if(studio.Store.Find(key) is {} previous)return previous;
            Require(!stopping.IsCancellationRequested && AcceptsMember(key,role) && live(),"设备状态已改变。");
            var before=Plan;
            var friend=new Friend(key,name,ip,new Access(),machine);
            var proposed=offer==null?
                before with {Targets=new(before.Targets){[key]=new(true)}} :
                offer with {Controller=key,AutomaticPrograms=true,ShareDisk=true};
            // The grant is empty until the local plan has committed. In particular
            // an incomplete first write never grants desktop or command access.
            studio.Store.Change(s=>s.Friends.Add(key,friend with {PendingDiscovery=true}));
            try { Configure(proposed); }
            catch
            {
                if(Plan==before)studio.Store.Change(s=>s.Friends.Remove(key));
                throw;
            }
            studio.Store.Change(s=>s.Friends[key]=s.Friends[key] with {PendingDiscovery=false});
            studio.Store.Note(role=="host"?"已识别主机 "+name:"资源上线 "+name);
            return friend;
        }
    }
}

internal sealed partial class Network
{
    internal Station? Resources;
    readonly ConcurrentDictionary<string,Offer> members=new();
    internal bool HostSeen => NearbyHosts.Any();
    internal bool HostConflict => NearbyHosts.Take(2).Count()>1;
    IEnumerable<Offer> NearbyHosts => members.Values.Where(x=>x.Role=="host" && Now-x.Seen is >=0 and <12000);
    internal byte[]? Advertisement()
    {
        if(Sleeping || Resources?.Installation is not {} install)return null;
        var role=Resources.LocalRole;
        return JsonSerializer.SerializeToUtf8Bytes(new {bh=2,key=local.Key,role,tag=install.Tag(local.Key,role)},Json);
    }
    // No alias, hardware data, installed tools or task state in discovery.
    internal bool ReceiveMember(JsonNode? o,IPAddress ip)
    {
        if(Sleeping || !Allowed(ip) || Resources?.Installation is not {} install || o.Num("bh")!=2)return false;
        string key=o.Str("key"),role=o.Str("role");
        if(key==local.Key || key.Length!=64 || !key.All(char.IsAsciiHexDigitUpper) ||
            !install.Matches(key,role,o.Str("tag")) || members.Count>=256 && !members.ContainsKey(key))return false;
        var peer=new Offer(key,"",ip.ToString(),Now,role);
        members[key]=peer;
        if(store.Find(key)!=null)found[key]=peer;
        return true;
    }
    internal bool Identified(string key,string ip,string? role=null)
    {
        return !Sleeping && !stop.IsCancellationRequested && members.TryGetValue(key,out var peer) &&
            peer.Address==ip && Now-peer.Seen is >=0 and <12000 &&
            (role==null || role==peer.Role) && (peer.Role!="host" || !HostConflict) &&
            Resources?.AcceptsMember(key,peer.Role)==true;
    }
    // Prefer the host as the caller. A worker can also connect when only its
    // outbound path is available. Duplicate sessions use Link's normal tie-break.
    async Task FindMembers()
    {
        while(!stop.IsCancellationRequested)
        {
            await Task.Delay(1600,stop.Token);
            foreach(var (id,peer) in members.ToArray())
            {
                if(Now-peer.Seen is <0 or >20000){members.TryRemove(new(id,peer));continue;}
                if(!Identified(id,peer.Address) || !dialing.TryAdd(id,1))continue;
                _=Task.Run(()=>Fire(async()=>
                {
                    try
                    {
                        if(peer.Role=="host")await Task.Delay(2200,stop.Token);
                        if(Get(id)==null && Identified(id,peer.Address))await Join(IPAddress.Parse(peer.Address),id,false);
                    }
                    finally {dialing.TryRemove(id,out _);}
                },_=>{}));
            }
        }
    }
}
