using System.Net;
using System.Text.Json;
using BotHead;
using static BotHead.Util;

internal static partial class Tests
{
    static async Task StatusCases(string root)
    {
        long clock = 100;
        var rows = Enumerable.Range(1, 30).Select(i => new Job("asset-" + i, "me", new("r-" + i, "lab", "灯塔预览 " + i, "仅检查当前项目的交班记录。"),
            "done", "已结束", 10, 120, Thread: "native-" + i, Turn: "turn-" + i, Started: 20, NativeMode: "默认")).ToArray();
        var sample = Candidate("pc", "场景") with
        {
            Jobs = rows
        };
        var server = new StatusPublisher(() => clock);
        var reader = new StatusReceiver();
        Device Poll(Device state) => server.Reply(state, Obj(reader.Request()));
        static Device Wire(Device state) => Obj(state).As<Device>();
        int Size(Device state) => JsonSerializer.SerializeToUtf8Bytes(new
        {
            reply = new string('a', 32),
            value = state
        }, Json).Length + 4;
        var plain = server.Reply(sample, new());
        Check(plain.Batch == null && reader.Read(Wire(sample), sample.Id).Jobs.Length == 30,
            "旧版请求始终收到完整状态，新版也能读取未协商复用的设备");
        var initial = Poll(sample);
        var begin = reader.Read(Wire(initial), sample.Id);
        var next = sample with
        {
            At = sample.At + 2000,
            State = "占用",
            Controller = "本机",
            Projects = [],
            Codex = sample.Codex with
            {
                Tools = [],
                External = [new("second", "工作", "", "", "工作中", "", 10)]
            }
        };
        var update = Poll(next);
        var seen = reader.Read(Wire(update), sample.Id);
        Check(initial.Batch is { Reused: false } && update.Batch is { Reused: true } && update.Jobs.Length == 0 &&
            update.Codex.Models.Length == 0 && seen.Batch == null && seen.Jobs == begin.Jobs && seen.Codex.Models == begin.Codex.Models &&
            seen.At == next.At && seen.State == "占用" && seen.Controller == "本机" && seen.Projects.Length == 0 &&
            seen.Codex.Tools.Length == 0 && seen.Codex.External.Length == 1,
            "重复状态复用记录和模型，仍逐次刷新控制、占用、工具、项目和原生线程");
        Check(Size(update) < Size(initial) / 5, "三十条合成回执下的重复状态包小于完整包的五分之一");
        Console.WriteLine($"Status bytes full={Size(initial)} reduced={Size(update)}");
        Check(Denied(() => new StatusReceiver().Read(Wire(update), sample.Id)) &&
            Denied(() => reader.Read(Wire(update with { Allowed = new(false) }), sample.Id)) &&
            Denied(() => reader.Read(Wire(update), sample.Id)) && Poll(sample).Batch is { Reused: false },
            "跨会话、授权不符或核对出错后禁止借用旧内容，要求完整状态");
        reader.Read(Wire(Poll(sample)), sample.Id);
        Check(Denied(() => reader.Read(Wire(Poll(sample) with { Jobs = rows }), sample.Id)) &&
            Denied(() => reader.Read(Wire(initial), "other")), "复用包不能夹带替代内容或变更身份");
        void Set(Device d) => reader.Read(Wire(Poll(d)), sample.Id);
        Set(sample);
        var changed = sample with
        {
            Jobs = rows.Select((j, i) => i == 2 ? j with { Reason = "修改回执" } : j).ToArray()
        };
        var changedPacket = Poll(changed);
        Check(changedPacket.Batch is { Reused: false } && reader.Read(Wire(changedPacket), sample.Id).Jobs[2].Reason == "修改回执",
            "同编号同时间的内容变化也会更新整组回执");
        bool Full(Device d)
        {
            var p = Poll(d);
            reader.Read(Wire(p), sample.Id);
            return p.Batch is { Reused: false };
        }
        Check(Full(changed with
        {
            ViewRevision = 1
        }) && Full(changed with
        {
            Allowed = new(false)
        }) &&
            Full(changed) && Full(changed with
            {
                Codex = changed.Codex with
                {
                    Models = []
                }
            }) && Full(changed),
            "共享版本、授权或模型目录变化会强制核对完整状态");
        clock += 60000;
        Check(Full(changed), "即使没有变化也按间隔刷新完整清单");

        int port = Free();
        using var tar = new Studio(Path.Combine(root, "batch-target"), port);
        var store = new Store(Path.Combine(root, "batch-reader"));
        using var identity = new Identity(store.Root);
        using var network = new Network(store, identity, Free(), true);
        network.Confirm = tar.Network.Confirm = _ => Task.FromResult<Access?>(new(true, true, true));
        tar.Store.Change(s => { foreach (var job in rows) s.Jobs.Add(job.Id, job with { Owner = identity.Key }); });
        tar.Network.PairMode(true);
        tar.Network.Start();
        await Task.Delay(150);
        await network.Join(IPAddress.Loopback, tar.Identity.Key, true, port);
        var source = network.Get(tar.Identity.Key)!;
        async Task<Device> Fetch() => source.Receiver.Read((await source.Call("status", source.Receiver.Request())).As<Device>(), tar.Identity.Key);
        long a = source.Downloaded;
        var full = await Fetch();
        long b = source.Downloaded;
        var again = await Fetch();
        long c = source.Downloaded;
        Console.WriteLine($"Status TLS full={b - a} reduced={c - b}");
        Check(full.Jobs.Length == 30 && again.Jobs == full.Jobs && source.Receiver.Complete == 1 &&
            source.Receiver.Reused == 1 && c > b && c - b < (b - a) / 4 && source.Uploaded > 0, "双向 TLS 上重复核对三十条回执，按实际收到的协议字节统计");
        var count = ProtocolTraffic.Read(source);
        Check(count.Downloaded == c && count.Full == 1 && count.Reused == 1 &&
            count.Line.Contains("已收 " + ProtocolTraffic.Size(c)) && count.Line.Contains("复用清单 1 次") &&
            !count.Line.Contains(identity.Key) && !count.Line.Contains(source.Session) && !count.Line.Contains(rows[0].Request.Goal) &&
            ProtocolTraffic.Size(1023) == "1023 B" && ProtocolTraffic.Size(1024) == "1 KiB" &&
            ProtocolTraffic.Size(1048576) == "1 MiB" && ProtocolTraffic.Size(4294967296) == "4 GiB",
            "本次连接信息只展示双向协议数据量及刷新次数，能统计大于四 GiB 的长连接");
        tar.Store.Change(s => s.Friends[identity.Key] = s.Friends[identity.Key] with { Grant = new() });
        var redacted = await Fetch();
        Check(!redacted.Allowed.Jobs && redacted.Jobs.All(j => j.Request.Goal == "" && j.Owner == "") &&
            source.Receiver.Complete == 2 && redacted.Batch == null && !Obj(redacted).ContainsKey("known") &&
            !Obj(redacted).ToJsonString().Contains("仅检查当前项目"),
            "撤销接单权限后立即完整更新，不复用包含任务目标的历史数据");
        var legacy = (await source.Call("status", null)).As<Device>();
        Check(legacy.Batch == null && legacy.Jobs.Length == 30 && legacy.Jobs.All(j => j.Owner == ""),
            "旧版在同一连接上单独查询也获得完整且已脱敏的回执");
    }
}
