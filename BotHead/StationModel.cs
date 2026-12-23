namespace BotHead;

// Only the person at this PC can change a role, approve an executable or bind a project.
// The peer receives operation names, never the program path or argument template.
internal sealed record StationTarget(bool Enabled, int Priority = 50);
internal sealed record StationProfile(string Name, string Program, string Extension, string Output,
    string[] Arguments, string Lane = "exclusive");
internal sealed record StationPlan
{
    public string Controller { get; init; } = "";
    public bool Protect { get; init; } = true;
    public string Revision { get; init; } = Id();
    public Dictionary<string, StationTarget> Targets { get; init; } = new();
    public Dictionary<string,string> Directories { get; init; } = new();
    public string Blender { get; init; } = "";
    public string RenderDevice { get; init; } = "CPU";
    public string Ffmpeg { get; init; } = "";
    public string Ffprobe { get; init; } = "";
    public bool Fingerprint { get; init; }
    public StationProfile[] Profiles { get; init; } = [];
    public bool ShareMeters { get; init; }
    public bool ShareDisk { get; init; }
    public bool AutomaticPrograms { get; init; }
    public string[] Excluded { get; init; } = [];
    public Access Permissions { get; init; } = new();
    [JsonIgnore] public bool Native => Permissions.Jobs;
    [JsonIgnore] public bool Host => Controller.Length == 0;
    internal bool Allows(string key) => Targets.GetValueOrDefault(key)?.Enabled == true;
    internal int Rank(string key) => Targets.GetValueOrDefault(key)?.Priority ?? 50;
}

internal sealed record StationTool(string Name, string Lane, string Input, string Output, string? Device = null);
internal sealed record StationOffer(string Revision, StationTool[] Tools, string? Block, string[] Occupied,
    string? Gpu = null, long? FreeMiB = null, int? Load = null, long? MemoryMiB = null,
    Dictionary<string,string>? Waiting = null, int? Cpu = null,long? DiskMiB=null);
internal sealed record StationPeer(string Id, string Name, bool Online, int Priority, StationOffer? Offer,
    long? ConfirmedAt=null,bool Connected=false);
internal sealed record WorkFile(string Name, long Bytes, string Sha);
internal sealed record WorkSpec(string RequestId, string Title, string Project, string Operation, string File,
    string[] Assets, string Machine = "auto", int First = 1, int Last = 1);
internal sealed record WorkPacket(string Id, string Revision, string Operation, string Title, int First, int Last,
    WorkFile[] Files)
{
    internal string Digest() => Hash(JsonSerializer.SerializeToUtf8Bytes(this, Json));
}
internal sealed record WorkReply(string Id, string Digest, string State, string Note,
    int Completed = 0, WorkFile[]? Outputs = null, string? Missing = null, long Offset = 0);
internal sealed record DirectWork(string Id, string Peer, string PeerName, bool Receiving,
    string State, string Note, long Created, long Updated, string Lane, WorkPacket Packet,
    WorkSpec? Request = null, string? Root = null, long[]? Stamps = null,
    WorkFile[]? Outputs = null, int Completed = 0, bool Cancel = false,
    int Pid = 0, long Began = 0, long Moved = 0, bool Submitted = false, StationTool? Tool = null, bool Retrieved = false,
    bool Offered = false, string? AbortReason = null, string Origin = "", bool AwaitingAck = false, bool Picked = false)
{
    [JsonIgnore] internal bool Terminal => State is "done" or "failed" or "cancelled";
    [JsonIgnore] internal bool Occupies => Receiving && State is "starting" or "running" or "hold";
    [JsonIgnore] internal string Title => Packet.Title;
    [JsonIgnore] internal int Total => Packet.Last - Packet.First + 1;
    [JsonIgnore] internal string Label => State switch
    {
        "queued" => "排队中", "staging" => "准备文件", "receiving" => "接收中",
        "sending" => "发送中", "starting" => "启动中", "running" => "执行中",
        "checking" => "核对中", "fetching" => "取回中", "done" => "已完成",
        "failed" => "失败", "cancelled" => "已取消", "hold" => "待核对", _ => "待确认"
    };
    [JsonIgnore] internal string? OutputDir => Root == null ? null :
        Path.Combine(Root, ".bothead-local", "results", Id);
}

