namespace BotHead;

// A verification request carries only the job ID. The receiver uses its
// immutable delivery manifest. No new path, file bytes or replacement hash
// can be requested from this endpoint.
internal sealed record FileObservation(string State, int? Bytes = null)
{
    internal string Label => State switch
    {
        "verified" => "一致",
        "changed" => "已改变",
        "missing" => "未找到",
        _ => "无法读取"
    };
    internal bool Valid => State == "verified" ? Bytes is >= 0 and <= 10_000_000 :
        Bytes == null && State is "missing" or "changed" or "unavailable";
}
internal sealed record FileCheck(string Id, string Digest, long Checked, FileObservation[] Items, string Result)
{
    internal static FileCheck Empty(Job job, string result) => new(job.Id, job.Digest, Now, [], result);
    internal int Verified => Items.Count(i => i.State == "verified");
    internal bool IsFor(Job job)
    {
        if (Id != job.Id || Digest != job.Digest || Items == null || Checked <= 0)
            return false;
        int count = job.Request.Files?.Length ?? 0;
        if (Result is "unavailable" or "unmapped")
            return Items.Length == 0;
        if (count == 0)
            return Result == "none" && Items.Length == 0;
        if (count > ProjectFiles.MaxFiles || Items.Length != count || Items.Any(item => item?.Valid != true) ||
            Items.Sum(i => (long)(i.Bytes ?? 0)) > 10_000_000)
            return false;
        return Result == (Verified == count ? "verified" : "partial");
    }
    internal string Note => Result switch
    {
        "none" => "本轮没有随附参考文件。",
        "unmapped" => "目标机的项目目录已变化，未读取原目录。",
        "verified" => $"{Verified} 份文件均能读取，内容与送达时一致。",
        "partial" => $"{Verified} / {Items.Length} 份与送达时一致，请检查其余文件。",
        _ => "未能核对，请检查连接、版本和权限。"
    };
    internal object Summary(Job job)
    {
        Require(IsFor(job), "文件核对回执与原请求不符");
        return new
        {
            Result,
            Checked,
            Note,
            expected = job.Request.Files?.Length ?? 0,
            Verified,
            files = Items.Select((item, index) => new { job.Request.Files![index].Name, item.State, item.Bytes }).ToArray()
        };
    }
}
internal static partial class ProjectFiles
{
    internal static FileCheck Verify(Job job)
    {
        if (job.Request.Files is not { Length: > 0 } refs)
            return FileCheck.Empty(job, "none");
        Require(refs.Length <= MaxFiles && Guid.TryParseExact(job.Id, "N", out _), "无效的附件记录");
        int remaining = MaxBytes;
        var states = new List<FileObservation>();
        foreach (var file in refs)
        {
            try
            {
                var path = Destination(job.Root, job.Id, file.Name, false);
                if (!File.Exists(path))
                {
                    states.Add(new("missing"));
                    continue;
                }
                var bytes = Read(path, ref remaining);
                states.Add(Hash(bytes) == file.Sha256 ? new("verified", bytes.Length) : new("changed"));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException or
                ArgumentException or InvalidOperationException or System.Security.SecurityException)
            {
                states.Add(new("unavailable"));
            }
        }
        return new(job.Id, job.Digest, Now, states.ToArray(), states.All(s => s.State == "verified") ? "verified" : "partial");
    }
}
internal sealed partial class Studio
{
    readonly SemaphoreSlim checkingFiles = new(1, 1);
    bool SameFolder(Job job) => Store.Read(s => s.Projects.GetValueOrDefault(job.Request.Project)?.Root is { } root &&
        NativeProjects.Same(root, job.Root));
    async Task<FileCheck> LocalFiles(Job job)
    {
        if (!await checkingFiles.WaitAsync(1500))
            return FileCheck.Empty(job, "unavailable");
        try
        {
            var current = Store.FindJob(job.Id);
            Require(current != null && current.Digest == job.Digest && current.Owner == job.Owner, "本机无对应的任务回执");
            if (!SameFolder(current!))
                return FileCheck.Empty(job, "unmapped");
            var result = await Task.Run(() => ProjectFiles.Verify(current!));
            return SameFolder(current!) ? result : FileCheck.Empty(job, "unmapped");
        }
        finally { checkingFiles.Release(); }
    }
    public async Task<FileCheck> InspectFiles(Job job, Link? link)
    {
        if (job.Request.Files is not { Length: > 0 })
            return FileCheck.Empty(job, "none");
        try
        {
            if (link != null)
                Require(job.Owner == Identity.Key, "仅可核对自己发出的参考资料");
            var result = link == null ? await LocalFiles(job).WaitAsync(TimeSpan.FromSeconds(12)) :
                (await link.Call("checkFiles", new
                {
                    id = job.Id
                }, 14)).As<FileCheck>();
            if (result.IsFor(job) && (link == null || Network.Get(link.Peer.Id) == link && link.Live))
                return result;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException) { }
        return FileCheck.Empty(job, "unavailable");
    }
}
