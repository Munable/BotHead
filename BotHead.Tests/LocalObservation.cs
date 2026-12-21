using System.Text.Json;
using System.Text.Json.Nodes;
using BotHead;
using static BotHead.Util;

internal static partial class Tests
{
    // Opt-in integration check only. Both connections are official local
    // app-server processes. The observer receives just one lab thread id.
    // A second, read-only mode can watch an already dispatched lab turn
    // from a disposable store, without enabling a second scheduler.
    static async Task LocalObservation(string folder, string? workId = null, string? previous = null)
    {
        string root = Path.GetFullPath(folder);
        Require(!Directory.Exists(root), "请选择未用过的保存目录");
        var state = JsonSerializer.Deserialize<Ledger>(File.ReadAllBytes(Path.Combine(Home, "studio.json")), Json)!;
        string lab = Path.Combine(Home, "Projects", "BotHead-Lab");
        var project = state.Projects["lab"];
        Require(!state.Reserved && Directory.Exists(lab) && NativeProjects.Same(project.Root, lab) &&
            Guid.TryParseExact(project.CodexProject, "D", out _), "只核对已绑定的独立 lab 目录");
        Directory.CreateDirectory(root);
        using var observer = new CodexRpc(Home);
        await observer.Start();
        await NativeProjects.VerifyProject(observer, lab, project.CodexProject);
        var isolated = new Store(Path.Combine(root, "observer"));
        using var wake = previous == null ? null : new WriterWake();
        using var local = workId == null ? new CodexRpc(Home) : null;
        string threadId, turnId;
        int blocked = 0;
        if (workId == null)
        {
            Require(state.Jobs.Values.All(j => j.Terminal), "请等本机受托任务结束再测试");
            await local!.Start();
            local.Request += (key, method, payload) =>
            {
                Interlocked.Increment(ref blocked);
                _ = Fire(() => local.Decline(key, "本次联调不使用工具"), _ => { });
            };
            JsonObject opened;
            if (previous == null)
                opened = await local.Call("thread/start", new
                {
                    cwd = lab,
                    projectId = project.CodexProject,
                    sandbox = "read-only",
                    historyMode = "paginated",
                    ephemeral = false,
                    allowProviderModelFallback = false
                });
            else
            {
                var prior = JsonNode.Parse(File.ReadAllBytes(Path.Combine(previous, "start.json")))!;
                var key = prior.Str("threadId");
                var lastKey = prior.Str("turnId");
                Require(Guid.TryParseExact(key, "D", out _) && Guid.TryParseExact(lastKey, "D", out _) &&
                    File.Exists(Path.Combine(previous, "complete.json")) && !Codex.WriterHeld(key), "上轮测试记录不完整或仍在使用中");
                var original = (await observer.Call("thread/read", new
                {
                    threadId = key,
                    includeTurns = false
                }))["thread"];
                NativeProjects.Confirm(original, key, project.CodexProject, lab);
                var newest = await Codex.Last(observer, key);
                Require(newest.Str("id") == lastKey && NativeTurns.Ended(newest) &&
                    (await NativeTurns.ReadAnswer(observer, key, lastKey)).Contains("BH-LOCAL-OBS"), "没有匹配的上一轮算术测试");
                opened = await local.Call("thread/resume", new
                {
                    threadId = key,
                    excludeTurns = true,
                    sandbox = "read-only"
                });
                Require(opened["thread"].Str("id") == key, "未能恢复原线程");
            }
            threadId = opened["thread"].Str("id");
            NativeProjects.Confirm(opened["thread"], threadId, project.CodexProject, lab);
            Require(NativeProjects.Same(opened.Str("cwd"), lab), "目录不匹配");
            if (previous == null)
                await local.Call("thread/name/set", new
                {
                    threadId,
                    name = "本机通知 · 计算纸片面积"
                });
            Atomic(Path.Combine(root, "thread.json"), JsonSerializer.SerializeToUtf8Bytes(new
            {
                threadId,
                at = Now
            }, Json));
            var receipt = await local.Call("turn/start", new
            {
                threadId,
                clientUserMessageId = Guid.NewGuid().ToString(),
                input = new[] { new { type = "text", text = previous != null ? "仅在这一条算术测试的原线程继续，把上一轮的结果加 7。只回复 BH-LOCAL-WAKE 和新数字。禁止使用工具、读写文件或派活。" : "BotHead-Lab 本机回合的独立观察测试。纸片长 31、宽 3，求面积。只回复 BH-LOCAL-OBS 与计算结果。不要调用工具、访问文件、操作桌面或发起其它任务。" } }
            });
            turnId = receipt["turn"].Str("id");
        }
        else
        {
            Job job = state.Jobs[workId];
            Require(job is { State: "running", Request: { Project: "lab", Client: "codex", Mode: "persistent", Exclusive: false } } &&
                job.NativeProject == project.CodexProject && NativeProjects.Same(job.Root, lab) && Codex.WriterHeld(job.Thread),
                "只允许独立核对已启动的 lab 持续任务");
            threadId = job.Thread;
            turnId = job.Turn;
        }
        Require(Guid.TryParseExact(threadId, "D", out _) && Guid.TryParseExact(turnId, "D", out _), "缺少原生编号");
        Atomic(Path.Combine(root, "start.json"), JsonSerializer.SerializeToUtf8Bytes(new
        {
            threadId,
            turnId,
            at = Now
        }, Json));
        var watch = System.Diagnostics.Stopwatch.StartNew();
        int rounds = 0, busy = 0, finished = 0, seen = 0, review = 0;
        var journal = new NativeJournal(isolated);
        journal.Finished += _ => Interlocked.Increment(ref finished);
        async Task<JsonArray> Rows(string[] ids)
        {
            Require(ids.SequenceEqual(new[] { threadId }), "只允许观察当前测试");
            var response = await observer.Call("thread/list", new
            {
                includedThreadIds = ids,
                currentAccountOnly = true,
                limit = 1,
                useStateDbOnly = true
            });
            var list = response["data"]!.AsArray();
            foreach (var t in list)
            {
                Require(t.Str("id") == threadId && NativeProjects.Same(t.Str("cwd"), lab), "不匹配的测试线程");
                if (t.Str("projectId") != "")
                    NativeProjects.Confirm(t, threadId, project.CodexProject, lab);
            }
            return list;
        }
        async Task<NativeThread[]> Read() => await journal.Read(Codex.WriterHeld(threadId) ? [threadId] : [], true, Rows,
            id => Codex.Last(observer, id), (id, turn) => NativeTurns.Find(observer, id, turn, 2), Codex.WriterHeld, _ => false);
        long progress = -1;
        if (wake != null)
            await wake.Next(CancellationToken.None);
        long initialWait = watch.ElapsedMilliseconds;
        while (watch.Elapsed.TotalSeconds < (workId == null ? 150 : 7500))
        {
            var snapshot = await Read();
            rounds++;
            if (snapshot.Length == 1)
                busy++;
            if (snapshot.Any(t => t.Review != null))
                review++;
            if (isolated.Read(s => s.LocalRuns.Any(r => r.Thread == threadId && r.Turn == turnId && r.Pending)))
                seen++;
            if (journal.Results.Any(e => e.Run.Turn == turnId))
                break;
            if ((int)watch.Elapsed.TotalMinutes > progress)
            {
                progress = (int)watch.Elapsed.TotalMinutes;
                File.AppendAllText(Path.Combine(root, "poll.jsonl"), JsonSerializer.Serialize(new
                {
                    utc = DateTimeOffset.UtcNow,
                    rounds,
                    busy,
                    seen,
                    review,
                    finished,
                    ms = watch.ElapsedMilliseconds
                }, Json) + Environment.NewLine);
            }
            if (wake != null)
                await wake.Next(CancellationToken.None);
            else
                await Task.Delay(workId == null ? 180 : 6200);
        }
        var check = await NativeTurns.Find(observer, threadId, turnId, 2);
        Check(blocked == 0 && NativeTurns.Ended(check) && check.Str("status") == "completed", "独立连接核对指定原生线程与回合结束时间");
        if (local != null)
        {
            string answer = await NativeTurns.ReadAnswer(observer, threadId, turnId);
            if (wake != null)
                Check(wake.Events > 0 && initialWait < WriterWake.IdleMs, "本机原生工作活动触发提前核对");
            Check(previous == null ? answer.Contains("BH-LOCAL-OBS") && answer.Contains("93") : answer.Contains("BH-LOCAL-WAKE") && answer.Contains("100"), "只读核对指定 lab 计算回合的答案，未给其他线程发送消息");
            await local.Call("thread/unsubscribe", new
            {
                threadId
            });
        }
        var empty = await Read();
        var result = journal.Results.Single();
        Check(empty.Length == 0 && busy > 0 && seen > 0 && finished == 1 && result.Run.Thread == threadId &&
            result.Run.Turn == turnId && result.Run.Ended == NativeReceipts.Timestamp(check, "completedAt"),
            "独立观察端确实见过未完成状态，结束后只记录一次，原生编号和时间相同");
        journal = new NativeJournal(new Store(isolated.Root));
        journal.Finished += _ => Interlocked.Increment(ref finished);
        await Read();
        Check(finished == 1 && journal.Results.Single().Run == result.Run, "重载观察端后只找回同一条记录，不重复提醒");
        string stats = JsonSerializer.Serialize(new
        {
            utc = DateTimeOffset.UtcNow,
            rounds,
            busy,
            seen,
            review,
            finished,
            ms = watch.ElapsedMilliseconds,
            initialWait,
            wakeEvents = wake?.Events,
            start = result.Run.Started,
            end = result.Run.Ended,
            span = result.Run.Ended - result.Run.Started,
            blocked
        }, Json);
        Atomic(Path.Combine(root, "complete.json"), Utf(stats));
        Console.WriteLine(stats);
    }
}
