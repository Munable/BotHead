using System.IO;
using BotHead;
using System.Net;
using System.Net.Sockets;
using System.Text.Json.Nodes;
using static BotHead.Util;

internal static partial class Tests
{
    static int count;
    static void Check(bool ok, string label)
    {
        if (!ok)
            throw new Exception("FAIL " + label);
        Console.WriteLine("PASS " + (++count) + "  " + label);
    }
    static async Task Until(Func<bool> check, int ms = 4500)
    {
        var start = Environment.TickCount64;
        while (!check() && Environment.TickCount64 - start < ms)
            await Task.Delay(35);
        if (!check())
            throw new Exception("condition timed out");
    }
    static int Free()
    {
        using var socket = new TcpListener(IPAddress.Loopback, 0);
        socket.Start();
        return ((IPEndPoint)socket.LocalEndpoint).Port;
    }
    static async Task Main(string[] args)
    {
        if(args is ["--private-kit",var build,var zip])
        {
            string exe=Path.GetFullPath(build),target=Path.GetFullPath(zip);
            Require(Path.GetFileName(exe)=="BotHead.exe" && File.Exists(exe) &&
                System.Diagnostics.FileVersionInfo.GetVersionInfo(exe).ProductVersion==Util.Version &&
                Path.GetExtension(target)==".zip" && !StudioFolder.Inside(target,Path.GetDirectoryName(exe)!),
                "请使用同版本的发行程序，指定一个独立的私密目录。");
            using var file=File.OpenRead(exe);
            var digest=Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(file));
            Require((digest+"  BotHead.exe").Equals(File.ReadAllText(exe+".sha256").Trim(),StringComparison.OrdinalIgnoreCase),
                "程序校验失败。");
            PersonalInstall.NewOwner(target,exe);
            Console.WriteLine("已生成一份个人安装包，请勿转发。");
            return;
        }
        if(args is ["--station-discovery",var discovery])
        {
            await StationDiscovery(Path.GetFullPath(discovery));
            return;
        }
        if(args is ["--join-ui",var part,var captures,var lanPort,var counterpart])
        {
            JoinUi(part,Path.GetFullPath(captures),int.Parse(lanPort),counterpart);
            return;
        }
        if(args is ["--submission-approval"])
        {
            await SubmissionApprovalCases();
            return;
        }
        if(args is ["--workflow-host"])
        {
            await WorkflowHost();
            return;
        }
        if(args is ["--my-connections",var preview])
        {
            StudioUiCases(Path.GetFullPath(preview),true);
            return;
        }
        if(args is ["--connections",var connectionsOutput])
        {
            await ConnectionCases(Path.GetFullPath(connectionsOutput));
            return;
        }
        if(args is ["--connection-summary"])
        {
            var b=ResourceVault.Local().Read();
            Console.WriteLine(System.Text.Json.JsonSerializer.Serialize(new{
                b.Sequence,b.UltraHidden,custom=b.Added.Count,room=b.Folder!=null,active=b.Work.Count(x=>x.Active),
                slots=b.Slots.Count(s=>s.Alive),scheduled=b.AutoRead.Count,
                stock=ResourceBook.Stock.Where(x=>b.Enabled(x)).Select(s=>new{s.Key,workflow=b.Workflow(s),linked=b.Connections.ContainsKey(s.Key),
                    last=b.Connections.GetValueOrDefault(s.Key)?.CheckedAt,issue=b.Connections.GetValueOrDefault(s.Key)?.Issue,
                    matched=b.Connections.GetValueOrDefault(s.Key)?.AccountKey!=null})}));
            return;
        }
        if(args is ["--station-mcp",var mcpRoot])
        {
            await StationMcp(Path.GetFullPath(mcpRoot));
            return;
        }
        if(args is ["--station-processes",var processRoot])
        {
            await StationProcesses(Path.GetFullPath(processRoot));
            return;
        }
        if(args is ["--station-loopback-worker",var workerKey,var workerPort] && StationFiles.ValidHash(workerKey)
            && int.TryParse(workerPort,out int testPort) && testPort is >=1024 and <=65535)
        {
            await StationLoopbackWorker(workerKey,testPort);
            return;
        }
        if(args is ["--station-routing",var routingRoot])
        {
            await StationRouting(Path.GetFullPath(routingRoot));
            return;
        }
        if(args is ["--station-recovery",var stationRoot])
        {
            await StationRecovery(Path.GetFullPath(stationRoot));
            return;
        }
        if(args is ["--station-process",var input,var processOutput])
        {
            // A test-only approved file processor. No command or script is accepted.
            var bytes=await File.ReadAllBytesAsync(input);
            if(bytes[0]==0)await Task.Delay(18000);
            await using var dest=new FileStream(processOutput,FileMode.CreateNew,FileAccess.Write,FileShare.None);
            await dest.WriteAsync(bytes);
            return;
        }
        if(args is ["--station-render",var renderShots])
        {
            if(string.IsNullOrEmpty(Environment.GetEnvironmentVariable("BOTHEAD_TEST_BLENDER")))
                Console.WriteLine("SKIP station render, set BOTHEAD_TEST_BLENDER to include it.");
            else StationUiCases(Path.GetFullPath(renderShots),render:true);
            return;
        }
        if(args is ["--station-journey",var journeyShots])
        {
            StationUiCases(Path.GetFullPath(journeyShots),true);
            return;
        }
        if(args is ["--station-copy-fixture",var source,var result])
        {
            // Only used by the isolated UI journey. Keep the actual child
            // process alive until the host is disconnected and reconnected.
            var data=await File.ReadAllBytesAsync(source);
            if(data[0]==0)await Until(()=>File.Exists(result+".ready"),85000);
            if(data[0]==2){Environment.ExitCode=7;return;}
            await using var testOutput=new FileStream(result,FileMode.CreateNew,FileAccess.Write,FileShare.None);
            await testOutput.WriteAsync(data);
            return;
        }
        if(args is ["--station-ui",var stationShots])
        {
            StationUiCases(Path.GetFullPath(stationShots));
            return;
        }
        if(args is ["--station",var stationPath])
        {
            await StationCases(Path.GetFullPath(stationPath));
            return;
        }
        if (args is ["--studio"])
        {
            await StudioCases();
            return;
        }
        if (args is ["--studio-ui", var location])
        {
            StudioUiCases(location);
            return;
        }
        if (args is ["--resource-ui", var shots])
        {
            ResourceUiCases(shots);
            return;
        }
        if (args is ["--resources"])
        {
            await ResourceCases();
            return;
        }
        if (args is ["--store-writes", var tries])
        {
            int n = int.Parse(tries);
            Require(n is >= 1 and <= 300, "请选择 1 至 300 轮");
            StoreWrites(Path.Combine(Path.GetTempPath(), "BotHead-Tests"), n);
            return;
        }
        if (args is ["--check-own-event-filter"])
        {
            CheckOwnEventFilter();
            return;
        }
        if (args is ["--software", .. var remainder])
        {
            System.Windows.Media.RenderOptions.ProcessRenderMode = System.Windows.Interop.RenderMode.SoftwareOnly;
            args = remainder;
        }
        if (args is ["--mcp-probe-fixture" or "--mcp-full-fixture", var isolatedPipe] && System.Text.RegularExpressions.Regex.IsMatch(isolatedPipe, @"^BotHead\.test\.[0-9a-fA-F]{32}\z"))
        {
            await Bridge.Mcp(isolatedPipe,full:args[0]=="--mcp-full-fixture");
            return;
        }
        if (args is ["--window-clock", var clockName, var clockSeconds, var clockDir])
        {
            WatchClock(clockName, int.Parse(clockSeconds), clockDir);
            return;
        }
        if (args is ["--ue-window", var executable, var appId, var run, var frameCount, var maximum, var cap])
        {
            StartUnrealWindow(executable, int.Parse(appId), run, int.Parse(frameCount), int.Parse(maximum), int.Parse(cap));
            return;
        }
        if (args is ["--observe-ue", var ue, var client, var label])
        {
            await ObserveUnreal(int.Parse(ue), int.Parse(client), label);
            return;
        }
        if (args is ["--resume-lab-watch", var previousOut, var nextOut])
        {
            await LocalObservation(nextOut, null, previousOut);
            return;
        }
        if (args is ["--local-lab-turn", var localOut])
        {
            await LocalObservation(localOut);
            return;
        }
        if (args is ["--watch-lab-turn", var observedJob, var observedOut])
        {
            await LocalObservation(observedOut, observedJob);
            return;
        }
        if (args is ["--soak-handoff" or "--soak-control", var handoffRounds, var handoffPeriod, var handoffOut])
        {
            await HandoffCycles(int.Parse(handoffRounds), int.Parse(handoffPeriod), handoffOut, args[0] == "--soak-control");
            return;
        }
        if (args is ["--soak-status", var runs, var interval, var outdir])
        {
            await SyncCycles(int.Parse(runs), int.Parse(interval), outdir);
            return;
        }
        if (args is ["--endurance" or "--render", var seconds])
        {
            Require(int.TryParse(seconds, out int duration) && duration is >= 6 and <= 43200, "时长应为 6 到 43200 秒");
            await PreviewEndurance(duration, args[0] == "--endurance");
            return;
        }
        if (args is ["--verify-agy-answer", var desktopId, var expectedHash])
        {
            VerifyAntigravityAnswer(desktopId, expectedHash);
            return;
        }
        if (args is ["--verify-files", var fileId])
        {
            VerifyFilesInLab(fileId);
            return;
        }
        if (args is ["--verify-pauses"])
        {
            await VerifyHistoricalPauses();
            return;
        }
        if (args is ["--inspect-local-finish", var observedId, var observedTurn])
        {
            await InspectLocalFinish(observedId, observedTurn);
            return;
        }
        if (args is ["--verify-inventory", var isolated])
        {
            await VerifyInventory(isolated);
            return;
        }
        if (args is ["--verify-live", var active])
        {
            await VerifyLive(active);
            return;
        }
        if (args is ["--verify-receipt", var job])
        {
            await VerifyReceipt(job);
            return;
        }
        if (args is ["--draw-cost", var measure])
        {
            DrawCost(int.Parse(measure));
            return;
        }
        if (args is ["--proof-card", var cardHash, var cardSeconds, var cardDir])
        {
            RunProofCard(cardHash, int.Parse(cardSeconds), Path.GetFullPath(cardDir));
            return;
        }
        if (args is ["--window-real-cost", var visibleCount])
        {
            CheckWindows(int.Parse(visibleCount), visible: true);
            return;
        }
        if (args is ["--surface-lifetime", var groups])
        {
            CheckWindows(int.Parse(groups), lifetime: true);
            return;
        }
        if (args is ["--surface-cost" or "--standby-cost", var windowCount])
        {
            CheckWindows(int.Parse(windowCount), args[0] == "--surface-cost", args[0] == "--standby-cost");
            return;
        }
        if (args is ["--surface-cost"])
        {
            CheckWindows(48, true);
            return;
        }
        if (args is ["--standby-cost"])
        {
            CheckWindows(48, false, true);
            return;
        }
        if (args is ["--window-cost", var period])
        {
            CheckWindows(int.Parse(period));
            return;
        }
        if (args is ["--cycle-delivery", var deliveryCount, var deliveryPeriod, var deliveryOut])
        {
            await DeliveryCycles(int.Parse(deliveryCount), int.Parse(deliveryPeriod), Path.GetFullPath(deliveryOut));
            return;
        }
        if (args is ["--soak-previews" or "--soak-regions", var previewRounds, var previewSeconds, var previewRoot])
        {
            SoakUi(int.Parse(previewRounds), int.Parse(previewSeconds), Path.GetFullPath(previewRoot),
                tray: false, show: false, reuse: true, regions: args[0] == "--soak-regions");
            return;
        }
        if (args is ["--soak-ui" or "--soak-tray" or "--soak-present" or "--soak-fixed", var cycles, var dwell, var output])
        {
            SoakUi(int.Parse(cycles), int.Parse(dwell), Path.GetFullPath(output), args[0] != "--soak-ui", args[0] == "--soak-present", args[0] == "--soak-fixed");
            return;
        }
        if (args is ["--guide-ui"])
        {
            GuideWindow();
            return;
        }
        if (args is ["--hold-ui"])
        {
            PreviewUi(hold: true);
            return;
        }
        if (args is ["--inspect-ui"])
        {
            PreviewUi(inspect: true);
            return;
        }
        if (args is ["--preview-ui" or "--watch-ui"])
        {
            PreviewUi(args[0] == "--watch-ui");
            return;
        }
        if (args is ["--cover-flow", var coverFolder])
        {
            ProfileLive(coverFolder, cover: true);
            return;
        }
        if (args is ["--viewer-flow", var flowFolder])
        {
            ProfileLive(flowFolder, true);
            return;
        }
        if (args is ["--handoff-scenes", var takeShots])
        {
            ProfileLive(takeShots, handoff: true, scenes: true);
            return;
        }
        if (args is ["--studio-scenes", var scenesFolder])
        {
            ProfileLive(scenesFolder, scenes: true);
            return;
        }
        if (args is ["--studio-review", var studioFolder])
        {
            ProfileLive(studioFolder, review: true);
            return;
        }
        if (args is ["--profile-live", var liveFolder])
        {
            ProfileLive(liveFolder);
            return;
        }
        if (args is ["--profile-ui", var folder])
        {
            ProfileUi(folder);
            return;
        }
        if (args is ["--view-sources", var samples, var capturePath])
        {
            Sources(int.Parse(samples), Path.GetFullPath(capturePath));
            return;
        }
        if (args is ["--live-window"])
        {
            LiveWindow();
            return;
        }
        if (args is ["--cursor-check"])
        {
            CursorCases();
            DisplayCases();
            return;
        }
        var temp = Path.Combine(Path.GetTempPath(), "BotHead-Tests", Id());
        Directory.CreateDirectory(temp);
        Console.WriteLine(temp);
        if (args is ["--cycle-alias", var aliasCount])
        {
            await AliasCycles(temp, int.Parse(aliasCount));
            return;
        }
        StoreWrites(temp);
        PreviewSwitchCases(temp);
        PreviewCoverCases(temp);
        await Connections(temp);
        await ListenerCases(temp);
        await SleepCases(temp);
        await MultiplePeers(temp);
        await TargetCases(temp);
        await AliasCycles(temp, 6);
        await StatusCases(temp);
        NoticeCases(temp);
        PowerCases(temp);
        await JournalCases(temp);
        await ArchiveCases(temp);
        await LostResume(temp);
        await SyncReceipts(temp);
        await SlowReceipts(temp);
        await DeliveryCases(temp);
        await TakeoverReview(temp);
        await LocalBridge(temp);
        await FileEvidence(temp);
        Leases();
        await InterruptedInput();
        CursorCases();
        DisplayCases();
        Presentation();
        WpfRegression(temp);
        Privacy(temp);
        Native();
        await WriterCases();
        ServiceRules(temp);
        RecoveryCases();
        await Scheduling(temp);
        await SubmissionRaces(temp);
        Console.WriteLine($"All {count} checks passed");
    }
    static async Task Connections(string root)
    {
        Check(Lan.Private(IPAddress.Parse("192.168.90.1")) && !Lan.Private(IPAddress.Parse("1.1.1.1")) && !Lan.Private(IPAddress.Loopback), "仅私网地址");
        Check(Lan.ReadAddress(" 192.168.50.143 ").Equals(IPAddress.Parse("192.168.50.143")) &&
            Denied(() => Lan.ReadAddress("192.168.2")) && Denied(() => Lan.ReadAddress("1.1.1.1")) &&
            Denied(() => Lan.ReadAddress("localhost")) && Denied(() => Lan.ReadAddress("10.0.0.1:47835")),
            "手动地址只接受完整的私网 IPv4");
        var a = new Store(Path.Combine(root, "a"));
        var b = new Store(Path.Combine(root, "b"));
        using var ka = new Identity(a.Root);
        using var kb = new Identity(b.Root);
        using var reread = new Identity(b.Root);
        Check(ka.Key != kb.Key && kb.Key == reread.Key, "身份隔离与 DPAPI 回读");
        int port = Free();
        using var na = new Network(a, ka, Free(), true);
        using var nb = new Network(b, kb, port, true);
        na.Start();
        nb.Start();
        await Task.Delay(150);
        na.Handle = nb.Handle = (link, op, data) => Task.FromResult<object>(new { op, data });
        async Task<bool> TryJoin()
        {
            try
            {
                await na.Join(IPAddress.Loopback, kb.Key, true, port);
                return true;
            }
            catch (Exception e) { Console.WriteLine("联调预期拒绝 · " + e.GetType().Name); return false; }
        }
        Check(!await TryJoin() && nb.Online.Length == 0, "未开启配对时拒绝陌生证书");
        string c1 = "", c2 = "";
        na.Confirm = pair => { c1 = pair.Code; return Task.FromResult<Access?>(new(true)); };
        nb.Confirm = pair => { c2 = pair.Code; return Task.FromResult<Access?>(null); };
        nb.PairMode(true);
        Check(!await TryJoin() && a.Find(kb.Key) == null && b.Find(ka.Key) == null, "单方拒绝不留配对");
        long tick = 777;
        var simulated = new PairWindow(() => tick);
        Check(PairWindow.Time(simulated.Remaining) == "03:00" && PairWindow.Time(119001) == "02:00",
            "配对和两端核对倒计时按秒向上取整");
        tick += 179999;
        Check(simulated.Remaining == 1 && PairWindow.Time(simulated.Remaining) == "00:01", "配对倒计时最后一毫秒仍显示一秒");
        tick++;
        Check(simulated.Remaining == 0 && PairWindow.Time(simulated.Remaining) == "00:00", "超过三分钟不再接受配对");
        var oldB = nb.BeginPairing();
        var oldA = na.Invitation!;
        var prompt = new TaskCompletionSource<Pairing>(TaskCreationOptions.RunContinuationsAsynchronously);
        var answer = new TaskCompletionSource<Access?>(TaskCreationOptions.RunContinuationsAsynchronously);
        nb.Confirm = pair => { prompt.TrySetResult(pair); return answer.Task; };
        var delay = TryJoin();
        var asked = await prompt.Task.WaitAsync(TimeSpan.FromSeconds(8));
        Check(asked.Remaining!() is > 0 and <= 120000 && na.Valid(oldA), "连接尝试不重置本轮邀请，设备核对最多两分钟");
        nb.ClosePairing(oldB);
        var again = nb.BeginPairing();
        nb.ClosePairing(oldB);
        bool closed = asked.Remaining() == 0;
        answer.SetResult(new(true, true, true));
        bool result = await delay;
        Check(closed && !result && !nb.Valid(oldB) && nb.Valid(again) && a.Find(kb.Key) == null && b.Find(ka.Key) == null,
            "关闭后重开邀请，上一轮迟到的操作不能配对或关闭新窗口");
        na.ClosePairing(oldA);
        bool invalid = false;
        try
        {
            await na.Join(IPAddress.Loopback, kb.Key, true, port, oldA);
        }
        catch (InvalidOperationException) { invalid = true; }
        Check(invalid && !na.PairingOpen && nb.Valid(again), "旧窗口的连接按钮不能延长或重新打开配对");
        nb.Confirm = pair => { c2 = pair.Code; return Task.FromResult<Access?>(new(false, true)); };
        await na.Join(IPAddress.Loopback, kb.Key, true, port);
        await Until(() => nb.Online.Length == 1);
        Check(c1 == c2 && c1.Length == 14 && a.Find(kb.Key)!.Grant.Jobs && !b.Find(ka.Key)!.Grant.Jobs, "双方指纹一致，授权按方向分离");
        var first = na.Get(kb.Key)!;
        var expired = Id();
        first.Ended(expired);
        Check(first.Revoked(expired) && !first.Revoked(Id()), "旧交还回执只终止同一租约");
        string latest = Id();
        first.Ended(latest, "本机先收回");
        first.Ended(expired, "上一轮迟到");
        first.Ended(latest, "重复通知");
        Check(first.Revoked(latest) && first.EndedReason(latest) == "本机先收回" &&
            first.Revoked(expired), "重复的收回通知不覆盖原始原因");
        first.ViewStopped(3);
        first.ViewStopped(2);
        Check(first.AwaitingViewStatus(2) && !first.AwaitingViewStatus(3), "暂停通知使在途旧画面无效，乱序到达不倒退");
        var calls = Enumerable.Range(0, 8).Select(async i => (await first.Call("test", new { i }))["data"].Num("i") == i);
        Check((await Task.WhenAll(calls)).All(b => b), "双向通道并发请求对应");
        Check((await nb.Get(ka.Key)!.Call("reverse")).Str("op") == "reverse", "反向请求");
        first.Dispose();
        await Until(() => nb.Online.Length == 0);
        var previous = a.Find(kb.Key)! with
        {
            Address = "192.168.1.35"
        };
        a.Change(s => s.Friends[kb.Key] = previous);
        var c = new Store(Path.Combine(root, "c"));
        using var kc = new Identity(c.Root);
        int otherPort = Free();
        using var nc = new Network(c, kc, otherPort, true);
        nc.PairMode(true);
        nc.Start();
        int approvals = 0;
        nc.Confirm = na.Confirm = _ => { approvals++; return Task.FromResult<Access?>(null); };
        await Task.Delay(150);
        bool rejected = false;
        try
        {
            await na.Reconnect(kb.Key, IPAddress.Loopback, otherPort);
        }
        catch (Exception) { rejected = true; }
        Check(rejected && approvals == 0 && a.Find(kb.Key) == previous && !na.PairingOpen && a.Find(kc.Key) == null && nc.Online.Length == 0,
            "新地址对应其他设备时拒绝，不修改旧记录或发起配对");
        await Task.WhenAll(na.Reconnect(kb.Key, IPAddress.Loopback, port), na.Reconnect(kb.Key, IPAddress.Loopback, port));
        var after = na.Get(kb.Key)!;
        Check(after.Session != first.Session && na.Online.Length == 1, "同时重试只保留一个新会话");
        Check(a.Find(kb.Key) is { Address: "127.0.0.1" } verified && verified.Grant == previous.Grant && approvals == 0 && !na.PairingOpen,
            "核对通过后更新旧地址，沿用双方最初授权");
        await na.Reconnect(kb.Key, IPAddress.Loopback, otherPort);
        Check(na.Get(kb.Key) == after, "已自动连回时手动恢复不会中断会话");
        nb.Forget(ka.Key);
        await Until(() => na.Online.Length == 0);
        Check(!await TryJoin() && b.Find(ka.Key) == null, "撤销后拒绝重连");
    }
}
