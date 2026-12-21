using LibGit2Sharp;
namespace BotHead;

// The only background operation accepted from the shared folder is an opt-in,
// bounded FFmpeg operation on one immutable media blob. No command strings,
// paths from outside the workspace, URLs, subtitles, scripts or model calls.
internal sealed record MediaJob(string Id, string From, string To, long Created, string Action,
    string File, string Revision, string Blob);
internal sealed record MediaInfo(string? Codec, int? Width, int? Height, decimal? Seconds, long Bytes);
internal sealed record MediaReply(string State, long At, string? Message = null, MediaInfo? Info = null, string? Checksum = null);

internal static class StudioMedia
{
    const int Limit = 96 * 1048576, FrameLimit = 2097152;
    static readonly string[] supported = [".mp4",".mov",".m4v",".webm",".mkv",".wav",".mp3",".png",".jpg",".jpeg"];
    static bool Supported(string name) => StudioFolder.Allowed(name) &&
        supported.Contains(Path.GetExtension(name), StringComparer.OrdinalIgnoreCase);
    static string JobDir(StudioFolder f) => f.Sub("media");
    static string Item(StudioFolder f, string id, string ext)
    {
        Require(StudioFolder.ValidId(id), "无法识别媒体任务编号。");
        string path = Path.Combine(JobDir(f), id + ext);
        StudioFolder.Plain(path);
        return path;
    }
    internal static MediaJob Send(StudioFolder f, string peer, string action, string name, string request)
    {
        f.Verify();
        Require(action is "info" or "poster" && Supported(name) && Regex.IsMatch(request, @"\A[a-zA-Z0-9_-]{8,64}\z"),
            "请选择已同步的媒体文件和有效任务编号。");
        string id = Hash(Utf(f.Member + "/" + request))[..32].ToLowerInvariant();
        string path = Item(f, id, ".job");
        if (File.Exists(path))
        {
            var existing = StudioFolder.Read<MediaJob>(path);
            Require(existing.File == name && existing.From == f.Member && existing.Action == action && existing.To == peer,
                "此编号已用于其他任务。");
            return existing;
        }
        Require(StudioBoard.Members(f).Any(m => m.Member == peer && m.Media && m.MediaTask == null &&
            (action != "poster" || m.Apps.Contains("FFmpeg"))), "目标电脑未开放此项处理或处于忙碌状态。");
        using var repo = f.OpenGit();
        var head = StudioSync.Tip(repo);
        var entry = head?.Tree[name];
        Require(entry?.Mode == Mode.NonExecutableFile && entry.Target is Blob source && source.Size is > 0 and <= Limit,
            "请先同步该文件。支持的媒体文件上限为 96 MiB。");
        var job = new MediaJob(id, f.Member, peer, Now, action, name, head!.Sha, entry!.Target.Id.Sha);
        StudioFolder.Put(path, job, false);
        return job;
    }
    internal static object Result(StudioFolder f, string id)
    {
        f.Verify();
        var job = StudioFolder.Read<MediaJob>(Item(f,id,".job"));
        Require(job.From == f.Member && job.Id == id, "请在发起这项工作的电脑上查询。");
        var path = Item(f,id,".result");
        if (!File.Exists(path))
            return new { id, status = Now - job.Created > 150000 ? "expired" :
                File.Exists(Item(f,id,".started")) ? "processing" : "queued" };
        var result = StudioFolder.Read<MediaReply>(path);
        string? copy = null;
        if (result.State == "done" && result.Checksum != null && job.Action == "poster")
        {
            var frame = Item(f,id,".jpg");
            Require(new FileInfo(frame).Length is > 0 and <= FrameLimit, "预览图超出限定大小。");
            var bytes = File.ReadAllBytes(frame);
            Require(bytes.Length > 4 && bytes[0] == 255 && bytes[1] == 216 && Hash(bytes) == result.Checksum,
                "预览图校验失败。");
            var dir = Path.Combine(f.Safety,"media");
            StudioFolder.Plain(f.Safety); StudioFolder.Plain(dir);
            copy = ".bothead-local/media/" + id + ".jpg";
            var file = Path.Combine(f.Mine,copy);
            StudioFolder.Plain(file);
            if (!File.Exists(file)) Atomic(file,bytes,false);
            Require(StudioSync.Fingerprint(file) == result.Checksum, "本机已有不同的文件，未覆盖。");
        }
        return new { id, status = result.State, result.Info, result.Message, copy, job.Revision };
    }

