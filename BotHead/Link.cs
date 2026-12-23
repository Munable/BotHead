using System.Buffers.Binary;
using System.Net.Security;
using System.Security.Authentication;
using System.Net.NetworkInformation;

namespace BotHead;

internal static class Lan
{
    public static bool Private(IPAddress a)
    {
        if (a.AddressFamily != AddressFamily.InterNetwork)
            return false;
        var b = a.GetAddressBytes();
        return b[0] == 10 || (b[0] == 172 && b[1] is >= 16 and <= 31) ||
            (b[0] == 192 && b[1] == 168) || (b[0] == 100 && b[1] is >= 64 and <= 127);
    }
    public static IPAddress ReadAddress(string value)
    {
        string text = value.Trim();
        Require(IPAddress.TryParse(text, out var ip) && ip.ToString() == text && Private(ip), "请输入对方显示的局域网 IPv4 地址");
        return ip!;
    }
    public static IEnumerable<UnicastIPAddressInformation> Addresses()
    {
        // Adapter teardown can invalidate a just-enumerated interface.
        // Treat that as no usable LAN for this check, never a wider network.
        try
        {
            return NetworkInterface.GetAllNetworkInterfaces().Where(n => n.OperationalStatus == OperationalStatus.Up)
                .SelectMany(n => n.GetIPProperties().UnicastAddresses).Where(a => Private(a.Address)).ToArray();
        }
        catch (NetworkInformationException) { return []; }
    }
    public static bool IsLocal(IPAddress remote)
    {
        if (!Private(remote))
            return false;
        var b = remote.GetAddressBytes();
        var here = Addresses().ToArray();
        return !here.Any(a => a.Address.Equals(remote)) && here.Any(a =>
        {
            var mask = a.IPv4Mask.GetAddressBytes();
            var local = a.Address.GetAddressBytes();
            return Enumerable.Range(0, 4).All(i => (local[i] & mask[i]) == (b[i] & mask[i]))
                || (local[0] == 100 && b[0] == 100);
        });
    }
    public static IPAddress Broadcast(UnicastIPAddressInformation a)
    {
        var b = a.Address.GetAddressBytes();
        var mask = a.IPv4Mask.GetAddressBytes();
        return new(Enumerable.Range(0, 4).Select(i => (byte)(b[i] | ~mask[i])).ToArray());
    }
    public static string Display() => string.Join("  ·  ", Addresses().Select(a => a.Address.ToString()));
    public static string Clean(string text)
    {
        var s = Regex.Replace(text, @"[^\p{L}\p{Nd}_ .\-（）()]", "").Trim();
        return s.Length > 36 ? s[..36] : s;
    }
}
internal sealed class Wire(TcpClient socket) : IDisposable
{
    readonly SslStream tls = new(socket.GetStream(), false);
    readonly SemaphoreSlim writing = new(1, 1);
    long uploaded, downloaded;
    public long Uploaded => Interlocked.Read(ref uploaded);
    public long Downloaded => Interlocked.Read(ref downloaded);
    int closed;
    public void Dispose()
    {
        if (Interlocked.Exchange(ref closed, 1) == 0)
        {
            socket.Dispose();
            tls.Dispose();
        }
    }
    public async Task<string> Authenticate(Identity local, bool dial, Func<string, bool> allow, CancellationToken ct)
    {
        socket.NoDelay = true;
        string remote = "";
        bool Verify(object _, X509Certificate? raw, X509Chain? chain, SslPolicyErrors errors)
        {
            if (raw == null)
                return false;
            using var cert = X509CertificateLoader.LoadCertificate(raw.GetRawCertData());
            using var pub = cert.GetRSAPublicKey();
            remote = Hash(cert.RawData);
            return pub?.KeySize >= 2048 && cert.NotBefore <= DateTime.Now && cert.NotAfter > DateTime.Now &&
                remote != local.Key && allow(remote);
        }
        const SslProtocols prot = SslProtocols.Tls12 | SslProtocols.Tls13;
        if (dial)
        {
            await tls.AuthenticateAsClientAsync(new SslClientAuthenticationOptions
            {
                TargetHost = "BotHead",
                EnabledSslProtocols = prot,
                RemoteCertificateValidationCallback = Verify,
                ClientCertificates = new X509CertificateCollection { local.Certificate },
                LocalCertificateSelectionCallback = (_, _, _, _, _) => local.Certificate,
                AllowRenegotiation = false,
                AllowTlsResume = false
            }, ct);
        }
        else
            await tls.AuthenticateAsServerAsync(new SslServerAuthenticationOptions
            {
                ServerCertificate = local.Certificate,
                EnabledSslProtocols = prot,
                RemoteCertificateValidationCallback = Verify,
                ClientCertificateRequired = true,
                AllowRenegotiation = false,
                AllowTlsResume = false
            }, ct);
        Require(tls.IsMutuallyAuthenticated && remote.Length == 64, "需要双向设备证书");
        return remote;
    }
    public async Task Write(object msg, CancellationToken ct)
    {
        var b = JsonSerializer.SerializeToUtf8Bytes(msg, Json);
        Require(b.Length <= MaxMessage, "消息太大");
        var len = new byte[4];
        BinaryPrimitives.WriteInt32BigEndian(len, b.Length);
        await writing.WaitAsync(ct);
        try
        {
            await tls.WriteAsync(len, ct);
            await tls.WriteAsync(b, ct);
            Interlocked.Add(ref uploaded, b.Length + 4L);
        }
        catch { Dispose(); throw; }
        finally { writing.Release(); }
    }
    public async Task<JsonObject> Read(int max, CancellationToken ct)
    {
        var len = new byte[4];
        await tls.ReadExactlyAsync(len, ct);
        int n = BinaryPrimitives.ReadInt32BigEndian(len);
        Require(n > 0 && n <= max, "无效的消息长度");
        byte[] b = new byte[n];
        await tls.ReadExactlyAsync(b, ct);
        Interlocked.Add(ref downloaded, n + 4L);
        return JsonNode.Parse(b, documentOptions: new()
        {
            MaxDepth = 40
        })!.AsObject();
    }
}
internal sealed class Link(Wire wire, Friend friend, bool outgoing) : IDisposable
{
    volatile Friend peer = friend;
    public Friend Peer => peer;
    internal void Rename(string alias) => peer = peer with { Name = alias };
    public readonly bool Outgoing = outgoing;
    public readonly string Session = Id();
    public readonly DesktopProof Preview = new();
    public readonly PreviewStats Desktops = new(), Windows = new();
    public readonly StatusPublisher Publisher = new();
    public readonly StatusReceiver Receiver = new();
    public long Uploaded => wire.Uploaded;
    public long Downloaded => wire.Downloaded;
    // Two windows can share a connection. An older acknowledgement arriving
    // late must not hide a newer revocation or overwrite its reason.
    readonly Dictionary<string, string> ended = new();
    readonly Queue<string> receipts = new();
    public string EndedReason(string lease)
    {
        lock (ended)
            return ended.TryGetValue(lease, out var why) && why != "" ? why : "对方已收回控制，恢复只读";
    }
    public bool Revoked(string lease)
    {
        lock (ended)
            return ended.ContainsKey(lease);
    }
    public void Ended(string lease, string reason = "")
    {
        Require(Guid.TryParseExact(lease, "N", out _), "无效控制回执");
        lock (ended)
        {
            if (!ended.TryAdd(lease, Short(reason, 90)))
                return;
            receipts.Enqueue(lease);
            while (receipts.Count > 64)
                ended.Remove(receipts.Dequeue());
        }
    }
    // A stop notice invalidates any older status response or frame still in flight.
    long stoppedRevision;
    public void ViewStopped(long revision)
    {
        lock (Preview)
            if (revision > stoppedRevision)
                Interlocked.Exchange(ref stoppedRevision, revision);
    }
    public bool AwaitingViewStatus(long revision) => Interlocked.Read(ref stoppedRevision) > revision;
    readonly ConcurrentDictionary<string, TaskCompletionSource<JsonObject>> pending = new();
    readonly CancellationTokenSource stop = new();
    readonly SemaphoreSlim workers = new(12);
    public bool Live => !stop.IsCancellationRequested;
    public async Task<JsonObject> Call(string op, object? data = null, int seconds = 10)
    {
        var id = Id();
        var done = new TaskCompletionSource<JsonObject>(TaskCreationOptions.RunContinuationsAsynchronously);
        pending[id] = done;
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
            timeout.CancelAfter(TimeSpan.FromSeconds(seconds));
            await wire.Write(new
            {
                id,
                op,
                data = data ?? new
                {
                }
            }, timeout.Token);
            var r = await done.Task.WaitAsync(timeout.Token);
            if (r["error"] != null)
                throw new InvalidOperationException(r.Str("error"));
            return r["value"]?.AsObject() ?? new();
        }
        catch (OperationCanceledException) { throw new IOException(Live ? "请求超时，请核对远端记录" : "连接已断开"); }
        finally { pending.TryRemove(id, out _); }
    }
    public async Task Run(Func<Link, string, JsonObject, Task<object>> handle)
    {
        _ = Fire(async () =>
        {
            while (Live)
            {
                await Task.Delay(2500, stop.Token);
                await Call("ping", null, 6);
            }
        }, _ => Dispose());
        try
        {
            while (Live)
            {
                var packet = await wire.Read(MaxMessage, stop.Token);
                if (packet["reply"] != null)
                {
                    if (pending.TryGetValue(packet.Str("reply"), out var done))
                        done.TrySetResult(packet);
                    continue;
                }
                var id = packet.Str("id");
                var op = packet.Str("op");
                Require(id.Length == 32 && op.Length <= 40 && workers.Wait(0), "连接过载");
                _ = Fire(async () =>
                {
                    try
                    {
                        // Do not let an input batch, an on-disk update or a screen grab
                        // block the reader from processing an urgent return packet.
                        // workers bounds concurrency. The driver awaits each input reply.
                        if (op is not ("ping" or "release" or "controlEnded" or "viewStopped"))
                            await Task.Yield();
                        if (!Live)
                            return;
                        object response;
                        try
                        {
                            var value = op == "ping" ? new
                            {
                                ok = true
                            } : await handle(this, op, packet["data"]!.AsObject());
                            response = new
                            {
                                reply = id,
                                value
                            };
                        }
                        catch (Exception ex) { response = new { reply = id, error = Short(ex.GetBaseException().Message, 400) }; }
                        await wire.Write(response, stop.Token);
                    }
                    finally { workers.Release(); }
                }, _ => Dispose());
            }
        }
        finally { Dispose(); }
    }
    public void Dispose()
    {
        if (!Live)
            return;
        stop.Cancel();
        wire.Dispose();
    }
}

