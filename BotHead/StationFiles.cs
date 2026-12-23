namespace BotHead;

internal static class StationFiles
{
    internal const int Chunk = 768 * 1024, MaxFiles = 512, MaxFrames = 1000;
    internal const long MaxBytes = 32L << 30;
    internal static readonly StringComparer Ci = StringComparer.OrdinalIgnoreCase;
    static readonly HashSet<string> Media = new(StringComparer.OrdinalIgnoreCase)
        { ".mp4",".mov",".m4v",".webm",".mkv",".avi",".wav",".mp3",".png",".jpg",".jpeg",".webp",".flac",".ogg" };
    static readonly HashSet<string> Asset = new(StringComparer.OrdinalIgnoreCase)
        { ".png",".jpg",".jpeg",".webp",".exr",".hdr",".tga",".tif",".tiff",".bmp",".psd",".dds",".ktx",".vdb",
          ".obj",".fbx",".gltf",".glb",".bin",".mtl",".abc",".usd",".usdc",".usda",".ply",".stl",".ttf",".otf" };
    internal static bool ValidId(string? id) => id != null && Regex.IsMatch(id, @"\A[a-fA-F0-9]{32}\z");
    internal static bool ValidRequest(string? id) => id!=null && Regex.IsMatch(id,@"\A[A-Za-z0-9._-]{8,96}\z");
    internal static bool ValidHash(string? h) => h != null && Regex.IsMatch(h, @"\A[A-F0-9]{64}\z");
    internal static bool ValidOperation(string? name) => name != null && Regex.IsMatch(name, @"\A[a-z][a-z0-9._-]{0,40}\z");
    internal static bool ValidExt(string? extension) => extension != null &&
        Regex.IsMatch(extension, @"\A\.[a-z0-9]{1,12}\z") &&
        !Regex.IsMatch(extension, @"\A\.(exe|dll|cmd|bat|lnk|ps1|scr|hta|msi|sys|cpl|pif|jar|reg|js|vbs|com|url|key|pem|pfx|kdbx|p12|dat|py|wsf|personal|dpapi)\z");
    internal static bool ValidName(string name)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Length > 240 || name.Contains('\\') || name.Contains(':')) return false;
        var parts = name.Split('/');
        return parts.Length <= 24 && parts.All(p => p.Length is > 0 and <= 128 && p.Trim() == p &&
            !p.StartsWith('.') && !p.EndsWith('.') && !p.Contains('~') &&
            p.IndexOfAny(Path.GetInvalidFileNameChars()) < 0 && !p.Any(c => char.GetUnicodeCategory(c)==UnicodeCategory.Format) &&
            !Regex.IsMatch(p, @"^(?:CON|AUX|PRN|NUL|CLOCK\$|CONIN\$|CONOUT\$|COM[0-9¹²³]|LPT[0-9¹²³]) *(?:\.|$)", RegexOptions.IgnoreCase) &&
            !Ci.Equals(p,"BotHead.studio") && !Ci.Equals(p,"BotHead.personal") && !Regex.IsMatch(p,@"(password|credential|client.secret|access.token|private.key|id_rsa)",RegexOptions.IgnoreCase));
    }
    internal static bool Accepts(StationTool tool,string name)
    {
        string ext=Path.GetExtension(name);
        return ValidExt(ext.ToLowerInvariant()) && tool.Input switch
        {
            "media" => Media.Contains(ext), "file" => true, _ => Ci.Equals(tool.Input,ext)
        };
    }
    internal static void ValidateTitle(string title) =>
        Require(!string.IsNullOrWhiteSpace(title) && title.Length <= 80 && !title.Any(char.IsControl), "请填写 1 到 80 字的任务名称。");

    internal static void Validate(WorkPacket p, StationTool tool, bool needHash)
    {
        ValidateTitle(p.Title);
        Require(ValidId(p.Id) && ValidId(p.Revision) && p.Operation == tool.Name, "执行能力或任务编号不符。");
        bool render = tool.Name == "blender.render";
        Require(p.First >= 1 && p.Last >= p.First && p.Last <= 999999 && p.Last - p.First < MaxFrames &&
            (render || p.First == 1 && p.Last == 1), "仅渲染可以指定帧范围，单次最多 1000 帧。");
        Require(p.Files.Length is > 0 and <= MaxFiles && (render || p.Files.Length == 1), "请核对输入文件数量。");
        var names = new HashSet<string>(Ci);
        long size = 0;
        foreach (var f in p.Files)
        {
            Require(ValidName(f.Name) && names.Add(f.Name) && f.Bytes is > 0 and <= MaxBytes &&
                (!needHash || ValidHash(f.Sha)), "输入名称、大小或版本无效。请使用项目内互不重名的相对路径。");
            size += f.Bytes;
            var ext = Path.GetExtension(f.Name);
            bool primary = f == p.Files[0];
            Require(ValidExt(ext.ToLowerInvariant()) && (primary ? Accepts(tool,f.Name) : Asset.Contains(ext) || Media.Contains(ext)), "文件类型不受此操作支持。请使用已打包的场景或指定相对素材。");
        }
        Require(size <= MaxBytes, "单次输入超过 32 GiB，请精简素材。");
    }

    internal static string Within(string root, string relative)
    {
        Require(ValidName(relative), "文件必须是项目中的相对路径，用 / 分隔。");
        string path = Path.GetFullPath(Path.Combine(root,relative.Replace('/',Path.DirectorySeparatorChar)));
        Require(path.StartsWith(Path.TrimEndingDirectorySeparator(Path.GetFullPath(root)) + Path.DirectorySeparatorChar,
            StringComparison.OrdinalIgnoreCase), "文件不在选定目录中。");
        Plain(path);
        return path;
    }
    internal static void Plain(string path)
    {
        // Check every component, including a junction higher up in a project.
        for (string? at = Path.GetFullPath(path); at != null; at = Path.GetDirectoryName(at))
        {
            try { Require((File.GetAttributes(at) & FileAttributes.ReparsePoint) == 0, "目录或文件包含链接，已停止。"); }
            catch (FileNotFoundException) { }
            catch (DirectoryNotFoundException) { }
        }
    }
    internal static FileInfo Source(string root, string name)
    {
        var info = new FileInfo(Within(root,name));
        Require(info.Exists && info.Length is > 0 and <= MaxBytes &&
            (info.Attributes & (FileAttributes.Directory | FileAttributes.Hidden | FileAttributes.System | FileAttributes.ReparsePoint)) == 0,
            "输入不可用，请检查文件和项目范围。");
        return info;
    }
    internal static string MakeDir(string dir)
    {
        Plain(dir);
        Directory.CreateDirectory(dir);
        Plain(dir);
        return dir;
    }
    internal static void SpaceFor(string directory, long bytes)
    {
        Require(bytes >= 0 && bytes <= MaxBytes, "文件大小超出范围。");
        if (Path.GetPathRoot(directory) is { Length: 3 } drive)
            Require(new DriveInfo(drive).AvailableFreeSpace > bytes + 256L * 1024 * 1024, "磁盘可用空间不足。");
    }
    internal static async Task<string> Sha(string file, CancellationToken ct)
    {
        Plain(file);
        using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read, 131072,
            FileOptions.Asynchronous | FileOptions.SequentialScan);
        return Convert.ToHexString(await SHA256.HashDataAsync(stream,ct));
    }
    internal static async Task<byte[]> Piece(string file, long length, long offset, CancellationToken ct)
    {
        Require(length is > 0 and <= MaxBytes && offset >= 0 && offset < length, "分块位置不正确。");
        Plain(file);
        using var f = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read, 65536, true);
        Require(f.Length == length, "文件大小发生变化。");
        f.Position = offset;
        byte[] bytes = new byte[(int)Math.Min(Chunk, length-offset)];
        await f.ReadExactlyAsync(bytes,ct);
        return bytes;
    }
    internal static long Append(string file, long length, long offset, byte[] bytes)
    {
        Require(length is > 0 and <= MaxBytes && offset >= 0 && offset < length &&
            bytes.Length == Math.Min(Chunk, length-offset), "分块长度不正确。");
        Plain(file);
        if (offset == 0) SpaceFor(Path.GetDirectoryName(file)!,length);
        using var f = new FileStream(file,FileMode.OpenOrCreate,FileAccess.Write,FileShare.None);
        Require(f.Length == offset, "请重新核对已传长度。");
        f.Position = offset;
        f.Write(bytes);
        return f.Position;
    }
    internal static string OutputName(StationTool t, int frame) => t.Name switch
    {
        "blender.render" => "frame-" + frame.ToString("D6",CultureInfo.InvariantCulture) + ".png",
        "ffmpeg.poster" => "poster.jpg", "ffmpeg.info" => "info.json", "ffmpeg.transcode" => "video.mp4",
        "file.sha256" => "checksum.txt", _ => "result" + t.Output
    };
    internal static void VerifyOutputs(DirectWork item, WorkFile[] files, StationTool tool)
    {
        Require(files.Length == item.Total, "返回文件数量不符。");
        for (int i=0; i<files.Length; i++)
        {
            var f = files[i];
            Require(f.Name == OutputName(tool,item.Packet.First+i) && ValidName(f.Name) && ValidHash(f.Sha) &&
                f.Bytes is > 0 and <= MaxBytes, "结果与指定任务不符。");
        }
        Require(files.Sum(x=>x.Bytes) <= MaxBytes, "输出超过 32 GiB。");
    }
}
