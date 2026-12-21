using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using BotHead;
using Step = BotHead.FirstSteps.Stage;

internal static partial class Tests
{
    // Detached WPF controls only. These are not system clicks or account calls.
    static void PracticeChecks(Studio studio, Dashboard board, FrameworkElement root, Action<double,double> arrange, string? dir)
    {
        Button ButtonId(string id) => Elements(root).OfType<Button>().Single(b => AutomationProperties.GetAutomationId(b) == "BotHead." + id);
        Button ButtonName(string name) => Elements(root).OfType<Button>().Single(b => AutomationProperties.GetName(b) == name);
        static void Press(Button b) => b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        void Shot(string name)
        {
            if (dir != null)
                Ui.Snapshot(root, Path.Combine(dir, "learn-" + name + ".png"));
        }
        void Next(Step state, string name)
        {
            arrange(826, 529);
            var btn = ButtonId("Practice.Next");
            var pt = btn.TranslatePoint(new Point(), root);
            Check(board.Practice?.Current == state && btn.IsEnabled && btn.ActualWidth > 54 && btn.ActualHeight > 26 &&
                pt.X > 0 && pt.Y > 50 && pt.X + btn.ActualWidth <= root.ActualWidth && pt.Y + btn.ActualHeight <= root.ActualHeight &&
                Elements(root).OfType<ScrollViewer>().All(v => v.ScrollableHeight < 1), "窄屏练习步骤与入口完整可见 · " + name);
            Shot(name);
        }
        var before = studio.Store.Read(s => (s.Jobs.Count, s.Sent.Count, s.Friends.Count, s.Projects.Count));
        Press(ButtonId("Welcome.Practice"));
        Next(Step.Ask, "ask");
        arrange(1295, 796);
        Shot("wide");
        var request = ButtonId("Practice.Next");
        Press(request);
        Next(Step.Watch, "watch");
        Press(request);
        Check(board.Practice?.Current == Step.Watch, "上一步的迟到点击不跳过练习");
        Press(ButtonId("Practice.Next"));
        Next(Step.Pin, "pin");
        Press(ButtonName("练习 · 放大画面"));
        Next(Step.Enlarged, "large");
        Check(board.Practice!.Escape() && board.Practice.Current == Step.Pin, "演示里放大只看，Esc 返回小屏");
        Press(ButtonId("Practice.Next"));
        Next(Step.Review, "review");
        Press(ButtonName("练习 · 保持只读"));
        Check(board.Practice.Current == Step.Pin, "拒绝中断回到原来的单窗只读");
        Press(ButtonId("Practice.Next"));
        Press(ButtonId("Practice.Next"));
        Next(Step.Control, "control");
        Check(board.Practice.Escape() && board.Practice.Current == Step.Returned, "练习 Esc 只交还，不自动继续");
        Next(Step.Returned, "returned");
        Appearance.Shared.Apply("dark");
        arrange(960, 635);
        Shot("dark");
        Appearance.Shared.Apply("light");
        Press(ButtonId("Practice.Next"));
        Next(Step.Done, "done");
        var finish = ButtonId("Practice.Next");
        bool HasTip(string word) => AutomationProperties.GetHelpText(finish).Contains(word);
        Check(HasTip("添加电脑"), "未配对练习结束先说明如何添加电脑");
        board.Practice.UpdateConnections(1, 0);
        Next(Step.Done, "offline");
        Check(HasTip("自动重连") && Elements(root).OfType<TextBlock>().Any(t => t.Text.Contains("都离线")),
            "已配对但离线时不要求用户选择在线电脑");
        board.Practice.UpdateConnections(2, 1);
        Next(Step.Done, "online");
        Check(HasTip("复制例句") && ButtonId("Practice.Next") == finish, "练习末页随连接变化提示查状态，保留当前键盘焦点目标");
        board.Practice.UpdateConnections(0, 0);
        Check(HasTip("添加电脑"), "最后一台电脑解除配对时能回到添加电脑提示");
        Press(ButtonName("练习 · 再练一次"));
        Press(ButtonName("练习第 4 步，交还"));
        Press(ButtonName("练习 · 交还并继续"));
        Check(board.Practice.Current == Step.Done && !board.Practice.Escape(), "练习可重放、跳步，也可明确交还并继续");
        Press(ButtonId("Practice.Next"));
        arrange(826, 529);
        Check(board.Practice == null && ButtonId("Welcome.Practice").ActualWidth > 0 && !studio.Network.PairingOpen &&
            !studio.Control.Busy && board.Previews.Count == 0 && before == studio.Store.Read(s => (s.Jobs.Count, s.Sent.Count, s.Friends.Count, s.Projects.Count)),
            "练习退出后返回原工作室，不开邀请、不取帧、不占键鼠、不产生工作或配对");
    }
}
