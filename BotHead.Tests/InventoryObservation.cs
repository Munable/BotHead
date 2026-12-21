using System.Text.Json;
using BotHead;
using static BotHead.Util;

internal static partial class Tests
{
    // One lab receipt, no workstation scheduler, durable production writes,
    // permission changes, engine commands or history of any other thread.
    static async Task VerifyInventory(string id)
    {
        Require(Guid.TryParseExact(id, "N", out _), "请指定本机联调任务编号");
        var production = JsonSerializer.Deserialize<Ledger>(File.ReadAllBytes(Path.Combine(Home, "studio.json")), Json)!;
        var j = production.Jobs[id];
        var project = production.Projects["lab"];
        string lab = Path.Combine(Home, "Projects", "BotHead-Lab");
        bool busy = j.State == "running";
        Require(j.State is "running" or "done" && j.Request is { Project: "lab", Client: "codex" } &&
            j.NativeProject == project.CodexProject && NativeProjects.Same(j.Root, lab) && NativeProjects.Same(project.Root, lab) &&
            Guid.TryParseExact(project.CodexProject, "D", out _) && Guid.TryParseExact(j.Thread, "D", out _) &&
            Guid.TryParseExact(j.Turn, "D", out _), "请先核对 lab 的项目、目录和原生回执");
        string path = Path.Combine(Path.GetTempPath(), "BotHead-Tests", "inventory-" + Guid.NewGuid().ToString("N"));
        var store = new Store(path);
        using var client = new Codex(store, new WorkQueue(store, new object()),
            () => busy && Codex.WriterHeld(j.Thread) ? [j.Thread] : []);
        int notices = 0;
        client.Journal.Finished += _ => Interlocked.Increment(ref notices);
        async Task Verify(bool first)
        {
            long before = Environment.TickCount64;
            if (first)
                await client.Refresh(true);
            else
                await Task.WhenAll(client.Refresh(false), client.Refresh(false));
            var (code, catalog) = client.ReadInventory();
            Check(catalog.Match(project, Now) == "linked" && (await client.Choices(project)).Any(p => p.CodexProject == project.CodexProject),
                "目录、已核对的项目清单和重新读取的可选项目一致");
            if (!code.LoggedIn)
                Console.WriteLine("Inventory state: " + code.Status.Split('·')[0]);
            bool current = code.LoggedIn && !Availability.Unknown(code, Now);
            bool linked = client.Inventory.Match(project, Now) == "linked";
            Console.WriteLine($"Read in {Environment.TickCount64 - before} ms. Current {current}. Project {linked}. Default {code.Models.Any(m => m.Default)}. Tool {code.Tools.Contains("bothead")}. External {code.External.Length}.");
            Check(current && linked && code.Models.Any(m => m.Default), "独立连接核对本机登录、模型清单和已关联的联调项目");
            Check(code.Tools.Contains("bothead"), "当前核心已列出本机对话工具");
            var marks = store.Read(s => s.LocalRuns);
            Check(busy ? code.External.Single().Id == j.Thread && marks.Length == 1 && marks[0].Thread == j.Thread &&
                    marks[0].Turn == j.Turn && marks[0].Pending && marks[0].Started > 0 :
                    code.External.Length == 0 && marks.Length == 0,
                busy ? "测试观察器只跟踪已有联调回合，未误判结束" : "已完成回执不会被重新登记为活动");
            Check(notices == 0 && store.Read(s => s.Jobs.Count == 0), "测试副本未接单，也未重复产生完成通知");
        }
        await Verify(true);
        var ensure = await client.Locate(j);
        ensure();
        client.InvalidateAccount();
        Check(Denied(ensure), "用于返回原线程的定位结果在账号清单失效后立即失效");
        Check(!client.Info.LoggedIn && client.Info.Tools.Length == 0 && client.Available.Length == 0 &&
            client.Info.External.All(t => t.Id.StartsWith("pending-")), "清空测试进程的临时清单后不保留旧标题或工具");
        await Verify(false);
        var latest = await client.Locate(j);
        latest();
        Check(store.Read(s => s.Jobs.Count == 0) && notices == 0, "只读核对当前账号、核心项目和原目录，不打开应用或重新派活");
        var proof = await client.Check(j);
        Check(proof.IsFor(j) && proof.Verified && (busy ? proof.SpanMs == null : proof.ObservedState == "completed"),
            "清单重新核实后仍能定位同一项目、原线程与指定回合");
        if (!busy)
        {
            var answer = await client.ReadResult(j);
            Check(!string.IsNullOrWhiteSpace(answer) && answer == await client.ReadResult(j with { NativeProject = "" }),
                "原项目与本轮派活消息匹配后读回答复，缺少历史项目号时仍核对当前项目和目录");
            bool refused = false;
            try { await client.ReadResult(j with { Id = Id() }); }
            catch (InvalidOperationException e) when (e.Message.Contains("派活消息")) { refused = true; }
            Check(refused, "即使指定线程和回合都存在，派活消息编号不一致时不返回答案");
            refused = false;
            try { await client.Locate(j with { NativeProject = Guid.NewGuid().ToString() }); }
            catch (InvalidOperationException) { refused = true; }
            Check(refused && notices == 0, "错误项目不能用于打开原线程，没有触发提醒");
        }
        Console.WriteLine("Independent inventory verified");
    }
}
