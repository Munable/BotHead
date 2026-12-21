namespace BotHead;

internal record Registration(string State, string Message, string Command = "")
{
    public bool CanRegister => State is "missing" or "moved" or "current";
}
internal static class Integration
{
    static readonly SemaphoreSlim writing = new(1, 1);
    static string? Cli(string name) => name switch { "codex" => Clients.Codex, "antigravity" => Clients.Agy, _ => null };
    static Registration Classify(string command, bool argumentsMatch, bool enabled)
    {
        command = command.Trim().Trim('"');
        if (!argumentsMatch || !Path.GetFileName(command).Equals("BotHead.exe", StringComparison.OrdinalIgnoreCase))
            return new("conflict", "已有其他同名工具，未修改");
        if (!enabled)
            return new("disabled", "入口在原生应用中已停用");
        return string.Equals(command, Exe, StringComparison.OrdinalIgnoreCase)
            ? new("current", "已关联当前版本", command)
            : new("moved", "入口仍指向其他版本", command);
    }
    static string Server(bool resources) => resources ? "bothead-resources" : "bothead";
    static string Switch(bool resources) => resources ? "--resource-mcp" : "--mcp";
    internal static Registration Parse(string name, string response, bool resources = false)
    {
        if (name == "codex")
        {
            var value = JsonNode.Parse(response);
            var transport = value?["transport"];
            if (value.Str("name") != Server(resources) || transport.Str("type") != "stdio")
                return new("conflict", "已有其他同名工具，未修改");
            var args = transport?["args"] as JsonArray;
            return Classify(transport.Str("command"), args?.Count == 1 && args[0]?.GetValue<string>() == Switch(resources), value.Flag("enabled", true));
        }
        if (name != "antigravity")
            throw new InvalidOperationException("未知的原生客户端");
        var line = response.Split('\n').Select(s => s.Trim()).SingleOrDefault(s => Regex.IsMatch(s, "^" + Server(resources) + @"\s"));
        if (line == null)
            return new("missing", "尚未关联");
        var m = Regex.Match(line, "^" + Server(resources) + @"\s+stdio\s+(enabled|disabled)\s+(.+?)\s+" + Switch(resources) + @"\s*$", RegexOptions.IgnoreCase);
        if (!m.Success)
            return new("conflict", "已有同名工具，未修改");
        return Classify(m.Groups[2].Value, true, m.Groups[1].Value.Equals("enabled", StringComparison.OrdinalIgnoreCase));
    }
    public static async Task<Registration> Check(string name, bool resources = false)
    {
        var cli = Cli(name);
        if (cli == null)
            return new("unavailable", "未找到命令行客户端");
        try
        {
            using var proc = Clients.Child(cli, Directory.Exists(Home) ? Home : AppContext.BaseDirectory,
                name == "codex" ? ["mcp", "get", Server(resources), "--json"] : ["mcp", "list"]);
            proc.StandardInput.Close();
            var output = proc.StandardOutput.ReadToEndAsync();
            var error = proc.StandardError.ReadToEndAsync();
            try
            {
                await proc.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(15));
            }
            catch (TimeoutException) { if (!proc.HasExited) proc.Kill(); return new("unknown", "入口核对超时"); }
            var text = await output;
            var err = await error;
            if (proc.ExitCode != 0)
            {
                if (name == "codex" && err.Contains("No MCP server named '" + Server(resources) + "' found", StringComparison.OrdinalIgnoreCase))
                    return new("missing", "尚未关联");
                return new("unknown", "无法核对原生配置，请在客户端检查");
            }
            return Parse(name, text, resources);
        }
        catch { return new("unknown", "读取配置失败，保留原有设置"); }
    }
    public static async Task Register(string name, bool resources = false)
    {
        await writing.WaitAsync();
        try
        {
            string cli = Cli(name) ?? throw new InvalidOperationException("未找到对应客户端");
            var previous = await Check(name, resources);
            Require(previous.CanRegister, previous.Message);
            if (previous.State != "current")
                await Clients.Run(cli, Home, ["mcp", "add", Server(resources), "--", Exe, Switch(resources)]);
            var now = await Check(name, resources);
            Require(now.State == "current", "原生应用未确认新的 BotHead 入口 · " + now.Message);
        }
        finally { writing.Release(); }
    }
}
