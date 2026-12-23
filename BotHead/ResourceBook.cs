namespace BotHead;

// Per-user only. No state from here goes in a peer status packet or the normal
// activity log. A subscription is not a balance and a balance is not permission.
internal sealed record ResourceItem(string Key, string Name, string[] Kinds, string Fee, string Channel,
    int Order, string? Site = null, bool Local = false, bool Custom = false, string? Guidance = null);

// Workflow is the user's choice for this entry, not a capability of a recipe.
// Records created before 0.9.4 remain query-only until explicitly enabled.
internal sealed record Allowance(bool Enabled = false, decimal? Left = null, long AsOf = 0,
    string Source = "", int? Priority = null, bool Busy = false, string Revision = "", bool Workflow = false);

internal sealed record ResourceSlip(string Id, string Route, string Kind, string Title, string Brief,
    long Created, string State, string Revision, string? Result = null, long Changed = 0,
    string? RequestKey = null, decimal? Expected = null, string? SuggestedName = null,
    decimal? Reported = null, long? PreviousAt = null, decimal? PreviousLeft = null)
{
    internal bool Active => State is "review" or "opened";
    internal bool Suggestion => SuggestedName != null;
    internal bool Booking => !Suggestion && Reported == null;
}

internal sealed class ResourceBook
{
    public int Format { get; set; } = 1;
    public int Tier { get; set; } = 5;
    public bool UltraHidden { get; set; }
    public Dictionary<string, Allowance> Rules { get; set; } = new();
    public List<ResourceItem> Added { get; set; } = new();
    public List<ResourceSlip> Work { get; set; } = new();
    public long Sequence { get; set; }
    public StudioFolder? Folder { get; set; }
    public List<Slot> Slots { get; set; } = new();
    public Dictionary<string, Reading> Observed { get; set; } = new();
    // The same protected, mutex-serialized record is read by every native
    // conversation and the desktop. Never include bindings in a peer packet.
    public Dictionary<string, ResourceBinding> Connections { get; set; } = new();
    public Dictionary<string, string> LinkGenerations { get; set; } = new();
    public string UnboundRevision { get; set; } = "";
    public HashSet<string> AutoRead { get; set; } = new();

