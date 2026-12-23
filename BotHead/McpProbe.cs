namespace BotHead;

// A local round trip through this exact executable. This is neither a native
// application turn nor proof that a particular conversation may call a tool.
internal sealed record McpCheck(bool Ok, string Stage, string Message, long At)
{
    public string Label => $"{Clock(At)}    {Message}";
}

internal static class McpProbe
{
    static readonly SemaphoreSlim single = new(1, 1);
    const string protocol = "2025-03-26";
    public static async Task<McpCheck> Check(string client)
    {
        if (!single.Wait(0))
            return new(false, "busy", "另一次工具自检还在进行", Now);
        try
        {
            var item = await Integration.Check(client);
            if (item.State != "current" || !string.Equals(item.Command, Exe, StringComparison.OrdinalIgnoreCase))
                return new(false, "registration", item.Message + "，未启动入口", Now);
            // Never execute a command obtained from the native config.
            return await Inspect(() => Clients.Child(Exe, Home, item.Full ? "--mcp-full" : "--mcp"), item.Full);
        }
        finally { single.Release(); }
    }

    internal static bool SameTools(JsonArray listed, bool full=false)
    {
        var expected = full ? Station.Tools() : CompactMcp.Tools();
        return expected.Length == listed.Count && expected.All(tool => listed.Any(remote =>
            tool.Str("name") == remote.Str("name") &&
            JsonNode.DeepEquals(tool["annotations"], remote?["annotations"]) &&
            JsonNode.DeepEquals(tool["inputSchema"], remote?["inputSchema"])));
    }
    internal static bool IsLocal(JsonNode? value) =>
        value?["local"].Str("machineName") == Machine &&
        value?["local"].Str("build") == Util.Version &&
        value?["local"]?["observedAt"]?.GetValue<long>() > 0 &&
        value?["targets"] is JsonArray;

    internal static async Task<McpCheck> Inspect(Func<Process> start, bool full=false)
    {
        string step = "启动入口";
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(16));
        var token = timeout.Token;
        try
        {
            using var child = start();
            try
            {
                var errors = child.StandardError.BaseStream.CopyToAsync(Stream.Null, token);
                async Task<JsonObject> Request(int id, string op, object args)
                {
                    var line = JsonSerializer.Serialize(new
                    {
                        jsonrpc = "2.0",
                        id,
                        method = op,
                        @params = args
                    }, Json);
                    await child.StandardInput.WriteLineAsync(line.AsMemory(), token);
                    await child.StandardInput.FlushAsync(token);
                    var reply = JsonNode.Parse(await child.StandardOutput.ReadLineAsync(token) ?? "{}")?.AsObject();
                    Require(reply.Str("jsonrpc") == "2.0" && reply?["id"]?.GetValue<int>() == id &&
                        reply["error"] == null && reply["result"] is JsonObject, "自检响应异常");
                    return reply!["result"]!.AsObject();
                }
                step = "核对入口版本";
                var hello = await Request(1, "initialize", new
                {
                    protocolVersion = protocol,
                    capabilities = new
                    {
                    },
                    clientInfo = new
                    {
                        name = "BotHeadCheck",
                        version = Util.Version
                    }
                });
                Require(hello.Str("protocolVersion") == protocol && hello["serverInfo"].Str("name") == "bothead" &&
                    hello["serverInfo"].Str("version") == Util.Version, "入口版本不相符");
                var notification = JsonSerializer.Serialize(new
                {
                    jsonrpc = "2.0",
                    method = "notifications/initialized",
                    @params = new
                    {
                    }
                }, Json);
                await child.StandardInput.WriteLineAsync(notification.AsMemory(), token);
                step = "核对工具清单";
                var list = await Request(2, "tools/list", new
                {
                });
                var tools = list["tools"]!.AsArray();
                Require(SameTools(tools,full), "工具清单不完整");
                step = "查询本机状态";
                var result = await Request(3, "tools/call", new
                {
                    name = "task_targets",
                    arguments = full ? (object)new { } : new { detail=true }
                });
                var answer = result["content"]?[0];
                Require(!result.Flag("isError") && answer.Str("type") == "text" && IsLocal(JsonNode.Parse(answer.Str("text"))),
                    "状态响应未核实");
                step = "关闭自检入口";
                child.StandardInput.Close();
                await child.WaitForExitAsync(token);
                await errors;
                Require(child.ExitCode == 0, "入口退出异常");
                return new(true, "complete", $"入口 {Util.Version} 已响应，{tools.Count} 项工具与本机状态已核对", Now);
            }
            finally
            {
                // Only our one-shot --mcp child belongs to this check.
                if (!child.HasExited)
                {
                    try
                    {
                        child.Kill();
                        await child.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(3));
                    }
                    catch (InvalidOperationException) { }
                }
            }
        }
        catch (Exception ex)
        {
            return new(false, step, step + (ex is OperationCanceledException ? "超时" : "失败") + "，请核对程序位置和运行版本", Now);
        }
    }
}
