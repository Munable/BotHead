using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using static BotHead.Ui;

namespace BotHead;

// This dialog explains the peer's plan. It cannot itself stop a turn or
// grant input. Only the viewer can continue after rechecking the plan.
internal static class ControlReview
{
    internal static Window Create(Window? owner, string alias, string message, bool interrupt)
    {
        var window = Dialog("接管前确认", owner, 496);
        var target = Text(alias, 15, "Ink", true, true);
        var heading = Text(interrupt ? "接管会中断当前工作" : "接管这台电脑？", 22, "Ink", true, true);
        var device = Docked(Icon("\uE7F4", 17, "Sub").Space(0, 0, 10).DockAt(Dock.Left), target);
        var description = Text(message.Trim(), 14, "Ink", false, true);
        var text = Box(Stack(device, description.Space(0, 10)), 16, "MutedSoft");
        var help = Text(interrupt ? "接管范围是整个桌面。按 Esc 交还键鼠，工作不会自动继续。" : "接管范围是整个桌面。按 Esc 即可交还键鼠。", 13, "Sub", false, true);
        var cancel = Btn("保持只读", window.Close);
        cancel.IsCancel = true;
        var accept = Btn(interrupt ? "中断本轮并接管" : "确认接管整机", () => window.DialogResult = true, "Release");
        AutomationProperties.SetHelpText(accept, alias + "。" + message);
        var actions = Row(cancel, accept.Space(10));
        actions.HorizontalAlignment = HorizontalAlignment.Right;
        var body = Stack(heading, text.Space(0, 15), help.Space(1, 12));
        var content = Docked(actions.Space(24, 19, 24, 22).DockAt(Dock.Bottom), Scroll(body.Space(24, 22, 24)));
        window.Background = content.Background = Brush("Pane");
        window.Content = content;
        KeyboardNavigation.SetTabNavigation(content, KeyboardNavigationMode.Cycle);
        window.ContentRendered += (_, _) => cancel.Focus();
        window.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                e.Handled = true;
                window.Close();
            }
        };
        return window;
    }
}