internal record Pairing(string Name, string MachineName, string Ip, string Code, string Key)
{
    [JsonIgnore]
    internal Func<long>? Remaining
    {
        get; init;
    }
}
internal sealed partial class Network(Store store, Identity local, int port = Port, bool loopback = false) : IDisposable
{
    readonly CancellationTokenSource stop = new();
    readonly ConcurrentDictionary<string, Link> online = new();
    readonly ConcurrentDictionary<string, Offer> found = new();
    readonly ConcurrentDictionary<string, byte> dialing = new();
    readonly SemaphoreSlim slots = new(24), pairLock = new(1);
    public Func<Pairing, Task<Access?>> Confirm = _ => Task.FromResult<Access?>(null);
    public Func<Link, string, JsonObject, Task<object>> Handle = (_, _, _) => throw new InvalidOperationException();
    public event Action<Link>? Closed;
    public event Action<Link>? Opened;
    public Link[] Online => Sleeping ? [] : online.Values.Where(l => l.Live).ToArray();
    public Offer[] Found => found.Values.Where(f => Now - f.Seen is >= 0 and < 12000 && store.Find(f.Id) == null).ToArray();
    public Link? Get(string key) => !Sleeping && online.TryGetValue(key, out var link) && link.Live ? link : null;
    // Resolve the user's label against the ledger and the winning live
    // connection in the same publication window as rename and reconnect.
    internal Link Named(string machine)
    {
        lock (online)
        {
            return store.Read(s =>
            {
                var target = PeerNames.Resolve(s.Friends.Values, machine);
                var link = Get(target.Id);
                Require(link != null, "电脑未连接，请检查配对和网络");
                Require(PeerNames.Matches(link!.Peer, machine), "设备名称刚刚变更，请重新核对");
                return link;
            });
        }
    }
    public void Start(bool outboundOnly = false)
    {
        if (Interlocked.Exchange(ref started, 1) != 0)
            return;
        OutboundOnly = outboundOnly;
        if (!outboundOnly)
            _ = Task.Run(() => incoming.Run(Listen, stop.Token));
        if (loopback)
            return;
        if (!outboundOnly || Resources!=null)
        {
            _ = Task.Run(() => discovery.Run(Discover, stop.Token));
            if(Resources!=null)_=Task.Run(()=>Fire(FindMembers,e=>store.Note("查找设备 · "+Short(e.Message))));
        }
        _ = Task.Run(() => Fire(Recover, e => { if (!stop.IsCancellationRequested) store.Note("重连 · " + e.Message); }));
    }
    async Task Recover()
    {
        while (!stop.IsCancellationRequested)
        {
            foreach (var p in store.Read(s => s.Friends.Values.ToArray()))
            {
                if (Sleeping || Get(p.Id) != null || !dialing.TryAdd(p.Id, 1))
                    continue;
                _ = Task.Run(() => Fire(async () =>
                {
                    try
                    {
                        if (stop.IsCancellationRequested || store.Find(p.Id) != p || Get(p.Id) != null)
                            return;
                        string ip = NextAddress(p, found.GetValueOrDefault(p.Id), Now);
                        if (IPAddress.TryParse(ip, out var addr) && Lan.IsLocal(addr))
                            await Join(addr, p.Id, false);
                    }
                    finally { dialing.TryRemove(p.Id, out _); }
                }, _ => { }));
            }
            await Task.Delay(4500, stop.Token);
        }
    }
    async Task Discover(Action bound)
    {
        // A previously installed outbound-only host can discover resources by
        // sending from an ephemeral port. It never starts a TCP listener.
        using var udp = new UdpClient(new IPEndPoint(IPAddress.Any, OutboundOnly?0:port)) { EnableBroadcast = true };
        using var scope = CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
        bound();
        var send = Announce(udp, scope.Token);
        var read = ReceiveAnnouncements(udp, scope.Token);
        await Task.WhenAny(send, read);
        scope.Cancel();
        await Task.WhenAll(send, read);
    }
    async Task Announce(UdpClient udp, CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            var member=Advertisement();
            foreach (var a in Lan.Addresses().Where(i => i.PrefixLength <= 30))
            {
                var opening = Invitation;
                var hello = JsonSerializer.SerializeToUtf8Bytes(new
                {
                    bh = 1,
                    key = local.Key,
                    name = opening!=null ? store.Read(s => s.Alias) : "",
                    pair = opening!=null
                }, Json);
                try
                {
                    var to=new IPEndPoint(Lan.Broadcast(a),port);
                    if(member!=null)await udp.SendAsync(member,to,token);
                    if(Resources==null || store.Read(s=>s.Friends.Count>0))await udp.SendAsync(hello,to,token);
                }
                catch (SocketException) { }
            }
            foreach (var item in found.Where(k => Now - k.Value.Seen is < 0 or > 20000).ToArray())
                found.TryRemove(item);
            await Task.Delay(PairingOpen || member!=null ? 2200 : 5000, token);
        }
    }
    async Task ReceiveAnnouncements(UdpClient udp, CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            UdpReceiveResult r;
            try
            {
                r = await udp.ReceiveAsync(token);
            }
            catch (SocketException ex) when (ex.SocketErrorCode == SocketError.ConnectionReset) { continue; }
            if (r.Buffer.Length > 1024 || !Lan.IsLocal(r.RemoteEndPoint.Address))
                continue;
            try
            {
                var o = JsonNode.Parse(r.Buffer);
                if(o.Num("bh")==2)
                {
                    if(ReceiveMember(o,r.RemoteEndPoint.Address) && !OutboundOnly && r.RemoteEndPoint.Port!=port &&
                        o.Str("role")!=Resources!.LocalRole && Advertisement() is {} reply)
                        await udp.SendAsync(reply,r.RemoteEndPoint,token);
                    continue;
                }
                if(Resources!=null && o.Flag("pair"))continue;
                string key = o.Str("key");
                if (o.Num("bh") != 1 || key == local.Key || !Regex.IsMatch(key, "^[0-9A-F]{64}$") ||
                   (!o.Flag("pair") && store.Find(key) == null) || found.Count >= 128 && !found.ContainsKey(key))
                    continue;
                found[key] = new(key, Lan.Clean(o.Str("name")), r.RemoteEndPoint.Address.ToString(), Now,
                    o.Flag("pair") && o.Str("role") is "host" or "resource" ? o.Str("role") : "");
            }
            catch (Exception) { }
        }
    }
    bool Allowed(IPAddress address) => loopback ? IPAddress.IsLoopback(address) : Lan.IsLocal(address);
    async Task Listen(Action bound)
    {
        using var listener = new TcpListener(loopback ? IPAddress.Loopback : IPAddress.Any, port);
        listener.Server.ExclusiveAddressUse = true;
        listener.Start();
        bound();
        while (!stop.IsCancellationRequested)
        {
            var tcp = await listener.AcceptTcpClientAsync(stop.Token);
            var ip = ((IPEndPoint)tcp.Client.RemoteEndPoint!).Address;
            long epoch = SessionEpoch;
            if (Sleeping || !Allowed(ip) || !slots.Wait(0))
            {
                tcp.Dispose();
                continue;
            }
            var invitation = Invitation;
            _ = Task.Run(() => Fire(async () =>
            {
                try
                {
                    await Connect(tcp, false, null, false, invitation, epoch);
                }
                finally { slots.Release(); tcp.Dispose(); }
            }, ex => { if (PairingOpen && ex is not EndOfStreamException) store.Note("连接未建立 · " + Short(ex.Message)); }));
        }
    }
    public async Task Join(IPAddress address, string? key, bool pairing, int? remotePort = null, PairWindow? window = null)
    {
        long epoch = SessionEpoch;
        Require(!Sleeping, "系统正在挂起，请在恢复后重试");
        Require(Allowed(address), "仅允许本地私有网络中的另一台电脑");
        if (pairing)
        {
            window ??= Invitation ?? BeginPairing();
            Require(Valid(window), "本轮配对已关闭，请重新打开添加电脑");
        }
        var tcp = new TcpClient(AddressFamily.InterNetwork);
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
            timeout.CancelAfter(4500);
            await tcp.ConnectAsync(address, remotePort ?? port, timeout.Token);
            await Connect(tcp, true, key, pairing, window, epoch);
        }
        catch { tcp.Dispose(); throw; }
    }
    public async Task Reconnect(string key, IPAddress address, int? remotePort = null)
    {
        Require(store.Find(key) != null, "这台电脑已解除配对");
        Require(Allowed(address), "请核对对方地址及当前的局域网连接");
        // An automatic retry may already be using the last saved address.
        // Do not disconnect a session that has recovered in the meantime.
        for (int i = 0; i < 100; i++)
        {
            if (Get(key) != null)
                return;
            if (dialing.TryAdd(key, 1))
            {
                try
                {
                    if (Get(key) == null)
                        await Join(address, key, false, remotePort);
                    Require(Get(key) != null, "连接已中断，请检查对方是否运行 BotHead");
                    return;
                }
                finally { dialing.TryRemove(key, out _); }
            }
            await Task.Delay(100, stop.Token);
        }
        throw new InvalidOperationException("还在尝试上次的地址，请稍后再试");
    }
    async Task Connect(TcpClient tcp, bool dial, string? expected, bool pair, PairWindow? window, long epoch)
    {
        var wire = new Wire(tcp);
        var ip = ((IPEndPoint)tcp.Client.RemoteEndPoint!).Address.ToString();
        using var ct = CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
        ct.CancelAfter(8500);
        try
        {
            string key = await wire.Authenticate(local, dial, k => (expected == null || expected == k) &&
                (store.Find(k) != null || (Resources==null ? Valid(window) && (!dial || pair) : Identified(k,ip))), ct.Token);
            var known = store.Find(key);
            string salt = Hash(RandomNumberGenerator.GetBytes(32));
            await wire.Write(new
            {
                v = 1,
                name = store.Read(s => s.Alias),
                machine = Machine,
                commit = Hash(Utf(salt)),
                role = Resources?.LocalRole,
                pair = Resources==null && (pair || known == null)
            }, ct.Token);
            var hello = await wire.Read(2048, ct.Token);
            Require(hello.Num("v") == 1, "协议版本不兼容");
            var name = Lan.Clean(hello.Str("name"));
            var machine = Lan.Clean(hello.Str("machine"));
            Require(name != "" && machine != "", "缺少设备名");
            bool first = known == null || hello.Flag("pair") || pair;
            if(first && Resources!=null)
            {
                string role=hello.Str("role");
                Require(known==null && !pair && !hello.Flag("pair") && Identified(key,ip,role),"未识别此设备。");
                known=Resources.AddMember(key,role,name,machine,ip,
                    ()=>!ct.IsCancellationRequested && SessionEpoch==epoch && Identified(key,ip,role));
            }
            else if (first)
            {
                Require(!dial || pair, "对方已不再保留配对，请重新核对两端设备");
                Require(Valid(window) && pairLock.Wait(0), "请先在两台电脑点「添加电脑」，一次只配对一台");
                try
                {
                    await wire.Write(new
                    {
                        salt
                    }, ct.Token);
                    var other = (await wire.Read(256, ct.Token)).Str("salt");
                    Require(other.Length == 64 && Hash(Utf(other)) == hello.Str("commit"), "配对校验失败");
                    var full = Hash(Utf(dial ? local.Key + salt + key + other : key + other + local.Key + salt));
                    string code = full[..4] + " " + full[4..8] + " " + full[8..12];
                    ct.CancelAfter(130000);
                    long started = Environment.TickCount64;
                    long Remaining() => Valid(window) && !ct.IsCancellationRequested ?
                        Math.Min(window!.Remaining, Math.Max(0, 120000 - (Environment.TickCount64 - started))) : 0;
                    Require(Remaining() > 0, "本轮配对已关闭，请重新核对设备");
                    var request = new Pairing(name,machine,ip,code,key){Remaining=Remaining};
                    Require(hello.Str("role")=="","请使用个人安装包。");
                    var grant = await Confirm(request).WaitAsync(ct.Token);
                    if (Remaining() == 0)
                        grant = null;
                    await wire.Write(new
                    {
                        ok = grant != null
                    }, ct.Token);
                    Require(grant != null && (await wire.Read(128, ct.Token)).Flag("ok"), "配对取消或对方未同意");
                    known = new(key, name, ip, grant!, machine);
                    SavePairing(window, known);
                    store.Note($"已配对 {machine} · {ip} · 设备 {key[..10]}");
                }
                finally { pairLock.Release(); }
            }
            Link link;
            lock (online)
            {
                Require(!Sleeping && SessionEpoch == epoch, "电脑已挂起或恢复，请重新连接");
                var prev = Get(key);
                if (prev != null && (prev.Outgoing == dial || dial != (string.CompareOrdinal(local.Key, key) < 0)))
                {
                    // A late hello on a discarded socket must never change
                    // the name or address of the connection the user sees.
                    wire.Dispose();
                    return;
                }
                known = store.Find(key) ?? throw new InvalidOperationException("已解除配对");
                if (!first && (known.Address != ip || known.Name != name || known.MachineName != machine))
                    store.Change(s => s.Friends[key] = known = s.Friends[key] with { Address = ip, Name = name, MachineName = machine });
                link = new Link(wire, known, dial);
                prev?.Dispose();
                online[key] = link;
                trySaved.TryRemove(key, out _);
            }
            async Task Session()
            {
                try
                {
                    store.Note($"{machine} 已连接 · {ip} · 会话 {link.Session[..8]}");
                    Opened?.Invoke(link);
                    await link.Run(Handle);
                }
                finally
                {
                    online.TryRemove(new KeyValuePair<string, Link>(key, link));
                    link.Dispose();
                    Closed?.Invoke(link);
                    store.Note(machine + " 连接断开，控制权已释放");
                }
            }
            // A manual pair or reconnect can be initiated by a WPF click.
            // Keep the receive loop off that dispatcher even in this case.
            var task = Task.Run(() => Fire(Session, _ => { }));
            if (!dial)
                await task;
        }
        catch { wire.Dispose(); throw; }
    }
    // Alias changes must not tear down screen links or invalidate receipts.
    // A status may update the display name of its authenticated identity only.
    internal void RefreshAlias(Link link, Device status)
    {
        string name = status.Name;
        var known = link.Peer;
        if (known.Id != status.Id || name == known.Name || string.IsNullOrWhiteSpace(name) || name.Length > 36 ||
            name != Lan.Clean(name) || Lan.Clean(status.MachineName) != known.MachineName || status.Controller != "")
            return;
        lock (online)
        {
            if (Get(known.Id) != link || store.Find(known.Id) is not { } prior || prior.Name != known.Name)
                return;
            bool updated = false;
            store.Change(s =>
            {
                if (s.Friends.TryGetValue(known.Id, out var record) && record.Name == known.Name)
                {
                    s.Friends[known.Id] = record with
                    {
                        Name = name
                    };
                    updated = true;
                }
            });
            if (updated)
                link.Rename(name);
        }
    }
    internal Action<string>? BeforeForget;
    public void Forget(string key)
    {
        BeforeForget?.Invoke(key);
        lock (online)
        {
            store.Change(s => { s.Friends.Remove(key); s.LastKnown.Remove(key); s.WatchSettings.Remove(key); });
            Get(key)?.Dispose();
            found.TryRemove(key, out _);
            trySaved.TryRemove(key, out _);
        }
    }
    public void Dispose()
    {
        PairMode(false);
        stop.Cancel();
        foreach (var l in Online)
            l.Dispose();
    }
}
