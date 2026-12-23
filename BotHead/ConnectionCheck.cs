namespace BotHead;

internal static partial class ConnectionTool
{
    static string Fingerprint(string salt,string account)=>
        Convert.ToHexString(SHA256.HashData(Utf(salt+"|"+account.Trim().ToLowerInvariant())));
    static JsonObject Check(ResourceVault vault,string id,string action,JsonObject a,Func<Reading>? colab,bool batch)
    {
        bool adding=action=="add";
        bool save=adding || action is "remember" or "switch_account";
        var book=vault.Read();
        var item=Item(book,id);
        var old=item==null?null:book.Connections.GetValueOrDefault(item.Key);
        if(item!=null && ResourceBook.IsUltra(item) && book.UltraHidden)return Paused();
        if(item!=null && old!=null && !book.Enabled(item))return Paused();
        var spec=old?.Recipe??ConnectionCatalog.BuiltIn.GetValueOrDefault(id);
        if(a["recipe"]!=null)
        {
            ConnectionRecipe draft;
            try{draft=ConnectionRecipe.Parse(a.Str("recipe"));}
            catch{return Problem("invalid","未通过纯数据模板校验。不会执行命令、安装程序或保存账号。");}
            if(draft.Id!=id || spec!=null && draft.Stamp()!=spec.Stamp() ||
                spec==null && (book.Find(id)!=null||book.All.Any(s=>s.Name.Equals(draft.Name,StringComparison.OrdinalIgnoreCase))||
                    ConnectionCatalog.BuiltIn.ContainsKey(ConnectionCatalog.Normalize(draft.Name))))
                return Problem("invalid","同名或内置资源不能被模板替换。");
            spec=draft;
        }
        if(spec==null)return Problem("missing","还没有这个用法。请由当前 AI 核实可信工具，生成 recipe 后再次检查。不要让用户填技术字段。");
        if(a["kind"]!=null && (item!=null && !item.Custom || old!=null && !item!.Kinds.Contains(a.Str("kind"))))
            return Problem("invalid","不能修改已有资源的用途。");
        var path=spec.Paths.Where(p=>(a["via"]==null || a.Str("via")==p.Via) && (a["need"]==null || a.Str("need")==p.Read))
            .OrderBy(p=>old?.Path==p?-1:p.Via switch{"cli"=>0,"mcp"=>1,_=>2}).FirstOrDefault();
        if(path==null)return Problem("no_match","没有找到符合本次用途的入口。");
        if(old!=null && path!=old.Path &&
            (save || old.Path.Read==path.Read && (old.Path.Unit!=path.Unit || old.AccountKey==null)))
            return Problem("changed","备用入口仅限同一账号、同一计费来源的一次性核对，不能覆盖原偏好。");
        if(action=="switch_account" && old?.AccountKey==null)
            return Problem("invalid","没有可更换的原账号。");
        bool direct=id=="colab" && path==new ConnectionPath("cli","colab","balance","CU");
        bool identity=path.Read=="profile"||path.Via=="browser"||old?.AccountKey!=null;
        string gen=Generation(book,id,item);
        string kind=item?.Kinds.FirstOrDefault()??a.Str("kind","other");
        string context=Context(spec,path,kind);
        string ticket=Ticket(gen,context,Now);
        JsonObject Next()=>Obj(new{
            state="verify",id,spec.Name,check=ticket,
            previouslySaved=old!=null,workflow=old!=null && book.Workflow(item!),accountBound=old?.AccountKey!=null,
            expectedPlan=action=="switch_account"?null:old?.Plan,
            direct,path=ConnectionCatalog.PublicPath(path),how=ConnectionCatalog.How(id,path),
            reply=(batch?"":VerifyGuide)+
                (direct?"传 id、check。":"传 id、check、status=ok"+
                (identity?"、当前账号邮箱 account、matches=1":"")+(path.Read=="balance"?"、实际剩余 amount":"")+
                (id=="flow"?"、实际会员 plan":"")+(item==null?"、相同的 recipe 和 kind":"")+
                (a["via"]!=null || a["need"]!=null?"，原样带回指定的 via 或 need":"")+
                "。只选匹配的账号。勿传凭据。")});
        if(action=="inspect")return Next();
        if(a["check"]!=null && !Current(gen,context,a.Str("check")))return Changed();
        if((!direct || adding) && a["check"]==null)return Next();
        string status=a.Str("status");
        if(direct && a.Any(k=>k.Key is "status" or "account" or "matches" or "plan" or "amount"))
            return Problem("invalid","Colab 余额由本机程序实际读取，不接受代填。");
        JsonObject Fail(string problem,string message)
        {
            // One-off failures never modify a preference or historical facts.
            if(!save && item!=null && old?.Path==path && problem is "login" or "account" or "ambiguous")
                vault.Observe(book,item,Reading.No("",""));
            if(!save || old==null || item==null)return Problem(problem,message);
            return vault.Access(b=>{
                if(Generation(b,id,Item(b,id))!=gen)return Changed();
                if(b.Connections.GetValueOrDefault(item.Key)?.Issue==problem)return Problem(problem,message);
                b.Connections[item.Key]=old with{Issue=problem};b.LinkGenerations[id]=Id();
                return Obj(new{state=problem,message,changed=true});
            },true,x=>x.Flag("changed"));
        }
        Reading reading;
        string? plan=null,salt=null,accountKey=null;
        if(direct)
        {
            if(vault.Practice && colab==null)return Problem("practice","演练不会访问本机账号。");
            // Release builds only run this fixed CLI verb from the application
            // tools directory, never a path, arguments or script from a template.
            try
            {
                if(colab!=null)reading=colab();
                else
                {
                    string pathToCli=Path.Combine(Home,"tools","colab","Scripts","colab.exe");
                    if(!File.Exists(pathToCli))return Fail("missing","当前电脑未找到 BotHead 的 Colab CLI。请使用现有可信入口，不要自行安装。");
                    reading=Quotas.Colab(Quotas.Query(pathToCli,["usage"],24).GetAwaiter().GetResult());
                }
            }
            catch{return Fail("unreadable","未能核实 Colab 余额，本次没有启动实例。");}
            if(!reading.Fresh || reading.Left is null or <0 or >1_000_000_000)
                return Fail("unreadable","Colab CLI 没有返回可核实的余额。请检查本机登录，不能将未知当作零。");
        }
        else
        {
            if(status=="login")return Fail(status,"需要在原服务登录，完成后回原对话继续。");
            if(status=="missing")return Fail(status,"当前对话没有能核对这项资源的工具。没有改用别的账号或 API。");
            if(status=="unreadable")return Fail(status,"没有读到可核实的结果，保留原偏好。");
            if(status=="ambiguous" || a.Num("matches",1)>1)
            {
                const string message="有多个账号符合要求。请用户选择要使用的账号，保留原选择。";
                return save?Problem("ambiguous",message):Fail("ambiguous",message);
            }
            if(status!="ok")return Next();
            if(a.Num("matches",1)==0)return Fail("account","没有找到符合要求的账号。");
            if(identity && (a["account"]==null || a["matches"]==null))return Next();
            if(!identity && a["account"]!=null)return Problem("invalid","此检查无需提交账号。");
            if(identity)
            {
                salt=old?.Salt??Id();
                accountKey=Fingerprint(salt,a.Str("account"));
                if(old?.AccountKey!=null && accountKey!=old.AccountKey && action!="switch_account")
                    return Fail("account","当前账号与之前不同。请在已有账号中找到原账号，不自动换号。");
            }
            if(a["plan"]!=null)plan=a.Str("plan");
            if(id=="flow" && plan==null)return Next();
            if(old?.Plan!=null && old.Plan!=plan && action!="switch_account")
                return Fail("account","会员级别与上次不同，保留原账号和用法。");
            if(path.Read=="balance" && a["amount"]==null)return Fail("unreadable","没有实际余额，未将它记作零。");
            if(path.Read!="balance" && (a["amount"]!=null || plan!=null))return Problem("invalid","当前检查不能证明余额或套餐。");
            var n=a["amount"]?.GetValue<decimal>();
            string result=n.HasValue?"剩余 "+n.Value.ToString("#,##0.######",CultureInfo.InvariantCulture)+" "+path.Unit:
                path.Read switch{"profile"=>"已核对当前账号","version"=>"已核对程序版本",_=>"已核对可用能力"};
            reading=new("read",result,path.Via switch{"mcp"=>"原对话 · MCP","browser"=>"原对话 · 网页",_=>"原对话 · 本机工具"},Now,n);
        }
        var link=new ResourceBinding(spec,path,reading.At,reading.Source,plan,salt,accountKey);
        // Close the gap between discovery and the external read. Even in a
        // different process, a pause, removal, switch or newer result wins.
        return vault.Access(b=>{
            var target=Item(b,id);
            if(Generation(b,id,target)!=gen)return Changed();
            if(target!=null && old!=null && !b.Enabled(target))return Paused();
            if(save)
            {
                if(target==null)
                {
                    Require(b.Added.Count<48 && !b.All.Any(x=>x.Name.Equals(spec.Name,StringComparison.OrdinalIgnoreCase)),
                        "已存在同名资源或已达到数量上限。");
                    target=b.Add(spec.Name,kind,path.Via=="cli",spec.Purpose);
                }
                var rule=b.Rule(target);
                if(action=="switch_account")
                {
                    Require(!b.Occupied(target),"资源仍被占用，请在结束使用后再换号。");
                    rule=rule with{Left=null,AsOf=0,Source="",Revision=Id()};
                }
                // A refresh cannot authorize a new account or expand an old
                // preference. A switch always returns to query-only mode.
                bool keep=action=="remember" && rule.Workflow && old!=null &&
                    old.AccountKey==accountKey && old.Path==path && old.Plan==plan;
                b.Set(target,rule with{Enabled=true,Workflow=adding || keep});
                b.Connections[target.Key]=link;
                b.LinkGenerations[id]=Id();
                b.Observed[target.Key]=reading;
            }
            // Recheck the actual choice under the vault mutex. A temporary
            // fallback path may prove a reading but never inherits permission.
            bool workflow=target!=null && b.Workflow(target) &&
                b.Connections.TryGetValue(target.Key,out var bound) && bound.Path==path &&
                bound.AccountKey==accountKey && bound.Plan==plan;
            bool busy=workflow && b.Occupied(target!);
            bool canUse=workflow && !busy && reading.Left!=0;
            string? scope=!workflow?"仅核对。当前入口没有工作流授权。":
                busy?"已占用，暂不使用。":reading.Left==0?"本次余额为零，不自动充值或更换入口。":
                batch?null:ResourcePolicy.WorkflowScope;
            if(!save && workflow)vault.Observe(b,target!,reading);
            if(direct)scope+="仅报告 CLI 读数，未分配实例，未验证邮箱。";
            return Obj(new{state=save?(old==null?"remembered":"updated"):"once",changed=save,
                id,spec.Name,path.Via,path.Read,plan,amount=reading.Left,path.Unit,at=reading.At,
                reading.Source,accountBound=accountKey!=null,
                matched=old?.AccountKey!=null?accountKey==old.AccountKey:(bool?)null,
                workflow,canUse,scope,instances=reading.Running,perHour=reading.Rate,
                message=link.Result(reading)+(adding?"。已添加到工作流。":save?"。已在本机记住。":"。仅本次核对。")});
        },save,r=>r.Flag("changed"));
    }
}
