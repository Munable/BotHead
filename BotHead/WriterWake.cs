namespace BotHead;

// A signal schedules an earlier status read. It is never proof of a session,
// a specific user's account or an ended turn. The normal 5 s poll stays on.
internal sealed class WriterWake : IDisposable
{
    readonly SemaphoreSlim changed = new(0, 1);
    readonly string folder;
    FileSystemWatcher? listener;
    long quickUntil, events;
    int disposed, reset;
    internal long Events => Interlocked.Read(ref events);
    internal bool Ready => listener != null;
    internal const int IdleMs = 5000, BurstMs = 380;
    public WriterWake(string? path = null)
    {
        folder = path ?? Path.Combine(Clients.CodexHome, "thread-writer-locks");
        Listen();
    }
    void Listen()
    {
        if (Interlocked.Exchange(ref reset, 0) != 0)
        {
            listener?.Dispose();
            listener = null;
        }
        if (listener != null || Volatile.Read(ref disposed) != 0 || !Directory.Exists(folder))
            return;
        try
        {
            listener = new FileSystemWatcher(folder, "*.lock")
            {
                IncludeSubdirectories = false,
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite
            };
            listener.Created += Notify;
            listener.Deleted += Notify;
            listener.Renamed += Notify;
            listener.Changed += Notify;
            listener.Error += (_, _) => Interlocked.Exchange(ref reset, 1);
            listener.EnableRaisingEvents = true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or PlatformNotSupportedException)
        {
            listener?.Dispose();
            listener = null;
        }
    }
    void Notify(object sender, FileSystemEventArgs args)
    {
        if (Volatile.Read(ref disposed) != 0 || !Guid.TryParseExact(Path.GetFileNameWithoutExtension(args.Name), "D", out _))
            return;
        Interlocked.Increment(ref events);
        Interlocked.Exchange(ref quickUntil, Environment.TickCount64 + 4200);
        try
        {
            changed.Release();
        }
        catch (SemaphoreFullException) { }
        catch (ObjectDisposedException) { }
    }
    public async Task Next(CancellationToken stop)
    {
        Listen();
        int delay = Environment.TickCount64 < Interlocked.Read(ref quickUntil) ? BurstMs : IdleMs;
        if (await changed.WaitAsync(delay, stop))
        {
            // Fold concurrent create/write/rename notifications together.
            await Task.Delay(185, stop);
            changed.Wait(0);
        }
    }
    public void Dispose()
    {
        Interlocked.Exchange(ref disposed, 1);
        listener?.Dispose();
        changed.Dispose();
    }
}
