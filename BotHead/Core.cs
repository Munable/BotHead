namespace BotHead;

internal static class Util
{
    internal const int Port = 47835, MaxMessage = 16 * 1024 * 1024;
    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        MaxDepth = 48
    };
    internal static string Version => typeof(Util).Assembly.GetName().Version!.ToString(3);
    internal static string Machine => Environment.MachineName;
    internal static string Home => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BotHead");
    internal static string Exe => Environment.ProcessPath!;
    internal static string Id() => Guid.NewGuid().ToString("N");
    internal static long Now => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
    internal static string Clock(long time) => time is <= 0 or > 253402300799999 ? "未知" : DateTimeOffset.FromUnixTimeMilliseconds(time).LocalDateTime.ToString("HH:mm:ss");
    // Keep the UTF-16 budget for tool replies and native labels, but never
    // cut a surrogate pair, variation selector or composed character apart.
    internal static int TextBoundary(ReadOnlySpan<char> text, int limit)
    {
        if (limit >= text.Length)
            return text.Length;
        int end = 0;
        while (end < limit)
        {
            int next = end + StringInfo.GetNextTextElementLength(text[end..]);
            if (next > limit)
                break;
            end = next;
        }
        return end;
    }
    internal static string Short(string? s, int length = 100) => s is null ? "" : s.Length <= length ? s : s[..TextBoundary(s, length)] + "…";
    internal static byte[] Utf(string text) => Encoding.UTF8.GetBytes(text);
    internal static string Hash(byte[] data) => Convert.ToHexString(SHA256.HashData(data));
    internal static JsonObject Obj(object v) => JsonSerializer.SerializeToNode(v, Json)!.AsObject();
    internal static string Str(this JsonNode? n, string key, string fallback = "") => n?[key]?.GetValue<string>() ?? fallback;
    internal static bool Flag(this JsonNode? n, string key, bool fallback = false) => n?[key]?.GetValue<bool>() ?? fallback;
    internal static int Num(this JsonNode? n, string key, int fallback = 0) => n?[key]?.GetValue<int>() ?? fallback;
    internal static T As<T>(this JsonNode? n) => n is null ? throw new InvalidDataException("缺少数据") : n.Deserialize<T>(Json) ?? throw new InvalidDataException();
    internal static void Require(bool ok, string reason)
    {
        if (!ok)
            throw new InvalidOperationException(reason);
    }
    internal static bool MayClear(Exception exception) =>
        exception is UnauthorizedAccessException or IOException &&
        unchecked((uint)exception.HResult) is 0x80070005 or 0x80070020 or 0x80070021;
    internal static void Atomic(string path, byte[] bytes, bool overwrite = true)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string part = path + "." + Id() + ".tmp";
        bool staged = false;
        try
        {
            using (var f = new FileStream(part, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                staged = true;
                f.Write(bytes);
                f.Flush(true);
            }
            // A short-lived Windows reader can deny replacement even when
            // both files are writable. Retry the rename of these same bytes,
            // never the mutation, the dispatch, or a delete of the original.
            ReadOnlySpan<int> delays = [12, 24, 48, 84, 128];
            for (int i = 0; ; i++)
            {
                try
                {
                    File.Move(part, path, overwrite);
                    staged = false;
                    return;
                }
                catch (Exception ex) when (i < delays.Length && MayClear(ex))
                {
                    Thread.Sleep(delays[i]);
                }
            }
        }
        finally
        {
            if (staged)
            {
                try
                {
                    File.Delete(part);
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }
    }
    internal static async Task Fire(Func<Task> work, Action<Exception> fail)
    {
        try
        {
            await work().ConfigureAwait(false);
        }
        catch (Exception ex) { fail(ex.GetBaseException()); }
    }
    internal static void Reveal(string root)
    {
        if (Directory.Exists(root))
            Process.Start(new ProcessStartInfo(root) { UseShellExecute = true });
    }
}
internal record Access(bool Jobs = false, bool View = false, bool Control = false, bool Maintain = false, bool Updates = false);
internal record Friend(string Id, string Name, string Address, Access Grant, string MachineName)
{
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)] public bool PendingDiscovery {get;init;}
}
internal record Project(string Key, string Root, string AgyProject = "", string CodexProject = "");
internal record Offer(string Id, string Name, string Address, long Seen, string Role = "");
internal record Reference(string Name, string Sha256, byte[] Body);
internal record Ticket(string Key, string Project, string Title, string Goal, string Client = "codex", string Mode = "default",
    string Model = "", bool Exclusive = true, string Parent = "", Reference[]? Files = null, string[]? Tools = null);
