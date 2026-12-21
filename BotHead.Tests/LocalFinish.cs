using BotHead;
using System.Text.Json;
using static BotHead.Util;

internal static partial class Tests
{
    // Read only one previously observed turn in this machine's mapped lab.
    // Do not write to the live journal, open a window or print conversation text.
    static async Task InspectLocalFinish(string threadId, string turnId)
    {
        Require(Guid.TryParseExact(threadId, "D", out _) && Guid.TryParseExact(turnId, "D", out _), "请指定原线程和回合");
        var data = JsonSerializer.Deserialize<Ledger>(File.ReadAllBytes(Path.Combine(Home, "studio.json")), Json)!;
        var project = data.Projects["lab"];
        var lab = Path.Combine(Home, "Projects", "BotHead-Lab");
        Require(NativeProjects.Same(project.Root, lab) && Guid.TryParseExact(project.CodexProject, "D", out _),
            "只核对已关联的本机 lab 项目");
        var mark = data.LocalRuns.Single(r => r.Thread == threadId && r.Turn == turnId);
        using var rpc = new CodexRpc(Home);
        await rpc.Start();
        bool archived = false;
        bool listed = await ThreadLocation.Visible(current =>
        {
            archived = current;
            return rpc.Call("thread/list", new
            {
                includedThreadIds = new[] { threadId }, currentAccountOnly = true,
                archived = current, limit = 2, useStateDbOnly = true
            });
        }, threadId, lab, "");
        Require(listed, "当前账户清单中未发现该 lab 线程");
        var read = (await rpc.Call("thread/read", new { threadId, includeTurns = false }))["thread"];
        Require(read.Str("id") == threadId && NativeProjects.Same(read.Str("cwd"), lab), "仅限独立联调项目");
        var latest = await Codex.Last(rpc, threadId);
        var turn = await NativeTurns.Find(rpc, threadId, turnId, 2);
        Console.WriteLine(JsonSerializer.Serialize(new
        {
            listed, archived,
            sameProject = read.Str("projectId") == project.CodexProject,
            held = Codex.WriterHeld(threadId),
            last = latest.Str("id") == turnId,
            sameStart = mark.Started == NativeReceipts.Timestamp(turn, "startedAt"),
            persisted = mark.Result,
            state = turn.Str("status"),
            end = NativeReceipts.Timestamp(turn, "completedAt"),
            finished = mark.Finish(turn) != null
        }));
        Require(archived && NativeTurns.Ended(turn) && !Codex.WriterHeld(threadId) &&
            read.Str("projectId") == project.CodexProject, "需要无写入者且有归档结束证据的独立项目回合");
        var isolated = new Store(Path.Combine(Path.GetTempPath(), "BotHead-Tests", "finish-" + Guid.NewGuid().ToString("N")));
        isolated.Change(s => s.LocalRuns = [new LocalRun(threadId, turnId, mark.Started)]);
        using var client = new Codex(isolated, new WorkQueue(isolated, new object()), () => []);
        int alerts = 0;
        client.Journal.Finished += _ => alerts++;
        await client.Refresh(true);
        Check(client.Info.LoggedIn && client.Info.External.Length == 0, "当前账号中已归档的联调回合核对后解除占用");
        var finished = isolated.Read(s => s.LocalRuns.Single());
        Check(finished.Result == turn.Str("status") && finished.Ended == NativeReceipts.Timestamp(turn, "completedAt") &&
            finished.Thread == threadId && finished.Turn == turnId && finished.Started == mark.Started &&
            alerts == 1, "读取准确的原生结束状态、原回合与起止时间");
        await client.Refresh(false);
        await client.Refresh(true);
        Check(client.Info.LoggedIn && client.Info.External.Length == 0 && client.Journal.Results.Single().Run == finished &&
            !isolated.Read(s => s.Jobs.Any() || s.Sent.Any()) && alerts == 1, "不重发、不创建任务、不重复结束通知");
        Check(JsonSerializer.Deserialize<Ledger>(File.ReadAllBytes(Path.Combine(Home, "studio.json")), Json)!
            .LocalRuns.Single(r => r.Thread == threadId && r.Turn == turnId) == mark, "真实台账的原回合没有被测试改写");
    }
}
