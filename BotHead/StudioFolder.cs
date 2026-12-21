using LibGit2Sharp;
namespace BotHead;

// This is a trusted private SMB folder selected on the desktop. No endpoints,
// passwords or code from a share are ever imported as local configuration.
internal sealed record StudioFolder(string Room, string Member, string Alias, string Title,
    string Mine, string Common, bool Auto = false, bool Broadcast = false, bool Media = false)
{
    [JsonIgnore] internal string Hub => Path.Combine(Common, "BotHead.studio");
    [JsonIgnore] internal string Repo => Path.Combine(Hub, "project.git");
    [JsonIgnore] internal string Marker => Path.Combine(Hub, "studio.json");
    [JsonIgnore] internal string Safety => Path.Combine(Mine, ".bothead-local");
    internal const string Main = "refs/heads/main";
    internal static string ProjectsRoot => Path.Combine(Home, "Projects");
    internal static string FirstProject => Path.Combine(ProjectsRoot,"Studio");
    internal const int MaxFiles = 12000, MaxFileMiB = 512;
    internal sealed record Info(int Format, string Id, string Name);
    internal static readonly StringComparer Ci = StringComparer.OrdinalIgnoreCase;
    internal static bool ValidId(string? s) => s != null && Regex.IsMatch(s, @"\A[a-f0-9]{32}\z");
    internal static string ShortName(string value)
    {
        var label = ResourceBook.Clean(value, 36);
        Require(!label.Any(c => char.IsControl(c) || c is '\\' or '/' or ':'), "名称不能有换行或路径符号。");
        return label;
    }
    internal static T Read<T>(string path, int limit = 65536, bool fresh = false) =>
        JsonSerializer.Deserialize<T>(Snapshot(path, limit, fresh), Json) ?? throw new InvalidDataException();

    static byte[] Snapshot(string path, int limit, bool fresh)
    {
        // After rename, this NAS can return the retired file on *repeated*
        // exclusive opens. Break reuse with a different sharing mode first.
        // Never parse or fall back to data from this first handle. No sleeps,
        // system-wide cache changes, or extended heartbeat lifetimes.
        if (fresh)
        {
            using var probe = File.OpenHandle(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        }
        byte[] data;
        using (var file = new FileStream(path, FileMode.Open, FileAccess.Read,
            fresh ? FileShare.None : FileShare.Read | FileShare.Delete))
        {
            Require(file.Length is > 0 && file.Length <= limit, "工作区记录超出限制。");
            data = new byte[(int)file.Length];
            file.ReadExactly(data);
        }
        return data;
    }
    // Notes and edit claims are replaced on every change. Read through an
    // independent handle, including when the directory cache says "absent".
    internal static List<T> Records<T>(string path, int limit) => Records<T>(path, limit, out _);
    internal static List<T> Records<T>(string path, int limit, out bool existing)
    {
        for (int attempt = 0; ; attempt++)
        {
            Plain(path);
            try
            {
                var rows = Read<List<T>>(path,limit,fresh:true);
                existing = true;
                return rows;
            }
            catch (FileNotFoundException) { existing = false; return []; }
            catch (IOException e) when (attempt<3 && (e.HResult & 0xffff) is 32 or 33 or 87 or 303)
            { Thread.Sleep(24 << attempt); }
        }
    }
    // This private bare repository maintains a loose main reference. Compare
    // its fresh value to libgit2 before operating on a possibly stale tip.
    internal static string RevisionAt(string repo)
    {
        string heads = Path.Combine(repo,"refs","heads"), path = Path.Combine(heads,"main");
        Plain(heads);
        Plain(path);
        for (int attempt = 0; ; attempt++)
        {
            try
            {
                var value = Encoding.ASCII.GetString(Snapshot(path, 64, true)).Trim();
                Require(Regex.IsMatch(value, @"\A[a-f0-9]{40}\z"), "无法核对共享版本，已暂停同步。");
                return value;
            }
            catch (FileNotFoundException) { return ""; }
            catch (IOException e) when (attempt<3 && (e.HResult & 0xffff) is 32 or 33 or 87 or 303)
            { Thread.Sleep(24 << attempt); }
        }
    }
    internal static void Put<T>(string path, T value, bool replace = true) =>
        Atomic(path, JsonSerializer.SerializeToUtf8Bytes(value, Json), replace);

    internal static bool Inside(string path, string parent) => Ci.Equals(path, parent) ||
        path.StartsWith(Path.TrimEndingDirectorySeparator(parent) + @"\", StringComparison.OrdinalIgnoreCase);
    internal static void Plain(string path)
    {
        try { Require(!File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint), "工作区不会跟随快捷路径或符号链接。"); }
        catch (FileNotFoundException) { }
        catch (DirectoryNotFoundException) { }
    }
    static string Normal(string raw)
    {
        Require(Path.IsPathFullyQualified(raw) && !raw.StartsWith(@"\\?") && !raw.StartsWith(@"\\.")
            && !raw[2..].Contains(':'), "请指定普通文件夹或已挂载的 NAS 子目录。");
        var dir = Path.TrimEndingDirectorySeparator(Path.GetFullPath(raw));
        Require(!Ci.Equals(dir, Path.GetPathRoot(dir)) && dir.Length < 360, "请选择专用子文件夹。");
        for (var parent = new DirectoryInfo(dir); parent != null; parent = parent.Parent)
            Plain(parent.FullName);
        return dir;
    }
    static bool Protected(string path)
    {
        Func<Environment.SpecialFolder, string> special = Environment.GetFolderPath;
        string[] system = [special(Environment.SpecialFolder.Windows), special(Environment.SpecialFolder.ProgramFiles),
            special(Environment.SpecialFolder.ProgramFilesX86), special(Environment.SpecialFolder.ApplicationData),
            special(Environment.SpecialFolder.LocalApplicationData), special(Environment.SpecialFolder.CommonApplicationData),
            Path.Combine(Clients.Profile, ".codex"), Path.Combine(Clients.Profile, ".gemini")];
        return system.Where(x => x.Length != 0).Any(x => Inside(path, x) || Inside(x, path))
            || new[] { Clients.Profile, special(Environment.SpecialFolder.MyDocuments), special(Environment.SpecialFolder.DesktopDirectory),
                Path.Combine(Clients.Profile, "Downloads") }.Any(y => Ci.Equals(path, y));
    }

    internal static StudioFolder Connect(string mine, string common, string title, string alias, StudioFolder? previous = null)
    {
        mine = Normal(mine);
        common = Normal(common);
        Require(!Inside(common, mine) && !Inside(mine, common), "本地副本和共享目录不能嵌套，需分开放置。");
        bool managed = Inside(mine, ProjectsRoot) && !Ci.Equals(mine, ProjectsRoot);
        Require((managed || !Protected(mine)) && !Protected(common), "请使用项目专用子目录，避开系统、应用数据和用户根目录。");
        Require(!mine.StartsWith(@"\\") && new DriveInfo(Path.GetPathRoot(mine)!).DriveType == DriveType.Fixed,
            "工作副本请放在本机固定磁盘。");
        var trial = new StudioFolder(Id(), Id(), ShortName(alias), ShortName(title), mine, common);
        Directory.CreateDirectory(mine);
        Directory.CreateDirectory(common);
        Plain(trial.Hub);
        Directory.CreateDirectory(trial.Hub);
        using var hold = trial.Lock("init");
        Plain(trial.Marker);
        Plain(trial.Repo);
        if (File.Exists(trial.Marker))
        {
            var saved = Read<Info>(trial.Marker);
            Require(saved.Format == 1 && ValidId(saved.Id), "共享目录的工作区版本不兼容。");
            trial = trial with { Room = saved.Id, Title = ShortName(saved.Name) };
        }
        else
        {
            Require(!Directory.EnumerateFileSystemEntries(trial.Hub).Any(p => Path.GetFileName(p) != "init.lock"),
                "目录里已有未识别的工作区数据，请选择新的共享目录。");
            trial.WithGitTrust(() => Repository.Init(trial.Repo, true));
            // Point HEAD at the unborn branch before the first file arrives.
            Atomic(Path.Combine(trial.Repo, "HEAD"), Utf("ref: " + Main + "\n"));
            Put(trial.Marker, new Info(1, trial.Room, trial.Title), false);
        }
        if (previous != null && trial.Room == previous.Room && Ci.Equals(mine, previous.Mine))
            trial = trial with { Member = previous.Member, Auto = previous.Auto, Broadcast = previous.Broadcast, Media = previous.Media };
        trial.Verify();
        using var check = trial.OpenGit();
        Require(check.Info.IsBare, "请选择 BotHead 创建的共享工作区。");
        return trial;
    }
    // SMB file ownership often differs from the Windows login. Only the
    // explicitly selected bare repo is trusted while opening it. This is an
    // application-private libgit2 search path, never a change to Git for Windows.
    static readonly Lock gitInit = new();
    T WithGitTrust<T>(Func<T> operation)
    {
        lock (gitInit)
        {
            var path = Path.GetFullPath(Repo).Replace('\\','/');
            Require(path.EndsWith("/BotHead.studio/project.git", StringComparison.Ordinal) &&
                !path.Any(c => c is '"' or '*' or '?' || char.IsControl(c)), "共享路径不兼容 Git。");
            var folder = Path.Combine(Path.GetTempPath(), "BotHead-Git-" + Id());
            var file = Path.Combine(folder, ".gitconfig");
            var old = GlobalSettings.GetConfigSearchPaths(ConfigurationLevel.Global).ToArray();
            try
            {
                Atomic(file, Utf("[safe]\n\tdirectory =\n\tdirectory = \"" + path + "\"\n"), false);
                GlobalSettings.SetConfigSearchPaths(ConfigurationLevel.Global, [folder]);
                return operation();
            }
            finally
            {
                GlobalSettings.SetConfigSearchPaths(ConfigurationLevel.Global, old);
                try { File.Delete(file); Directory.Delete(folder); } catch { }
            }
        }
    }
    internal Repository OpenGit()
    {
        foreach (var sub in new[] { "HEAD", "refs", "objects", "config" }) Plain(Path.Combine(Repo,sub));
        Require(!File.Exists(Path.Combine(Repo,"objects","info","alternates")), "不支持外部 Git 对象目录。");
        var repo = WithGitTrust(() => new Repository(Repo));
        if (repo.Info.IsBare) return repo;
        repo.Dispose();
        throw new InvalidOperationException("请选择工作区专用的 Git 存储。");
    }
    internal void Verify()
    {
        Require(ValidId(Room) && ValidId(Member) && Directory.Exists(Mine) && Directory.Exists(Hub)
            && Directory.Exists(Repo), "工作区或共享盘暂不可用，保留本机文件。");
        Plain(Mine); Plain(Common); Plain(Hub); Plain(Marker); Plain(Repo); Plain(Safety);
        var info = Read<Info>(Marker);
        Require(info.Format == 1 && info.Id == Room, "共享盘的标识变了，请在本机重新核对工作区。");
    }
    internal string Sub(string name)
    {
        var path = Path.Combine(Hub, name);
        Plain(path);
        Directory.CreateDirectory(path);
        return path;
    }
    internal FileStream Lock(string key)
    {
        var path = Path.Combine(Hub, key + ".lock");
        Plain(path);
        try { return new(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
        catch (IOException) { throw new InvalidOperationException("另一台电脑正在更新共享记录，稍后再试。"); }
    }
    internal string LocalPath(string name)
    {
        Require(Allowed(name), "这个相对路径不在同步范围内。");
        string path = Mine;
        foreach (var part in name.Split('/'))
        {
            path = Path.Combine(path, part);
            Plain(path);
        }
        Require(Inside(Path.GetFullPath(path), Mine), "路径超出选定的工作副本。");
        return path;
    }
    static readonly HashSet<string> Excluded = new(StringComparer.OrdinalIgnoreCase)
    {
        "node_modules", "bin", "obj", "dist", "build", "__pycache__", "venv", "cache", "caches",
        "AppData", "Library", "Temp", "Intermediate", "DerivedDataCache", "Saved", "Logs",
        "project.git", "BotHead.studio", "desktop.ini", "Thumbs.db", "ntuser.dat",
        "id_rsa", "id_ed25519", "auth.json", "config.toml", "secrets", "credentials", "passwords",
        "credentials.json", "credentials.xml", "token.json", "tokens.json", "service-account.json"
    };
    static readonly HashSet<string> Extensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".pem", ".pfx", ".key", ".cer", ".der", ".p12", ".ppk", ".kdbx", ".ovpn", ".rdp", ".log", ".tmp",
        ".partial", ".part", ".lock", ".crdownload", ".blend1", ".blend2", ".lnk", ".url", ".scf",
        ".com", ".exe", ".dll", ".sys", ".msi", ".pdb", ".scr", ".cpl", ".hta", ".chm", ".vbs"
    };
    internal static bool Segment(string s) => s.Length is > 0 and <= 200 && s[0] is not ('.' or '~' or '$')
        && s.Trim() == s && s[^1] != '.' && s.IndexOfAny(Path.GetInvalidFileNameChars()) < 0
        && !s.Any(c => char.GetUnicodeCategory(c) == UnicodeCategory.Format)
        && !Excluded.Contains(s) && !Extensions.Contains(Path.GetExtension(s))
        && !Regex.IsMatch(s, @"^(?:con|prn|aux|nul|conin\$|conout\$|(?:com|lpt)[0-9¹²³]) *(?:\.|$)|(?:^|[_\-\.])(?:client[_\-]?secret|private[_\-]?key|credentials?|passwords?|secret[s]?|tokens?|service[_\-]?account)(?:$|[_\-.])",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    internal static bool Allowed(string name) => name.Length is > 0 and <= 460 && !name.Contains('\\') &&
        !name.Contains(':') && name.Count(c => c == '/') < 24 && name.Split('/').All(Segment);
    internal static string Error(Exception e) => e switch
    {
        InvalidOperationException ex when ex.Message.Length is > 0 and < 130 && ex.Message[0] >= 0x4e00 => ex.Message,
        UnauthorizedAccessException => "无法读写此目录，请核对 Windows 共享权限。",
        LibGit2SharpException => "Git 记录不可读，请检查共享目录。已保留本机副本。",
        _ => "无法完成操作，检查本机目录、NAS 连接和可用空间。"
    };
}
