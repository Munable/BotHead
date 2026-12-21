using BotHead;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using static BotHead.Util;

internal static partial class Tests
{
    static void HandoffCases(string? folder)
    {
        var task = new Job(Id(), "sender", new("pause", "lab", "灯塔关卡 · 晨雾和远景的能见度检查、预览及效果对比", "测试"),
            "paused", "原生中断", Now, Now, Guid.NewGuid().ToString(), Id(), NativeProject: "lab");
        var later = NativeCheck.For(task, "advanced", "后续要求已送达");
        var interrupted = NativeCheck.For(task, "verified", "核对通过", "interrupted");
        Check(HandoffBar.Matches(task, task, "sender") && !HandoffBar.Matches(task with
        {
            Turn = Id()
        }, task, "sender") &&
            !HandoffBar.Matches(task with
            {
                Owner = "someone"
            }, task, "sender") && !HandoffBar.Matches(task with
            {
                State = "running"
            }, task, "sender") &&
            !HandoffBar.Matches(task with
            {
                NativeProject = "other"
            }, task, "sender"),
            "交还后的收件、权限、线程、状态和项目须一致");
        Check(HandoffBar.Read(task, interrupted) == HandoffStep.Paused &&
            HandoffBar.Read(task, later) == HandoffStep.Advanced && HandoffBar.Read(task, interrupted with
            {
                Turn = "other"
            }) == HandoffStep.Unconfirmed &&
            HandoffBar.Read(task, interrupted with
            {
                ObservedState = "unconfirmed"
            }) == HandoffStep.Unconfirmed,
            "仅最新暂停回合可显示继续入口，其他回合和未确认的终态均需核对");
        var root = new StackPanel { Background = Ui.Brush("Back"), Width = 684 };
        List<HandoffBar> strips = [];
        foreach (var step in new[] { HandoffStep.Controlling, HandoffStep.Returning, HandoffStep.Checking, HandoffStep.Paused, HandoffStep.Advanced, HandoffStep.Unconfirmed, HandoffStep.Offline })
        {
            var strip = new HandoffBar(() => throw new Exception(), () => throw new Exception());
            strip.Show(task, step);
            root.Children.Add(strip.Root);
            strips.Add(strip);
        }
        root.Measure(new Size(684, 900));
        root.Arrange(new Rect(new Point(), root.DesiredSize));
        root.UpdateLayout();
        if (folder != null)
            Ui.Snapshot(root, Path.Combine(folder, "handoff-states.png"));
        bool Has(HandoffStep at, string expected) => Elements(strips.Single(b => b.Step == at).Root).OfType<Button>()
            .Any(b => b.Content is string text && text == expected && b.Visibility == Visibility.Visible);
        Check(Has(HandoffStep.Paused, "继续原线程") && Has(HandoffStep.Controlling, "交还并继续") &&
            Has(HandoffStep.Unconfirmed, "重新核对") && Has(HandoffStep.Advanced, "工作详情") &&
            !Has(HandoffStep.Advanced, "继续原线程") && !Has(HandoffStep.Offline, "继续原线程") &&
            !Has(HandoffStep.Controlling, "工作详情"), "窄屏接管、原回合停留、已推进、断线和待核对的操作彼此独立");
        Check(strips.All(s => s.Root.ActualHeight is > 40 and < 79) &&
            Elements(root).OfType<Button>().Where(b => b.Visibility == Visibility.Visible).All(b => b.ActualWidth >= 60),
            "最小放大窗口内交还状态行高度有界，续作入口可读");
        var old = strips[0];
        old.Hide();
        Check(old.Root.Visibility == Visibility.Collapsed && !Elements(old.Root).OfType<TextBlock>().Any(t => t.Text == task.Request.Title),
            "结束交接后移除上一项的文字");
    }
}
