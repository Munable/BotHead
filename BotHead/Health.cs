namespace BotHead;

// Local diagnostics only. No goals, file names, images, window titles, job IDs,
// auth tokens or full device certificates are exported by the sampling script.
internal static class Health
{
    internal static object Snapshot(Studio studio, bool includePreview = false)
    {
        using var process = Process.GetCurrentProcess();
        var code = studio.Codex.Info;
        var ag = studio.Agy.Info;
        var power = studio.Power.View;
        var jobs = studio.Store.Read(s => s.Jobs.Values.ToArray());
        var readings = studio.ReadPeers();
        long at = Now;
        return new
        {
            at,
            lastResume = studio.LastResume,
            wakeApplied = power.Applied,
            wakeTimed = power.Timed,
            wakeAuto = power.Automatic,
            wakeFailed = power.Failed,
            build = Util.Version,
            outboundOnly = studio.Network.OutboundOnly,
            acceptingConnections = studio.Network.Listening,
            discovering = studio.Network.Discovering,
            retryingPort = studio.Network.RetryPending,
            interfacePreference = studio.Store.Read(s => s.SoftwareRendering) ? "software" : "system",
            processId = process.Id,
            started = new DateTimeOffset(process.StartTime).ToUnixTimeMilliseconds(),
            handles = process.HandleCount,
            memoryMiB = process.PrivateMemorySize64 / (1024 * 1024),
            cpuMs = (long)process.TotalProcessorTime.TotalMilliseconds,
            codeAge = Age(at, code.Checked),
            agAge = Age(at, ag.Checked),
            controlled = studio.Control.Busy,
            sharingPaused = studio.Store.Read(s => s.SharingPaused),
            localPreviewsPaused = studio.Previews.Paused,
            pauseCovered = studio.Store.Read(s => s.PauseCovered),
            active = jobs.Count(j => j.Busy),
            queued = jobs.Count(j => j.State == "queued"),
            peers = readings.Select(reading =>
            {
                var (p, observation) = reading;
                var link = observation.Link;
                var d = observation.Last;
                return new
                {
                    name = p.MachineName,
                    key = p.Id,
                    session = link == null ? "" : Hash(Utf(link.Session))[..12],
                    fresh = observation.Fresh(at),
                    age = observation.Age(at),
                    at = d?.At ?? 0,
                    build = d?.Build ?? "",
                    codeAge = Age(d?.At ?? 0, d?.Codex.Checked ?? 0),
                    agAge = Age(d?.At ?? 0, d?.AntigravityInfo?.Checked ?? 0),
                    controlled = d != null && d.Controller != "",
                    fullStatus = link?.Receiver.Complete,
                    reusedStatus = link?.Receiver.Reused,
                    uploadedBytes = link?.Uploaded,
                    downloadedBytes = link?.Downloaded,
                    desktopPreview = link?.Desktops.Read(includePreview),
                    windowPreview = link?.Windows.Read(includePreview),
                    active = d?.Jobs.Count(j => j.Busy) ?? 0,
                    queued = d?.Jobs.Count(j => j.State == "queued") ?? 0
                };
            }).ToArray()
        };
    }

    static long Age(long now, long stamp) => stamp <= 0 || now < stamp ? -1 : now - stamp;
}