    internal static async Task Accept(ResourceVault vault, StudioFolder f, Action<string?> status, CancellationToken ct)
    {
        if (!f.Media || !f.Broadcast || Quotas.Program("ffprobe.exe") == null) return;
        foreach (var file in Directory.EnumerateFiles(JobDir(f), "*.job").OrderByDescending(File.GetLastWriteTimeUtc).Take(40))
        {
            ct.ThrowIfCancellationRequested();
            var id = Path.GetFileNameWithoutExtension(file);
            if (!StudioFolder.ValidId(id) || File.Exists(Item(f,id,".started")) || File.Exists(Item(f,id,".result"))) continue;
            MediaJob job;
            try { job = StudioFolder.Read<MediaJob>(Item(f,id,".job"), 8192); } catch { continue; }
            if (job.Id != id || job.To != f.Member || !StudioFolder.ValidId(job.From) || Now-job.Created is < -10000 or > 90000 ||
                job.Action is not ("info" or "poster") || !Supported(job.File) ||
                !Regex.IsMatch(job.Revision, @"\A[a-f0-9]{40}\z") || !Regex.IsMatch(job.Blob, @"\A[a-f0-9]{40}\z")) continue;
            if (vault.Read().Folder != f) return;
            try { StudioFolder.Put(Item(f,id,".started"), new { at = Now }, false); }
            catch (IOException) { continue; }
            MediaReply reply;
            try
            {
                status(job.Action);
                using var repo = f.OpenGit();
                var tip = StudioSync.Tip(repo);
                var revision = repo.Lookup<Commit>(job.Revision);
                var entry = revision?.Tree[job.File];
                Require(tip != null && revision != null && repo.ObjectDatabase.CalculateHistoryDivergence(tip,revision).BehindBy == 0
                    && entry?.Mode == Mode.NonExecutableFile && entry.Target.Id.Sha == job.Blob &&
                    entry.Target is Blob blob && blob.Size is > 0 and <= Limit, "媒体版本不可用。");
                var media = (Blob)entry!.Target;
                var bytes = await Run(media, job.Action, ct);
                Require(vault.Read().Folder == f, "共享已关闭。");
                if (job.Action == "info")
                {
                    var root = JsonNode.Parse(bytes)!;
                    var stream = (root["streams"] as JsonArray)?.FirstOrDefault();
                    var len = root["format"].Str("duration");
                    decimal? seconds = decimal.TryParse(len, NumberStyles.Number, CultureInfo.InvariantCulture,out var t) ? t : null;
                    reply = new("done",Now, Info:new(Short(stream.Str("codec_name"), 28), stream?["width"]?.GetValue<int>(),
                        stream?["height"]?.GetValue<int>(),seconds,media.Size));
                }
                else
                {
                    Require(bytes.Length > 4 && bytes[0] == 255 && bytes[1] == 216, "没有读取到可用画面。");
                    Atomic(Item(f,id,".jpg"),bytes,false);
                    reply = new("done", Now, Checksum:Hash(bytes));
                }
            }
            catch { reply = new("failed",Now,"媒体不可读、超时或程序不可用。请检查格式和目标端工具。"); }
            finally { status(null); }
            StudioFolder.Put(Item(f,id,".result"), reply, false);
            return;
        }
    }

    static async Task<byte[]> Run(Blob blob, string action, CancellationToken ct)
    {
        bool info = action == "info";
        string[] common = ["-v","error","-max_alloc","134217728","-protocol_whitelist","pipe",
            "-format_whitelist","mov,mp4,m4a,3gp,3g2,mj2,matroska,webm,wav,mp3,png_pipe,jpeg_pipe","-threads","1"];
        string[] args = info ? [.. common, "-show_entries","stream=codec_name,width,height:format=duration","-of","json","-i","pipe:0"]
            : ["-nostdin",.. common, "-i","pipe:0","-map","0:v:0","-frames:v","1","-vf",
                "scale=640:360:force_original_aspect_ratio=decrease","-f","image2pipe","-c:v","mjpeg","-threads","1","pipe:1"];
        var exe = Quotas.Program(info ? "ffprobe.exe" : "ffmpeg.exe") ?? throw new FileNotFoundException();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(14));
        using var p = Clients.Child(exe, Path.GetDirectoryName(exe)!,args);
        try
        {
            try { p.PriorityClass = ProcessPriorityClass.BelowNormal; } catch { }
            var token = timeout.Token;
            var errors = p.StandardError.BaseStream.CopyToAsync(Stream.Null, token);
            var write = Pipe();
            async Task Pipe()
            {
                using var source = blob.GetContentStream();
                try { await source.CopyToAsync(p.StandardInput.BaseStream,token); }
                catch (IOException) { /* ffprobe may stop after just the header. */ }
                finally { p.StandardInput.Close(); }
            }
            using var data = new MemoryStream();
            byte[] block = new byte[8192];
            while (await p.StandardOutput.BaseStream.ReadAsync(block,token) is int read && read != 0)
            {
                Require(data.Length + read <= FrameLimit, "返回数据过大。");
                data.Write(block,0,read);
            }
            await Task.WhenAll(errors,write,p.WaitForExitAsync(token)).WaitAsync(token);
            Require(p.ExitCode == 0, "媒体处理失败。");
            return data.ToArray();
        }
        finally { try { if (!p.HasExited) p.Kill(true); } catch { } }
    }
}