    internal static readonly Dictionary<string, string> Kinds = new()
    {
        ["compute"] = "计算", ["image"] = "图片", ["video"] = "视频", ["music"] = "音乐",
        ["storage"] = "存储", ["code"] = "开发", ["api"] = "API", ["other"] = "其他"
    };
    internal static readonly ResourceItem[] Stock = [
        new("workstation", "本机算力", ["compute"], "使用本机硬件", "本机", 10, Local:true),
        new("drive-c", "本机磁盘", ["storage"], "本机存储", "本机", 10, Local:true),
        new("colab", "Colab", ["compute"], "Colab 计算单元", "会员网页", 20, "https://colab.research.google.com/"),
        new("flow", "Flow", ["image", "video"], "Flow 积分", "默认浏览器", 10, "https://flow.google.com/"),
        new("music", "Flow Music", ["music"], "独立音乐积分", "默认浏览器", 10, "https://www.flowmusic.app/"),
        new("drive", "Google Drive", ["storage"], "Google 共享空间", "会员网页", 20, "https://drive.google.com/"),
        new("agy", "Antigravity", ["code"], "订阅配额，需核对超额设置", "原生应用", 10, "https://antigravity.google/docs/plans/"),
        new("cloud", "Google Cloud", ["api"], "开发者赠金，超额可能收费", "默认浏览器", 10, "https://developers.google.com/program/my-benefits")
    ];
    internal static bool IsUltra(ResourceItem s) => !s.Local && !s.Custom;
    internal static string Unit(ResourceItem s) => s.Key switch
    {
        "colab" => "CU", "flow" or "music" => "积分", "cloud" => "美元", "drive" => "TB",
        _ when s.Custom => "单位", _ => ""
    };
    internal string Grant(ResourceItem s) => s.Key switch
    {
        "colab" => Tier == 5 ? "每月 1,000 CU" : "每月 2,000 CU",
        "flow" => Tier == 5 ? "每月 10,000 积分" : "每月 25,000 积分",
        "music" => "每月 30,000 积分",
        "cloud" => Tier == 5 ? "每月 40 美元" : "每月 100 美元",
        "drive" => Tier == 5 ? "共享 20 TB" : "共享 30 TB",
        "agy" => "按模型限额", _ => ""
    };
    internal static string Describe(ResourceItem s) => s.Key switch
    {
        "colab" => "用云端 CPU 或 GPU 做计算。在 Colab 的资源面板查看可用计算单元。实例分配与每小时消耗以现场为准，用完记得断开并删除自己创建的运行时。",
        "flow" => "生成、编辑图片和视频。可把一份要求交给 Flow Agent 批量处理。生成前核对使用的模型、次数和扣费来源。",
        "music" => "生成或改编音乐。到 Flow Music 的账户页查看剩余积分。音乐积分单独计算，不与视频共用。",
        "cloud" => "只打开开发者权益页。赠金需领取并满足结算条件，使用 API 有额外扣费风险。此入口不会调用 API。",
        "drive" => "用于选定文件的中转。存储空间由多项 Google 服务共用，容量与计算积分分开记录。不会自动上传文件或同步整个项目。",
        "agy" => "在原生 Antigravity 中使用开发额度。确认模型、超额开关和 API 密钥设置。网页入口只打开官方套餐说明。",
        "workstation" => "读本机显卡、内存和处理器负载。瞬时利用率不能证明设备空闲，外部工作可以由你手动标记占用。",
        "drive-c" => "只读系统盘可用空间，不列出文件，不读取其他盘或网络共享。",
        _ => s.Guidance ?? "写下它的用途、使用条件和限制。不会执行其中的命令。"
    };
    internal IEnumerable<ResourceItem> All => Stock.Concat(Added);
    internal ResourceItem? Find(string key) => All.FirstOrDefault(s => s.Key == key);
    internal Allowance Rule(ResourceItem s) => Rules.GetValueOrDefault(s.Key) ?? new();
    internal bool Enabled(ResourceItem s) => !(UltraHidden && IsUltra(s)) && Rule(s).Enabled;
    internal bool Workflow(ResourceItem s) => Enabled(s) && Rule(s).Workflow;
    internal void SetWorkflow(ResourceBook shown,ResourceItem s,bool allow)
    {
        // A click cannot transfer to a replacement binding or an edited URL.
        var binding=shown.Connections.GetValueOrDefault(s.Key);
        Require(Find(s.Key)!=null && Enabled(s) && Rule(s)==shown.Rule(s) &&
            (binding==null ? !Connections.ContainsKey(s.Key) :
                Connections.ContainsKey(s.Key) &&
                LinkGenerations.GetValueOrDefault(binding.Recipe.Id)==shown.LinkGenerations.GetValueOrDefault(binding.Recipe.Id)),
            "资源已变更，请重新查看。");
        Set(s,Rule(s) with{Workflow=allow});
    }
    internal int Rank(ResourceItem s) => Rule(s).Priority ?? s.Order;
    internal bool Occupied(ResourceItem s) => Rule(s).Busy || ResourceSlots.Busy(this, s.Key) ||
        Work.Any(w => w.Active && w.Booking && w.Route == s.Key);
    internal static bool Fresh(Allowance a, long at) =>
        a.Left != null && a.AsOf > 0 && at >= a.AsOf && at - a.AsOf < 24 * 3600_000L;

