using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media.Imaging;
using static BotHead.Ui;

namespace BotHead;

// Open from the tray without opening the overview or subscribing to any
// remote feed. All data in this panel is local, including the permissions.
internal sealed class SharingPanel
{
    static Window? current;
    readonly StackPanel list = Stack();
    readonly TextBlock headline = Text("", 19, "Ink", true, true);
    readonly TextBlock hint = Text("", 13, "Sub", false, true);
    readonly TextBlock status = Text("", 13, "Amber", false, true);
    readonly Button release, pause;
    readonly Image indicator = new() { Width = 32, Height = 32, VerticalAlignment = VerticalAlignment.Top };
    readonly Dictionary<TrayState, BitmapSource> icons = new();
    ShareDetails? last;
    internal DockPanel Body
    {
        get;
    }
    internal static void Show(Studio host)
    {
        if (current != null)
        {
            if (current.WindowState == WindowState.Minimized)
                current.WindowState = WindowState.Normal;
            current.Activate();
            return;
        }
        var w = Dialog("本机共享", null, 538);
        w.SizeToContent = SizeToContent.Manual;
        w.Height = Math.Min(638, w.MaxHeight);
        SharingPanel? panel = null;
        void Paint() => panel!.Update(host.DescribeSharing());
        panel = new SharingPanel(paused => { host.PauseSharing(paused); Paint(); }, () => { host.Control.Release(); Paint(); }, w.Close);
        w.Content = panel.Body;
        w.PreviewKeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Escape) { e.Handled = true; w.Close(); } };
        Paint();
        var timer = Timer(680, Paint);
        current = w;
        w.Closed += (_, _) => { timer.Stop(); current = null; };
        try
        {
            w.Show();
        }
        catch { timer.Stop(); current = null; throw; }
    }

    internal SharingPanel(Action<bool> sharing, Action reclaim, Action close)
    {
        using var set = new TrayIcons();
        foreach (var state in Enum.GetValues<TrayState>())
        {
            var icon = Imaging.CreateBitmapSourceFromHIcon(set.Image(state).Handle, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            icon.Freeze();
            icons[state] = icon;
        }
        var top = Docked(indicator.Space(0, 3, 14).DockAt(Dock.Left), Stack(headline, hint.Space(0, 5), status.Space(0, 6)));
        var header = Stack(Text("本机共享", 22, "Ink", true), Box(top, 15).Space(0, 14), Text("配对电脑", 15, "Ink", true).Space(0, 17),
            Text("查看范围记录最近 4 秒提供的画面。下方权限是配对时保存的设置。", 12, "Sub", false, true).Space(0, 5));
        release = Btn("立即收回控制", reclaim, "Danger");
        pause = Btn("暂停本机共享", () => { if (last != null) sharing(!last.Paused); });
        var buttons = Docked(Btn("关闭", close, "Quiet").DockAt(Dock.Right), Row(release.Space(0, 0, 8), pause));
        var legend = new Grid();
        for (int i = 0; i < 4; i++)
            legend.ColumnDefinitions.Add(new ColumnDefinition());
        foreach (var (state, label) in new[] { (TrayState.Default, "常态"), (TrayState.Viewing, "被查看"), (TrayState.Controlling, "被接管"), (TrayState.Paused, "已暂停") })
        {
            var pic = new Image { Source = icons[state], Width = 19, Height = 19 };
            var item = Row(pic, Text(label, 12, "Sub").Space(6));
            Grid.SetColumn(item, legend.Children.Count);
            legend.Children.Add(item);
        }
        var foot = Stack(Rule(), legend.Space(2, 12, 2, 14), buttons);
        Body = Docked(header.Space(22, 18, 22, 6).DockAt(Dock.Top), foot.Space(22, 4, 22, 16).DockAt(Dock.Bottom), Scroll(list.Space(22, 0, 22, 6)));
    }
    internal void Update(ShareDetails current)
    {
        if (last != null && current.Paused == last.Paused && current.Reserved == last.Reserved &&
            current.Owner == last.Owner && current.Devices.SequenceEqual(last.Devices))
            return;
        last = current;
        var viewers = ShareAudience.Build(current.Devices.Select(v => (v.Name, v.Recent)));
        var state = TrayIcons.State(current.Owner, current.Paused, viewers.Visible);
        indicator.Source = icons[state];
        headline.Text = state switch
        {
            TrayState.Controlling => "本机正由 " + current.Owner + " 接管",
            TrayState.Paused => "本机已暂停共享",
            TrayState.Viewing => viewers.Caption,
            _ => "最近没有提供画面"
        };
        headline.Foreground = Brush(state == TrayState.Controlling ? "Red" : state == TrayState.Viewing ? "Amber" : "Ink");
        hint.Text = state switch
        {
            TrayState.Controlling => "移动本机鼠标或按键可收回控制，收回后仍可按授权观看。",
            TrayState.Paused => "已停止提供本机画面和键鼠控制。恢复后沿用配对权限。",
            _ => "暂停共享会停止提供本机画面并收回控制，后台工作继续。"
        };
        status.Text = current.Reserved ? "本机已留给自己，接单和接管已暂停。" : "";
        status.Visibility = current.Reserved ? Visibility.Visible : Visibility.Collapsed;
        release.Visibility = current.Owner != "" ? Visibility.Visible : Visibility.Collapsed;
        pause.Content = current.Paused ? "按原授权恢复共享" : "暂停本机共享";
        list.Children.Clear();
        if (current.Devices.Length == 0)
            list.Children.Add(Text("还没有配对电脑。添加电脑时，可分别选择是否允许观看和接管。", 14, "Sub", false, true).Space(0, 18));
        foreach (var peer in current.Devices)
        {
            bool recent = peer.Recent != ViewScope.None && !current.Paused && peer.Grant.View;
            var observed = peer.Control ? "接管中" : recent ? "查看" + ShareAudience.Source(peer.Recent) :
                !peer.Online ? "离线" : current.Paused ? "已暂停" : !peer.Grant.View ? "未授权观看" : "近期未查看";
            var color = peer.Control ? "Red" : recent ? "Amber" : "Sub";
            var badge = Tag(observed, color, peer.Control ? "DangerSoft" : recent ? "CautionSoft" : "Tile");
            var name = Text(peer.Name, 15, "Ink", true);
            name.ToolTip = peer.Name + "\n" + peer.Machine + "\n" + peer.Id;
            string rights = peer.Grant.View ? peer.Grant.Control ? "观看与接管" : "仅观看" : "未授权画面";
            var address = Text(peer.Machine + "    ·    " + Short(peer.Id, 10) + "    ·    " + rights, 12, "Sub");
            address.ToolTip = peer.Machine + "\n" + peer.Id + "\n" + rights;
            list.Children.Add(Box(Stack(Docked(badge.DockAt(Dock.Right), name.Space(0, 0, 8)), address.Space(0, 5)), 12).Space(0, 6));
        }
    }
}
