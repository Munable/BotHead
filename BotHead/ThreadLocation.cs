using System.Text.Json.Nodes;

namespace BotHead;

// The current account's index, the actual native thread and its project
// must all agree. A successful read of an ID alone is not an account check.
// No session is loaded for writing. A missing record never starts a new one.
internal static class ThreadLocation
{
    internal static bool Listed(JsonObject response, string thread, string root, string project)
    {
        Require(response["data"] is JsonArray rows && rows.Count <= 1 && response.Str("nextCursor") == "",
            "Codex 未能唯一定位这条会话，请核对当前账号。");
        var entries = response["data"]!.AsArray();
        if (entries.Count == 0)
            return false;
        var row = entries[0];
        Require(Guid.TryParseExact(thread, "D", out _) && row.Str("id") == thread,
            "Codex 返回的线程编号不一致，请回原应用核对。");
        // Some indexes have only the thread id. An explicit contradiction
        // is different from absent metadata; the full read is mandatory.
        Require(row.Str("cwd") == "" || NativeProjects.Same(row.Str("cwd"), root),
            "原线程的工作目录已经变化，请核对原项目。");
        Require(row.Str("projectId") == "" || project == "" || row.Str("projectId") == project,
            "原线程的项目已经变化，请核对原项目。");
        return true;
    }
    internal static async Task<bool> Visible(Func<bool, Task<JsonObject>> list, string thread, string root, string project)
    {
        Require(Guid.TryParseExact(thread, "D", out var id) && id != Guid.Empty && NativeProjects.Same(root, root),
            "没有完整的原线程或执行目录，请先核对原生回执。");
        if (Listed(await list(false), thread, root, project))
            return true;
        return Listed(await list(true), thread, root, project);
    }

    internal static async Task RequireVisible(CodexRpc rpc, Job job)
    {
        bool visible = await Visible(archived => rpc.Call("thread/list", new
        {
            includedThreadIds = new[] { job.Thread },
            currentAccountOnly = true,
            archived,
            limit = 2,
            useStateDbOnly = true
        }, 5), job.Thread, job.Root, job.NativeProject);
        Require(visible, "当前 Codex 账号的记录中未找到这条会话，请在目标机核对登录和项目。");
    }

    internal static async Task<JsonObject> Confirm(CodexRpc rpc, Job job)
    {
        Require(job.Request.Client == "codex", "请核对客户端。");
        await RequireVisible(rpc, job);
        var read = await rpc.Call("thread/read", new { threadId = job.Thread, includeTurns = false }, 7);
        // Old receipts can predate recording the native project ID. For
        // these, require the current project to own the original directory
        // without claiming a match against a nonexistent historical ID.
        string id = job.NativeProject == "" ? read["thread"].Str("projectId") : job.NativeProject;
        NativeProjects.Confirm(read["thread"], job.Thread, id, job.Root);
        var project = await rpc.Call("project/read", new { projectId = id }, 6);
        NativeProjects.Match(NativeProjects.Parse(project["project"]), job.Root, id);
        return read;
    }
}
