using System.Windows;
using System.Windows.Controls;
using static BotHead.Ui;
namespace BotHead;

internal static partial class Lab
{
    internal static volatile TestSurface? Surface;
    internal static volatile bool FixtureRequired;
    internal static Dashboard? Dashboard;
    internal static void Attach(Studio studio, Dashboard dashboard, bool fixture)
    {
        Dashboard = dashboard;
        FixtureRequired = fixture;
        if (fixture)
            Surface = new TestSurface();
    }
    // Local test pipe only. An ordinary exit can only be requested from the
    // exact process, project and finished lab thread supplied by the test.
    internal static async Task<object> CheckApp(Studio studio, JsonObject args)
    {
        string action = args.Str("action");
        Require(action is "check" or "close", "仅联调检查及关闭");
        Require(!studio.Queue.Active && !studio.Service.Busy && !studio.Control.Busy, "仍有工作或控制");
        var job = studio.Store.FindJob(args.Str("id"));
        Require(job is { State: "done", Request.Project: "lab", Request.Client: "antigravity" } && job.Thread != "", "非联调会话");
        var binding = studio.Store.Read(s => s.Projects["lab"]);
        Require(binding.AgyProject == job!.NativeProject && binding.Root == job.Root, "联调项目已改变");
        using var process = Clients.AppProcess("antigravity");
        Require(process != null && process.Id == args.Num("pid") && process.StartTime.ToString("yyyy-MM-dd HH:mm:ss") == args.Str("started"), "并非本轮启动的联调进程");
        var native = new AntigravityDesktop(process!.MainWindowHandle, binding.Root);
        var view = native.Inspect(job.Turn);
        Require(view.Linked && view.HasPrompt && view.Thread == job.Thread && view.ProjectId == binding.AgyProject &&
            view.State == "answered" && !view.Busy && !view.Draft && view.Detail == "", "当前不是空闲的联调会话");
        await studio.Agy.Refresh();
        Require(studio.Agy.Info.Available && !studio.Agy.Info.OtherWork, "桌面状态已改变");
        return studio.Service.Submit(studio.Identity.Key, "antigravity", action, Id());
    }
    public static async Task<object> View(string size)
    {
        var dashboard = Dashboard ?? throw new InvalidOperationException("没有联调窗口");
        return await dashboard.Dispatcher.InvokeAsync<object>(() => dashboard.LabLayout(size));
    }
}