// This directory is private to one Windows profile, separate from NAS and the legacy ledger.
internal sealed class StationJournal
{
    readonly Dictionary<string, DirectWork> entries = new();
    readonly object serial = new();
    readonly Dictionary<string, DirectWork> pending = new();
    DirectWork[]? active;
    long change;
    internal long ListRevision => Interlocked.Read(ref change);
    readonly string dir;
    readonly string setup;
    internal bool Configured => File.Exists(setup);
    long lastCreated;
    internal volatile StationPlan Plan;
    internal readonly string Base;
    internal string? Warning { get; }
    internal StationJournal(string root)
    {
        Base = Path.Combine(root, "station-v1");
        dir = Path.Combine(Base, "jobs");
        setup = Path.Combine(Base, "plan.json");
        Directory.CreateDirectory(dir);
        Plan = File.Exists(setup) ? Read<StationPlan>(setup) : new();
        // A broken receipt is not evidence of free capacity. Keep other
        // receipts readable, leave the bad file untouched and disallow starts.
        int unreadable=0;
        foreach (var path in Directory.EnumerateFiles(dir, "*.json"))
        {
            DirectWork item;
            try
            {
                StationFiles.Plain(path);
                item=Read<DirectWork>(path);
                Require(StationFiles.ValidId(item.Id) && item.Packet?.Id==item.Id &&
                    Path.GetFileName(path)==Key(item.Id,item.Receiving)+".json" &&
                    !string.IsNullOrWhiteSpace(item.Peer) && item.Note!=null && item.Packet.Title!=null &&
                    item.Packet.Files is {Length:>0} && item.Packet.Files.All(f=>f?.Name!=null && f.Sha!=null) &&
                    item.State is "queued" or "staging" or "receiving" or "sending" or "starting" or "running"
                        or "checking" or "fetching" or "done" or "failed" or "cancelled" or "hold" &&
                    (item.Receiving || item.Request!=null) &&
                    (item.Outputs==null || item.Outputs.All(f=>f?.Name!=null && f.Sha!=null)),
                    "任务记录不完整。");
            }
            catch(Exception e) when (e is JsonException or IOException or UnauthorizedAccessException
                or InvalidDataException or InvalidOperationException or ArgumentException)
            {
                unreadable++;
                continue;
            }
            entries.Add(Key(item.Id, item.Receiving), item);
            if(!item.Terminal)pending.Add(Key(item.Id,item.Receiving),item);
            lastCreated=Math.Max(lastCreated,item.Created);
        }
        if(unreadable>0)Warning=$"有 {unreadable} 份工作记录无法读取。已保留原文件，暂停新工作。请核对本机记录或从备份恢复后重启，勿重复提交。";
        foreach (var item in All().Where(x => x.Occupies && x.State != "hold"))
            Save(item with { State = "hold", Note = "执行端重新启动，请核对本机进程。不会自动重跑。" });
    }
    static T Read<T>(string file) where T: class =>
        JsonSerializer.Deserialize<T>(File.ReadAllBytes(file), Json) ?? throw new InvalidDataException("本机任务记录不可读。");
    static string Key(string id, bool rx) => (rx ? "in-" : "out-") + id;
    internal void Configure(StationPlan plan)
    {
        lock (serial)
        {
            Atomic(setup, JsonSerializer.SerializeToUtf8Bytes(plan, Json));
            Plan = plan;
        }
    }
    internal DirectWork[] All()
    {
        lock (serial) return entries.Values.OrderBy(x => x.Created).ThenBy(x => x.Id).ToArray();
    }
    // The scheduler, device status, and power manager only read live
    // receipts. Do not re-sort the entire history several times a second.
    internal DirectWork[] Pending()
    {
        lock(serial)return active??=pending.Values.OrderBy(x=>x.Created).ThenBy(x=>x.Id).ToArray();
    }
    internal DirectWork? Find(string id, bool rx = false)
    {
        lock (serial) return entries.GetValueOrDefault(Key(id,rx));
    }
    internal DirectWork Save(DirectWork work)
    {
        lock (serial)
        {
            Require(StationFiles.ValidId(work.Id), "任务编号无效。");
            var key = Key(work.Id,work.Receiving);
            var old = entries.GetValueOrDefault(key);
            if(old==null && Warning!=null)throw new InvalidOperationException(Warning);
            Require(old == null || old.Peer == work.Peer && (!old.Terminal || old == work), "任务已经结束或归属已变更。");
            if (old == work) return work;
            // Two native threads can enqueue during one millisecond. Preserve the
            // actual order of admission across both scheduling and restarts.
            long created = old?.Created ?? Math.Max(work.Created,lastCreated+1);
            var next = work with { Created=created, Updated = Math.Max(Math.Max(created, Now),(old?.Updated??0)+1),
                Cancel = work.Cancel || old?.Cancel == true };
            Atomic(Path.Combine(dir,key + ".json"),JsonSerializer.SerializeToUtf8Bytes(next, Json),old!=null);
            lastCreated=Math.Max(lastCreated,created);
            entries[key] = next;
            if(next.Terminal)pending.Remove(key);else pending[key]=next;
            active=null;
            // Live progress is read directly by the row. A full layout is
            // needed only when a job enters the list or moves to history.
            if(old==null || next.Terminal)Interlocked.Increment(ref change);
            return next;
        }
    }
    internal DirectWork Update(string id, bool rx, Func<DirectWork,DirectWork> change)
    {
        lock (serial)
        {
            var item = entries[Key(id,rx)];
            return item.Terminal ? item : Save(change(item));
        }
    }
    internal void Retrieved(string id,bool receiving=true)
    {
        lock(serial)
        {
            string key=Key(id,receiving);
            var current=entries[key];
            Require(current.State=="done","执行尚未完成。");
            if(receiving ? current.Retrieved : !current.AwaitingAck)return;
            var updated=receiving ? current with {Retrieved=true,Updated=Math.Max(Now,current.Updated+1)} :
                current with {AwaitingAck=false};
            Atomic(Path.Combine(dir,key+".json"),JsonSerializer.SerializeToUtf8Bytes(updated,Json));
            entries[key]=updated;
            if(receiving)Interlocked.Increment(ref change);
        }
    }
}
