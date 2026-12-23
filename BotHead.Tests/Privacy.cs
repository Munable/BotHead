using BotHead;
using static BotHead.Util;

internal static partial class Tests
{
    static void Privacy(string temp)
    {
        var path = Path.Combine(temp, "privacy");
        using var studio = new Studio(path);
        var friend = new Friend("test", "Beta", "192.168.12.1", new(true, true, true), "Beta");
        var noView = new Friend("noview", "Gamma", "192.168.12.2", new(true, false, false), "Gamma");
        var job = new Job("test-job", friend.Id, new("sample", "lab", "demo", "private goal"), "done", "目录 C:\\private 遇到故障", 1, 2, Root: "C:\\private",
            CompletedTools: ["project-only / tool"], ToolIssues: [new("private / render", "denied")]);
        studio.Store.Change(s =>
        {
            s.Friends[friend.Id] = friend;
            s.Friends[noView.Id] = noView;
            s.Jobs[job.Id] = job;
        });
        var hub=studio.Hub!;
        Check(studio.GrantFor(friend.Id)==new Access(),"固定主机拒绝旧配对反向接单和控屏");
        hub.Configure(hub.Plan with {Controller=friend.Id});
        Check(studio.GrantFor(friend.Id)==new Access(),"指定主机后仍需单独开放原生 AI 和桌面");
        hub.Permissions(friend,friend.Grant);
        Check(studio.GrantFor(friend.Id) == friend.Grant, "仅指定主机取得明确授予的权限");
        var continuation = WorkHistory.Followup(job.Id);
        Check(continuation.Contains(job.Id) && !continuation.Contains(friend.Name) && !continuation.Contains(job.Request.Goal) &&
            !continuation.Contains(job.Root), "续作提示指定原任务，不复制电脑名、目标、目录或原会话");
        var health = Obj(Health.Snapshot(studio));
        var json = health.ToJsonString();
        Check(!json.Contains("private goal") && !json.Contains("test-job") && !json.Contains("192.168.") &&
            health["peers"]!.AsArray().All(p => !p.Flag("fresh") && p.Num("age") == -1), "本机自检省略工作内容、任务号与地址，未知时间不当作刚刚确认");
        studio.SetReserved(true);
        Check(studio.Status(friend.Id).Reserved && new Store(path).Read(s => s.Reserved) && studio.GrantFor(friend.Id).View,
            "托盘和看板共用自用开关，保留观看授权");
        studio.SetReserved(false);
        studio.PauseSharing(true);
        var state = studio.Status(friend.Id);
        Check(state.SharingPaused && !state.Allowed.View && !state.Allowed.Control && state.Allowed.Jobs && !state.Reserved, "暂停画面、键鼠时保持工作与队列通道");
        Check(new Store(path).Read(s => s.SharingPaused && s.Friends["test"].Grant.View), "隐私开关跨进程保留，原授权不变");
        studio.PauseSharing(false);
        var restored = studio.Status(friend.Id);
        Check(restored.Allowed == friend.Grant && studio.GrantFor(noView.Id) == new Access() && restored.ViewRevision > state.ViewRevision, "恢复只按原权限，旧画面版本作废");
        Check(restored.Jobs.Single().Request.Goal == job.Request.Goal && studio.Status(noView.Id).Jobs.Length==0, "目标仅向发起端返回");
        studio.Store.Change(s => s.Friends[friend.Id] = friend with { Grant = new() });
        var summary = studio.Status(friend.Id);
        Check(summary.Jobs.Length==0 && summary.Projects.Length==0,"收回接单后不再发送任务和项目清单");
        Check(!Obj(summary).ToJsonString().Contains("private") && summary.Codex.External.Length==0,
            "收回接单后隐藏原生线程、工具和错误详情");
    }
}