    internal void Set(ResourceItem entry, Allowance rule)
    {
        Require(Find(entry.Key) != null && rule.Priority is null or (>= 1 and <= 99)
            && rule.Left is null or (>= 0 and <= 1_000_000_000), "请检查资源设置");
        Require(!rule.Enabled || !IsUltra(entry) || !UltraHidden, "这个订阅已关闭，请先在用户页恢复。");
        var old = Rule(entry);
        bool changed = old.Enabled != rule.Enabled || old.Workflow != rule.Workflow || old.Busy != rule.Busy ||
            old.Priority != rule.Priority;
        Rules[entry.Key] = rule with { Revision = changed || old.Revision == "" ? Id() : old.Revision };
        if (changed)
        {
            if (Connections.TryGetValue(entry.Key,out var binding)) LinkGenerations[binding.Recipe.Id] = Id();
            if (!rule.Enabled)
            {
                Observed.Remove(entry.Key);
                AutoRead.Remove(entry.Key);
            }
            Invalidate(entry.Key);
            // Ordering new work must not orphan an accepted job or a receipt.
            // Never carry over a receipt through disable/re-enable.
            if (old.Enabled && rule.Enabled)
                for (int i=0;i<Work.Count;i++)
                    if (Work[i].Route == entry.Key && Work[i].Revision == old.Revision)
                        Work[i] = Work[i] with { Revision = Rules[entry.Key].Revision };
        }
    }
    void Invalidate(string key)
    {
        for (int i = 0; i < Work.Count; i++)
            if (Work[i].Route == key && Work[i].State == "review")
                Work[i] = Work[i] with { State = "expired", Changed = Now };
        // Already opened work stays on the user's page until reconciled.
    }
    internal void SetPlan(int tier, bool hide)
    {
        Require(tier is 5 or 20, "请检查套餐");
        bool switched = Tier != tier;
        Tier = tier;
        UltraHidden = hide;
        foreach (var s in Stock.Where(IsUltra))
        {
            // Tier is an estimate for older entitlement cards. It cannot
            // replace an account or the balance observed at the service.
            bool linked = Connections.ContainsKey(s.Key);
            if (linked && !hide) continue;
            if (linked) LinkGenerations[s.Key] = Id();
            Observed.Remove(s.Key);
            AutoRead.Remove(s.Key);
            var a = Rule(s);
            Rules[s.Key] = (switched || linked ? new Allowance(Priority:a.Priority, Busy:a.Busy) : a)
                with { Enabled = false, Revision = Id() };
            Invalidate(s.Key);
        }
    }
    internal static string Clean(string value, int limit)
    {
        value = value.Trim();
        Require(value.Length is > 0 && value.Length <= limit && !value.Any(c =>
            char.IsControl(c) && c != '\n' && c != '\r' || char.GetUnicodeCategory(c) == UnicodeCategory.Format),
            "请填写有效的文字，检查长度和不可见字符。");
        return value;
    }
    internal ResourceItem Add(string name, string kind, bool local, string? guidance = null, string? site = null)
    {
        name = Clean(name, 42);
        Require(!name.Contains('\n') && !name.Contains('\r') && Kinds.ContainsKey(kind), "请选择用途并填写单行名称");
        Require(Added.Count < 48 && !All.Any(x => x.Name.Equals(name, StringComparison.OrdinalIgnoreCase)), "请检查数量或重名");
        site = string.IsNullOrWhiteSpace(site) ? null : ResourceWeb.Normalize(site);
        Require(!local || site == null, "网页需要联网，请取消仅在本机使用。");
        var s = new ResourceItem(Id(), name, [kind], local ? "用户登记 · 本地" : "费用需确认", site==null ? "手动操作" : "默认浏览器", 50, site,
            Local:local, Custom:true, Guidance:string.IsNullOrWhiteSpace(guidance) ? null : Clean(guidance,360));
        Added.Add(s);
        return s;
    }
    // Only the interactive Add action enables a manually registered resource.
    // Merely parsing a template or receiving a suggestion grants nothing.
    internal ResourceItem AddForWorkflow(string name,string kind,bool local,string? guidance=null,string? site=null)
    {
        var item=Add(name,kind,local,guidance,site);
        Set(item,new Allowance(Enabled:true,Workflow:true));
        return item;
    }
    internal void SetWebsite(ResourceItem s, string value)
    {
        var before = Find(s.Key);
        Require(before is { Custom:true, Local:false } && before.Site == s.Site, "资源已更新，请重新打开。");
        var site = string.IsNullOrWhiteSpace(value) ? null : ResourceWeb.Normalize(value);
        if (site == s.Site) return;
        Require(!Slots.Any(t => t.Key==s.Key && t.Alive) && !Work.Any(w=>w.Route==s.Key && w.State=="opened"),
            "请在占用结束后更改网址。");
        var rule = Rule(s);
        DropCustomBinding(s);
        Observed.Remove(s.Key);
        Invalidate(s.Key);
        Rules[s.Key] = new Allowance(false, Priority:rule.Priority, Busy:rule.Busy, Revision:Id());
        Added[Added.IndexOf(before!)] = before! with { Site=site, Channel=site==null ? "手动操作" : "默认浏览器" };
    }
    internal void Remove(ResourceItem s)
    {
        Require(s.Custom && !Work.Any(w => w.Route == s.Key && w.State == "opened"), "先核对已经开始的任务。");
        Invalidate(s.Key);
        Rules.Remove(s.Key);
        DropCustomBinding(s);
        Observed.Remove(s.Key);
        AutoRead.Remove(s.Key);
        Added.RemoveAll(c => c.Key == s.Key);
        Work.RemoveAll(w => w.Route == s.Key);
    }
    void DropCustomBinding(ResourceItem s)
    {
        if (!Connections.Remove(s.Key,out var link)) return;
        // Invalidate checks for recipes still awaiting first registration
        // without retaining a list of previously removed community IDs.
        LinkGenerations.Remove(link.Recipe.Id);
        LinkGenerations.Remove(s.Key);
        UnboundRevision = Id();
    }
}

