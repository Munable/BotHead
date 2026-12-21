namespace BotHead;

// No page cache or extra transcript. Recheck the native answer on every
// call. A cursor binds to one job, native turn, exact text and position.
// It is a consistency check only. Queue.Get and the link still authorize it.
internal static class AnswerPages
{
    internal const int DefaultSize = 4096, MinSize = 8, MaxSize = 12000, DesktopLimit = 1000000;
    const int LegacyLimit = 50000;
    static bool Requested(JsonObject args) => args.ContainsKey("cursor") || args.ContainsKey("pageSize");
    static int Position(string cursor)
    {
        int dot = cursor.IndexOf('.');
        if (dot is >= 1 and <= 10 && cursor.Length == dot + 65 && cursor[0] != '0' &&
            int.TryParse(cursor.AsSpan(0, dot), NumberStyles.None, CultureInfo.InvariantCulture, out int offset) && offset > 0 &&
            cursor.AsSpan(dot + 1).IndexOfAnyExcept("0123456789ABCDEF") < 0)
            return offset;
        throw new InvalidOperationException("请沿用上次答复的 nextCursor，或省略 cursor 从头读");
    }
    static string Cursor(Job job, string text, int offset)
    {
        string prefix = offset.ToString(CultureInfo.InvariantCulture);
        string key = string.Join('\0', job.Owner, job.Id, job.Request.Client, job.Thread, job.Turn, prefix, text);
        return prefix + "." + Hash(Utf(key));
    }
    internal static int Start(JsonObject args)
    {
        Require(args.Num("pageSize", DefaultSize) is >= MinSize and <= MaxSize, "请核对答复的分段长度");
        return args.ContainsKey("cursor") ? Position(args.Str("cursor")) : 0;
    }
    internal static void Ready(Job job) =>
        Require(job.Terminal && job.Thread != "" && job.Turn != "" && job.Request.Client is "codex" or "antigravity",
            "未确认该工作的原生线程和回合已结束，未读取答复");
    internal static string Source(string client) => client == "codex" ? "Codex 原生答复" : "Antigravity 原生答复区域，可能含界面标签";
    internal static JsonObject Read(Job job, string text, JsonObject args)
    {
        Ready(job);
        Require(job.Id == args.Str("id") && text.Length > 0, "没有与这项工作匹配的原生答复");
        int start = Start(args);
        if (start > 0)
            Require(start < text.Length && Cursor(job, text, start) == args.Str("cursor"),
                "工作、原生回合或原文已变化，请核对后从头读取。未拼接其他内容");
        bool paged = Requested(args);
        Require(paged || text.Length <= LegacyLimit, "原文较长，请更新两端 BotHead 后分段读取，或回原线程查看");
        int size = paged ? args.Num("pageSize", DefaultSize) : LegacyLimit;
        int count = TextBoundary(text.AsSpan(start), size);
        Require(count > 0, "单个组合字符比本段还长。请增大 pageSize 或回到原生应用查看");
        int end = start + count;
        return Obj(new
        {
            job.Id,
            job.Thread,
            job.Turn,
            source = Source(job.Request.Client),
            pageFormat = 1,
            offset = start,
            length = count,
            totalLength = text.Length,
            unit = "UTF-16",
            hasMore = end < text.Length,
            nextCursor = end < text.Length ? Cursor(job, text, end) : null,
            text = text.Substring(start, count)
        });
    }

    // A previous dashboard or executable might ignore all pagination
    // options. Never splice such an answer into a paginated result.
    internal static void Check(JsonObject args, JsonObject value, Job? job = null)
    {
        const string mismatch = "答复与原工作、回合或分段不一致，请核对原线程并从头读取";
        string text = value.Str("text");
        Require(text.Length > 0 && value.Str("thread") != "" && value.Str("turn") != "", mismatch);
        if (job != null)
        {
            Ready(job);
            Require(args.Str("id") == job.Id && job.Thread == value.Str("thread") && job.Turn == value.Str("turn"), mismatch);
        }
        if (!value.ContainsKey("pageFormat"))
        {
            Require(!Requested(args) && text.Length < LegacyLimit && !value.ContainsKey("nextCursor") &&
                !value.ContainsKey("offset") && !value.ContainsKey("hasMore"),
                "当前版本无法确认答复是否完整，请更新两端 BotHead 并重连 MCP，或回到原线程查看");
            value["notice"] = "旧版回执，无法核对原文总长度。需要全文请回原线程。";
            return;
        }
        int start = Start(args);
        int total = value.Num("totalLength");
        Require(value.Num("pageFormat") == 1 && value.Str("id") == args.Str("id") && value.Str("unit") == "UTF-16" &&
            value.Num("offset", -1) == start && text.Length == value.Num("length") && text.Length <= args.Num("pageSize", DefaultSize) &&
            start < total && text.Length <= total - start && value["hasMore"] != null, mismatch);
        int end = start + text.Length;
        Require(value.Flag("hasMore") == (end < total) &&
            (end < total ? Position(value.Str("nextCursor")) == end : value["nextCursor"] == null), mismatch);
    }
}
