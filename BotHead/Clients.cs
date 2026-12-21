using Windows.Management.Deployment;

namespace BotHead;

internal static class Clients
{
    public static readonly string Profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
    public static readonly string CodexHome = Environment.GetEnvironmentVariable("CODEX_HOME") ?? Path.Combine(Profile, ".codex");
    static readonly string AppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
    static string? PathExe(string name)
    {
        foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';'))
        {
            if (!Path.IsPathFullyQualified(dir))
                continue;
            var p = Path.Combine(dir, name);
            if (File.Exists(p))
                return p;
        }
        return null;
    }
    static volatile string? cached;
    public static void RefreshInstall() => cached = null;
    static string? Bundled()
    {
        if (cached != null && File.Exists(cached))
            return cached;
        try
        {
            var pack = new PackageManager().FindPackagesForUser("", "OpenAI.Codex_2p2nqsd0c76g0").FirstOrDefault();
            if (pack != null)
            {
                var p = Path.Combine(pack.InstalledLocation.Path, "app", "resources", "codex.exe");
                if (File.Exists(p))
                    return cached = p;
            }
        }
        catch { }
        foreach (var p in Process.GetProcessesByName("codex"))
        {
            using (p)
                try
                {
                    var path = p.MainModule?.FileName;
                    if (path != null && path.Contains(@"\WindowsApps\OpenAI.Codex_", StringComparison.OrdinalIgnoreCase) && path.EndsWith(@"\app\resources\codex.exe", StringComparison.OrdinalIgnoreCase))
                        return cached = path;
                }
                catch { }
        }
        return null;
    }
    public static string? Codex => Bundled() ?? PathExe("codex.exe");
    public static string? Agy => new[] { Path.Combine(AppData, "agy", "bin", "agy.exe"), PathExe("agy.exe") }.FirstOrDefault(File.Exists);
    public static string? Antigravity => new[] { Path.Combine(AppData, "Programs", "antigravity", "Antigravity.exe"), Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Antigravity", "Antigravity.exe") }.FirstOrDefault(File.Exists);
    public static string? AppPath(string client)
    {
        if (client == "antigravity")
            return Antigravity;
        if (client != "codex")
            return null;
        var cli = Bundled();
        if (cli == null)
            return null;
        var dir = Path.GetDirectoryName(Path.GetDirectoryName(cli));
        if (dir == null)
            return null;
        return new[] { Path.Combine(dir, "ChatGPT.exe"), Path.Combine(dir, "Codex.exe") }.FirstOrDefault(File.Exists);
    }
    public static Process? AppProcess(string client, bool includeHidden = false)
    {
        var app = AppPath(client);
        if (app == null)
            return null;
        Process? target = null;
        foreach (var p in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(app)))
        {
            try
            {
                if (target == null && (includeHidden || p.MainWindowHandle != 0) && string.Equals(p.MainModule?.FileName, app, StringComparison.OrdinalIgnoreCase))
                {
                    target = p;
                    continue;
                }
            }
            catch { }
            p.Dispose();
        }
        return target;
    }
    public static bool IsOpen(string client)
    {
        using var p = AppProcess(client);
        return p != null;
    }
    public static bool Running(string client)
    {
        using var p = AppProcess(client, true);
        return p != null;
    }
    public static void Open(string client, string id = "", string path = "")
    {
        if (client == "codex")
        {
            Require(id == "" || Guid.TryParse(id, out _), "无效的 Codex 线程编号");
            var url = id != "" ? "codex://threads/" + id : path == "" ? "codex://threads/new" : "codex://new?path=" + Uri.EscapeDataString(path);
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true })?.Dispose();
        }
        else if (client == "antigravity")
        {
            var start = new ProcessStartInfo(Antigravity ?? throw new InvalidOperationException("未安装 Antigravity 桌面版")) { UseShellExecute = false };
            start.ArgumentList.Add("--force-renderer-accessibility");
            if (path != "")
                start.WorkingDirectory = path;
            Process.Start(start)?.Dispose();
        }
        else
            throw new InvalidOperationException("未知客户端");
    }
    public static Process Child(string file, string cwd, params string[] args)
    {
        var start = new ProcessStartInfo(file)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = cwd,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = true,
            StandardInputEncoding = new UTF8Encoding(false),
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };
        foreach (var arg in args)
            start.ArgumentList.Add(arg);
        // A new local client must not inherit the caller's thread identity.
        foreach (var k in start.Environment.Keys.Where(k => k.StartsWith("CODEX_", StringComparison.OrdinalIgnoreCase) &&
            !k.Equals("CODEX_HOME", StringComparison.OrdinalIgnoreCase)).ToArray())
            start.Environment.Remove(k);
        return Process.Start(start) ?? throw new IOException("无法启动客户端");
    }
    public static async Task<string> Run(string file, string cwd, string[] args, int timeout = 20)
    {
        using var p = Child(file, cwd, args);
        p.StandardInput.Close();
        var output = p.StandardOutput.ReadToEndAsync();
        var error = p.StandardError.ReadToEndAsync();
        try
        {
            await p.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(timeout));
        }
        catch { if (!p.HasExited) p.Kill(); throw; }
        Require(p.ExitCode == 0, "客户端命令失败 · " + Short(await error, 240));
        return (await output).Trim();
    }
}
internal sealed class CodexRpc : IDisposable
{
    readonly Process proc;
    readonly SemaphoreSlim write = new(1, 1);
    readonly ConcurrentDictionary<int, TaskCompletionSource<JsonObject>> calls = new();
    int serial;
    public volatile bool Closed;
    public event Action<string, JsonObject>? Notification;
    public event Action<JsonNode, string, JsonObject>? Request;
    public event Action? Lost;
    public readonly string PathExe;
    public CodexRpc(string cwd)
    {
        PathExe = Clients.Codex ?? throw new InvalidOperationException("缺少 Codex，请先安装并登录桌面应用");
        // Release our writer immediately after unsubscribe so the native desktop can continue.
        proc = Clients.Child(PathExe, cwd, "-c", "thread_unload_delay_secs=0", "app-server", "--stdio");
        proc.ErrorDataReceived += (_, _) => { };
        proc.BeginErrorReadLine();
        _ = Task.Run(ReadLoop);
    }
    async Task ReadLoop()
    {
        try
        {
            while (await proc.StandardOutput.ReadLineAsync() is string line)
            {
                JsonObject msg;
                try
                {
                    msg = JsonNode.Parse(line, documentOptions: new()
                    {
                        MaxDepth = 128
                    })!.AsObject();
                }
                catch { continue; }
                if (msg["method"] != null)
                {
                    try
                    {
                        var method = msg.Str("method");
                        var args = msg["params"]?.AsObject() ?? new();
                        if (msg["id"] != null)
                            Request?.Invoke(msg["id"]!, method, args);
                        else
                            Notification?.Invoke(method, args);
                    }
                    catch (Exception) { }
                }
                else if (msg["id"] is JsonValue id && id.TryGetValue<int>(out int i) && calls.TryRemove(i, out var reply))
                {
                    if (msg["error"] != null)
                        reply.TrySetException(new IOException(Short(msg["error"].Str("message"), 500)));
                    else
                        reply.TrySetResult(msg["result"] as JsonObject ?? new());
                }
            }
        }
        catch (IOException) { }
        finally
        {
            Closed = true;
            foreach (var call in calls.Values)
                call.TrySetException(new IOException("Codex App Server 已断开"));
            Lost?.Invoke();
        }
    }
    async Task Send(object payload)
    {
        await write.WaitAsync();
        try
        {
            Require(!Closed, "Codex 已断开");
            await proc.StandardInput.WriteLineAsync(JsonSerializer.Serialize(payload, Json));
            await proc.StandardInput.FlushAsync();
        }
        finally { write.Release(); }
    }
    public async Task<JsonObject> Call(string method, object? args = null, int seconds = 45)
    {
        int id = Interlocked.Increment(ref serial);
        var reply = new TaskCompletionSource<JsonObject>(TaskCreationOptions.RunContinuationsAsynchronously);
        calls[id] = reply;
        try
        {
            if (method == "config/mcpServer/reload")
                await Send(new
                {
                    id,
                    method
                });
            else
                await Send(new
                {
                    id,
                    method,
                    @params = args ?? new
                    {
                    }
                });
            return await reply.Task.WaitAsync(TimeSpan.FromSeconds(seconds));
        }
        finally { calls.TryRemove(id, out _); }
    }
    public Task Decline(JsonNode id, string reason) => Send(new { id, error = new { code = -32001, message = reason } });
    public async Task<string> Start()
    {
        var init = await Call("initialize", new
        {
            clientInfo = new
            {
                name = "bothead",
                title = "BotHead",
                version = Util.Version
            },
            capabilities = new
            {
                experimentalApi = true
            }
        });
        await Send(new
        {
            method = "initialized"
        });
        return init.Str("userAgent").Split('(')[0].Trim();
    }
    public void Dispose()
    {
        try
        {
            proc.StandardInput.Close();
        }
        catch { }
    }
}
