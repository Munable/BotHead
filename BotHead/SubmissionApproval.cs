namespace BotHead;

// User-initiated only. The workflow flag belongs to BotHead. This optional
// Codex preference is deliberately scoped to one distinct native MCP tool.
internal static class SubmissionApproval
{
    const string Key="mcp_servers.bothead.tools.task_submit.approval_mode";
    internal sealed record Setting(string File,string Version,bool Allowed);

    internal static Setting Read(JsonObject result,string exe)
    {
        const string message="请先在当前 Windows 用户的 Codex 中连接本版 BotHead 主机。";
        var user=result["layers"]?.AsArray().SingleOrDefault(x=>x?["name"].Str("type")=="user");
        var file=user?["name"].Str("file")??"";
        var home=Environment.GetEnvironmentVariable("CODEX_HOME");
        if(string.IsNullOrWhiteSpace(home))home=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),".codex");
        bool Matches(JsonNode? server)=>server!=null && server.Flag("enabled",true) &&
            string.Equals(server.Str("command"),exe,StringComparison.OrdinalIgnoreCase) &&
            server["args"] is JsonArray {Count:1} args && args[0]?.GetValue<string>()=="--mcp";
        var saved=user?["config"]?["mcp_servers"]?["bothead"];
        var active=result["config"]?["mcp_servers"]?["bothead"];
        Require(user.Str("version")!="" && string.Equals(file,Path.Combine(Path.GetFullPath(home),"config.toml"),
            StringComparison.OrdinalIgnoreCase) && Matches(saved) && Matches(active),message);
        var mode=saved?["tools"]?["task_submit"].Str("approval_mode")??"";
        Require(mode is "" or "approve" && (active?["tools"]?["task_submit"].Str("approval_mode")??"")==mode &&
            (mode=="approve" || saved?["default_tools_approval_mode"]==null),
            "已有自定义审批设置，请在 Codex 管理，BotHead 不会覆盖。");
        return new(file,user.Str("version"),mode=="approve");
    }

    internal static async Task<bool?> Change(CodexRpc rpc,string exe,Func<bool,bool> confirm)
    {
        await rpc.Start();
        async Task<Setting> Current()=>Read(await rpc.Call("config/read",new{includeLayers=true},10),exe);
        var previous=await Current();
        bool allow=!previous.Allowed;
        if(!confirm(allow))return null;
        Require(await Current()==previous,"Codex 配置已更新，请重新核对。");
        // Version guard also protects against a registration change in another
        // window. Null removes the override, restoring normal Codex behavior.
        var args=Obj(new{keyPath=Key,filePath=previous.File,expectedVersion=previous.Version,mergeStrategy="replace"});
        args["value"]=allow?"approve":null;
        var response=await rpc.Call("config/value/write",args,10);
        Require(response.Str("status")=="ok" && (await Current()).Allowed==allow,
            "未能确认新设置，请在 Codex 核对程序任务审批。");
        return allow;
    }
}
