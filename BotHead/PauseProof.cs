namespace BotHead;

// A person may have continued in the native application during a takeover.
// A stored "paused" flag cannot authorize another continuation on its own.
internal static class PauseProof
{
    internal static Job Parent(Store store, Job next)
    {
        var parent = store.FindJob(next.Request.Parent);
        Require(parent != null && parent.State == "paused" && next.PriorTurn != "" && parent.Turn == next.PriorTurn &&
            parent.Thread == next.Thread && parent.Owner == next.Owner && parent.Request.Client == next.Request.Client &&
            parent.Request.Project == next.Request.Project && NativeProjects.Same(parent.Root, next.Root) &&
            parent.NativeProject != "" && parent.NativeProject == next.NativeProject,
            "暂停回执与原项目或线程不一致，请在原生应用核对");
        return parent!;
    }
    internal static async Task<NativeCheck> Read(CodexRpc rpc, Job paused)
    {
        var latest = await Codex.Last(rpc, paused.Thread);
        var head = latest.Str("id") == paused.Turn ? await NativeReceipts.Head(rpc, paused.Thread, paused.Turn) : null;
        return FromCodex(paused, latest, head);
    }
    internal static NativeCheck FromCodex(Job paused, JsonNode? latest, JsonObject? head)
    {
        if (paused.State != "paused" || latest is not JsonObject turn || latest.Str("id") == "")
            return NativeCheck.For(paused, "partial", "未取得原线程的最新回合，保留暂停记录。");
        if (latest.Str("id") != paused.Turn)
            return NativeCheck.For(paused, "advanced", "原线程的最新回合已经改变，未按旧记录续作。请回到原生会话。");
        if (head == null || !NativeReceipts.Contains(head, paused.Turn, paused.Id))
            return NativeCheck.For(paused, "partial", "最新回合与原始派活消息未能匹配，请到原生会话核对。");
        if (!NativeTurns.Ended(turn) || turn.Str("status") != "interrupted")
            return NativeCheck.For(paused, "unconfirmed", "原生应用尚未确认最新回合已中断，不会重复提交。");
        return NativeCheck.FromCodex(paused, turn, head) with
        {
            Note = "原项目、线程与本轮消息一致。最新回合仍是这次中断。"
        };
    }
    internal static NativeCheck FromDesktop(Job paused, AntigravityDesktop.View view)
    {
        var proof = NativeCheck.FromDesktop(paused, view);
        if (!proof.Verified)
            return proof;
        if (paused.State != "paused" || view.State != "stopped" || view.Busy)
            return NativeCheck.For(paused, "unconfirmed", "未确认最新消息仍处于中断状态，请核对原生会话。");
        return proof with
        {
            Note = "项目和原线程一致。最新消息仍是这次中断。"
        };
    }
    internal static void RequireMatch(Job paused, NativeCheck proof) =>
        Require(paused.State == "paused" && proof.IsFor(paused) && proof.Verified && proof.ObservedState == "interrupted",
            "没有继续原线程。" + proof.Note);
}