// The UI and each stdio client have separate lifetimes. Serialize the entire
// read/modify/write sequence across processes. Never use a stale fallback copy.
internal sealed class ResourceVault(string root)
{
    // Reuse the latest reading from the same authorized account and route.
    // No new query, file write, account details or refresh timer. Ignore probes
    // and old observations after pause, replacement or a permission change.
    readonly Dictionary<string,(string Generation,Reading Sample)> recent=new();
    internal void Observe(ResourceBook b,ResourceItem item,Reading sample)
    {
        if(!b.Workflow(item) || !b.Connections.TryGetValue(item.Key,out var binding) ||
            !b.LinkGenerations.TryGetValue(binding.Recipe.Id,out var gen) || Now-sample.At is <0 or >=900_000)return;
        lock(recent)
        {
            if(recent.TryGetValue(item.Key,out var previous) && previous.Generation==gen &&
                previous.Sample.At>sample.At && previous.Sample.At<=Now)return;
            if(recent.Count>64)recent.Clear();
            recent[item.Key]=(gen,sample with {Text="",Source="",Windows=null});
        }
    }
    internal Reading? Current(ResourceBook b,string key)
    {
        var saved=b.Observed.GetValueOrDefault(key);
        if(b.Find(key) is {} item && b.Workflow(item) && b.Connections.TryGetValue(key,out var binding))
        {
            lock(recent)
                if(recent.TryGetValue(key,out var live) &&
                    live.Generation==b.LinkGenerations.GetValueOrDefault(binding.Recipe.Id) &&
                    Now-live.Sample.At is >=0 and <900_000 && live.Sample.At>=(saved?.At??0))return ForDisplay(live.Sample);
        }
        return ForDisplay(saved);
        Reading? ForDisplay(Reading? r) => key=="colab" && r!=null &&
            (r.Running!=null || r.Rate!=null) && !r.UsageFresh ? r with { Running=null,Rate=null,Text="" } : r;
    }
    internal string Root => root;
    internal string StateDir => Path.Combine(Root, "studio");
    internal static ResourceVault Local() => new(Home);
    // A rehearsal has its own in-memory book and no path to a real client.
    // Preserve the same transaction and rollback semantics as the real book.
    byte[]? sandbox;
    readonly Lock sandboxLock = new();
    internal bool Practice => sandbox != null;
    internal static ResourceVault Rehearsal()
    {
        var book = new ResourceBook();
        book.Set(book.Find("music")!, new Allowance(true, 860, Now, "演示数据"));
        return new ResourceVault(Path.Combine(Path.GetTempPath(), "BotHead-Practice-" + Id()))
            { sandbox = JsonSerializer.SerializeToUtf8Bytes(book, Json) };
    }
    readonly string path = Path.Combine(root, "resources-v1.dat");
    readonly string gate = @"Local\BotHead.Resources." + Convert.ToHexString(SHA256.HashData(Utf(Path.GetFullPath(root).ToUpperInvariant())))[..24];
    internal ResourceBook Read() => Access(b => b, false);
    internal void Change(Action<ResourceBook> edit) => Access(b => { edit(b); return true; }, true);
    internal T Access<T>(Func<ResourceBook, T> work, bool save, Func<T,bool>? commit=null)
    {
        if (Practice)
        {
            lock (sandboxLock)
            {
                var copy = JsonSerializer.Deserialize<ResourceBook>(sandbox!, Json)!;
                var value = work(copy);
                if (save && (commit==null || commit(value)))
                {
                    copy.Sequence++;
                    sandbox = JsonSerializer.SerializeToUtf8Bytes(copy, Json);
                }
                return value;
            }
        }
        using var mutex = new Mutex(false, gate);
        try { Require(mutex.WaitOne(3000), "设置正在更新，请稍后再试。"); }
        catch (AbandonedMutexException) { }
        try
        {
            ResourceBook book;
            try
            {
                book = !File.Exists(path) ? new() :
                    JsonSerializer.Deserialize<ResourceBook>(ProtectedData.Unprotect(File.ReadAllBytes(path),
                        null, DataProtectionScope.CurrentUser), Json) ?? throw new InvalidDataException();
                Require(book.Format == 1 && book.Added.Count <= 48 && book.Work.Count <= 160 &&
                    book.Connections != null && book.Connections.Count <= 56 && book.LinkGenerations != null, "资源记录格式不兼容。");
            }
            catch { throw new InvalidOperationException("无法核对本机资源记录，已停止提供资源。原文件保留。"); }
            var result = work(book);
            if (save && (commit==null || commit(result)))
            {
                book.Sequence++;
                Atomic(path, ProtectedData.Protect(JsonSerializer.SerializeToUtf8Bytes(book, Json), null, DataProtectionScope.CurrentUser));
            }
            return result;
        }
        finally { mutex.ReleaseMutex(); }
    }
}
