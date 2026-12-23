namespace BotHead;

// One entry in the native dialogue. The desktop never requests an API key,
// reads browser profiles or turns an imported descriptor into a command.
internal static partial class ConnectionTool
{
    internal const string Name="resource_connect";
    internal const string ReadName="resource_check";
    const string VerifyGuide="核对用 resource_check once。用户明确添加时用 resource_connect add 授权工作流，只记用法用 remember。";
    internal const string Guide="工作流复用只读 resource_check list → once，canUse=true 时按原用途使用现有额度，无需再问或重存。仅用户要求添加才 inspect 后 resource_connect add，只记用法用 remember。多项合并 items。不换号、不额外付费、不扩大共享范围。";
    static readonly string[] ReadActions=["list","inspect","once","template"];
    static readonly string[] WriteActions=["add","remember","pause","resume","forget","switch_account"];
    internal static bool Handles(string name)=>name is Name or ReadName;
    static JsonObject Field(string hint,int max=64)=>Obj(new{type="string",maxLength=max,description=hint});
    internal static JsonObject Schema(bool readOnly=false)
    {
        var props=new JsonObject{
            ["action"]=Obj(new{type="string",@enum=readOnly?ReadActions:WriteActions,description=readOnly?
                "list 列出已记住用法，inspect 获取验证方式，once 核对一次，template 只导出用法。":
                "仅用户要求添加时 add，允许工作流按用途使用现有额度。remember 只保存读数和用法，不新增授权。switch_account 换号清除授权。pause 停用，resume 恢复原范围，forget 移除。"}),
            ["id"]=Field("flow、colab、drive 或社区说明 id。list 不需要。"),
            ["check"]=Field("检查前从 resource_check 的 list 或 inspect 获取，提交结果时原样带回，过期后重新核对。"),
            ["account"]=Field("仅在实际核实后传服务显示的当前 Google 邮箱。本机仅保存匿名比对值。不要传密码、Cookie、授权码或令牌。",254),
            ["matches"]=Obj(new{type="integer",minimum=0,maximum=50,description="符合用户条件的账号数量。多个符合时先请用户选，禁止选第一个。"}),
            ["plan"]=Field("实际显示的会员级别，Flow Ultra 传 Ultra。",24),
            ["amount"]=Obj(new{type="number",minimum=0,maximum=1000000000,description="实际读到的剩余值。不要把上限或未知当作余额。"}),
            ["status"]=Obj(new{type="string",@enum=new[]{"ok","login","missing","ambiguous","unreadable"},description="回传已核实结果用 ok。无法核实则说明原因。"}),
            ["via"]=Obj(new{type="string",@enum=new[]{"cli","mcp","browser"},description="仅多入口时选择本次核实方式。"}),
            ["need"]=Obj(new{type="string",@enum=new[]{"balance","profile","availability","version"},description="按实际要查询的内容选入口。"}),
            ["recipe"]=Field("未预设的资源由 AI 提供纯 JSON 字符串。仅 id、name、for、paths。路径含 via、target、read，查余额另有 unit。不要带账号、命令、路径、密钥或参数。",4096),
            ["kind"]=Obj(new{type="string",@enum=ResourceBook.Kinds.Keys.ToArray(),description="仅社区新资源可指定适用任务。"})
        };
        var sub=props.DeepClone().AsObject();sub.Remove("action");
        props["items"]=Obj(new{type="array",minItems=1,maxItems=8,
            description=readOnly?"同时查询多个资源，每项至少有 id，inspect 可以只传 id。":"一起添加或保存多个已验证的资源，限 add、remember。每项独立返回结果。",
            items=new{type="object",properties=sub,required=new[]{"id"},additionalProperties=false}});
        return Obj(new{name=readOnly?ReadName:Name,description=readOnly?
            "只读查询 BotHead 记住的 Flow、Colab、Google Drive 和社区资源。换线程先 list，接入前 inspect。按 how 核实后用 once 比对。多个服务一次传 items。Colab 的 once 直接查本机 CLI，不启动实例。不会更改偏好。":
            "用户明确添加时，按 resource_check inspect 核实后用 add 一次提交 items。只保存用法用 remember。换线程复用只用 resource_check，不重复添加。",
            annotations=new{readOnlyHint=readOnly,destructiveHint=!readOnly,idempotentHint=readOnly,openWorldHint=true},
            inputSchema=new{type="object",required=new[]{"action"},properties=props,additionalProperties=false}});
    }
    // The 0.8 stdio entry point also calls this validator without the station.
    static void Validate(JsonObject a)
    {
        var properties=Schema(ReadActions.Contains(a.Str("action")))["inputSchema"]!["properties"]!.AsObject();
        Require(a["action"]!=null && a.ToJsonString().Length<=18000,"请核对接入操作。");
        foreach(var field in a)
        {
            var rule=properties[field.Key];
            Require(rule!=null && field.Value!=null,"接入请求含未声明的字段。");
            var value=field.Value!;
            bool valid=rule.Str("type") switch
            {
                "string"=>value.GetValueKind()==JsonValueKind.String && value.GetValue<string>() is {Length:>0} s &&
                    s.Length<=rule.Num("maxLength",64) && (rule?["enum"]==null || rule["enum"]!.As<string[]>().Contains(s)),
                "number"=>value is JsonValue v && v.TryGetValue<decimal>(out var n) && n is >=0 and <=1_000_000_000 && decimal.Round(n,6)==n,
                "integer"=>value is JsonValue d && d.TryGetValue<int>(out var i) && i is >=0 and <=50,
                _=>false
            };
            Require(valid,"接入请求格式不正确，请按工具说明重试。");
        }
        if(a.Str("action")=="list"){Require(a.Count==1,"列出偏好无需额外参数。");return;}
        Require(a["id"]!=null,"请指定要接入的服务。");
        if(a.Str("action") is "pause" or "resume" or "forget" or "template")
            Require(a.All(p=>p.Key is "id" or "action" or "check"),"管理偏好时不要提交账号或读数。");
        if(a.Str("action")=="inspect")
            Require(a.All(p=>p.Key is "id" or "action" or "via" or "need" or "recipe" or "kind"),"请先获取检查编号，再提交结果。");
        if(a["account"]!=null)
            Require(Regex.IsMatch(a.Str("account"),@"\A[a-zA-Z0-9_.+%-]{1,100}@[a-zA-Z0-9-]+(?:\.[a-zA-Z0-9-]+)+\z",RegexOptions.CultureInvariant),
                "仅接受当前账号公开显示的邮箱。不要提供登录凭据。");
        if(a["plan"]!=null)
            Require(a.Str("plan") is "Ultra" or "Pro" or "Free" or "Plus" or "Business" or "Team","未能核实该会员级别。");
    }
    internal static JsonObject[] ValidateRequest(string name,JsonObject args)
    {
        Require(Handles(name) && args["action"]?.GetValueKind()==JsonValueKind.String,"请指定接入操作。");
        string act=args.Str("action");
        Require((name==ReadName?ReadActions:WriteActions).Contains(act),name==ReadName?
            "只读入口不能更改偏好。":"查询使用 resource_check。");
        if(!args.ContainsKey("items")){Validate(args);return [args];}
        Require(args.Count==2 && act is "inspect" or "add" or "remember" or "once" && args["items"] is JsonArray {Count:>0 and <=8},
            "批量请求只接受一个操作和一至八项资源。");
        var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var result=new List<JsonObject>();
        foreach(var child in args["items"]!.AsArray())
        {
            Require(child is JsonObject x && !x.ContainsKey("action") && !x.ContainsKey("items"),"资源项请勿嵌套操作。");
            var row=child!.DeepClone().AsObject();row["action"]=act;Validate(row);
            Require(seen.Add(ConnectionCatalog.Normalize(row.Str("id"))),"每项资源一次只需提交一份结果。");
            result.Add(row);
        }
        return result.ToArray();
    }
    internal static JsonObject Call(string name,ResourceVault vault,JsonObject args,Func<Reading>? colab=null,bool excludeCompute=false)
    {
        var rows=ValidateRequest(name,args);
        if(args.Str("action")=="list")return Available(vault.Read(),excludeCompute);
        if(!args.ContainsKey("items"))return Execute(vault,args,colab);
        var output=new JsonArray();
        foreach(var row in rows)
        {
            JsonObject r;
            try{r=Execute(vault,row,colab,batch:true);}
            catch(InvalidOperationException){r=Problem("unavailable","这项未完成。请核对本机权限和资源状态。");}
            r["id"]=ConnectionCatalog.Normalize(row.Str("id"));output.Add(r);
        }
        string note=output.Any(x=>x.Str("state")=="verify")?VerifyGuide+"多项合并 items。":"";
        if(output.Any(x=>x.Flag("canUse")))note+="仅 canUse=true 的项可"+ResourcePolicy.WorkflowScope;
        return Obj(new{results=output,note=note==""?null:note});
    }
    internal static JsonObject Execute(ResourceVault vault,JsonObject args,Func<Reading>? colab=null,bool batch=false)
    {
        Validate(args);
        string action=args.Str("action"), id=ConnectionCatalog.Normalize(args.Str("id"));
        if(action=="list")return Available(vault.Read());
        Require(Regex.IsMatch(id,@"\A[a-z][a-z0-9_.-]{0,47}\z") && !id.Contains("..") && !id.EndsWith('.'),"请核对资源名称。");
        if(action is "pause" or "resume" or "forget" or "template")
            return Manage(vault,id,action,args.Str("check"));
        return Check(vault,id,action,args,colab,batch);
    }
    internal static JsonObject Available(ResourceBook book,bool excludeCompute=false)
    {
        var records=book.All.Where(s=>book.Enabled(s) && book.Connections.ContainsKey(s.Key))
            .OrderBy(s=>book.Connections[s.Key].Recipe.Id,StringComparer.Ordinal)
            .Select(s=>{
                var c=book.Connections[s.Key];
                string id=c.Recipe.Id;
                return new {c.Recipe.Id,c.Recipe.Name,purpose=c.Recipe.Purpose,c.Path.Via,c.Path.Target,c.Path.Read,c.Path.Unit,c.Plan,
                    workflow=book.Workflow(s),accountBound=c.AccountKey!=null,lastChecked=c.CheckedAt,issue=c.Issue,
                    check=ReadingTicket(book,s),
                    how=ConnectionCatalog.How(id,c.Path),
                    next=ConnectionCatalog.Next(id,c.Path,c.AccountKey!=null)};
            }).ToArray();
        var manual=book.All.Where(s=>book.Workflow(s) && !book.Connections.ContainsKey(s.Key) &&
            !(excludeCompute && s.Key=="workstation")).Select(s=>new{label=s.Name,s.Kinds,s.Local}).ToArray();
        return Obj(new{state="saved",saved=records,manual=manual.Length==0?null:manual,
            note="用 once 核对，canUse=true 可直接复用，无需再保存。"+
                (manual.Length>0?"手动登记项用 resource_find 核对。":"")});
    }
    static ResourceItem? Item(ResourceBook b,string id)
    {
        if(ConnectionCatalog.BuiltIn.ContainsKey(id))return b.Find(id);
        return b.Added.FirstOrDefault(x=>b.Connections.GetValueOrDefault(x.Key)?.Recipe.Id==id);
    }
    static string Generation(ResourceBook b,string id,ResourceItem? item)
    {
        var r=item==null?null:b.Rule(item);
        var read=item==null?null:b.Observed.GetValueOrDefault(item.Key);
        return string.Join("|",id,item==null?b.UnboundRevision:b.LinkGenerations.GetValueOrDefault(id),
            item?.Key,r?.Revision,r?.AsOf,read?.At,b.UltraHidden);
    }
    static string Ticket(string revision,string context,long at)
    {
        var hash=Convert.ToHexString(SHA256.HashData(Utf(revision+"|"+context+"|"+at)));
        return at.ToString(CultureInfo.InvariantCulture)+"-"+hash[..16];
    }
    static string Context(ConnectionRecipe spec,ConnectionPath path,string kind)=>
        string.Join("|",spec.Stamp(),path.Via,path.Target,path.Read,kind);
    static bool Current(string revision,string context,string ticket)
    {
        int dash=ticket.IndexOf('-');
        return dash>0 && long.TryParse(ticket[..dash],NumberStyles.None,CultureInfo.InvariantCulture,out var at) &&
            Now-at is >=0 and <480000 && ticket==Ticket(revision,context,at);
    }
    static JsonObject Problem(string state,string message)=>Obj(new{state,message});
    static JsonObject Changed()=>Problem("changed","检查期间偏好或读数已变更。保留最新选择，不要重新启用已停用的资源。");
    static JsonObject Paused()=>Problem("paused","这项资源已停用。只有用户明确要求恢复后才可以再次使用。");
    internal static string ControlTicket(ResourceBook b,ResourceItem s)=>Ticket(Generation(b,b.Connections[s.Key].Recipe.Id,s),"control",Now);
    internal static string ReadingTicket(ResourceBook b,ResourceItem item)
    {
        var c=b.Connections[item.Key];
        return Ticket(Generation(b,c.Recipe.Id,item),Context(c.Recipe,c.Path,item.Kinds.FirstOrDefault()??"other"),Now);
    }
    internal static JsonObject Manage(ResourceVault vault,string id,string action,string check="")
    {
        return vault.Access(b=>{
            var item=Item(b,id);
            if(item==null || !b.Connections.TryGetValue(item.Key,out var link))return Problem("missing","没有记住这项资源。");
            if(check!="" && !Current(Generation(b,id,item),"control",check) &&
                !Current(Generation(b,id,item),Context(link.Recipe,link.Path,item.Kinds.FirstOrDefault()??"other"),check))return Changed();
            if(action=="template")return b.Enabled(item)?Obj(new{template=link.Recipe}):Paused();
            var a=b.Rule(item);
            if(action=="forget")
            {
                if(b.Slots.Any(x=>x.Key==item.Key && x.Alive) || b.Work.Any(x=>x.Route==item.Key && x.State=="opened"))
                    return Problem("busy","这项资源仍有占用，结束占用后再移除。");
                if(item.Custom)b.Remove(item);
                else
                {
                    b.Set(item,new Allowance(Priority:a.Priority,Busy:a.Busy));
                    b.Observed.Remove(item.Key);b.AutoRead.Remove(item.Key);
                    b.Connections.Remove(item.Key);
                    b.LinkGenerations[id]=Id();
                }
                return Obj(new{state="forgotten",changed=true,message="已移除本机用法。原服务账号和文件不变。"});
            }
            bool on=action=="resume";
            Require(on || action=="pause","未知操作。");
            if(on && ResourceBook.IsUltra(item) && b.UltraHidden)
                return Problem("paused","整个订阅已关闭。先恢复订阅，再按需启用这项资源。");
            if(a.Enabled!=on)b.Set(item,a with {Enabled=on});
            return Obj(new{state=on?"resumed":"paused",changed=a.Enabled!=on,workflow=b.Workflow(item),
                message=on?"已恢复原范围，使用前重新核对。":"已停用，之后不会再推荐这项资源。"});
        },action!="template",r=>r.Flag("changed"));
    }
}