internal record Job(string Id, string Owner, Ticket Request, string State, string Reason, long Created, long Updated,
    string Thread = "", string Turn = "", long Started = 0, string NativeMode = "未核实", string Model = "", string Root = "", string Digest = "", string PriorTurn = "", string NativeProject = "", long LastConfirmed = 0, string[]? CompletedTools = null, string Interaction = "", bool SwarmActivity = false, long? NativeElapsedMs = null, string InitialModel = "", string BlockedBy = "", ToolIssue[]? ToolIssues = null)
{
    [JsonIgnore] public bool Terminal => State is "done" or "failed" or "cancelled" or "rejected" or "resolved";
    [JsonIgnore] public bool Busy => !Terminal && State != "queued";
    [JsonIgnore]
    public string Label => State switch
    {
        "unknown" => "回执不明",
        "pausing" => "正在暂停",
        "paused" => "已暂停",
        "queued" => "排队",
        "preparing" => "核对项目",
        "sending" => "已提交待确认",
        "running" => "工作中",
        "done" => "已结束",
        "failed" => "失败",
        "rejected" => "未发送",
        "hold" => "待核对",
        "cancelled" => "已撤回",
        "resolved" => Reason == "已确认在原线程继续" ? "已续作" : "人工确认结束",
        "waiting" => "等待处理",
        _ => State
    };
}
internal record Outgoing(string Peer, string Id, string Digest, string State, string Title, long Updated, Job? Snapshot = null, string Origin = "");
internal record Remembered(Device Last, long Seen);
internal sealed class Ledger
{
    public string Alias { get; set; } = Machine;
    public bool Reserved
    {
        get; set;
    }
    public bool SharingPaused
    {
        get; set;
    }
    public bool Sound { get; set; } = true;
    public bool AwakeOnWork { get; set; }
    public bool PrivateNotices
    {
        get; set;
    }
    public string AppTheme { get; set; } = "system";
    public bool SoftwareRendering
    {
        get; set;
    }
    public bool SaveBandwidth
    {
        get; set;
    }
    public bool PauseCovered { get; set; } = true;
    public bool PreviewsPaused
    {
        get; set;
    }
    public ServiceOrder? Service
    {
        get; set;
    }
    public Dictionary<string, Project> Projects { get; set; } = new();
    public Dictionary<string, Friend> Friends { get; set; } = new();
    public Dictionary<string, OverviewPreference> WatchSettings { get; set; } = new();
    public Dictionary<string, Job> Jobs { get; set; } = new();
    public LocalRun[] LocalRuns { get; set; } = [];
    public Dictionary<string, Outgoing> Sent { get; set; } = new();
    public Dictionary<string, Remembered> LastKnown { get; set; } = new();
}
internal sealed class Store
{
    readonly object gate = new();
    readonly string statePath;
    Ledger current;
    public readonly string Root;
    public Store(string root)
    {
        Root = Path.GetFullPath(root);
        Directory.CreateDirectory(Root);
        statePath = Path.Combine(Root, "studio.json");
        if (File.Exists(statePath))
            current = JsonSerializer.Deserialize<Ledger>(File.ReadAllBytes(statePath), Json) ?? throw new InvalidDataException("无法读取本机记录，已暂停接单");
        else
        {
            current = new();
            string lab = Path.Combine(root, "Projects", "BotHead-Lab");
            Directory.CreateDirectory(lab);
            Change(s => s.Projects.Add("lab", new("lab", lab)));
        }
    }
    public T Read<T>(Func<Ledger, T> get)
    {
        lock (gate)
            return get(current);
    }
    public void Change(Action<Ledger> set)
    {
        lock (gate)
        {
            var n = new Ledger
            {
                Alias = current.Alias,
                Reserved = current.Reserved,
                SharingPaused = current.SharingPaused,
                Sound = current.Sound,
                AwakeOnWork = current.AwakeOnWork,
                PrivateNotices = current.PrivateNotices,
                SaveBandwidth = current.SaveBandwidth,
                PreviewsPaused = current.PreviewsPaused,
                PauseCovered = current.PauseCovered,
                SoftwareRendering = current.SoftwareRendering,
                Service = current.Service,
                Projects = new(current.Projects),
                Friends = new(current.Friends),
                WatchSettings = new(current.WatchSettings),
                Jobs = new(current.Jobs),
                Sent = new(current.Sent),
                LocalRuns = current.LocalRuns,
                LastKnown = new(current.LastKnown)
            };
            set(n);
            Atomic(statePath, JsonSerializer.SerializeToUtf8Bytes(n, Json));
            current = n;
        }
    }
    public Friend? Find(string key) => Read(s => s.Friends.GetValueOrDefault(key));
    public Job? FindJob(string key) => Read(s => s.Jobs.GetValueOrDefault(key));
    public event Action<string>? Event;
    readonly object logLock = new();
    public void Note(string msg)
    {
        var line = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss}  {Short(msg.ReplaceLineEndings(" "), 350)}";
        try
        {
            lock (logLock)
            {
                var file = Path.Combine(Root, "events.log");
                if (File.Exists(file) && new FileInfo(file).Length > 2_000_000)
                    File.Move(file, file + ".old", true);
                File.AppendAllText(file, line + Environment.NewLine);
            }
        }
        catch (IOException) { }
        Event?.Invoke(line);
    }
}
internal sealed class Identity : IDisposable
{
    public readonly X509Certificate2 Certificate;
    public readonly string Key;
    public Identity(string root)
    {
        string file = Path.Combine(root, "identity.dpapi");
        if (!File.Exists(file))
        {
            using var rsa = RSA.Create(3072);
            var req = new CertificateRequest("CN=BotHead", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            req.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature | X509KeyUsageFlags.KeyEncipherment, true));
            using var cert = req.CreateSelfSigned(DateTimeOffset.Now.AddDays(-1), DateTimeOffset.Now.AddYears(5));
            byte[] key = cert.Export(X509ContentType.Pfx);
            try
            {
                Atomic(file, ProtectedData.Protect(key, null, DataProtectionScope.CurrentUser), overwrite: false);
            }
            finally { CryptographicOperations.ZeroMemory(key); }
        }
        byte[] raw = ProtectedData.Unprotect(File.ReadAllBytes(file), null, DataProtectionScope.CurrentUser);
        try
        {
            Certificate = X509CertificateLoader.LoadPkcs12(raw, null, X509KeyStorageFlags.UserKeySet);
        }
        finally { CryptographicOperations.ZeroMemory(raw); }
        Key = Hash(Certificate.RawData);
    }
    public void Dispose() => Certificate.Dispose();
}
