using LibGit2Sharp;
using static BotHead.StudioFolder;
namespace BotHead;

internal sealed record Stamp(string Blob, string Digest, long Size, long Modified);
internal sealed record Collision(string Path, string Shared, string Local, string Copy, string Reason);
internal sealed record SyncReport(long At, string Head, int Uploaded, int Downloaded, int Same, int Ignored,
    int Missing, List<Collision> Conflicts, string[] Changes, string? Issue = null, bool Preview = false, int Held = 0)
{
    internal static SyncReport Empty => new(0, "", 0, 0, 0, 0, 0, [], []);
    internal string Line => Issue ?? (At == 0 ? "还未同步" :
        $"{(Preview ? "预计" : "")}发出 {Uploaded}    收到 {Downloaded}" +
        (Conflicts.Count>0 ? $"    冲突 {Conflicts.Count}" : "") +
        (Missing>0 ? $"    本机缺失 {Missing}" : "") + (Held>0 ? $"    他机编辑 {Held}" : ""));
    internal object Brief() => new { at = At, preview = Preview, revision = Head, sent = Uploaded,
        received = Downloaded, unchanged = Same, excluded = Ignored, locallyMissing = Missing,
        conflicts = Conflicts.Take(16).Select(x => new { path = x.Path, copy = x.Copy, reason = x.Reason }),
        conflictCount = Conflicts.Count, heldByPeers=Held, recentPaths = Changes.Take(16), issue = Issue };
}

