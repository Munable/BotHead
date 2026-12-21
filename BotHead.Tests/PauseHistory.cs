using BotHead;
using System.Text.Json;
using static BotHead.Util;
internal static partial class Tests
{
    // Read-only regression with real, previously interrupted and resumed lab
    // turns. No RPC in this test attaches a writer, submits or interrupts.
    static async Task VerifyHistoricalPauses()
    {
        var ledger = JsonSerializer.Deserialize<Ledger>(File.ReadAllBytes(Path.Combine(Home, "studio.json")), Json)!;
        var lab = Path.Combine(Home, "Projects", "BotHead-Lab");
        var project = ledger.Projects["lab"];
        Require(project.CodexProject != "" && NativeProjects.Same(project.Root, lab), "缺少独立联调项目");
        var history = ledger.Jobs.Values.Where(j => j is { State: "resolved", Request: { Project: "lab", Client: "codex" } } &&
            j.Thread != "" && j.Turn != "" && j.Request.Key.StartsWith("BH-PAUSE-", StringComparison.Ordinal) &&
            NativeProjects.Same(j.Root, lab) && (j.NativeProject == "" || j.NativeProject == project.CodexProject) &&
            ledger.Jobs.Values.Any(c => c.Request.Parent == j.Id && c.Thread == j.Thread && c.Owner == j.Owner && c.State == "done")).ToArray();
        Require(history.Length != 0, "联调项目还没有中断后在原会话续作成功的回合");
        using var rpc = new CodexRpc(Home);
        await rpc.Start();
        foreach (var original in history)
        {
            var paused = original with
            {
                State = "paused",
                NativeProject = project.CodexProject
            };
            var before = await Codex.Last(rpc, paused.Thread);
            var previous = await NativeTurns.Find(rpc, paused.Thread, paused.Turn);
            var items = await NativeReceipts.Head(rpc, paused.Thread, paused.Turn);
            var then = PauseProof.FromCodex(paused, previous, items);
            PauseProof.RequireMatch(paused, then);
            Check(then.ObservedState == "interrupted" && then.SpanMs >= 0, "原中断回合与联调消息严格匹配");
            var current = await NativeCheck.Read(rpc, paused);
            Check(current.Result == "advanced" && Denied(() => PauseProof.RequireMatch(paused, current)),
                "后续原生回合存在时拒绝按旧中断状态续作");
            var after = await Codex.Last(rpc, paused.Thread);
            Check(after.Str("id") != "" && before.Str("id") == after.Str("id") && after.Str("id") != paused.Turn,
                "只读核对前后的原生最新回合没有变化");
        }
        Console.WriteLine("Verified prior interruptions " + history.Length);
    }
}
