namespace BotHead;

// A working directory alone does not prove the original desktop project.
// Always match an exact local root, then check the native id again before submitting.
internal static class NativeProjects
{
    internal static bool Same(string a, string b)
    {
        static string Normalize(string path)
        {
            if (path.StartsWith(@"\\?\", StringComparison.Ordinal))
                path = path[4..];
            if (!Path.IsPathFullyQualified(path) || path.StartsWith(@"\\", StringComparison.Ordinal))
                return "";
            return Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        }
        if (string.IsNullOrWhiteSpace(a) || string.IsNullOrWhiteSpace(b))
            return false;
        try
        {
            var left = Normalize(a);
            return left != "" && left.Equals(Normalize(b), StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or NotSupportedException) { return false; }
    }
    internal static IEnumerable<Project> Parse(JsonNode? node)
    {
        if (node == null || node.Str("id") == "" || node["roots"] is not JsonArray roots)
            yield break;
        foreach (var root in roots)
        {
            string path = root.Str("path");
            if (Same(path, path))
                yield return new Project(node.Str("name"), path, CodexProject: node.Str("id"));
        }
    }
    internal static async Task<Project[]> List(CodexRpc rpc)
    {
        var rows = new List<Project>();
        var seen = new HashSet<string>();
        string cursor = "";
        do
        {
            Require(seen.Count < 100 && seen.Add(cursor), "Codex 项目列表分页异常，暂不建立新项目");
            var page = await rpc.Call("project/list", new
            {
                limit = 100,
                cursor = cursor == "" ? null : cursor
            });
            Require(page["data"] is JsonArray, "Codex 未返回项目清单");
            rows.AddRange(page["data"]!.AsArray().SelectMany(Parse));
            cursor = page.Str("nextCursor");
        } while (cursor != "");
        return rows.ToArray();
    }

    internal static string Match(IEnumerable<Project> rows, string path, string requested = "")
    {
        var matches = rows.Where(p => p.CodexProject != "" && Same(p.Root, path)).Select(p => p.CodexProject).Distinct().ToArray();
        if (requested != "")
        {
            Require(matches.Contains(requested), "原 Codex 项目与目录不再匹配，未向原生应用发送");
            return requested;
        }
        Require(matches.Length <= 1, "同一目录对应多个 Codex 项目，请在本机「项目与连接」中选择");
        return matches.SingleOrDefault() ?? "";
    }

    internal static void Confirm(JsonNode? thread, string id, string project, string root)
    {
        Require(Guid.TryParseExact(id, "D", out _) && thread.Str("id") == id, "原生线程编号不一致");
        Require(project != "" && thread.Str("projectId") == project, "原生项目编号不一致，未发送");
        Require(Same(thread.Str("cwd"), root), "原生线程目录不一致，未发送");
    }
    internal static async Task VerifyProject(CodexRpc rpc, string path, string id)
    {
        Require(id != "", "项目未绑定");
        var read = await rpc.Call("project/read", new
        {
            projectId = id
        });
        Match(Parse(read["project"]), path, id);
    }
    internal static async Task<string> Resolve(CodexRpc rpc, Job job, Project binding)
    {
        Require(binding.Root == job.Root && Directory.Exists(job.Root), "本机目录已变更，未发送");
        string requested = binding.CodexProject;
        if (job.Thread != "")
        {
            await ThreadLocation.RequireVisible(rpc, job);
            var read = await rpc.Call("thread/read", new
            {
                threadId = job.Thread,
                includeTurns = false
            });
            var original = read["thread"];
            string originalProject = original.Str("projectId");
            Require(job.NativeProject == "" || originalProject == job.NativeProject, "会话的原生项目已改变，未续作");
            Require(requested == "" || requested == originalProject, "项目关联已改变，未续作");
            Confirm(original, job.Thread, originalProject, job.Root);
            requested = originalProject;
        }
        return await Ensure(rpc, job.Root, requested);
    }
    internal static async Task<string> Ensure(CodexRpc rpc, string path, string requested)
    {
        Require(Directory.Exists(path) && Same(path, path), "请先核对本机目录");
        var id = Match(await List(rpc), path, requested);
        if (id == "")
        {
            var create = await rpc.Call("project/create", new
            {
                name = new DirectoryInfo(path).Name,
                roots = new[] { new { path } },
                idempotencyKey = new Guid(SHA256.HashData(Utf(path.ToLowerInvariant()))[..16]).ToString()
            });
            id = Match(Parse(create["project"]), path);
            Require(id != "", "Codex 未确认新建的本机项目，未发送");
        }
        await VerifyProject(rpc, path, id);
        return id;
    }
}
