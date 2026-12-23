namespace BotHead;

// No scheduled service. One of the currently open desktop / stdio processes
// holds a per-profile file handle. Windows releases it even on process exit.
internal sealed class StudioWorker : IDisposable
{
    readonly ResourceVault vault;
    readonly CancellationTokenSource stop = new();
    readonly Task loop;
    StudioFolder? watching;
    string[] apps = [];
    FileSystemWatcher? watcher;
    long dirty, nextScan, lastQuota, lastPulse;
    string? lastRevision;
    CancellationTokenSource? mediaCancellation;
    Task? media;
    volatile string? processing;
    Task? refresh;
    Task? sync;
    CancellationTokenSource? syncing;
    readonly bool quotaOnly;
    readonly Func<bool>? canRefresh;
    internal StudioWorker(ResourceVault v,bool quotaOnly=false,Func<bool>? canRefresh=null)
    {
        this.canRefresh=canRefresh;
        this.quotaOnly=quotaOnly;
        vault = v;
        loop = v.Practice ? Task.CompletedTask : Task.Run(() => Run(stop.Token));
    }
    public void Dispose()
    {
        stop.Cancel();
        try { loop.Wait(350); } catch { }
    }
    void Dirty() => Interlocked.Exchange(ref dirty, Now);
    void Reset(StudioFolder? f)
    {
        watcher?.Dispose(); watcher = null;
        mediaCancellation?.Cancel();
        syncing?.Cancel();
        if (watching is { Broadcast:true } old && (f?.Member != old.Member || !f.Broadcast))
        {
            try { old.Verify(); StudioBoard.Announce(old with { Broadcast = false }, new(), MachineMeters.Empty, []); } catch { }
        }
        watching = f;
        lastRevision = null;
        lastPulse = 0;
        nextScan = 0;
        if (f == null) return;
        apps = f.Media ? StudioBoard.Apps(true) : [];
        if (!f.Auto || !Directory.Exists(f.Mine)) return;
        watcher = new FileSystemWatcher(f.Mine) { IncludeSubdirectories = true,
            NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite | NotifyFilters.Size };
        void Change(object s, FileSystemEventArgs e)
        {
            if (e.Name == null || StudioFolder.Allowed(e.Name.Replace('\\','/'))) Dirty();
        }
        watcher.Created += Change; watcher.Changed += Change; watcher.Renamed += (s,e) => Change(s,e);
        watcher.Deleted += Change; watcher.Error += (_,_) => Dirty();
        watcher.EnableRaisingEvents = true;
        Dirty();
    }
    async Task Run(CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            try
            {
                Directory.CreateDirectory(vault.StateDir);
                using var role = new FileStream(Path.Combine(vault.StateDir, "worker.lock"), FileMode.OpenOrCreate,
                    FileAccess.ReadWrite, FileShare.None);
                while (!token.IsCancellationRequested)
                {
                    try { Tick(token); }
                    catch (Exception ex) { Signal(StudioFolder.Error(ex)); }
                    await Task.Delay(2400,token);
                }
            }
            catch (OperationCanceledException) { break; }
            catch { if (!token.IsCancellationRequested) try { await Task.Delay(4700,token); } catch { break; } }
        }
        watcher?.Dispose();
        mediaCancellation?.Cancel();
        syncing?.Cancel();
    }
    internal sealed record WorkerState(long At, string? Issue, bool AutoSync, string? TaskName);
    void Signal(string? issue)
    {
        if (watching == null) return;
        try { StudioFolder.Put(Path.Combine(vault.StateDir, watching.Member, "active.json"),
            new WorkerState(Now, issue, sync?.IsCompleted == false, processing)); } catch { }
    }
    internal static WorkerState? Latest(ResourceVault v, StudioFolder f)
    {
        try
        {
            var pulse = StudioFolder.Read<WorkerState>(Path.Combine(v.StateDir, f.Member, "active.json"));
            return Now - pulse.At is >= 0 and < 28000 ? pulse : null;
        }
        catch { return null; }
    }
    void Tick(CancellationToken stopToken)
    {
        var b = vault.Read();
        if (canRefresh?.Invoke()!=false && b.AutoRead.Count != 0 && Now - lastQuota > 60_000 && refresh?.IsCompleted != false)
        {
            lastQuota = Now;
            refresh = Task.Run(async () =>
            {
                foreach (var key in b.AutoRead)
                {
                    if (stopToken.IsCancellationRequested || canRefresh?.Invoke()==false) break;
                    if (b.Observed.TryGetValue(key, out var r) && Now - r.At is >= 0 and < 480000) continue;
                    try { await Quotas.Refresh(vault, key, true); } catch { }
                }
            });
        }
        if (quotaOnly) return;
        var f = b.Folder;
        if (f != watching) Reset(f);
        if (f == null) return;
        if (Now - lastPulse >= 6000)
        {
            f.Verify();
            if (f.Broadcast)
            {
                var meter = b.All.Any(s => s.Local && !s.Custom && b.Enabled(s)) ? MeterReader.Poll() : MachineMeters.Empty;
                StudioBoard.Announce(f, b, meter, apps, processing);
            }
            if (f.Media && f.Broadcast && media?.IsCompleted != false)
            {
                mediaCancellation?.Dispose();
                var m = mediaCancellation = CancellationTokenSource.CreateLinkedTokenSource(stopToken);
                media = Task.Run(async () =>
                {
                    try { await StudioMedia.Accept(vault,f,value => processing = value,m.Token); }
                    catch { processing = null; }
                });
            }
            if (f.Auto && sync?.IsCompleted != false)
            {
                string revision = StudioFolder.RevisionAt(f.Repo);
                long change = Interlocked.Read(ref dirty);
                if (lastRevision != revision || change != 0 && Now - change > 1800 || Now > nextScan)
                {
                    lastRevision = revision; nextScan = Now + 180_000;
                    Interlocked.Exchange(ref dirty,0);
                    syncing?.Dispose();
                    var s = syncing = CancellationTokenSource.CreateLinkedTokenSource(stopToken);
                    sync = Task.Run(() =>
                    {
                        try
                        {
                            if (vault.Read().Folder == f)
                            {
                                var r = new StudioSync(vault,f).Run(token:s.Token);
                                lastRevision = r.Head;
                                issue = null;
                            }
                        }
                        catch (Exception e) { issue = StudioFolder.Error(e); Dirty(); }
                    });
                }
            }
            lastPulse = Now;
            Signal(f.Auto ? issue : null);
        }
    }
    volatile string? issue;
}
