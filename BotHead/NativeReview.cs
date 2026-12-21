namespace BotHead;

// A local native activity can predate a lease. It must never be mistaken
// for a BotHead turn that the controller can interrupt. No titles, prompts,
// project paths or native identifiers are required in the review message.
internal sealed class NativeReview
{
    readonly HashSet<(string Id, long Since)> codex;
    readonly string? antigravity;
    readonly bool codeInstalled, agInstalled, codeUnknown, agUnknown;
    public readonly string Message = "";
    public readonly string Id = "";
    public NativeReview(CodexInfo code, AgyInfo ag, bool codeInstalled = true, bool agInstalled = true)
    {
        this.codeInstalled = codeInstalled;
        this.agInstalled = agInstalled;
        codeUnknown = codeInstalled && Availability.Unknown(code, Now);
        agUnknown = agInstalled && Availability.Unknown(ag, Now);
        codex = code.External.Select(n => (n.Id, n.Since)).ToHashSet();
        antigravity = ag.OtherWork ? ag.LocalThread : null;
        if (codex.Count == 0 && antigravity == null && !codeUnknown && !agUnknown)
            return;
        var parts = new List<string>();
        if (codex.Count > 0)
            parts.Add("Codex 有 " + codex.Count + " 条本机会话占用或待核对");
        if (antigravity != null)
            parts.Add("Antigravity 另有活动或状态待核对");
        if (codeUnknown)
            parts.Add("Codex 占用信息未更新");
        if (agUnknown)
            parts.Add("Antigravity 占用信息未更新");
        Message = string.Join("，", parts) + "。请先从画面确认没有其他程序在操作键鼠。BotHead 无法暂停未托管的会话。";
        Id = Hash(JsonSerializer.SerializeToUtf8Bytes(new
        {
            codex = codex.OrderBy(t => t.Id, StringComparer.Ordinal).ThenBy(t => t.Since).Select(t => new { t.Id, t.Since }),
            antigravity,
            codeUnknown,
            agUnknown
        }, Json));
    }
    public bool Covers(CodexInfo code, AgyInfo ag)
    {
        if (codeInstalled && !codeUnknown && Availability.Unknown(code, Now) ||
            agInstalled && !agUnknown && Availability.Unknown(ag, Now))
            return false;
        if (ag.OtherWork && antigravity != ag.LocalThread)
            return false;
        foreach (var t in code.External)
            if (!codex.Contains((t.Id, t.Since)))
                return false;
        return true;
    }
    public void Check(string reviewed) =>
        Require(Id == "" || Id == reviewed, "对方的原生工作已变化，请重新检查后接管。两端需升级到支持占用提示的版本。");
}
