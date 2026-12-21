using BotHead;
using System.Text.Json;
using static BotHead.Util;

internal static partial class Tests
{
    static async Task VerifyLive(string id)
    {
        var ledger = JsonSerializer.Deserialize<Ledger>(File.ReadAllBytes(Path.Combine(Home, "studio.json")), Json)!;
        var job = ledger.Jobs[id];
        string lab = Path.Combine(Home, "Projects", "BotHead-Lab");
        Require(job is { State: "running", Request: { Project: "lab", Client: "codex", Mode: "persistent", Exclusive: false } } &&
            NativeProjects.Same(job.Root, lab) && job.NativeProject == ledger.Projects["lab"].CodexProject && job.Turn != "",
            "仅核对本机独立联调项目内的持续模式后台回合");
        using var rpc = new CodexRpc(Home);
        await rpc.Start();
        var proof = await NativeCheck.Read(rpc, job);
        Check(proof.IsFor(job) && proof.Verified && proof.SpanMs == null && proof.ObservedState is "running" or "unconfirmed",
            "持有中的真实原生回合有客户消息凭据且未误报结束");
        Console.WriteLine("Observed state " + proof.ObservedState);
        Console.WriteLine("Read " + proof.CurrentSettings + " / " + proof.TurnTools?.Display);
        Check(proof.CurrentThreadEffort == "persistent" && proof.TurnTools is { Read: > 0, Finished: > 0, CommandsOk: > 0 },
            "真实持续工作线程当前设置和指定回合返回 0 的命令可独立读回");
        bool held = Codex.WriterHeld(job.Thread);
        Check(held, "独立观察发现本轮仍有原生持有者");
        var list = await rpc.Call("thread/list", new
        {
            includedThreadIds = new[] { job.Thread },
            currentAccountOnly = true,
            limit = 1,
            useStateDbOnly = true
        });
        var native = await NativeWriters.Read([job.Thread], list["data"]!.AsArray(), async tid =>
        {
            var turns = await rpc.Call("thread/turns/list", new
            {
                threadId = tid,
                sortDirection = "desc",
                limit = 1,
                itemsView = "notLoaded"
            });
            return turns["data"]!.AsArray().FirstOrDefault();
        }, Codex.WriterHeld, _ => false);
        Check(native.Length == 1 && native[0].Id == job.Thread && native[0].Mode == "persistent" && native[0].Since > 0,
            "独立读取的原生线程在占用清单中，启动时间和持续参数可读");
    }
    static async Task VerifyReceipt(string id)
    {
        Require(Guid.TryParseExact(id, "N", out _), "需要联调工作编号");
        var ledger = JsonSerializer.Deserialize<Ledger>(File.ReadAllBytes(Path.Combine(Home, "studio.json")), Json)!;
        var job = ledger.Jobs[id];
        string lab = Path.Combine(Home, "Projects", "BotHead-Lab");
        var binding = ledger.Projects["lab"];
        Require(binding.CodexProject != "" && NativeProjects.Same(lab, binding.Root), "未绑定原生联调项目");
        // Legacy lab fixtures predate storing the project on each job.
        // Simulate the current pre-submit record in memory only.
        if (job.NativeProject == "")
            job = job with
            {
                NativeProject = binding.CodexProject
            };
        Require(job is { State: "done", Request: { Project: "lab", Client: "codex" } } && job.Turn != "" && job.NativeProject == binding.CodexProject && NativeProjects.Same(job.Root, lab),
            "仅核对独立项目里已完成的 Codex 联调记录");
        using var rpc = new CodexRpc(Home);
        await rpc.Start();
        var proof = await NativeCheck.Read(rpc, job);
        Check(proof.IsFor(job) && proof.Verified && proof.ObservedState == "completed" && proof.SpanMs >= 0,
            "按指定项目、线程、回合和客户消息编号核对原生结束时间");
        Console.WriteLine("Native span ms " + proof.SpanMs);
        var payload = Obj(job);
        payload["nativeCheck"] = Obj(proof);
        var brief = Obj(Bridge.McpValue("bothead_job", payload));
        var display = proof.Displayed(job);
        Check(display.NativeElapsedMs == (job.NativeElapsedMs ?? proof.SpanMs) &&
            brief["nativeElapsedMs"].As<long>() == display.NativeElapsedMs &&
            (job.NativeElapsedMs != null || brief.Str("timingSource") == "nativeCheck"),
            "本轮原生时长与工具读取的回执一致，历史数据注明来源");
        Console.WriteLine("Receipt " + brief["evidence"].Str("mode") + " / " + brief.Str("timingSource") + " / " + display.NativeMode);
        Console.WriteLine("Thread now " + proof.CurrentSettings + " / " + proof.TurnTools?.Display);
        Check(proof.TurnTools is { Read: > 0 }, "独立读取本轮工具记录，未请求任何命令输出");
        Console.WriteLine("Tool outcomes " + string.Join(", ", (proof.TurnTools?.ToolIssues ?? []).Select(i => i.Kind + " " + i.ExitCode)));
        Check((proof.TurnTools?.ToolIssues ?? []).All(i => display.ToolIssues?.Contains(i) == true) &&
            brief["toolIssues"]!.AsArray().Count == (display.ToolIssues?.Length ?? 0), "核对原生工具异常与查询结果，未触发重试");
        Job missing = job with
        {
            State = "hold",
            Started = 0,
            Turn = ""
        };
        var answer = await NativeReceipts.Find(rpc, missing);
        Check(answer != null && answer.Str("id") == job.Turn && answer["completedAt"] != null, "缺失回执时原线程的客户消息编号对应真实原回合");
        var receipt = NativeReceipts.Confirm(missing, answer.Str("id"), NativeReceipts.Started(answer!));
        Check(receipt.Id == job.Id && receipt.Thread == job.Thread && receipt.Started > 0 && NativeTurns.Finish(receipt, answer!, true).State == "done",
            "只读核对重建了启动时间与终态，未发起新回合");
        var wrong = await NativeReceipts.Find(rpc, missing with
        {
            Id = Id().ToUpperInvariant()
        });
        Check(wrong == null, "同一原线程中没有对应消息就保留待核对");
    }
}
