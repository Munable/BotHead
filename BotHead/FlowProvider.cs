using ModelContextProtocol.Client;
namespace BotHead;

internal sealed record FlowBinding(string Project, string? ProjectUrl = null, long VerifiedAt = 0)
{
    internal bool Active => Guid.TryParse(Project,out _) && ProjectUrl != null && FlowProvider.ValidProject(ProjectUrl)
        && Now - VerifiedAt is >= 0 and < 86400000;
}

// A narrow client for hitjcl/google-flow-mcp. The raw website snapshot never
// reaches the caller. No generation, generic click, download or upload tools
// are forwarded. The user's browser profile is separate from everyday Chrome.
internal sealed class FlowProvider : IAsyncDisposable
{
    static string ToolsDir => Path.Combine(Home, "tools", "flow-1", "node_modules");
    static string Node => Path.Combine(ToolsDir, "node-win-x64", "bin", "node.exe");
    static string Entrypoint => Path.Combine(ToolsDir, "google-flow-browser-mcp", "dist", "src", "index.js");
    internal static bool Installed => File.Exists(Node) && File.Exists(Entrypoint);
    static readonly string[] Required = ["project_create","flow_start_login","flow_auth_status","flow_confirm_login",
        "flow_inspect_page","flow_open_project","flow_prepare_generation","mcp_health_check"];
    McpClient? client;
    readonly string profile;
    internal FlowProvider(ResourceVault v)
    {
        Require(!v.Practice,"练习模式不会连接浏览器。");
        profile = Path.Combine(v.StateDir,"flow");
    }
    internal static bool ValidProject(string raw) => Regex.IsMatch(raw,
        @"\Ahttps://labs\.google/fx/tools/flow/project/[A-Za-z0-9_-]{8,96}/?\z", RegexOptions.CultureInvariant);
    public async ValueTask DisposeAsync()
    {
        if (client != null)
        {
            try { await client.DisposeAsync(); } catch { }
            client = null;
        }
    }
    async Task<JsonNode> Use(string method, Dictionary<string,object?>? args = null, int seconds = 45)
    {
        Require(Installed && Required.Contains(method), "需要先安装 Flow 连接组件。");
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(seconds));
        try
        {
            if (client == null)
            {
                Directory.CreateDirectory(profile);
                var env = new Dictionary<string,string?>();
                foreach (var k in new[]{"PATH","SystemRoot","USERPROFILE","LOCALAPPDATA","APPDATA","ProgramFiles","ProgramFiles(x86)","TEMP","TMP","COMSPEC","PATHEXT"})
                    if (Environment.GetEnvironmentVariable(k) is string val) env[k]=val;
                env["FLOW_DATA_DIR"] = profile;
                env["FLOW_FFPROBE_EXECUTABLE"] = Quotas.Program("ffprobe.exe") ?? "ffprobe";
                var transport = new StdioClientTransport(new StdioClientTransportOptions {
                    Name = "Local Flow", Command = Node, Arguments = [Entrypoint], WorkingDirectory = profile,
                    InheritEnvironmentVariables = false, EnvironmentVariables = env, ShutdownTimeout = TimeSpan.FromSeconds(2)
                });
                client = await McpClient.CreateAsync(transport, cancellationToken:cts.Token);
                var tools = await client.ListToolsAsync(cancellationToken:cts.Token);
                Require(Required.All(k => tools.Any(x => x.Name == k)),"组件版本不兼容，未连接浏览器。");
            }
            var reply = await client.CallToolAsync(method, args ?? new(), cancellationToken:cts.Token);
            if (reply.IsError == true || reply.StructuredContent == null) throw new InvalidDataException();
            return JsonSerializer.SerializeToNode(reply.StructuredContent,Json) ?? throw new InvalidDataException();
        }
        catch
        {
            await DisposeAsync();
            throw new InvalidOperationException("连接未完成，请检查专用浏览器、项目链接或组件版本。没有点击生成。");
        }
    }
    internal async Task<string> Health()
    {
        var x = await Use("mcp_health_check", seconds:12);
        Require(x["browserExecutable"].Flag("exists") && x["database"].Str("integrity") == "ok",
            "请检查 Chrome、Edge 或本地存储。");
        return x["ffprobe"].Flag("available") ? "浏览器、数据库、媒体工具已就绪" : "浏览器与数据库就绪，未发现 ffprobe";
    }
    internal async Task<FlowBinding> StartLogin()
    {
        var project = await Use("project_create",new() { ["title"]="BotHead" });
        Require(Guid.TryParse(project.Str("id"), out _), "未收到项目标识。");
        var session = await Use("flow_start_login",new(){ ["projectId"]=project.Str("id") });
        Require(session.Str("status")=="awaiting_user_fresh_sign_in","没有启动登录窗口。");
        return new(project.Str("id"));
    }
    internal async Task<FlowBinding> Confirm(FlowBinding info, string url)
    {
        Require(ValidProject(url),"请使用 labs.google 的 Flow 项目链接，不要附加查询参数。");
        await Use("flow_confirm_login",new()
        {
            ["projectId"]=info.Project, ["userConfirmedFreshSignIn"]=true,
            ["membershipConfirmed"]=true, ["creditsAvailableConfirmed"]=true
        },65);
        await Use("flow_open_project",new(){ ["projectId"]=info.Project, ["projectUrl"]=url },65);
        return info with { ProjectUrl=url, VerifiedAt=Now };
    }
    internal async Task<object> Draft(ResourceVault v, string route, string kind,string brief,string request)
    {
        var b = v.Read();
        Require(ResourceSlots.Resolve(b,route).Key=="flow" && b.Flow?.Active==true && kind is "image" or "video",
            "请先在本机连接并确认 Flow 项目。");
        Require(Regex.IsMatch(request,@"\A[A-Za-z0-9_-]{8,64}\z"),"请检查请求编号。");
        brief = ResourceBook.Clean(brief,2048);
        var info = b.Flow!;
        var rule = b.Rule(b.Find("flow")!);
        Require(!rule.Busy && rule.Left != 0 && b.Observed.GetValueOrDefault("flow")?.Depleted != true,
            "该资源当前忙碌或额度不足。");
        var open = await Use("flow_open_project",new(){ ["projectId"]=info.Project, ["projectUrl"]=info.ProjectUrl },60);
        var page = await Use("flow_inspect_page");
        var controls = page["textboxes"] as JsonArray;
        Require(page.Str("url").TrimEnd('/') == info.ProjectUrl!.TrimEnd('/') && controls?.Count == 1 &&
            controls[0].Flag("multiline"), "网页布局变化或有多个输入框，请在专用窗口核对。");
        var fresh = v.Read();
        Require(ResourceSlots.Resolve(fresh,route).Key=="flow" && fresh.Flow == info,"授权已变化，停止填写。");
        int index = BitConverter.ToInt32(SHA256.HashData(Utf(request)),0) & 0x7fffffff;
        var output = await Use("flow_prepare_generation",new()
        {
            ["projectId"]=info.Project, ["operation"]=kind, ["shotIndex"]=index, ["version"]=1,
            ["prompt"]=brief, ["textboxIndex"]=0
        });
        return new { status=output.Flag("reused")?"previous_request":"draft", generated=false,
            message="仅准备草稿。请在浏览器核对内容、模式和积分。没有提交生成。" };
    }
}
