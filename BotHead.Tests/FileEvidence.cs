using BotHead;
using System.Net;
using System.Text.Json;
using static BotHead.Util;

internal static partial class Tests
{
    static void VerifyFilesInLab(string id)
    {
        Require(Guid.TryParseExact(id, "N", out _), "需要联调工作编号");
        var ledger = JsonSerializer.Deserialize<Ledger>(File.ReadAllBytes(Path.Combine(Home, "studio.json")), Json)!;
        var lab = Path.Combine(Home, "Projects", "BotHead-Lab");
        var job = ledger.Jobs[id];
        Require(job.Request.Project == "lab" && NativeProjects.Same(lab, ledger.Projects["lab"].Root) &&
            NativeProjects.Same(job.Root, lab) && job.Terminal && job.Request.Files?.Length > 0, "仅核对已结束的独立联调收件");
        var proof = ProjectFiles.Verify(job);
        Check(proof.IsFor(job) && proof.Result == "verified", "独立项目已送达的参考资料当前可读且与原收件内容一致");
        Console.WriteLine($"Verified {proof.Verified} files, {proof.Items.Sum(i => i.Bytes)} bytes");
    }
    static async Task FileEvidence(string root)
    {
        int port = Free();
        using var sender = new Studio(Path.Combine(root, "refs-send"), Free());
        using var target = new Studio(Path.Combine(root, "refs-receive"), port);
        target.Network.Confirm = sender.Network.Confirm = _ => Task.FromResult<Access?>(new(true));
        target.Network.PairMode(true);
        target.Network.Start();
        await Task.Delay(170);
        await sender.Network.Join(IPAddress.Loopback, target.Identity.Key, true, port);
        await Until(() => sender.IsFresh(target.Identity.Key));
        string[] paths = ["分镜.md", "检验.txt", "精简样例.csv"];
        foreach (string file in paths)
            File.WriteAllText(Path.Combine(root, file), "fixture-bytes-only " + file);
        var ticket = ProjectFiles.Attach(new("lab-file-check", "lab", "验证参考文件", "不运行"), paths.Select(p => Path.Combine(root, p)).ToArray());
        var link = sender.Network.Get(target.Identity.Key)!;
        var job = await sender.Dispatch(target.Identity.Key, ticket);
        Check(job.State == "queued" && job.Request.Files!.All(f => f.Body.Length == 0) &&
            Obj(Bridge.Brief(job)).Num("fileCount") == 3 && !Obj(Bridge.Brief(job)).ToJsonString().Contains("sha256"),
            "摘要只显示附件数量，送达后两端台账均不保存正文");
        var proof = await sender.InspectFiles(job, link);
        Check(proof.Result == "verified" && proof.Verified == 3 && proof.IsFor(job) && proof.Items.All(i => i.Bytes > 0),
            "通过已配对连接核对清单中的实际文件");
        var alt = proof with
        {
            Items = [new("verified", 1)]
        };
        Check(!alt.IsFor(job) && !(proof with
        {
            Id = Id()
        }).IsFor(job) && !(proof with
        {
            Digest = "wrong"
        }).IsFor(job) &&
            !(proof with
            {
                Items = [new("verified", 5), new("changed"), new("verified", 6)]
            }).IsFor(job),
            "拒绝文件个数、摘要、任务编号及结论不符的核对结果");
        string dir = Path.Combine(job.Root, ".bothead-files", job.Id);
        string changed = Path.Combine(dir, paths[1]);
        string removed = Path.Combine(dir, paths[2]);
        File.WriteAllText(changed, "local edit");
        File.Move(removed, removed + ".fixture-backup");
        var partial = await sender.InspectFiles(job, link);
        Check(partial.IsFor(job) && partial.Result == "partial" && partial.Verified == 1 &&
            partial.Items[1] is { State: "changed", Bytes: null } && partial.Items[2] is { State: "missing", Bytes: null },
            "逐项识别未改、已改、丢失，不返回被修改后的内容或大小");
        var tag = "BotHead.test." + Id();
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var bridge = new Bridge(sender);
        var listening = bridge.Listen(cts.Token, tag);
        try
        {
            var args = Obj(new
            {
                machine = target.Identity.Key,
                id = job.Id,
                verifyFiles = true,
                verifyNative = true
            });
            var response = await Bridge.Send("bothead_job", args, tag);
            var mcp = Obj(Bridge.McpValue("bothead_job", response));
            string raw = mcp.ToJsonString();
            Check(mcp["fileCheck"].Str("result") == "partial" && mcp["nativeCheck"].Str("result") == "not_started" &&
                mcp["fileCheck"]?["files"]?.AsArray().Count == 3 && !raw.Contains("local edit") && !raw.Contains("fixture-bytes") &&
                !raw.Contains("digest") && !raw.Contains(".bothead-files") && !raw.Contains("sha256"),
                "同一只读请求可核对原线程和参考资料，模型回执没有文件目录、内容或摘要");
        }
        finally
        {
            cts.Cancel();
            try
            {
                await listening;
            }
            catch (OperationCanceledException) { }
        }
        Check(!File.Exists(removed) && File.ReadAllText(changed) == "local edit" && target.Store.FindJob(job.Id)?.State == "queued" &&
            Denied(() => ProjectFiles.Prompt(job)), "核对不恢复缺失文件、不覆盖现场、不启动任务，提交前仍拒绝已改动资料");
        using (var open = new FileStream(changed, FileMode.Open, FileAccess.Read, FileShare.None))
            Check((await sender.InspectFiles(job, link)).Items[1].State == "unavailable", "占用中的文件明确标为无法读取");
        target.Store.Change(s => s.Projects["lab"] = new("lab", root));
        Check((await sender.InspectFiles(job, link)) is { Result: "unmapped", Items.Length: 0 }, "目标机项目切换后拒绝访问旧目录");
        target.Store.Change(s => s.Friends[sender.Identity.Key] = s.Friends[sender.Identity.Key] with { Grant = new(false) });
        bool refused = false;
        try
        {
            await link.Call("checkFiles", new
            {
                id = job.Id
            });
        }
        catch (InvalidOperationException) { refused = true; }
        Check(refused, "撤销接单后不可用于核对文件");
    }
}