// A bare Git repository holds history, bytes and branch updates. There is no
// checkout, hook, clean/smudge filter, submodule or external Git command here.
// Every PC tracks its own last accepted blob per path. Never mirror deletes.
internal sealed class StudioSync(ResourceVault vault, StudioFolder folder)
{
    internal string State => Path.Combine(vault.StateDir, folder.Member);
    string Table => Path.Combine(State, "base.json");
    string Result => Path.Combine(State, "sync.json");
    const long MaxBytes = MaxFileMiB * 1048576L;
    internal SyncReport Last()
    {
        try { return File.Exists(Result) ? Read<SyncReport>(Result, 32 * 1048576) : SyncReport.Empty; }
        catch { return SyncReport.Empty with { Issue = "本地同步摘要不可读，请重新检查。" }; }
    }
    internal static Commit? Tip(Repository repo)
    {
        var current = RevisionAt(repo.Info.Path);
        var branch = repo.Refs[Main] as DirectReference;
        Require((branch?.TargetIdentifier ?? "") == current, "共享版本正在更新，请稍后重新同步。");
        return branch == null ? null : repo.Lookup<Commit>(current) ?? throw new InvalidDataException();
    }
    internal static Commit CommitTree(Repository repo, Commit? parent, TreeDefinition tree, StudioFolder room, string message)
    {
        var signature = new Signature(room.Alias, "member@bothead.invalid", DateTimeOffset.Now);
        var next = repo.ObjectDatabase.CreateCommit(signature, signature, message, repo.ObjectDatabase.CreateTree(tree),
            parent == null ? Array.Empty<Commit>() : new[] { parent }, false);
        Require(Tip(repo)?.Sha == parent?.Sha, "共享版本刚刚改变，请重新同步。");
        if (parent == null) repo.Refs.Add(Main, next.Id);
        else repo.Refs.UpdateTarget(repo.Refs[Main], next.Id);
        return next;
    }
    internal static void Walk(Tree tree, string prefix, Dictionary<string, string> list)
    {
        Require(prefix.Length < 480 && prefix.Count(c => c == '/') <= 24, "目录嵌套过深。");
        foreach (var entry in tree)
        {
            var name = prefix + entry.Name;
            Require(Segment(entry.Name) && Allowed(name), "共享记录包含不支持的文件名，已停止同步。");
            if (entry.Mode == Mode.Directory) Walk((Tree)entry.Target, name + "/", list);
            else
                Require(entry.Mode == Mode.NonExecutableFile && list.Count < MaxFiles && list.TryAdd(name, entry.Target.Id.Sha),
                    "检测到重名、链接或过多文件，已停止同步。");
        }
    }
    // Evaluate the user's ignore patterns locally. No per-project .git is written or read.
    Repository Filters()
    {
        var path = Path.Combine(State, "ignore");
        if (!Directory.Exists(path)) Repository.Init(path);
        var filter = new Repository(path);
        try
        {
            foreach (var name in new[] { ".gitignore", ".botheadignore" })
            {
                var file = Path.Combine(folder.Mine, name);
                Plain(file);
                if (!File.Exists(file)) continue;
                Require(new FileInfo(file).Length <= 256 * 1024, "忽略规则文件过大，请检查。");
                filter.Ignore.AddTemporaryRules(File.ReadAllLines(file));
            }
            return filter;
        }
        catch { filter.Dispose(); throw; }
    }
    static string Digest(Stream input) => Convert.ToHexString(SHA256.HashData(input));
    internal static string Fingerprint(string path)
    {
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        Require(file.Length <= MaxBytes, "单文件超过工作区大小上限。");
        return Digest(file);
    }
    static Stamp Info(string path, string blob, string digest)
    {
        var info = new FileInfo(path);
        return new(blob, digest, info.Length, info.LastWriteTimeUtc.Ticks);
    }
    static FileStream OpenStable(string path)
    {
        Plain(path);
        return new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 128 * 1024, FileOptions.SequentialScan);
    }
    internal static string Extract(Blob blob, string destination)
    {
        Require(blob.Size <= MaxBytes, "共享文件超过单文件大小上限。");
        using var source = blob.GetContentStream();
        using var file = new FileStream(destination, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None);
        source.CopyTo(file);
        Require(file.Length == blob.Size, "接收不完整，未覆盖本机文件。");
        file.Flush(true);
        file.Position = 0;
        return Digest(file);
    }
    static string LocalCopy(string rel, string remote, string tag) =>
        $".bothead-local/{tag}/{remote[..10]}-{Hash(Utf(rel))[..8]}-{Path.GetFileName(rel)}";
    static string SafetyPath(StudioFolder f, string rel)
    {
        var dir = Path.Combine(f.Safety, rel.Split('/')[1]);
        Plain(f.Safety); Plain(dir);
        Directory.CreateDirectory(dir);
        string path = Path.Combine(f.Mine, rel);
        Plain(path);
        return path;
    }
    internal static void CleanTemp(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); } catch { }
    }
    internal SyncReport Run(string mode = "both", Collision? resolve = null, bool takeShared = false,
        CancellationToken token = default, string? only = null)
    {
        bool preview = mode == "preview";
        Require(mode is "both" or "preview" or "pull" or "push", "请指定同步方向。");
        Require(only == null || Allowed(only), "请选择工作区内的普通文件。");
        Require(!vault.Practice, "练习模式不连接共享目录。");
        folder.Verify();
        using var hold = folder.Lock("sync");
        var editing = ProjectEdits.Active(folder).Where(x=>x.Member != folder.Member)
            .ToDictionary(x=>x.File,x=>x.By,Ci);
        Directory.CreateDirectory(State);
        using var filter = Filters();
        using var repo = folder.OpenGit();
        Require(repo.Info.IsBare, "无法识别共享存储。");
        var tip = Tip(repo);
        var remote = new Dictionary<string,string>(Ci);
        if (tip != null) Walk(tip.Tree, "", remote);
        var baselines = File.Exists(Table) ? new Dictionary<string, Stamp>(
            Read<Dictionary<string, Stamp>>(Table, 32 * 1048576), Ci) : new(Ci);
        int ignored = 0, sent = 0, got = 0, same = 0, missing = 0, reserved = 0;
        var local = new Dictionary<string,FileInfo>(Ci);
        var blocked = new HashSet<string>(Ci);
        var changed = new List<string>();
        var conflicts = new List<Collision>();
        var additions = new Dictionary<string, Stamp>(Ci);
        var tree = tip == null ? new TreeDefinition() : TreeDefinition.From(tip.Tree);
        void Scan(string root, string prefix)
        {
            token.ThrowIfCancellationRequested();
            foreach (var item in new DirectoryInfo(root).EnumerateFileSystemInfos())
            {
                var name = prefix + item.Name;
                if (only != null && !Ci.Equals(name, only) && !only.StartsWith(name + "/", StringComparison.OrdinalIgnoreCase))
                    continue;
                if (!Allowed(name) || (item.Attributes & (FileAttributes.ReparsePoint | FileAttributes.System | FileAttributes.Hidden)) != 0
                    || filter.Ignore.IsPathIgnored(name + (item is DirectoryInfo ? "/" : "")))
                { ignored++; blocked.Add(name); continue; }
                if (item is DirectoryInfo dir) { Scan(dir.FullName, name + "/"); continue; }
                if (item is not FileInfo file || file.Length > MaxBytes) { ignored++; blocked.Add(name); continue; }
                Require(local.Count < MaxFiles && local.TryAdd(name, file), "本机文件过多或重名。请缩小同步范围。");
            }
        }
        Scan(folder.Mine, "");
        var names = remote.Keys.Concat(local.Keys).Distinct(Ci).Order(Ci).ToArray();
        Require(names.Length <= MaxFiles, "工作区文件过多，请按项目拆分。");
        bool acted = false;
        foreach (var name in names)
        {
            token.ThrowIfCancellationRequested();
            if (resolve != null && !Ci.Equals(name, resolve.Path) || only != null && !Ci.Equals(name, only)) continue;
            if (editing.TryGetValue(name,out var editor))
            {
                Require(resolve==null,"对方正在编辑该文件，暂缓处理。");
                reserved++; if(changed.Count<32)changed.Add("已跳过 · "+editor+" 正在编辑 "+name);
                continue;
            }
            var pieces = name.Split('/');
            if (blocked.Contains(name) || filter.Ignore.IsPathIgnored(name) ||
                Enumerable.Range(1, pieces.Length - 1).Any(i => blocked.Contains(string.Join("/", pieces.Take(i))))) continue;
            var path = folder.LocalPath(name);
            var old = baselines.GetValueOrDefault(name);
            var hash = remote.GetValueOrDefault(name);
            local.TryGetValue(name, out var file);
            string? localDigest = null;
            if (file != null)
            {
                if (old != null && old.Modified == file.LastWriteTimeUtc.Ticks && old.Size == file.Length &&
                    resolve == null && hash == old.Blob && mode == "both")
                { same++; continue; }
                try { localDigest = Fingerprint(path); }
                catch (IOException) { ignored++; continue; }
            }
            if (Directory.Exists(path)) throw new InvalidOperationException("另一台电脑的文件与本机文件夹重名，已保留双方文件。");
            if (resolve != null)
            {
                Require(hash != null && hash == resolve.Shared && (localDigest ?? "") == resolve.Local,
                    "冲突两端已变化，请刷新后再选择。");
                acted = true;
            }
            bool edited = localDigest != null && localDigest != old?.Digest;
            bool incoming = hash != null && hash != old?.Blob;
            if (file == null && old != null && !incoming && mode != "pull" && resolve == null)
            {
                if (hash != null) { missing++; if (changed.Count < 32) changed.Add("缺失 · " + name); }
                continue;
            }
            if (incoming || hash != null && file == null || resolve != null)
            {
                if (mode == "push" && !edited) continue;
                var blob = repo.Lookup<Blob>(hash!) ?? throw new InvalidDataException();
                string? received = null;
                if (edited)
                {
                    using var content = blob.GetContentStream();
                    received = Digest(content);
                    if (received == localDigest)
                    {
                        baselines[name] = Info(path, hash!, received);
                        same++; continue;
                    }
                }
                if (resolve == null && (edited || file == null && old != null && incoming))
                {
                    var copy = LocalCopy(name, hash!, "conflicts");
                    if (!preview)
                    {
                        string target = SafetyPath(folder, copy);
                        if (!File.Exists(target))
                        {
                            var temp = target + "." + Id() + ".tmp";
                            try { Extract(blob, temp); File.Move(temp, target); }
                            finally { CleanTemp(temp); }
                        }
                    }
                    conflicts.Add(new(name, hash!, localDigest ?? "", preview ? "" : copy,
                        edited ? "两边都改过，已保留本机版本" : "本机移除了文件，共享版有更新"));
                    continue;
                }
                if (resolve == null || takeShared)
                {
                    if (mode == "push") continue;
                    if (!preview)
                    {
                        token.ThrowIfCancellationRequested();
                        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                        folder.LocalPath(name);
                        string temp = Path.Combine(Path.GetDirectoryName(path)!, ".bothead-" + Id() + ".tmp");
                        try
                        {
                            received = Extract(blob, temp);
                            if (file != null)
                            {
                                Require(localDigest == Fingerprint(path), "本地文件在接收期间变动，已停止替换。");
                                var keep = LocalCopy(name, Id(), "backups");
                                var backup = SafetyPath(folder, keep);
                                File.Replace(temp, path, backup);
                                Require(Fingerprint(backup) == localDigest, "写入时本机文件变了，已保存至 .bothead-local/backups。");
                            }
                            else File.Move(temp, path);
                            baselines[name] = Info(path, hash!, received);
                        }
                        finally { CleanTemp(temp); }
                    }
                    got++; if (changed.Count < 32) changed.Add("收到 · " + name);
                    continue;
                }
            }
            if (file == null) { missing++; continue; }
            if (!edited && hash != null)
            {
                same++;
                baselines[name] = Info(path, hash, localDigest!);
                continue;
            }
            if (mode == "pull") continue;
            if (!preview)
            {
                using var input = OpenStable(path);
                Require(input.Length <= MaxBytes && Digest(input) == localDigest, "文件正在变化，稍后再同步。");
                input.Position = 0;
                var blob = repo.ObjectDatabase.CreateBlob(input);
                tree.Add(name, blob, Mode.NonExecutableFile);
                additions[name] = Info(path, blob.Id.Sha, localDigest!);
            }
            sent++; if (changed.Count < 32) changed.Add("发出 · " + name);
        }
        Require(resolve == null || acted, "冲突已经变化，请刷新。");
        if (!preview)
        {
            token.ThrowIfCancellationRequested();
            if (additions.Count != 0)
            {
                folder.Verify();
                tip = CommitTree(repo, tip, tree, folder, $"Sync {sent} file(s)");
                foreach (var pair in additions) baselines[pair.Key] = pair.Value;
            }
            Put(Table, baselines);
        }
        var report = new SyncReport(Now, tip?.Sha ?? "", sent, got, same, ignored, missing,
            conflicts, changed.ToArray(), Preview:preview,Held:reserved);
        if (!preview)
        {
            var path = resolve?.Path ?? only;
            if (path == null) Put(Result, report);
            else
            {
                // One-file requests must leave other unresolved conflicts on screen.
                var carried = Last().Conflicts.Where(c => !Ci.Equals(c.Path, path)).Concat(conflicts).ToList();
                Put(Result, report with { Conflicts=carried });
            }
        }
        return report;
    }
    internal object History(int count = 8)
    {
        folder.Verify();
        using var repo = folder.OpenGit();
        var list = new List<object>();
        var cursor = Tip(repo);
        for (int i = 0; i < count && cursor != null; i++)
        {
            var prior = cursor.Parents.FirstOrDefault();
            var diff = repo.Diff.Compare<TreeChanges>(prior?.Tree, cursor.Tree,
                new LibGit2Sharp.CompareOptions { Similarity = SimilarityOptions.None });
            list.Add(new { revision = cursor.Sha, author = Short(cursor.Author.Name, 36), at = cursor.Author.When.ToUnixTimeMilliseconds(),
                count = diff.Count(), files = diff.Take(12).Select(d => d.Path).ToArray() });
            cursor = prior;
        }
        return list;
    }
}
