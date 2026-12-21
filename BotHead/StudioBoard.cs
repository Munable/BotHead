namespace BotHead;

internal sealed record MemberPulse(string Member, string Alias, long At, string Version, bool Media,
    string? GPU, int? Load, long? FreeMiB, long? RamMiB, bool? Busy, int? Priority, long? StorageMiB, string[] Apps,
    string? MediaTask = null)
{
    internal bool Online => Now - At is >= -10_000 and < 28_000;
}
internal sealed record BriefNote(string Id, string By, long At, string Kind, string Text, string? Path, string Request);
internal sealed record RoomState(MemberPulse[] Members, BriefNote[] Notes, SyncReport Last, long? Free, string? Error = null, EditClaim[]? Editing = null)
{
    internal static readonly RoomState Empty = new([], [], SyncReport.Empty, null);
}

internal static class StudioBoard
{
    internal static readonly string[] Types = ["goal","decision","avoid","result","note"];
    internal static string Caption(string tag) => tag switch
    {
        "goal" => "目标", "decision" => "决定", "avoid" => "踩坑", "result" => "进展", _ => "笔记"
    };
    internal static BriefNote Post(StudioFolder room, string kind, string text, string? path, string request)
    {
        Require(Types.Contains(kind) && Regex.IsMatch(request, @"\A[A-Za-z0-9_-]{8,64}\z"), "请指定笔记类型和请求编号。");
        text = ResourceBook.Clean(text, 640);
        Require(string.IsNullOrEmpty(path) || StudioFolder.Allowed(path), "仅可关联工作区相对路径。");
        room.Verify();
        string dest = Path.Combine(room.Hub, "brief.json");
        StudioFolder.Plain(dest);
        using var hold = room.Lock("brief");
        var notes = StudioFolder.Records<BriefNote>(dest, 10 * 1048576, out bool existing);
        var prior = notes.FirstOrDefault(n => n.Request == request);
        if (prior != null)
        {
            Require(prior.Kind == kind && prior.Text == text && prior.Path == path, "同一编号对应不同的笔记。");
            return prior;
        }
        Require(notes.Count < 1500, "项目记录已满，请先在工作区归档旧记录。");
        var next = new BriefNote(Id(), room.Alias, Now, kind, text, path, request);
        notes.Add(next);
        // A cached negative lookup must never allow overwriting a new peer's first note.
        StudioFolder.Put(dest, notes, replace:existing);
        return next;
    }
    internal static BriefNote[] Recent(StudioFolder room, int limit = 6, string? term = null)
    {
        var path = Path.Combine(room.Hub, "brief.json");
        var notes = StudioFolder.Records<BriefNote>(path, 10 * 1048576);
        return notes.AsEnumerable().Reverse().Where(n => Types.Contains(n.Kind) && n.Text.Length <= 640 &&
            (string.IsNullOrWhiteSpace(term) || n.Text.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                n.Kind == term || n.Path?.Contains(term, StringComparison.OrdinalIgnoreCase) == true))
            .Take(Math.Clamp(limit, 1, 24)).ToArray();
    }

    [DllImport("kernel32.dll", EntryPoint = "GetDiskFreeSpaceExW", CharSet = CharSet.Unicode)]
    static extern bool FreeSpace(string path, out ulong available, out ulong total, out ulong free);
    internal static long? Capacity(string path) => FreeSpace(path, out var available, out _, out _) ? (long)(available / 1048576) : null;

    internal static string[] Apps(bool media)
    {
        List<string> list = [];
        if (Clients.Codex != null) list.Add("Codex");
        if (Clients.Agy != null || Clients.Antigravity != null) list.Add("Antigravity");
        if (media && Quotas.Program("ffprobe.exe") != null) list.Add("ffprobe");
        if (media && Quotas.Program("ffmpeg.exe") != null) list.Add("FFmpeg");
        return list.ToArray();
    }
    internal static void Announce(StudioFolder folder, ResourceBook book, MachineMeters m, string[] apps, string? task = null)
    {
        var path = Path.Combine(folder.Sub("members"), folder.Member + ".json");
        StudioFolder.Plain(path);
        if (!folder.Broadcast)
        {
            if (File.Exists(path)) File.Delete(path);
            return;
        }
        var gpu = book.Find("workstation")!;
        var disk = book.Find("drive-c")!;
        bool show = book.Enabled(gpu) && m.Fresh;
        bool media = folder.Media && apps.Contains("ffprobe");
        var pulse = new MemberPulse(folder.Member, folder.Alias, Now, Util.Version, media,
            show ? m.Card : null, show ? m.Load : null, show ? m.VideoFree : null, show ? m.RamFree : null,
            show ? book.Occupied(gpu) || m.Heavy : null, show ? book.Rank(gpu) : null,
            book.Enabled(disk) && m.Fresh && !book.Occupied(disk) ? m.DiskFree : null,
            apps.Where(v => media && v is "ffprobe" or "FFmpeg").ToArray(), task);
        StudioFolder.Put(path, pulse);
    }
    internal static MemberPulse[] Members(StudioFolder f)
    {
        var dir = Path.Combine(f.Hub, "members");
        StudioFolder.Plain(dir);
        if (!Directory.Exists(dir)) return [];
        var result = new List<MemberPulse>();
        // A remote atomic rename can leave a brief gap in an SMB directory
        // cache. Cap the total retry budget per scan, even in a large room.
        int retries = 2;
        foreach (var file in Directory.EnumerateFiles(dir, "*.json").Take(100))
        {
            var id = Path.GetFileNameWithoutExtension(file);
            if (id == f.Member || !StudioFolder.ValidId(id)) continue;
            try
            {
                MemberPulse p;
                while (true)
                {
                    try
                    {
                        StudioFolder.Plain(file);
                        p = StudioFolder.Read<MemberPulse>(file, 8192, fresh:true);
                        break;
                    }
                    catch (IOException ex) when (retries > 0 && (ex.HResult & 0xffff) is 2 or 32 or 33 or 87 or 303)
                    {
                        Thread.Sleep(retries-- == 2 ? 40 : 80);
                    }
                }
                if (p.Member == f.Member || p.Member + ".json" != Path.GetFileName(file) ||
                    !p.Online || StudioFolder.ShortName(p.Alias) != p.Alias || p.Apps.Length > 4 ||
                    p.Apps.Any(a => a is not ("FFmpeg" or "ffprobe" or "Codex" or "Antigravity"))) continue;
                result.Add(p);
            }
            catch { /* Partial/obsolete peers never count as free. */ }
        }
        return result.OrderBy(m => m.Alias).ToArray();
    }
    internal static RoomState Inspect(ResourceVault v, StudioFolder f)
    {
        var last = new StudioSync(v,f).Last();
        try
        {
            f.Verify();
            return new(Members(f), Recent(f, 12), last, Capacity(f.Hub),Editing:ProjectEdits.Active(f).ToArray());
        }
        catch (Exception e) { return new([], [], last, null, StudioFolder.Error(e)); }
    }
}
