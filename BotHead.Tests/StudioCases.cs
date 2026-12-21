using BotHead;
using System.IO;
using System.Text.Json.Nodes;
using static BotHead.Util;

internal static partial class Tests
{
    static async Task StudioCases()
    {
        var dir = Path.Combine(Environment.CurrentDirectory,"artifacts","studio-test-" + Id());
        var mine = Path.Combine(dir,"left");
        var other = Path.Combine(dir,"right");
        var share = Path.Combine(dir,"hub");
        var l = new ResourceVault(Path.Combine(dir,"prefs-A"));
        var r = new ResourceVault(Path.Combine(dir,"prefs-B"));
        var local = new MachineMeters("sample", 12, 4000, 8000, 12000, 16000, 20000, 80000,23,Now,0);
        var left = new ResourceMcp(l,()=>local);
        var right = new ResourceMcp(r,()=>local);
        static bool Blocked(Action action)
        {
            try { action(); return false; } catch (Exception) { return true; }
        }
        static void Add(ResourceVault v,string name)
            => v.Change(b => b.Set(b.Find(name)!,new Allowance(true)));
        try
        {
            Check(!Quotas.SupportsUsage("1.5.17") && Quotas.SupportsUsage("agy version v1.5.22"),"version gate protects CLI");
            var colab = Quotas.Colab("Current balance: 81.52 compute units\r\nUsage rate: 3.90/hr\r\nActive assignments: 1");
            Check(colab.Fresh && colab.Left == 81.52m && colab.Running == 1 && colab.Rate == 3.9m &&
                !Quotas.Colab("compute 1000 CU per month").Fresh,"account level CU, rate, active runtimes, fail closed");
            Check(Quotas.Tier("""{"tier":"SUBSCRIPTION_TIER_PRO_PLUS"}""").Left == null,"plan has no CU balance");
            var limits = Quotas.Agy("""{"status":"SUCCESS","num_turns":0,"command":{"data":{"groups":[{"name":"First","buckets":[{"id":"week","remaining_fraction":0,"reset_time":"2026-12-26T00:00:00Z"},{"id":"day","disabled":true}]}]}}}""");
            Check(limits.Fresh && limits.Depleted && limits.Windows![1].Percent == null,"disabled and empty quota buckets");
            Check(!Quotas.Agy("""{"groups":[{"name":"Other","buckets":[]}]}""").Fresh, "missing windows are not 100%");
            Check(Quotas.Drive("""{"storageQuota":{"limit":"15000000000000","usage":"2000000000000"}}""").Left == 13,"Drive decimal capacity");
            Check(FlowProvider.ValidProject("https://labs.google/fx/tools/flow/project/alpha012345") &&
                !FlowProvider.ValidProject("https://labs.google/fx/tools/flow/project/alpha012345?q=1"), "strict official project destination");
            if (FlowProvider.Installed)
            {
                await using var flow = new FlowProvider(l);
                Check((await flow.Health()).Length > 0, "real third party Flow MCP startup and database health · no browser");
            }
            Check(!Obj(left.Execute("studio_read",Obj(new {view="status"}))).Flag("connected"),"private by default");
            Check(Blocked(()=>StudioFolder.Connect(mine,Path.Combine(mine,"hub"),"test","Left")),"nested directories rejected");
            Check(!new[] {"../a","C:/outside","/absolute","con.jpg","x:y","x\\y",".ssh/id_rsa","p/.env",
                "client_secret_1.json","node_modules/p","foo/COM1.txt","token.json","p/hidden.lnk","a.zip:other","a/.. /b"}
                .Any(StudioFolder.Allowed),"unsafe and private names rejected");
            var a = StudioFolder.Connect(mine,share,"测试","Left") with {Broadcast=true};
            var b = StudioFolder.Connect(other,share,"测试","Right") with {Broadcast=true,Media=true};
            Check(a.Room == b.Room && a.Member != b.Member,"peer joined same Git store");
            l.Change(x=>x.Folder=a);
            r.Change(x=>x.Folder=b);
            var la = new StudioSync(l,a);
            var rb = new StudioSync(r,b);
            Check(StudioFolder.RevisionAt(a.Repo) == "", "brand new room has no main revision");
            File.WriteAllText(Path.Combine(mine,".gitignore"),"*.never\n");
            File.WriteAllText(Path.Combine(mine,"ignore.never"),"not for share");
            File.WriteAllText(Path.Combine(mine,".env"),"not for share");
            Directory.CreateDirectory(Path.Combine(mine,"素材"));
            var f1 = Path.Combine(mine,"素材","方向.md"); var f2 = Path.Combine(other,"素材","方向.md");
            File.WriteAllText(f1,"first");
            Check(la.Run("preview").Uploaded == 1 && rb.Run().Downloaded == 0, "preview without publishing, ignore patterns");
            var sent = la.Run();
            Check(StudioFolder.RevisionAt(b.Repo) == sent.Head, "worker checks the published Git revision");
            Check(sent.Uploaded == 1 && sent.Head.Length == 40 && rb.Run().Downloaded == 1 &&
                File.ReadAllText(f2) == "first", "initial copy with Chinese paths");
            Check(la.Run().Same == 1 && rb.Run().Uploaded == 0,"steady state has no writes to the shared branch");
            left.Execute("studio_update",Obj(new { workspace=a.Room,action="lock",file="素材/方向.md", requestId="edit-check" }));
            Check(rb.Run().Held==1 && Blocked(()=>ProjectEdits.Change(b,"素材/方向.md","same-file",false)), "editing holds back the other PC");
            Check(Blocked(()=>ProjectEdits.Change(a,"素材/方向.md","wrong-id",true)), "another thread cannot release the claim");
            left.Execute("studio_update",Obj(new { workspace=a.Room,action="unlock",file="素材/方向.md", requestId="edit-check" }));
            Check(rb.Run().Held==0, "editing release");
            File.WriteAllText(f1,"left change"); File.WriteAllText(Path.Combine(other,"note.md"),"second");
            var one = la.Run(); var two = rb.Run();
            Check(StudioFolder.RevisionAt(a.Repo) == two.Head && one.Head != two.Head, "subsequent remote revision supersedes previous one");
            Check(one.Uploaded == 1 && two.Uploaded == 1 && two.Downloaded == 1 && la.Run().Downloaded == 1,
                "independent edits combine");
            File.WriteAllText(f1,"edit A"); File.WriteAllText(f2,"edit B");
            la.Run();
            var c = rb.Run().Conflicts.Single();
            Check(File.ReadAllText(f2)=="edit B" && File.ReadAllText(Path.Combine(other,c.Copy))=="edit A","overlap preserves both");
            File.WriteAllText(f1,"edit A+"); la.Run();
            Check(Blocked(()=>rb.Run(resolve:c,takeShared:true)),"resolve refuses a stale decision");
            rb.Run(resolve:rb.Run().Conflicts.Single(),takeShared:true);
            Check(File.ReadAllText(f2)=="edit A+" && File.Exists(f1),"accept shared version");
            File.WriteAllText(f1,"new one"); File.WriteAllText(f2,"prefer B");
            la.Run();
            rb.Run(resolve:rb.Run().Conflicts.Single());
            Check(la.Run().Downloaded == 1 && File.ReadAllText(f1)=="prefer B","keep local version");
            File.Delete(f2);
            Check(rb.Run().Missing == 1 && File.Exists(f1) && rb.Run("pull").Downloaded == 1, "no delete propagation and explicit restore");
            using (var guard = a.Lock("sync")) Check(Blocked(()=>rb.Run()), "writer contention fails closed");
            Check(Obj(right.Execute("studio_read",Obj(new {view="status"}))).Flag("connected") &&
                !string.IsNullOrWhiteSpace(System.Text.Json.JsonSerializer.Serialize(la.History())), "history and status");
            var post = Obj(new { workspace = a.Room, action = "note", kind="avoid", text="失败经验", requestId="test-note1" });
            var ledger = Path.Combine(a.Hub,"brief.json");
            _ = StudioFolder.Records<BriefNote>(ledger, 4096, out bool existed);
            left.Execute("studio_update",post); left.Execute("studio_update",post);
            Check(!existed && Blocked(()=>StudioFolder.Put(ledger,Array.Empty<BriefNote>(),existed)),
                "a previously missing note ledger cannot overwrite a peer's first note");
            Check(StudioBoard.Recent(b).Length == 1 && StudioBoard.Recent(b,1,"失败").Single().By == "Left", "notes deduplicate by request");
            StudioBoard.Post(b,"decision","新方向",null,"test-note2");
            Check(StudioBoard.Recent(a).First().Text=="新方向" && StudioBoard.Recent(b).Length==2,"two writers see the latest notes");
            var reads=await Task.WhenAll(Enumerable.Range(0,4).Select(i=>Task.Run(()=>StudioBoard.Recent(i%2==0?a:b).Length)));
            Check(reads.All(n=>n==2),"simultaneous short reads preserve note visibility");
            Check(Blocked(()=>right.Execute("studio_update",Obj(new {workspace=Id(),action="push"}))),"wrong workspace is rejected");
            Add(r,"workstation");
            StudioBoard.Announce(b,r.Read(),local,StudioBoard.Apps(true));
            Check(StudioBoard.Members(a).Single().GPU != null,"authorized GPU heartbeat");
            r.Change(x=>x.Set(x.Find("workstation")!,new Allowance(false)));
            StudioBoard.Announce(b,r.Read(),local,StudioBoard.Apps(true));
            Check(StudioBoard.Members(a).Single().GPU == null,"disabled hardware is withdrawn");
            var pulsePath = Path.Combine(b.Hub,"members",b.Member + ".json");
            var series = StudioFolder.Read<MemberPulse>(pulsePath);
            bool current = true;
            for(int i=0;i<16;i++)
            {
                var next = series with { At=Now, Load=i, Busy=(i%2==0) };
                StudioFolder.Put(pulsePath,next);
                var seen = StudioBoard.Members(a).Single();
                current &= seen.Load==i && seen.Busy==next.Busy;
            }
            Check(current,"fresh heartbeat tracks replacements including busy changes");
            StudioBoard.Announce(b,r.Read(),local,StudioBoard.Apps(true));
            using (var busy = new FileStream(pulsePath,FileMode.Open,FileAccess.ReadWrite,FileShare.None))
            {
                var afterReplace = Task.Run(async () => { await Task.Delay(20); busy.Dispose(); });
                Check(StudioBoard.Members(a).Single().GPU == null, "transiently busy heartbeat is reread without caching hardware");
                await afterReplace;
            }
            var expired = StudioFolder.Read<MemberPulse>(pulsePath) with { At = Now - 60000 };
            StudioFolder.Put(pulsePath,expired);
            Check(StudioBoard.Members(a).Length == 0, "stale status never advertises capacity");
            StudioBoard.Announce(b,r.Read(),local,StudioBoard.Apps(true));
            Add(l,"colab");Add(r,"colab");
            var route=Obj(left.Execute("resource_find",Obj(new{kind="compute",allowOnline=true}))).Str("route");
            var request=Obj(new { action="reserve",route,minutes=5,requestId="claim-abcd" });
            var reservation = Obj(left.Execute("resource_use",request)).Str("slot");
            Check(reservation.Length==32 && Obj(left.Execute("resource_use",request)).Str("slot")==reservation &&
                !Obj(right.Execute("resource_find",Obj(new{kind="compute",allowOnline=true}))).Flag("eligible"),
                "two clients in different profiles can't double-book an online allowance");
            left.Execute("resource_use",Obj(new {action="release",slot=reservation}));
            Check(Obj(right.Execute("resource_find",Obj(new{kind="compute",allowOnline=true}))).Flag("eligible"),"release travels to the other client");
            if (Quotas.Program("ffprobe.exe") != null && Quotas.Program("ffmpeg.exe") != null)
            {
                File.WriteAllBytes(Path.Combine(mine,"test.png"),Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII="));
                la.Run();
                foreach (var op in new[] {"info","poster"})
                {
                    StudioBoard.Announce(b,r.Read(),local,StudioBoard.Apps(true));
                    var job = StudioMedia.Send(a,b.Member,op,"test.png","test-media-"+op);
                    await StudioMedia.Accept(r,b,_=>{},CancellationToken.None);
                    var result = Obj(StudioMedia.Result(a,job.Id));
                    Check(result.Str("status")=="done" && (op=="info" ? result["info"].Num("width")==1 :
                        File.Exists(Path.Combine(mine,result.Str("copy")))), "isolated peer " + op + " " + result.Str("message"));
                }
            }
            var watch = Path.Combine(mine,"saved.txt");
            var receive = Path.Combine(other,"saved.txt");
            l.Change(x=>x.Folder=a with { Auto = true });
            using (var worker = new StudioWorker(l))
            {
                await Until(()=> StudioWorker.Latest(l,a) != null,6000);
                File.WriteAllText(watch,"saved on A");
                await Until(()=> la.Last().Uploaded==1 && la.Last().Changes.Any(s=>s.EndsWith("saved.txt")),16000);
                Check(rb.Run("pull",only:"saved.txt").Downloaded == 1 && File.ReadAllText(receive)=="saved on A",
                    "saving a file publishes through the background worker");
                File.WriteAllText(receive,"changed on B");
                rb.Run("push",only:"saved.txt");
                await Until(()=>File.ReadAllText(watch)=="changed on B",16000);
                Check(File.ReadAllText(watch)=="changed on B","background worker notices another computer's revision");
                l.Change(x=>x.Folder=a);
            }
            Console.WriteLine("Studio: " + count + " checks.");
        }
        finally
        {
            if (Path.GetFileName(dir).StartsWith("studio-test-",StringComparison.Ordinal) && Directory.Exists(dir))
            {
                foreach (var f in Directory.EnumerateFiles(dir,"*",SearchOption.AllDirectories))
                    File.SetAttributes(f, FileAttributes.Normal);
                Directory.Delete(dir,true);
            }
        }
    }
}
