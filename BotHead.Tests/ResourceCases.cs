using BotHead;
using System.Text.Json;
using System.Text.Json.Nodes;
using static BotHead.Util;

internal static partial class Tests
{
    static async Task ResourceCases()
    {
        var root = Path.Combine(Path.GetTempPath(), "BotHead-Tests", "local-" + Id());
        try
        {
            var vault = new ResourceVault(root);
            var meter = new MachineMeters("Test GPU", 12, 6000, 8000, 8000, 16000, 20000, 50000, 23, Now);
            int samples = 0;
            var endpoint = new ResourceMcp(vault, () => { Interlocked.Increment(ref samples); return meter; });
            JsonObject Find(string kind = "compute", bool online = false) =>
                Obj(endpoint.Execute("resource_find", Obj(new { kind, allowOnline = online })));
            static bool Denied(Action f)
            {
                try { f(); return false; } catch (InvalidOperationException) { return true; }
            }
            void Set(string key, bool value = true, int order = 10) => vault.Change(b =>
            {
                var s = b.Find(key)!;
                b.Set(s, b.Rule(s) with { Enabled = value, Priority = order });
            });
            string Apply(string route, string key = "test-12345") =>
                Obj(endpoint.Execute("resource_prepare", Obj(new { route, kind = "compute", title="one",
                    brief="review only", requestId=key }))).Str("receipt");
            JsonObject Status(string receipt) => Obj(endpoint.Execute("resource_receipt", Obj(new { receipt })));
            Check(!Find(online:true).Flag("available") && !Directory.Exists(root), "empty profile closed, read-only tools create no files");
            Set("colab");
            var route = Find(online:true).Str("route");
            Check(!Find().Flag("available") && route.Length == 32 && !Find(online:true).ContainsKey("balance"), "requires explicit online flag, monthly allotment is never a balance");
            Check(samples==0, "a chat cannot trigger a disabled hardware sensor");
            Set("workstation", order:4);
            Check(Find(online:true).Str("route") != route && Find().Str("status") == "ready", "preferred local candidate");
            Check(!Find().Flag("available") && Find().Flag("requiresReview") && !Find().Flag("workflow"),
                "idle hardware alone does not authorize a local workflow");
            vault.Change(b=>b.Set(b.Find("workstation")!,b.Rules["workstation"] with{Workflow=true}));
            Check(Find().Flag("available") && !Find().Flag("requiresReview"),"explicitly enabled local hardware needs no review");
            vault.Change(b=>b.Set(b.Find("workstation")!,b.Rules["workstation"] with{Workflow=false}));
            meter = meter with { Load=0, GpuClients=1 };
            Check(Find().Str("status")=="wait" && Find(online:true).Str("route")==route,"one idle sample with an external GPU client still holds device");
            var quiet = meter with {At = Now - 2000};
            Check(meter.After(meter).Heavy && meter.After(quiet with {At=meter.At-20_000}).Heavy,
                "cached and expired samples cannot confirm low GPU load");
            Check(meter.After(quiet with {Load=85}).Heavy && meter.After(quiet with {GpuClients=2}).Heavy &&
                meter.After(quiet with {Gpu="another"}).Heavy,"activity or context changes reset the low-load check");
            meter = meter.After(quiet);
            Check(!meter.Heavy && Find().Str("status")=="ready" && Find(online:true).Str("route")!=route,
                "a resident low-load GPU client does not force local work to the cloud");
            Check((meter with {Load=20}).Heavy && (meter with {VideoFree=5999}).Heavy &&
                (meter with {Cpu=95}).Heavy && (meter with {Load=null}).Heavy &&
                (meter with {VideoTotal=null}).Heavy,"pressure and missing measurements still hold the device");
            meter = meter with { GpuClients=0, At=Now-21_000 };
            Check(Find().Str("status")=="wait","stale hardware sample not offered");
            meter = meter with { At=Now };
            meter = meter with { Load = 94 };
            Check(Find().Str("status") == "wait" && Find(online:true).Str("route") == route, "high load blocks local only");
            var slip = Apply(route);
            Check(Apply(route) == slip && Status(slip).Str("status") == "review" && vault.Read().Work.Count == 1, "retry keeps one review");
            Set("colab", false);
            Check(Denied(() => Apply(route)) && Denied(() => Status(slip)) && !Find(online:true).ToString().Contains("Colab") &&
                vault.Read().Work.Single().State == "expired", "old routes and receipts invisible after disable");
            Set("colab");
            Check(Denied(() => Apply(route)) && Find(online:true).Str("route") != route, "reenabling does not revive old request");
            var route2 = Find(online:true).Str("route");
            var attempts = await Task.WhenAll(Enumerable.Range(0,10).Select(i => Task.Run(() =>
                !Denied(() => Apply(route2, "parallel-" + i)))));
            Check(attempts.Count(x=>x) == 1, "ten concurrent requests, one review");
            string opened = vault.Read().Work.Single(w=>w.Active).Id;
            vault.Change(b=>ResourcePolicy.Open(b, opened, meter));
            vault.Change(b=>b.SetPlan(5,true));
            Check(Denied(()=>Status(opened)) && vault.Read().Work.First().State == "opened", "disable does not claim website was closed");
            vault.Change(b=>ResourcePolicy.Finish(b,opened,false));
            vault.Change(b=>b.SetPlan(20,false));
            Check(!Find(online:true).Flag("available"), "plan change requires fresh permission");
            Set("music");
            vault.Change(b=>b.Set(b.Find("music")!, b.Rules["music"] with { Left = 10, AsOf = Now, Source = "manual" }));
            var f = Find("music",true);
            Check(f.Num("balance")==10, "fresh manually verified amount");
            Check(Denied(()=>endpoint.Execute("resource_prepare", Obj(new { kind="music", route=f.Str("route"),
                requestId="music-123", title="test", brief="test", expected=11 }))), "decline estimate exceeding known balance");
            vault.Change(b=>b.Set(b.Find("music")!, b.Rules["music"] with { AsOf = Now - 86400001 }));
            Check(!Find("music",true).ContainsKey("balance"), "stale balance never reported as live");
            string Music(string id) => Obj(endpoint.Execute("resource_prepare", Obj(new { kind="music", route=Find("music",true).Str("route"),
                requestId=id, title="test", brief="music", expected=1 }))).Str("receipt");
            var old = Music("old-music");
            vault.Change(b=>b.Work[0] = b.Work[0] with { Created=Now-31*60_000L });
            Check(Status(old).Str("status")=="expired" && Find("music",true).Flag("eligible") && !Find("music",true).Flag("available"),"expired review unblocks the route without claiming live availability");
            var fresh = Music("fresh-music");
            vault.Change(b=>ResourcePolicy.Open(b,fresh,meter));
            Set("music",order:2);
            Check(Status(fresh).Str("status")=="opened" && !Find("music",true).Flag("available"),"reorder leaves accepted work intact");
            var original=vault.Read().Rules["music"];
            vault.Change(b=>b.Set(b.Find("music")!,original with {Left=91,AsOf=Now+1}));
            Check(Denied(()=>vault.Change(b=>ResourcePolicy.Finish(b,fresh,true,"draft",98,original))) &&
                vault.Read().Rules["music"].Left==91,"late receipt cannot overwrite a newer manual reading");
            vault.Change(b=>ResourcePolicy.Finish(b,fresh,true,"draft"));
            Check(Status(fresh).Str("result")=="draft" && vault.Read().Rules["music"].Left==91,"newer balance survives releasing the task");
            var next = Music("next-music");
            vault.Change(b=>ResourcePolicy.Open(b,next,meter));
            vault.Change(b=>ResourcePolicy.Finish(b,next,true));
            Check(vault.Read().Rules["music"].Left==null,"completion without verified usage clears earlier balance, no estimated deduction");
            Set("music",false);
            Set("music");
            Check(Denied(()=>Status(fresh)), "historic receipts stay inaccessible across a permission reset");
            string current = Find("music",true).Str("route");
            string Suggest(string key, decimal amount, string unit="积分") => Obj(endpoint.Execute("resource_propose",
                Obj(new{kind="music",requestId=key,route=current,remaining=amount,unit}))).Str("receipt");
            Check(Denied(()=>Suggest("wrong-unit",30,"CU")) && Denied(()=>Suggest("too-precise",30.12345m)),
                "cannot mix balance units or silently round a reported amount");
            var firstUpdate = Suggest("new-balance",18);
            Check(Suggest("new-balance",18)==firstUpdate && !Find("music",true).ContainsKey("balance") &&
                Denied(()=>vault.Change(b=>ResourcePolicy.Open(b,firstUpdate,meter))),"a quota proposal is neither a booking nor a balance");
            vault.Change(b=>ResourcePolicy.Finish(b,firstUpdate,true));
            Check(Find("music",true).Num("balance")==18 && Status(firstUpdate).Str("status")=="done","only user approval makes a proposed balance visible");
            var stale = Suggest("old-reading",17);
            vault.Change(b=>b.Set(b.Find("music")!,b.Rules["music"] with { Left=33, AsOf=Now }));
            Check(Denied(()=>vault.Change(b=>ResourcePolicy.Finish(b,stale,true))) && Find("music",true).Num("balance")==33,"do not replay balance proposal over a new reading");
            vault.Change(b=>ResourcePolicy.Finish(b,stale,false));
            var zero = Suggest("out-of-budget",0);
            vault.Change(b=>ResourcePolicy.Finish(b,zero,true));
            Check(Find("music",true).Str("status")=="limit","user-confirmed zero suspends new work");
            var stalePermit=Suggest("unconfirmed",10);
            Set("music",false);
            Check(Denied(()=>Status(stalePermit)) && Denied(()=>Suggest("revoked-key",10)) &&
                vault.Read().Work.First().State=="expired","disabled item hides and expires balance changes");
            var demo = ResourceVault.Rehearsal();
            Check(demo.Practice && demo.Read().Rules["music"].Left==860 && vault.Read().Rules["music"].Left==0, "rehearsal does not share permissions, storage or readings");
            var actual = Obj(new { name="bothead-resources", enabled=true, transport=new { type="stdio",command=@"C:\apps\BotHead.exe",args=new[]{"--resource-mcp"} } });
            Check(Integration.Parse("codex",actual.ToString(),true).State=="moved" && Integration.Parse("codex",actual.ToString()).State=="conflict" &&
                Integration.Parse("antigravity",@"bothead-resources stdio disabled C:\apps\BotHead.exe --resource-mcp",true).State=="disabled","native resource connector distinct from peer control");
            string hidden = "private-test-" + Id()[..8];
            string id = Obj(endpoint.Execute("resource_propose", Obj(new { kind="other", label=hidden, requestId="proposed-1" }))).Str("receipt");
            vault.Change(b=>ResourcePolicy.Finish(b,id,true));
            Check(!Find("other",true).Flag("available") && vault.Read().Added.Last().Name==hidden, "new entry private after user accepts proposal");
            var colab = ResourceBook.Stock.Single(s=>s.Key=="colab");
            Check(QuotaReading.Parse("Current balance: 1,234.5 compute units", colab) == 1234.5m &&
                QuotaReading.Parse("剩余 883.21 CU", colab) == 883.21m && QuotaReading.Parse("余额：0",colab) == 0, "read official and localized balance labels");
            Check(new[]{"1,000/mo","每月 1,000 CU","1,00","1,200 CU 40", "-30","1.5/hr", "100 积分","12\n35"}
                .All(v=>QuotaReading.Parse(v,colab) == null), "reject amounts with ambiguous source or units");
            var input = new StringReader(string.Join('\n',
                """{"id":1,"jsonrpc":"2.0","method":"tools/list"}""",
                """{"id":2,"method":"tools/call","params":{"name":"resource_find","arguments":{"kind":"other","allowOnline":true}}}""",
                """{"id":3,"method":"tools/call","params":{"name":"resource_find","arguments":{"kind":"other","force":true}}}""",
                """{"id":4,"method":"tools/call","params":{"name":"resource_enable","arguments":{"kind":"compute"}}}"""));
            var output = new StringWriter();
            await endpoint.Run(input,output);
            var rows = output.ToString().Split('\n',StringSplitOptions.RemoveEmptyEntries).Select(s=>JsonNode.Parse(s)!["result"]).ToArray();
            Check(rows.Length==4 && !output.ToString().Contains(hidden) && rows[2].Flag("isError") && rows[3].Flag("isError"),
                "stdio filters names and rejects unrecognized arguments and permission changes");
            var path=Path.Combine(root,"resources-v1.dat");
            Check(!File.ReadAllText(path).Contains(hidden), "no plain-text catalog on disk");
            File.WriteAllText(path,"corrupt fixture");
            Check(Denied(()=>Find()) && File.ReadAllText(path)=="corrupt fixture", "corrupt data fails closed and stays intact");
            var probe=MeterReader.Poll();
            Check(probe.RamFree > 0 && probe.DiskTotal > 0 && probe.Fresh, "actual local hardware counters");
            Console.WriteLine($"{probe.Card}  {probe.Line}   disk {MachineMeters.Space(probe.DiskFree)}   {probe.ComputeStatus}");
        }
        finally
        {
            if (Directory.Exists(root))
            {
                File.Delete(Path.Combine(root,"resources-v1.dat"));
                Directory.Delete(root);
            }
        }
    }
}
