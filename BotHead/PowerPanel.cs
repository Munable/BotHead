using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using static BotHead.Ui;

namespace BotHead;

// Only reachable through this computer's tray and preferences. Opening
// the window and choosing a duration must never start a request.
internal sealed class PowerPanel
{
    static Window? current;
    readonly WorkPower power;
    readonly TextBlock summary = Text("", 19, "Ink", true, true);
    readonly TextBlock detail = Text("", 13, "Sub", false, true);
    readonly TextBlock status = Text("", 12, "Sub", true);
    readonly TextBlock remaining = Text("", 13, "Sub");
    readonly CheckBox automatic = new() { Content = "本机工作时自动保持唤醒" };
    readonly Button start, stop;
    int picked = 3;
    PowerView? shown;
    internal DockPanel Body { get; }

    internal static void Show(WorkPower request)
    {
        if (current != null)
        {
            if (current.WindowState == WindowState.Minimized)
                current.WindowState = WindowState.Normal;
            current.Activate();
            return;
        }
        request.Refresh();
        var window = Dialog("保持唤醒", null, 466);
        window.MaxWidth = Math.Max(300, SystemParameters.WorkArea.Width - 20);
        window.SizeToContent = SizeToContent.Manual;
        window.Height = Math.Min(548, window.MaxHeight);
        var panel = new PowerPanel(request, window.Close);
        window.Content = panel.Body;
        window.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) { e.Handled = true; window.Close(); }
        };
        var timer = Timer(950, panel.Update);
        current = window;
        window.Closed += (_, _) => { timer.Stop(); current = null; };
        try { window.Show(); }
        catch { timer.Stop(); current = null; throw; }
    }

    internal PowerPanel(WorkPower power, Action close)
    {
        this.power = power;
        var header = Docked(status.DockAt(Dock.Right), Text("保持唤醒", 22, "Ink", true));
        var hero = Box(Stack(summary, detail.Space(0, 6)), 15);
        AutomationProperties.SetLiveSetting(summary, AutomationLiveSetting.Polite);
        var slots = new Grid();
        foreach (int h in WorkPower.Durations)
        {
            var choice = new RadioButton
            {
                Style = (Style)Application.Current.FindResource("Duration"),
                GroupName = "Duration",
                Content = h + " 小时",
                Margin = new Thickness(3, 0, 3, 0),
                IsChecked = h == picked
            };
            choice.Checked += (_, _) => picked = h;
            Grid.SetColumn(choice, slots.Children.Count);
            slots.ColumnDefinitions.Add(new ColumnDefinition());
            slots.Children.Add(choice);
        }
        start = Btn("开始计时", () => { power.SetTimer(picked); Update(); }, "Positive");
        stop = Btn("停止计时", () => { power.SetTimer(0); Update(); }, "Secondary");
        automatic.Click += (_, _) =>
        {
            try { power.SetAutomatic(automatic.IsChecked == true); }
            catch (Exception ex) { automatic.IsChecked = power.View.Automatic; Report(ex); }
            Update();
        };
        var timer = Docked(remaining.DockAt(Dock.Right), Text("临时计时", 15, "Ink", true));
        var controls = Docked(Row(stop.Space(0, 0, 7), start).DockAt(Dock.Right), Row(Btn("关闭", close, "Quiet")));
        var content = Stack(hero, timer.Space(0, 19), slots.Space(-3, 10, -3),
            Text("空闲时继续保持唤醒。计时到期或退出 BotHead 后结束。", 12, "Sub", false, true).Space(0, 8),
            Rule().Space(0, 15, 0, 10), automatic,
            Text("仅限本机正在执行或等待回复的工作。只排队、暂停或派给其他电脑时不启用。此选项会保存。", 12, "Sub", false, true).Space(0, 3));
        var footer = Stack(Text("仅接通电源时生效。屏幕可熄灭，仍能手动睡眠。", 12, "Blue", false, true),
            controls.Space(0, 12));
        Body = Docked(header.Space(0, 0, 0, 14).DockAt(Dock.Top),
            footer.Space(0, 12).DockAt(Dock.Bottom), Scroll(content));
        Body.Margin = new Thickness(22);
        Body.SizeChanged += (_, _) =>
        {
            bool small = Body.ActualHeight < 370;
            hero.Padding = new Thickness(small ? 10 : 15);
            header.Margin = new Thickness(0, 0, 0, small ? 6 : 14);
            footer.Margin = new Thickness(0, small ? 7 : 12, 0, 0);
            timer.Margin = new Thickness(0, small ? 10 : 19, 0, 0);
        };
        Update();
    }

    internal void Update()
    {
        var v = power.View;
        if (v.Timed)
        {
            var mins = Math.Max(1, (int)Math.Ceiling((v.Until - Now) / 60000d));
            string duration = mins >= 60 ? (mins / 60) + " 小时" : "";
            string label = "还剩 " + duration + (mins % 60 > 0 ? (mins >= 60 ? " " : "") + (mins % 60) + " 分" : "");
            if (remaining.Text != label)
                remaining.Text = label;
        }
        else
            remaining.Text = "";
        if (shown == v) return;
        shown = v;
        status.Text = v.Failed ? "请求失败" : v.Applied ? "已请求保持唤醒" :
            v.Wanted ? "暂未生效" : "本机";
        status.Foreground = Brush(v.Failed || v.Wanted && !v.Applied ? "Amber" : v.Applied ? "Green" : "Sub");
        summary.Text = v.Label;
        detail.Text = v.Detail;
        automatic.IsChecked = v.Automatic;
        start.Content = v.Timed ? "重新计时" : "开始计时";
        stop.Visibility = v.Timed ? Visibility.Visible : Visibility.Collapsed;
    }
}
