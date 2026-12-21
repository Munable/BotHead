using System.Windows;
using System.Windows.Controls;
using static BotHead.Ui;

namespace BotHead;

internal enum HandoffStep
{
    Controlling, Returning, Checking, Paused, Advanced, Unconfirmed, Continuing, Offline
}

internal sealed class HandoffBar
{
    readonly TextBlock state = Text("", 12, "Amber", true);
    readonly TextBlock name = Text("", 14, "Ink", true);
    readonly TextBlock hint = Text("", 12, "Sub");
    readonly Button inspect, act;
    readonly Border badge;
    readonly Border accent = new() { Width = 3, CornerRadius = new(1.5) };
    internal readonly Border Root;
    internal HandoffStep Step
    {
        get; private set;
    }
    (string Id, HandoffStep Step, string Title, string Note)? last;

    internal HandoffBar(Action details, Func<Task> onClick)
    {
        inspect = Btn("工作详情", details, "Quiet");
        act = AsyncBtn("", onClick, "Secondary");
        act.FontSize = inspect.FontSize = 13;
        act.Padding = inspect.Padding = new(11, 6, 11, 6);
        badge = new Border
        {
            Background = Brush("CautionSoft"),
            Padding = new(8, 5, 8, 5),
            CornerRadius = new(6),
            Child = state,
            VerticalAlignment = VerticalAlignment.Center
        };
        Root = Box(Docked(accent.Space(0, 0, 11).DockAt(Dock.Left), Row(inspect, act.Space(6)).DockAt(Dock.Right),
            badge.Space(0, 0, 12).DockAt(Dock.Left), Stack(name, hint.Space(0, 2)).Space(0, 0, 8)), 9);
        Root.Padding = new(0, 8, 12, 8);
        Root.Background = Brush("Pane");
        Root.CornerRadius = new(6);
        Root.Space(14, 0, 16, 9);
        System.Windows.Automation.AutomationProperties.SetLiveSetting(Root, System.Windows.Automation.AutomationLiveSetting.Polite);
        Root.Visibility = Visibility.Collapsed;
    }
    internal static bool Matches(Job? current, Job saved, string owner) =>
        current is { State: "paused" } && saved.State == "paused" &&
        current.Owner == owner && current.Id == saved.Id && current.Owner == saved.Owner &&
        current.Thread != "" && current.Thread == saved.Thread && current.Turn != "" && current.Turn == saved.Turn &&
        current.Request.Client == saved.Request.Client && current.Request.Project == saved.Request.Project &&
        current.NativeProject == saved.NativeProject;

    internal static HandoffStep Read(Job paused, NativeCheck check)
    {
        if (!check.IsFor(paused) || paused.State != "paused")
            return HandoffStep.Unconfirmed;
        if (check.Result == "advanced")
            return HandoffStep.Advanced;
        return check.Verified && check.ObservedState == "interrupted" ? HandoffStep.Paused : HandoffStep.Unconfirmed;
    }
    internal void Hide()
    {
        last = null;
        Root.Visibility = Visibility.Collapsed;
        name.ToolTip = hint.ToolTip = null;
        state.Text = name.Text = hint.Text = "";
        System.Windows.Automation.AutomationProperties.SetName(Root, "");
    }
    internal void Show(Job job, HandoffStep step, string note = "")
    {
        if (last == (job.Id, step, job.Request.Title, note))
            return;
        last = (job.Id, step, job.Request.Title, note);
        Step = step;
        Root.Visibility = Visibility.Visible;
        var (label, instruction, button) = step switch
        {
            HandoffStep.Controlling => ("工作暂停", "交还并继续会让 AI 回到原线程工作。", "交还并继续"),
            HandoffStep.Returning => ("正在交还", "本机已停止输入，正在等待对方确认。", ""),
            HandoffStep.Checking => ("核对线程", "正在核对原线程的最新进度。", ""),
            HandoffStep.Paused => ("工作暂停", "已核对原线程，可以在同一条对话里继续。", "继续原线程"),
            HandoffStep.Advanced => ("回合已变", "原线程已有新进展。请查看详情，避免重复执行。", ""),
            HandoffStep.Continuing => ("准备继续", "先核对交还状态和原线程，再请求继续。", ""),
            HandoffStep.Offline => ("待确认", "连接或控制权有变化，恢复后请重新核对。", ""),
            _ => ("待确认", "还不能确定工作是否暂停。请先核对原线程。", "重新核对")
        };
        bool confirmed = step == HandoffStep.Paused;
        bool progress = step is HandoffStep.Checking or HandoffStep.Continuing or HandoffStep.Returning;
        badge.Background = Brush(progress ? "AccentSoft" : "CautionSoft");
        state.Foreground = accent.Background = Brush(progress ? "Blue" : "Amber");
        act.Style = (Style)act.FindResource(confirmed ? "Positive" : "Secondary");
        act.ToolTip = step == HandoffStep.Controlling ? "先停止操作，确认交还并核对原线程，只继续这项工作。" :
            confirmed ? "仅在本轮仍暂停时续作。原线程有变化时会停下。" : "仅核对，不发送新要求。";
        state.Text = label;
        System.Windows.Automation.AutomationProperties.SetName(Root, label + "，" + job.Request.Title + "。" + instruction);
        name.Text = job.Request.Title;
        name.ToolTip = job.Request.Title + "   /   " + AppName(job.Request.Client) + "   /   " + job.Request.Project;
        hint.Text = instruction;
        hint.ToolTip = note == "" ? instruction : instruction + "\n" + note;
        inspect.Visibility = step is HandoffStep.Controlling or HandoffStep.Returning or HandoffStep.Continuing ?
            Visibility.Collapsed : Visibility.Visible;
        act.Visibility = button == "" ? Visibility.Collapsed : Visibility.Visible;
        act.Content = button;
    }
}
