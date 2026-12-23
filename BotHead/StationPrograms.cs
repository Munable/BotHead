namespace BotHead;

// Only local fixed programs. Neither the network protocol nor the native AI
// tools accept command lines, environment variables, output paths or URLs.
internal static class StationPrograms
{
    static bool Installed(string path) => Path.IsPathFullyQualified(path) &&
        Path.GetPathRoot(path)?.Length == 3 && File.Exists(path) &&
        Path.GetExtension(path).Equals(".exe",StringComparison.OrdinalIgnoreCase);
    internal static string Suggest(string name)
    {
        if(Quotas.Program(name) is {} installed)return installed;
        if(name=="blender.exe")
        {
            string dir=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),"Blender Foundation");
            try
            {
                if(Directory.Exists(dir) && Directory.EnumerateDirectories(dir,"Blender *")
                    .OrderByDescending(d=>d,StringComparer.OrdinalIgnoreCase).Select(d=>Path.Combine(d,name)).FirstOrDefault(Installed) is {} path)return path;
            }
            catch(Exception ex) when(ex is IOException or UnauthorizedAccessException) { }
        }
        return "";
    }
    // Discover filenames only. Never start a candidate during discovery.
    static string PortableBlender()
    {
        var options=new EnumerationOptions{IgnoreInaccessible=true,
            AttributesToSkip=FileAttributes.ReparsePoint|FileAttributes.Hidden|FileAttributes.System};
        var roots=new List<string>{Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Programs"),
            Path.Combine(Clients.Profile,"Apps"),Path.Combine(Clients.Profile,"Tools")};
        string system=Path.GetPathRoot(Environment.SystemDirectory)!;
        try
        {
            roots.AddRange(Directory.EnumerateDirectories(system,"*",options).Take(128)
                .Select(x=>Path.Combine(x,"_Local")));
        }
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException) { }
        foreach(var dir in roots)
        {
            try
            {
                if(!Directory.Exists(dir) || File.GetAttributes(dir).HasFlag(FileAttributes.ReparsePoint))continue;
                foreach(string folder in Directory.EnumerateDirectories(dir,"Blender*",options).Take(32)
                    .OrderByDescending(x=>x,StringComparer.OrdinalIgnoreCase))
                {
                    var exe=Path.Combine(folder,"blender.exe");
                    if(Installed(exe) && !File.GetAttributes(exe).HasFlag(FileAttributes.ReparsePoint) &&
                        FileVersionInfo.GetVersionInfo(exe).ProductName=="Blender")return exe;
                }
            }
            catch(Exception ex) when(ex is IOException or UnauthorizedAccessException) { }
        }
        return "";
    }
    internal static StationPlan Suggestions(StationPlan current, MachineMeters meter)
    {
        var blender=Suggest("blender.exe");
        if(blender=="")blender=PortableBlender();
        bool rtx=blender!="" && meter.Fresh && meter.Gpu.Contains("RTX",StringComparison.OrdinalIgnoreCase)
            && meter.GpuClients!=null && meter.VideoFree!=null && meter.Load!=null;
        return new StationPlan{Revision=current.Revision,Directories=current.Directories,
            Blender=blender,RenderDevice=rtx?"OPTIX":"CPU",Ffmpeg=Suggest("ffmpeg.exe"),
            Ffprobe=Suggest("ffprobe.exe"),Fingerprint=true,ShareMeters=true};
    }
    // Automatic access is limited to known local programs. A mapped drive,
    // a junction, the download cache or a project-provided EXE cannot opt in.
    internal static StationPlan Automatic(StationPlan current,MachineMeters meter)
    {
        var p=Suggestions(current,meter);
        static string Local(string file)
        {
            try
            {
                if(!Installed(file) || new DriveInfo(Path.GetPathRoot(file)!).DriveType!=DriveType.Fixed ||
                    StudioFolder.Inside(file,Path.GetTempPath()) ||
                    StudioFolder.Inside(file,Path.Combine(Clients.Profile,"Downloads")))return "";
                StationFiles.Plain(file);
                if(StationFiles.Ci.Equals(Path.GetFileName(file),"blender.exe") &&
                    FileVersionInfo.GetVersionInfo(file).ProductName!="Blender")return "";
                return file;
            }
            catch(Exception e) when(e is IOException or UnauthorizedAccessException or InvalidOperationException
                or System.ComponentModel.Win32Exception or ArgumentException){return "";}
        }
        return p with {Blender=Local(p.Blender),Ffmpeg=Local(p.Ffmpeg),Ffprobe=Local(p.Ffprobe)};
    }
    internal static void Validate(StationPlan plan)
    {
        foreach (var (path,name) in new[]{(plan.Blender,"blender.exe"),(plan.Ffmpeg,"ffmpeg.exe"),(plan.Ffprobe,"ffprobe.exe")})
            Require(path == "" || Installed(path) && StationFiles.Ci.Equals(Path.GetFileName(path),name), "请在本机选择 "+name+"，或关闭这项能力。");
        Require(plan.RenderDevice is "CPU" or "OPTIX" or "CUDA","请选择 CPU、OptiX 或 CUDA。");
        Require(plan.Profiles.Length<=16 && plan.Profiles.Select(x=>x.Name).Distinct().Count()==plan.Profiles.Length,"最多保存 16 种不重名的本机操作。");
        foreach(var profile in plan.Profiles)
        {
            Require(StationFiles.ValidOperation(profile.Name) && profile.Name.StartsWith("custom.",StringComparison.Ordinal)
                && profile.Name.Length > 7 && Installed(profile.Program) && StationFiles.ValidExt(profile.Extension)
                && StationFiles.ValidExt(profile.Output) && profile.Lane is "cpu" or "gpu" or "exclusive",
                "请核对本机程序、操作名称、文件类型和资源。");
            Require(!Regex.IsMatch(Path.GetFileName(profile.Program),@"^(cmd|powershell|pwsh|wscript|cscript|mshta|rundll32|reg|bash|wsl|sh)\.exe$",RegexOptions.IgnoreCase),
                "请选择专用的文件处理程序。");
            Require(profile.Arguments.Length is >= 2 and <= 48 && profile.Arguments.All(x=>x.Length is > 0 and <= 512 && !x.Any(char.IsControl)) &&
                profile.Arguments.Count(a=>a=="{input}")==1 && profile.Arguments.Count(a=>a=="{output}")==1,
                "每行一个参数，{input} 和 {output} 各占一行且仅出现一次。");
        }
    }
    internal static StationTool[] Tools(StationPlan plan)
    {
        var tools = new List<StationTool>();
        if (plan.Fingerprint) tools.Add(new("file.sha256","cpu","file",".txt"));
        if (Installed(plan.Blender))
            tools.Add(new("blender.render",plan.RenderDevice=="CPU"?"cpu":"gpu",".blend",".png",plan.RenderDevice));
        if (Installed(plan.Ffmpeg))
        {
            tools.Add(new("ffmpeg.poster","cpu","media",".jpg"));
            tools.Add(new("ffmpeg.transcode","cpu","media",".mp4"));
        }
        if (Installed(plan.Ffprobe)) tools.Add(new("ffmpeg.info","cpu","media",".json"));
        foreach(var p in plan.Profiles.Where(x=>Installed(x.Program)))
            tools.Add(new(p.Name,p.Lane,p.Extension,p.Output));
        return tools.ToArray();
    }
    // Open only explicitly staged dependencies. Disable embedded startup
    // scripts, compositor file writes and implicit rendering to project paths.
    const string RenderScript = """
import bpy, os, sys
src, dest, first, last, device = sys.argv[sys.argv.index('--')+1:]
base = os.path.normcase(os.path.realpath(os.path.join(os.path.dirname(dest), "inputs")))
bpy.ops.wm.open_mainfile(filepath=src, load_ui=False, use_scripts=False)
brushes = bpy.utils.system_resource('DATAFILES', path='assets/brushes')
brushes = os.path.normcase(os.path.realpath(brushes)) if brushes else None
for raw in bpy.utils.blend_paths(absolute=True, packed=False):
    if not raw:
        continue
    p = os.path.normcase(os.path.realpath(bpy.path.abspath(raw)))
    # Blender saves its own brush library relative to the original project.
    # After transfer that old path can be dangling. Only match shipped brushes.
    brush = os.path.basename(p)
    if brushes and brush.startswith("essentials_brushes-") and brush.endswith(".blend") and os.path.isfile(os.path.join(brushes, brush)) and (os.path.dirname(p) == brushes or not os.path.exists(p)):
        continue
    if not p.startswith(base + os.sep) or not os.path.exists(p):
        raise RuntimeError("BOTHEAD_ASSET")
s = bpy.context.scene
s.render.use_compositing = False
s.render.use_sequencer = False
s.render.use_stamp = False
s.render.use_file_extension = True
s.render.image_settings.file_format = 'PNG'
s.render.image_settings.color_mode = 'RGBA'
s.render.use_multiview = False
s.render.threads_mode = 'FIXED'
s.render.threads = max(1, min(16, (os.cpu_count() or 2) - 1))
if s.render.engine != 'CYCLES':
    s.render.engine = 'CYCLES'
if device != 'CPU':
    prefs = bpy.context.preferences.addons['cycles'].preferences
    prefs.compute_device_type = device
    prefs.refresh_devices()
    for d in prefs.devices:
        d.use = d.type == device
    if not any(d.use for d in prefs.devices):
        raise RuntimeError("BOTHEAD_GPU")
    s.cycles.device = 'GPU'
else:
    s.cycles.device = 'CPU'
for f in range(int(first), int(last)+1):
    s.frame_set(f)
    s.render.filepath = os.path.join(dest, "frame-%06d.png" % f)
    if 'FINISHED' not in bpy.ops.render.render(write_still=True):
        raise RuntimeError("BOTHEAD_FRAME")
    print("BOTHEAD_FRAME_DONE", f, flush=True)
""";
    // The transcoder reports an output timestamp. It is neither a percent
    // complete nor a prediction of the time remaining.
    internal static string? TranscodePosition(string line)
    {
        const string prefix="out_time_us=";
        if(!line.StartsWith(prefix,StringComparison.Ordinal) ||
            !long.TryParse(line.AsSpan(prefix.Length),NumberStyles.None,CultureInfo.InvariantCulture,out var micros) ||
            micros<=0)return null;
        long seconds=micros/1_000_000;
        return $"已转码至 {seconds/3600:D2}:{seconds/60%60:D2}:{seconds%60:D2}";
    }
    internal static async Task<WorkFile[]> Execute(StationPlan plan, DirectWork work, string input, string output,
        Action<int,long> started, Action<int,string> progress, CancellationToken ct)
    {
        var tool = work.Tool!;
        var first = work.Packet.First;
        var file = Path.Combine(output,StationFiles.OutputName(tool,first));
        string inputPath = StationFiles.Within(input,work.Packet.Files[0].Name);
        string mediaFormat="mov,mp4,m4a,3gp,3g2,mj2,matroska,webm,avi,wav,mp3,png_pipe,jpeg_pipe,webp_pipe,flac,ogg";
        string[] read = ["-v","error","-protocol_whitelist","file","-format_whitelist",mediaFormat,
            "-threads","2","-i",inputPath];
        switch(tool.Name)
        {
            case "file.sha256":
                Atomic(file,Utf(await StationFiles.Sha(inputPath,ct)+"\n"),false);
                break;
            case "ffmpeg.poster":
                await Run(plan.Ffmpeg,["-nostdin","-n",..read,"-frames:v","1","-vf","scale=1280:720:force_original_aspect_ratio=decrease","-threads","2",file]);
                break;
            case "ffmpeg.transcode":
                await Run(plan.Ffmpeg,["-nostdin","-n","-nostats","-progress","pipe:1",..read,"-map","0:v:0","-map","0:a:0?","-vf","pad=ceil(iw/2)*2:ceil(ih/2)*2",
                    "-c:v","libx264","-preset","fast","-crf","20","-pix_fmt","yuv420p","-c:a","aac","-threads","4","-movflags","+faststart",file]);
                break;
            case "ffmpeg.info":
                await Run(plan.Ffprobe,[..read,"-show_entries","stream=codec_name,codec_type,width,height:format=duration,size","-of","json","-o",file]);
                break;
            case "blender.render":
                var script = Path.Combine(Path.GetDirectoryName(output)!,"render.py");
                Atomic(script,Utf(RenderScript),false);
                await Run(plan.Blender,["--background","--factory-startup","--disable-autoexec","--offline-mode",
                    "--python-exit-code","7","--python",script,"--",inputPath,output,
                    first.ToString(CultureInfo.InvariantCulture),work.Packet.Last.ToString(CultureInfo.InvariantCulture),plan.RenderDevice]);
                break;
            default:
                var p = plan.Profiles.Single(x=>x.Name==tool.Name);
                await Run(p.Program,p.Arguments.Select(arg=>arg switch
                {
                    "{input}" => inputPath, "{output}" => file, _ => arg
                }).ToArray());
                break;
        }
        var results = new List<WorkFile>();
        for(int i=first; i<=work.Packet.Last; i++)
        {
            string name = StationFiles.OutputName(tool,i);
            var info = StationFiles.Source(output,name);
            await Inspect(tool,info.FullName,ct);
            results.Add(new(name,info.Length,await StationFiles.Sha(info.FullName,ct)));
        }
        var files = results.ToArray();
        StationFiles.VerifyOutputs(work,files,tool);
        return files;

        async Task Run(string program,string[] args)
        {
            ct.ThrowIfCancellationRequested();
            using var process = Clients.Child(program,Path.GetDirectoryName(program)!,args);
            try
            {
                process.StandardInput.Close();
                started(process.Id,process.StartTime.ToUniversalTime().Ticks);
                try { process.PriorityClass=ProcessPriorityClass.BelowNormal; } catch { }
                string signal = "";
                async Task Drain(StreamReader stream)
                {
                    if(tool.Name=="ffmpeg.transcode" && stream==process.StandardOutput)
                    {
                        while(await stream.ReadLineAsync(ct) is {} update)
                            if(TranscodePosition(update) is {} note)progress(0,note);
                        return;
                    }
                    var buffer = new char[4096];
                    string tail="";
                    while(await stream.ReadAsync(buffer.AsMemory(),ct) is int n && n>0)
                    {
                        if(tool.Name!="blender.render") continue;
                        string line=tail+new string(buffer,0,n);
                        if(line.Contains("BOTHEAD_ASSET"))signal="场景有缺失或外部素材，请打包或指定相对素材。";
                        if(line.Contains("BOTHEAD_GPU"))signal="未找到所选渲染设备。";
                        foreach(Match m in Regex.Matches(line,@"BOTHEAD_FRAME_DONE (\d{1,6})\s"))
                        {
                            int frame=int.Parse(m.Groups[1].Value);
                            if(frame<first || frame>work.Packet.Last)continue;
                            int done=frame-first+1;
                            progress(done,$"已写出 {done} / {work.Total} 帧");
                        }
                        tail=line.Length>48 ? line[^48..] : line;
                    }
                }
                var stdout = Drain(process.StandardOutput);
                var stderr = Drain(process.StandardError);
                await Task.WhenAll(process.WaitForExitAsync(ct),stdout,stderr).WaitAsync(ct);
                Require(process.ExitCode==0,signal!="" ? signal : $"程序退出码 {process.ExitCode}。请检查输入、依赖和执行端的程序版本。");
            }
            finally
            {
                if (!process.HasExited)
                {
                    process.Kill(true);
                    await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(20));
                }
            }
        }
    }
    static async Task Inspect(StationTool tool,string path,CancellationToken ct)
    {
        if (tool.Name=="ffmpeg.info")
        {
            Require(new FileInfo(path).Length<=4*1024*1024 && JsonNode.Parse(await File.ReadAllBytesAsync(path,ct))?["streams"] is JsonArray { Count: > 0 },
                "媒体信息无有效流。");
            return;
        }
        if (tool.Name is not ("blender.render" or "ffmpeg.poster" or "ffmpeg.transcode")) return;
        using var file = File.OpenRead(path);
        byte[] header=new byte[12];
        await file.ReadExactlyAsync(header,ct);
        bool valid=tool.Name switch
        {
            "ffmpeg.poster"=>header[0]==255 && header[1]==216 && header[2]==255,
            "blender.render"=>header.AsSpan(0,8).SequenceEqual(new byte[]{137,80,78,71,13,10,26,10}),
            _=>Encoding.ASCII.GetString(header,4,4)=="ftyp"
        };
        Require(valid,"输出格式不符。");
    }
}
