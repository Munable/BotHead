namespace BotHead;

// Times are compared on the machine which took the inventory. A live LAN
// heartbeat cannot turn a stale native-client inventory into an idle PC.
internal static class Availability
{
    static bool Stale(long checkedAt, long now) => checkedAt <= 0 || now - checkedAt is < 0 or > 75000;

    internal static bool Unknown(CodexInfo info, long now) => Stale(info.Checked, now) ||
        info.Status.StartsWith("核对失败", StringComparison.Ordinal);

    internal static bool Unknown(AgyInfo info, long now) => Stale(info.Checked, now) ||
        info.Status.StartsWith("待核对", StringComparison.Ordinal);

    internal static bool Pending(CodexInfo code, AgyInfo ag, bool codexInstalled, bool agInstalled, long now) =>
        codexInstalled && Unknown(code, now) || agInstalled && Unknown(ag, now);

    internal static bool OtherWork(CodexInfo code, AgyInfo ag) => code.External.Length > 0 || ag.OtherWork;

    internal static string Describe(bool reserved, bool controlled, bool service, Job[] jobs, CodexInfo code,
        AgyInfo ag, bool codexInstalled, bool agInstalled, long now)
    {
        if (reserved)
            return "自用";
        if (controlled)
            return "接管中";
        if (service)
            return "维护中";
        if (jobs.Any(j => j.Busy) || OtherWork(code, ag))
            return "占用";
        if (jobs.Any(j => j.State == "queued"))
            return "排队";
        return Pending(code, ag, codexInstalled, agInstalled, now) ? "核对中" : "空闲";
    }
}
