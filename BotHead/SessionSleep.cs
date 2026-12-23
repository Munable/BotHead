namespace BotHead;

internal sealed partial class Network
{
    long sessionEpoch;
    internal long SessionEpoch => Interlocked.Read(ref sessionEpoch);
    internal volatile bool Sleeping;

    // Connections and in-flight TLS negotiations are tied to one awake
    // interval. Keep pairing grants, listener, saved addresses and jobs.
    internal void SuspendLinks()
    {
        Link[] previous;
        lock (online)
        {
            Sleeping = true;
            members.Clear();
            Interlocked.Increment(ref sessionEpoch);
            previous = online.Values.ToArray();
        }
        PairMode(false);
        foreach (var link in previous)
            link.Dispose();
    }

    internal void ResumeLinks()
    {
        lock (online)
        {
            Interlocked.Increment(ref sessionEpoch);
            Sleeping = false;
        }
    }
}

internal sealed partial class Studio
{
    readonly object sleepGate = new();
    long suspendedAt, lastResume;
    internal long LastResume => Interlocked.Read(ref lastResume);

    // A resume notification can arrive without the original suspend. In
    // that case also discard the previously usable input and screen paths.
    internal void SleepChanged(bool sleeping)
    {
        lock (sleepGate)
        {
            if (stop.IsCancellationRequested || sleeping && Network.Sleeping)
                return;
            long now = Now;
            if (!Network.Sleeping)
            {
                Control.StopAccepting("系统挂起，已停止控制");
                Network.SuspendLinks();
                Control.Release(reason: "系统挂起，已停止控制");
                lock (gate)
                {
                    viewRevision++;
                    watchers.Clear();
                }
                if (sleeping)
                    suspendedAt = now;
            }
            if (sleeping)
                Store.Note("本机挂起，已停止共享画面与控制，连接待恢复");
            else
            {
                Interlocked.Exchange(ref lastResume, now);
                Network.ResumeLinks();
                string length = suspendedAt > 0 && now >= suspendedAt ?
                    $"，两次系统通知间隔 {(now - suspendedAt) / 1000} 秒" : "";
                Store.Note("本机恢复" + length + "，重新核对连接，默认只读");
                suspendedAt = 0;
            }
            Power.Suspend(sleeping);
        }
        Updated?.Invoke();
    }
}
