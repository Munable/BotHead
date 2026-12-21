using BotHead;
using System.Diagnostics;

internal static partial class Tests
{
    static void RecoveryCases()
    {
        var run = new ClientRun("codex", @"C:\Lab\Client.exe", 1234, 133500000000000123);
        var xml = $"""
        <Event xmlns="http://schemas.microsoft.com/win/2004/08/events/event">
          <System><Provider Name="Application Error"/><EventID>1000</EventID></System>
          <EventData>
            <Data Name="ExceptionCode">c0000005</Data>
            <Data Name="ProcessId">0x{run.Process:x}</Data>
            <Data Name="ProcessCreationTime">0x{run.Created:x}</Data>
            <Data Name="AppPath">{run.Path}</Data>
          </EventData>
        </Event>
        """;
        Check(run.Matches(xml) && run.Matches(xml.Replace("0x4d2", "1234")) &&
            !run.Matches(xml.Replace("Client.exe", "Other.exe")) &&
            !(run with
            {
                Created = run.Created + 1
            }).Matches(xml) && !(run with
            {
                Process = 33
            }).Matches(xml),
            "故障记录同时核对程序路径、进程编号和创建时间，拒绝复用的进程号");
        Check(!run.Matches(xml.Replace("Application Error", "Other")) && !run.Matches(xml.Replace("1000", "1001")) &&
            !run.Matches(xml.Replace("c0000005", "0x0")) && !run.Matches(xml.Replace("c0000005", "缺失")) &&
            !run.Matches(xml.Replace("ProcessCreationTime", "OtherTime")) && !run.Matches("invalid"),
            "未识别来源、缺少故障证据或时间不符时保持关闭");
        var watch = new RecoveryWatch();
        long request = watch.Revision(run.Client);
        watch.Stop(run.Client);
        Check(!watch.Attach(run, request), "已要求关闭时，迟到的启动通知不会恢复监控");
        bool Start(ClientRun item) => watch.Attach(item, watch.Revision(item.Client));
        Check(Start(run) && !Start(run) && watch.Watching(run), "同一次启动只跟踪一次");
        var newer = run with
        {
            Created = run.Created + 500
        };
        Check(Start(newer) && watch.Finished(run, 1, true, true, 1) == RecoveryDecision.Ignore && watch.Watching(newer),
            "旧应用退出不能触发对新实例的恢复操作");
        Check(watch.Finished(newer, 0, true, true, 2) == RecoveryDecision.Ignore &&
            Start(run) && watch.Finished(run, 1, false, true, 3) == RecoveryDecision.Unconfirmed &&
            Start(run) && watch.Finished(run, 1, true, false, 4) == RecoveryDecision.Ignore,
            "正常退出、只有非零退出码或正在接管时不自动恢复");
        bool Attempt(long at, RecoveryDecision expect) => Start(run) && watch.Finished(run, 2, true, true, at) == expect;
        Check(Attempt(10, RecoveryDecision.Reopen) && Attempt(500, RecoveryDecision.Reopen) &&
            Attempt(35000, RecoveryDecision.Limit) && Attempt(300010, RecoveryDecision.Reopen),
            "同一应用五分钟最多尝试恢复两次，按单调时钟移出旧记录");
        var alt = run with
        {
            Client = "antigravity"
        };
        Check(Start(alt) && watch.Finished(alt, 1, true, true, 35001) == RecoveryDecision.Reopen &&
            watch.Finished(alt, 1, true, true, 35002) == RecoveryDecision.Ignore, "不同客户端的恢复次数独立，每个退出事件仅处理一次");
    }

    static void CheckOwnEventFilter()
    {
        using var process = Process.GetCurrentProcess();
        var run = ClientRun.Capture("fixture", process);
        Check(!run.HasFailure(), "Windows 只读故障查询可用，只查当前仍在运行的联调进程");
    }
}
