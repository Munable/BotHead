namespace BotHead;

// Paths never cross the network as references. Only a base name, body and digest do.
internal static partial class ProjectFiles
{
    const int MaxBytes = 10_000_000;
    internal const int MaxFiles = 20;
    static readonly HashSet<string> Extensions = new(StringComparer.OrdinalIgnoreCase)
        {".jpg",".jpeg",".png",".webp",".gif",".bmp",".pdf",".txt",".md",".csv",".json",".docx",".pptx",".xlsx",".rtf",".wav",".mp3",".mp4",".mov",".svg",".obj",".glb",".gltf",".fbx",".psd"};
    public static bool LocalPath(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !Regex.IsMatch(path, @"^[A-Za-z]:[\\/]") || path.AsSpan(2).Contains(':'))
            return false;
        try
        {
            var root = Path.GetPathRoot(Path.GetFullPath(path));
            return root != null && new DriveInfo(root).DriveType is DriveType.Fixed or DriveType.Removable or DriveType.Ram;
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or UnauthorizedAccessException or NotSupportedException) { return false; }
    }
    public static void ValidateName(string name)
    {
        Require(!string.IsNullOrWhiteSpace(name) && name.Length <= 100 && name.Trim() == name && name == Path.GetFileName(name) &&
            name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0 && Extensions.Contains(Path.GetExtension(name)) &&
            !Regex.IsMatch(name, @"\p{Cf}|^(?:con|prn|aux|nul|conin\$|conout\$|com[0-9¹²³]|lpt[0-9¹²³])[\s.]", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant),
            "参考文件名或类型不支持");
    }
    static void CheckFolder(string folder)
    {
        for (var part = new DirectoryInfo(folder); part != null; part = part.Parent)
            Require(part.Exists && (part.Attributes & FileAttributes.ReparsePoint) == 0, "参考资料必须位于本机的普通目录中，不能通过链接或挂载点读写");
    }
    static byte[] Read(string path, ref int remaining)
    {
        Require(LocalPath(path), "请选择本机参考文件");
        var info = new FileInfo(path);
        CheckFolder(info.DirectoryName!);
        Require(info.Exists && (info.Attributes & FileAttributes.ReparsePoint) == 0, "参考文件不存在，或指向链接");
        using var f = new FileStream(info.FullName, FileMode.Open, FileAccess.Read, FileShare.Read);
        var length = f.Length;
        Require(length <= remaining, "参考文件总大小上限 10 MB");
        remaining -= (int)length;
        var bytes = new byte[(int)length];
        f.ReadExactly(bytes);
        Require(f.Length == length, "读取时参考文件发生变化");
        return bytes;
    }
    public static Ticket Attach(Ticket t, string[]? files)
    {
        if (files == null || files.Length == 0)
            return t;
        Require(files.Length <= MaxFiles, "最多传送 20 个参考文件");
        int remaining = MaxBytes;
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var records = new List<Reference>();
        foreach (var path in files)
        {
            Require(LocalPath(path), "请选择本机参考文件");
            var name = Path.GetFileName(path);
            ValidateName(name);
            Require(seen.Add(name), "参考文件重名");
            var bytes = Read(path, ref remaining);
            records.Add(new(name, Hash(bytes), bytes));
        }
        return t with
        {
            Files = records.ToArray()
        };
    }
    static string Destination(string root, string id, string file, bool create)
    {
        ValidateName(file);
        Require(LocalPath(root) && Guid.TryParseExact(id, "N", out _), "项目或任务编号无效");
        CheckFolder(root);
        string dir = root;
        foreach (var component in new[] { ".bothead-files", id })
        {
            dir = Path.Combine(dir, component);
            if (create)
                Directory.CreateDirectory(dir);
            CheckFolder(dir);
        }
        var result = Path.Combine(dir, file);
        Require(new FileInfo(result).LinkTarget == null && !Directory.Exists(result), "参考文件目标异常");
        return result;
    }
    public static void Deliver(string root, string id, Reference[]? files)
    {
        if (files is not { Length: > 0 })
            return;
        Require(files.Length <= MaxFiles && files.Sum(f => (long)f.Body.Length) <= MaxBytes, "参考文件不能超过 20 个或 10 MB");
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var f in files)
        {
            ValidateName(f.Name);
            Require(seen.Add(f.Name) && Hash(f.Body) == f.Sha256, "参考文件重名或摘要不匹配");
        }
        foreach (var f in files)
        {
            var path = Destination(root, id, f.Name, true);
            if (File.Exists(path))
            {
                int size = MaxBytes;
                Require(Hash(Read(path, ref size)) == f.Sha256, "任务目录已存在不同的参考文件，未覆盖");
                continue;
            }
            Atomic(path, f.Body, overwrite: false);
        }
    }
    public static string Prompt(Job job)
    {
        var b = new StringBuilder(job.Request.Goal);
        int remaining = MaxBytes;
        foreach (var f in job.Request.Files ?? [])
        {
            var path = Destination(job.Root, job.Id, f.Name, false);
            Require(Hash(Read(path, ref remaining)) == f.Sha256, "参考文件缺失或发生变化");
            b.Append("\n参考资料（已传到本机） ").Append(path);
        }
        return b.ToString();
    }
}
