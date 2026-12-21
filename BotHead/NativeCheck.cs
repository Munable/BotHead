namespace BotHead;

// Manual, read-only corroboration of a single saved job. Never treat this
// observation as a command to submit, resume, release or focus anything.
// A different reader can report "interrupted" while the real owner is running.
internal sealed record NativeCheck(string Id, string Thread, string Turn, string Source, string Result,
    string Note, long Checked, string ObservedState = "", long? SpanMs = null, string CurrentThreadModel = "", string CurrentThreadEffort = "", RoundTools? TurnTools = null)
{
    [JsonIgnore] internal bool Verified => Result == "verified";
    internal static NativeCheck For(Job j, string result, string note, string state = "", long? span = null) =>
        new(j.Id, j.Thread, j.Turn, j.Request.Client == "codex" ? "Codex 核心" : "Antigravity 桌面", result, note, Now, state, span);
    internal static NativeCheck? Before(Job j)
    {
        if (j.State is "queued" or "cancelled" or "preparing" or "rejected")
            return For(j, "not_started", "这一轮尚未启动。");
        if (!Guid.TryParseExact(j.Id, "N", out _) || !Guid.TryParseExact(j.Thread, "D", out _) ||
            j.Turn == "" || j.Started == 0)
            return For(j, "pending", "尚无完整的原生启动回执，请保留当前编号。");
        if (j.NativeProject == "" || !NativeProjects.Same(j.Root, j.Root))
            return For(j, "partial", "本次回执缺少项目编号或工作目录，未确认原项目。");
        return null;
    }
    internal static NativeCheck FromCodex(Job j, JsonObject turn, JsonObject messages)
    {
        if (turn.Str("id") != j.Turn || !NativeReceipts.Contains(messages, j.Turn, j.Id))
            return For(j, "partial", "已找到原项目和线程，本轮的派活消息编号未能匹配。");
        string state = turn.Str("status");
        if (NativeTurns.Ended(turn))
        {
            string mark = state switch
            {
                "completed" => "已结束",
                "interrupted" => "已中断",
                _ => "失败"
            };
            long start = NativeReceipts.Started(turn);
            long? span = start > 0 ? NativeReceipts.Timestamp(turn, "completedAt") - start : null;
            return For(j, "verified", "项目、目录、原线程与本轮消息一致。原生回合" + mark + "。", state, span);
        }
        bool running = state == "inProgress";
        return For(j, "verified", "项目、目录、原线程与本轮消息一致。" + (running ? "核心显示正在执行。" : "尚无可靠的回合结束时间。"),
            running ? "running" : "unconfirmed");
    }
    internal static async Task<NativeCheck> Read(CodexRpc rpc, Job j)
    {
        if (Before(j) is { } early)
            return early;
        JsonObject read;
        try
        {
            read = await ThreadLocation.Confirm(rpc, j);
        }
        catch (InvalidOperationException)
        {
            return For(j, "mismatch", "当前账号未能核实原项目、线程和执行目录，请回 Codex 检查。");
        }
        if (j.State == "paused")
            return await PauseProof.Read(rpc, j);
        var turn = await NativeTurns.Find(rpc, j.Thread, j.Turn);
        if (turn == null)
            return For(j, "partial", "已确认项目和线程，未找到指定回合。");
        var messages = await NativeReceipts.Head(rpc, j.Thread, j.Turn);
        var initial = FromCodex(j, turn, messages);
        if (!initial.Verified)
            return initial;
        return initial with
        {
            CurrentThreadModel = RoundReader.Plain(read["thread"].Str("model")),
            CurrentThreadEffort = RoundReader.Plain(read["thread"].Str("reasoningEffort")),
            TurnTools = await RoundReader.Inspect(rpc, j, messages)
        };
    }
    internal static NativeCheck FromDesktop(Job j, AntigravityDesktop.View view)
    {
        if (view.Thread != j.Thread || !view.Linked || view.ProjectId != j.NativeProject)
            return For(j, "not_visible", "当前未显示这个项目下的原线程，已保留桌面现场。");
        if (!view.HasPrompt || j.Turn != Antigravity.Marker(j))
            return For(j, "partial", "当前在原线程中，未见指定回合的消息标记。可在原生应用中查看更早的内容。");
        return For(j, "verified", "桌面中的项目、原线程与本轮消息标记一致。", view.State switch
        {
            "running" => "running",
            "answered" => "answered",
            "waiting" => "waiting",
            "stopped" => "interrupted",
            _ => "unconfirmed"
        });
    }
    internal bool IsFor(Job j) => j.Id == Id && j.Thread == Thread && j.Turn == Turn;
    // Project timing and observed errors only in the current read result.
    // Never change the stored job, schedule a turn or invent a mode from
    // the thread's present settings.
    internal Job Displayed(Job j)
    {
        if (j.State != "done" || j.Request.Client != "codex" ||
            !Verified || !IsFor(j) || ObservedState != "completed" ||
            Source != "Codex 核心" || Before(j) != null)
            return j;
        if (j.NativeElapsedMs == null && SpanMs is long span)
            j = NativeTurns.WithSpan(j, span);
        foreach (var issue in TurnTools?.ToolIssues ?? [])
            j = ToolIssue.Observe(j, issue, j.LastConfirmed);
        return j;
    }
    internal string CurrentSettings => string.Join("   ·   ", new[] { CurrentThreadModel, CurrentThreadEffort }.Where(s => s != ""));
    internal string Display => Source + "  ·  " + Ui.When(Checked) + "\n" + Note + (SpanMs.HasValue ? "  本轮跨度 " + Ui.VerifiedSpan(SpanMs.Value) + "。" : "");
}
