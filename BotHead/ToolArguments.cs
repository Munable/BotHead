namespace BotHead;

// Build the accepted shapes from the same schema exported to the native client.
// In particular a misspelled restriction must not silently switch to defaults.
internal static class ToolArguments
{
    sealed record Field(string Type, string[]? Choices, int Min, int Max)
    {
        internal bool Allows(JsonNode? value) => Type switch
        {
            "boolean" => value?.GetValueKind() is JsonValueKind.True or JsonValueKind.False,
            "string" => value?.GetValueKind() == JsonValueKind.String &&
                (Choices == null || Choices.Contains(value.GetValue<string>())),
            "number" => value is JsonValue d && d.TryGetValue<decimal>(out var amount) && amount>=0 && amount<=1000000000,
            "integer" => value is JsonValue v && v.TryGetValue<int>(out var n) && n >= Min && n <= Max,
            "array" => value is JsonArray a && a.All(x => x?.GetValueKind() == JsonValueKind.String),
            _ => false
        };
    }
    sealed record Shape(string[] Required, Dictionary<string, Field> Fields);
    static readonly Dictionary<string, Shape> known = Bridge.Tools().ToDictionary(t => t.Str("name"), t =>
    {
        var schema = t["inputSchema"]!.AsObject();
        var fields = schema["properties"]!.AsObject().ToDictionary(p => p.Key, p =>
            new Field(p.Value.Str("type"), p.Value?["enum"]?.As<string[]>(),
                p.Value.Num("minimum", int.MinValue), p.Value.Num("maximum", int.MaxValue)));
        return new Shape(schema["required"].As<string[]>(), fields);
    });

    internal static void Validate(string name, JsonObject args)
    {
        if(ConnectionTool.Handles(name)){ConnectionTool.ValidateRequest(name,args);return;}
        if (!known.TryGetValue(name, out var schema))
            throw new InvalidOperationException("未找到工具");
        if (name is "bothead_dispatch" or "bothead_followup" or "task_submit" or "task_cancel")
            Require(args["execute"]?.GetValueKind() == JsonValueKind.True, "只在用户明确要求执行时设置参数 execute=true");
        foreach (string key in schema.Required)
            Require(args[key] != null, "缺少必要参数 " + key + "，本次请求未执行");
        foreach (var field in args)
        {
            if (!schema.Fields.TryGetValue(field.Key, out var rule))
            {
                string hint = name == "bothead_followup" ? "追加只沿用原项目、客户端、模式和原线程。" : "";
                throw new InvalidOperationException("含工具未声明的参数，请核对工具定义。" + hint + "本次请求未执行");
            }
            Require(rule.Allows(field.Value), "参数 " + field.Key + " 的类型或取值不正确，本次请求未执行");
        }
        if (name=="task_status")
            Require(args.Count==1 && (StationFiles.ValidId(args.Str("id")) || StationFiles.ValidRequest(args.Str("requestId"))),
                "查询只传有效的任务 id 或原 requestId。");
        if (name=="task_submit")
            Require(StationFiles.ValidRequest(args.Str("requestId")),"参数 requestId 需要 8–96 位英文、数字或 ._-。");
        if (name=="task_cancel")
            Require(StationFiles.ValidId(args.Str("id")),"请提供有效的任务 id。");
        if (name == "bothead_status")
            MatchSpec.Parse(args);
        if (name == "bothead_result")
            AnswerPages.Start(args);
    }

    // A desktop app can keep the previous local process running during an
    // upgrade. A valid basic status or job receipt does not prove the extra
    // read-only check was honored.
    internal static void CheckReply(string name, JsonObject args, JsonObject value)
    {
        if(name is "task_submit" or "task_status" or "task_cancel")
            Require(StationFiles.ValidId(value.Str("id")) && value.Str("state")!="" &&
                (args["id"]==null || value.Str("id")==args.Str("id")) &&
                (args["requestId"]==null || value.Str("requestId")==args.Str("requestId")),
                "任务回执与请求不符。请用原 requestId 或 id 核对，勿重复提交。");
        const string help = "，请核对本机看板和 MCP 入口版本并重连。未改动任务";
        if (name == "bothead_status" && MatchSpec.Parse(args) != null)
            Require(value["selection"] is JsonObject match && match["targets"] is JsonArray &&
                match["criteria"] is JsonObject, "看板未返回项目与电脑预检" + help);
        if (name == "bothead_result")
            AnswerPages.Check(args, value);
        if (name != "bothead_job")
            return;
        if (args.Flag("verifyNative"))
            Require(value["nativeCheck"] is JsonObject, "看板未返回原生回合核对结果" + help);
        if (args.Flag("verifyFiles"))
            Require(value["fileCheck"] is JsonObject, "看板未返回参考文件核对结果" + help);
    }
}
