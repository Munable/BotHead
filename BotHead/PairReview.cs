using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using static BotHead.Ui;

namespace BotHead;

internal sealed class PairReview
{
    readonly CheckBox jobs, video, control, manage, updates;
    readonly TextBlock counter = Text("", 13, "Green", true);
    readonly Pairing peer;
    readonly long opened = Environment.TickCount64;
    readonly bool editing;
    internal readonly Button Approve, Cancel;
    internal readonly FrameworkElement Content;
    internal Access Selection => new(jobs.IsChecked == true, video.IsChecked == true,
        control.IsChecked == true, manage.IsChecked == true, updates.IsChecked == true);
    internal bool Refresh()
    {
        if (editing)
            return true;
        long left = Math.Min(120000 - (Environment.TickCount64 - opened), peer.Remaining?.Invoke() ?? 120000);
        counter.Text = left > 0 ? "剩余  " + PairWindow.Time(left) : "本轮已结束";
        counter.Foreground = Brush(left <= 20000 ? "Amber" : "Green");
        return Approve.IsEnabled = left > 0;
    }
    internal PairReview(Pairing pair, Access? before, Action<Access> save, Action cancel, bool compact = false, bool identityOnly=false)
    {
        peer = pair;
        editing = before != null;
        counter.Visibility = editing ? Visibility.Collapsed : Visibility.Visible;
        var name = Text(peer.Name, 20, "Ink", true);
        name.ToolTip = peer.Name;
        name.TextTrimming = TextTrimming.CharacterEllipsis;
        var address = Text(peer.MachineName + "    ·    " + peer.Ip, 13, "Sub");
        address.TextTrimming = TextTrimming.CharacterEllipsis;
        address.ToolTip = address.Text;
        var heading = Stack(Docked(counter.Space(8).DockAt(Dock.Right), name), address.Space(0, 3));
        if (!editing)
        {
            var code = Text(pair.Code, 31, "Green", true);
            code.FontFamily = new FontFamily("Consolas");
            code.LineHeight = 39;
            var note = Text(compact ? "两边核对验证码" : "核对两台电脑上的三组验证码", 13, "Ink", true);
            if (compact)
            {
                code.FontSize = 27;
                code.LineHeight = 33;
            }
            var identity = Box(compact ? Docked(code.DockAt(Dock.Right), note) : Stack(note, code.Space(0, 4)), compact ? 9 : 13, "AccentSoft");
            heading.Children.Add(identity.Space(0, compact ? 7 : 13));
        }
        else
        {
            var identity = Text("设备指纹    " + Short(peer.Key, 24), 12, "Sub");
            identity.ToolTip = peer.Key;
            heading.Children.Add(identity.Space(0, 4));
        }
        heading.Children.Add(Rule().Space(0, compact ? 8 : 16, 0, compact ? 5 : 10));
        var grants = Stack(Text(compact ? "双方可查看状态。下方权限只对本机生效" : "允许对方在这台电脑上做什么？", compact ? 13 : 15, "Ink", true));
        if (!compact)
            grants.Children.Add(Text("默认互看工作状态。想看另一台电脑的画面，请在另一台上勾选观看。", 13, "Sub", false, true).Space(0, 4, 0, 8));
        CheckBox Item(string title, string info, bool value, bool child = false)
        {
            var check = new CheckBox { Content = Text(title, 14, "Ink", false, true), IsChecked = value, ToolTip = info };
            AutomationProperties.SetName(check, title);
            AutomationProperties.SetHelpText(check, info);
            grants.Children.Add(check.Space(child ? 24 : 0, compact ? 3 : 6, 4, compact ? 3 : 6));
            return check;
        }
        jobs = Item("接收对方的原生 AI 委派", "仅在已关联项目中执行，按发起方核对任务。", before?.Jobs ?? !identityOnly);
        video = Item("允许观看本机画面", "对方可只读查看正在显示的画面。", before?.View ?? false);
        control = Item("允许接管本机键鼠", "包含观看画面，接管后可操作整台电脑。", before?.Control ?? false, true);
        var extra = Btn("", () => { }, "Quiet");
        extra.Padding = new(3, 6, 3, 6);
        extra.HorizontalAlignment = HorizontalAlignment.Left;
        extra.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
        grants.Children.Add(extra.Space(0, 4));
        manage = Item("启动、退出和重启 AI 客户端", "允许维护 Codex、Antigravity 及其对话入口。", before?.Maintain ?? false);
        updates = Item("通过官方渠道更新客户端", "包含维护权限，应用可能需要重启。", before?.Updates ?? false, true);
        void Expand(bool open)
        {
            // Never let a selected permission disappear before confirmation.
            bool granted = manage.IsChecked == true || updates.IsChecked == true;
            bool expanded = open || granted || compact;
            manage.Visibility = updates.Visibility = expanded ? Visibility.Visible : Visibility.Collapsed;
            extra.IsEnabled = !granted;
            SetIconText(extra, expanded ? "\uE70E" : "\uE70D", expanded ? "客户端维护权限" : "更多权限 · 客户端维护", "Sub", 12);
            AutomationProperties.SetHelpText(extra, granted ? "取消维护权限后可以折叠" : "管理客户端的启动和更新");
        }
        Expand(false);
        extra.Click += (_, _) => Expand(manage.Visibility != Visibility.Visible);
        manage.Checked += (_, _) => Expand(true);
        manage.Unchecked += (_, _) => Expand(true);
        updates.Checked += (_, _) => manage.IsChecked = true;
        manage.Unchecked += (_, _) => updates.IsChecked = false;
        updates.Unchecked += (_, _) => Expand(true);
        control.Checked += (_, _) => video.IsChecked = true;
        video.Unchecked += (_, _) => control.IsChecked = false;
        var summary = Text("", 12, "Sub", false, true);
        void Summarize()
        {
            var a = Selection;
            bool powerful = a.Control || a.Maintain;
            summary.Foreground = Brush(powerful ? "Amber" : "Sub");
            summary.Text = (a.Control ? "含整机键鼠" : a.View ? "只读观看" : "不共享画面") +
                "    ·    " + (a.Updates ? "含更新" : a.Maintain ? "允许维护" : "不允许维护") +
                "    ·    " + (a.Jobs ? "可接单" : "不接单");
        }
        foreach (var item in new[] { jobs, video, control, manage, updates })
        {
            item.Checked += (_, _) => Summarize();
            item.Unchecked += (_, _) => Summarize();
        }
        Summarize();
        Cancel = Btn(editing ? "取消" : "不配对", cancel);
        Approve = Btn(editing ? "保存权限" : "验证码相同，确认配对", () =>
        {
            if (Refresh())
                save(Selection);
            else
                cancel();
        }, "Positive");
        var buttons = Row(Cancel, Approve.Space(10));
        buttons.HorizontalAlignment = HorizontalAlignment.Right;
        var foot = Stack(Rule().Space(0, compact ? 5 : 9), summary.Space(0, compact ? 4 : 9), buttons.Space(0, compact ? 6 : 13));
        if(identityOnly)
        {
            summary.Text="配对仅确认身份。请在执行端设置中指定主机，再选择要提供的能力。";
            Content=Stack(heading,foot).Space(23,16,23,18);
        }
        else Content = Docked(heading.DockAt(Dock.Top), foot.DockAt(Dock.Bottom), Scroll(grants)).Space(23, compact ? 10 : 17, 23, compact ? 12 : 21);
        Refresh();
    }
    internal static Access? Show(Window owner, Pairing pair, Access? before)
    {
        Access? result = null;
        var window = Dialog(before == null ? "核对设备" : "配对权限", owner, 520);
        var view = new PairReview(pair, before, a => { result = a; window.Close(); }, window.Close, window.MaxHeight < 610,identityOnly:before==null);
        if (!view.Refresh())
            return null;
        window.Content = view.Content;
        window.PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) { e.Handled = true; window.Close(); } };
        var clock = before == null ? Timer(300, () => { if (!view.Refresh()) window.Close(); }) : null;
        try
        {
            window.ShowDialog();
        }
        finally { clock?.Stop(); }
        return result;
    }
}
