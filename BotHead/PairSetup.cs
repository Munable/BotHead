using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using static BotHead.Ui;

namespace BotHead;

internal sealed class PairSetup
{
    internal readonly FrameworkElement Content;
    internal readonly TextBox Ip = new() { MinWidth = 156, MaxLength = 32, VerticalContentAlignment = VerticalAlignment.Center };
    internal readonly Button Connect, Manual;
    readonly StackPanel input;
    bool expanded;
    bool forced;
    void DisplayInput()
    {
        input.Visibility = expanded || forced ? Visibility.Visible : Visibility.Collapsed;
        Manual.Visibility = forced ? Visibility.Collapsed : Visibility.Visible;
        devices.Visibility = discover == true && !expanded && !forced ? Visibility.Visible : Visibility.Collapsed;
        SetIconText(Manual, expanded ? "\uE70E" : "\uE70D", expanded ? "收起手动连接" : "找不到电脑？手动输入地址", "Accent", 12);
        AutomationProperties.SetHelpText(Manual, "输入另一台电脑的局域网地址");
    }
    readonly TextBlock counter = Text("", 13, "Green", true);
    readonly TextBlock address = Text("", 18, "Ink", true, true);
    readonly TextBlock status = Text("", 13, "Sub", false, true);
    readonly TextBlock prompt = Text("", 13, "Sub", false, true);
    readonly StackPanel rows = Stack();
    readonly ScrollViewer devices;
    readonly Func<IPAddress, string?, Task> submit;
    readonly Func<bool> current;
    bool busy;
    Offer[] prior = [];
    bool? discover;
    internal PairSetup(string alias, Func<IPAddress, string?, Task> submit, Func<bool> current, Action dismiss)
    {
        this.submit = submit;
        this.current = current;
        var head = Docked(counter.Space(12).DockAt(Dock.Right), Text("连接另一台电脑", 21, "Ink", true));
        var name = Text("本机    ·    " + alias, 13, "Sub");
        name.TextTrimming = TextTrimming.CharacterEllipsis;
        name.ToolTip = alias;
        var mine = Box(Stack(name, address.Space(0, 3)), 13, "AccentSoft");
        var top = Stack(head, prompt.Space(0, 7), mine.Space(0, 14, 0, 10));
        AutomationProperties.SetName(Ip, "对方的局域网 IPv4 地址");
        Ip.ToolTip = "在另一台电脑的「添加电脑」里查看地址";
        Connect = AsyncBtn("发起连接", () => Join(Ip.Text, null), "Secondary");
        Ip.PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter)
                return;
            e.Handled = true;
            if (!busy && !e.IsRepeat)
                Connect.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        };
        var manual = Docked(Connect.Space(10).DockAt(Dock.Right), Ip);
        devices = Scroll(rows);
        devices.MaxHeight = 185;
        var close = Btn("关闭邀请", dismiss);
        var hint = Text("开放 3 分钟，关闭后本轮邀请失效。", 12, "Sub", false, true);
        var foot = Stack(Rule().Space(0, 13), Docked(close.Space(8).DockAt(Dock.Right), hint).Space(0, 11));
        Manual = Btn("", () =>
        {
            if (busy || forced) return;
            expanded = !expanded;
            DisplayInput();
            if (expanded) Ip.Focus();
        }, "Quiet");
        Manual.Padding = new(1, 7, 2, 7);
        Manual.HorizontalAlignment = HorizontalAlignment.Left;
        input = Stack(Text("另一台电脑上显示的地址", 13, "Ink", true).Space(0, 4, 0, 7),
            manual);
        status.Visibility = Visibility.Collapsed;
        DisplayInput();
        var extra = Stack(Manual, input, status.Space(0, 9));
        Content = Docked(top.DockAt(Dock.Top), foot.DockAt(Dock.Bottom), extra.DockAt(Dock.Bottom), devices.Space(0, 2, 0, 5)).Space(24, 20, 24, 20);
    }
    async Task Join(string raw, string? key)
    {
        if (busy || !current())
            return;
        busy = true;
        status.Visibility = Visibility.Visible;
        Connect.IsEnabled = Ip.IsEnabled = rows.IsEnabled = false;
        try
        {
            var ip = Lan.ReadAddress(raw);
            status.Text = "正在连接 " + ip + "，请留意两边的验证码。";
            status.Foreground = Brush("Sub");
            await submit(ip, key);
            if (current())
            {
                status.Text = "正在核对最新状态…";
                status.Foreground = Brush("Green");
            }
        }
        catch (Exception ex)
        {
            if (!current())
                return;
            status.Text = ex switch
            {
                InvalidOperationException => Short(ex.Message, 128),
                System.Security.Authentication.AuthenticationException => "未能核对设备。请确认对方已打开「添加电脑」，再检查地址。",
                OperationCanceledException => "本轮连接已超时或取消，请重新核对两边的邀请。",
                _ => "未连接。请检查两台电脑的局域网、地址与配对窗口后重试。"
            };
            status.Foreground = Brush("Amber");
        }
        finally
        {
            busy = false;
            Connect.IsEnabled = Ip.IsEnabled = rows.IsEnabled = true;
        }
    }
    internal void Refresh(long left, bool outbound, bool inboundFailed, bool missingDiscovery, string ips, Offer[] seen)
    {
        counter.Text = left > 0 ? "剩余  " + PairWindow.Time(left) : "邀请已结束";
        counter.Foreground = Brush(left <= 30000 ? "Amber" : "Green");
        address.Text = ips == "" ? "未找到可用的局域网地址" : ips;
        address.Foreground = Brush(ips == "" ? "Amber" : "Ink");
        prompt.Text = outbound ? "本机只主动连接。在对方打开「添加电脑」，从这里输入对方地址并发起。" :
            inboundFailed ? "本机暂不能接收入站连接。请从这里发起，核对对方的名称与地址。" :
            missingDiscovery ? "暂时无法自动发现电脑。两边都打开「添加电脑」，输入对方地址即可连接。" :
            "在另一台电脑上也点「添加电脑」，然后在这里选择它。";
        prompt.Foreground = Brush(inboundFailed || missingDiscovery ? "Amber" : "Sub");
        if (busy)
            return;
        bool available = !outbound && !missingDiscovery;
        bool manualOnly = !available;
        if (manualOnly != forced)
        {
            if (forced && (Ip.Text != "" || Ip.IsKeyboardFocusWithin)) expanded = true;
            forced = manualOnly;
            DisplayInput();
        }
        var ordered = available ? seen.OrderBy(f => f.Name).ThenBy(f => f.Id).Select(f => f with { Seen = 0 }).ToArray() : [];
        if (discover == available && prior.SequenceEqual(ordered))
            return;
        discover = available;
        prior = ordered;
        rows.Children.Clear();
        devices.Visibility = available && !expanded && !forced ? Visibility.Visible : Visibility.Collapsed;
        if (!available)
            return;
        if (ordered.Length == 0)
            rows.Children.Add(Docked(Icon("\uE701", 16, "Green").Space(0, 0, 8).DockAt(Dock.Left),
                Text("正在查找同一局域网里的电脑…", 13, "Sub", false, true)).Space(1, 9, 0, 5));
        foreach (var f in ordered)
        {
            string label = string.IsNullOrWhiteSpace(f.Name) ? "未命名电脑" : f.Name;
            var button = AsyncBtn("配对", () => Join(f.Address, f.Id), "Positive");
            AutomationProperties.SetName(button, "配对 " + label + " " + f.Address);
            var title = Text(label, 15, "Ink", true);
            title.TextTrimming = TextTrimming.CharacterEllipsis;
            title.ToolTip = label;
            var detail = Text(f.Address, 12, "Sub");
            detail.ToolTip = "设备 " + Short(f.Id, 10);
            rows.Children.Add(Box(Docked(button.Space(9).DockAt(Dock.Right), Stack(title, detail.Space(0, 3))), 11).Space(0, 3, 4, 4));
        }
    }
    internal static void Show(Window owner, Studio host)
    {
        var net = host.Network;
        var w = Dialog("添加电脑", owner, 548);
        var session = net.BeginPairing();
        bool Current() => net.Valid(session);
        string address = "";
        long addressAt = -1;
        try
        {
            var view = new PairSetup(host.Store.Read(s => s.Alias),
                (ip, key) => net.Join(ip, key, true, window: session), Current, w.Close);
            w.Content = view.Content;
            w.PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) { e.Handled = true; w.Close(); } };
            w.Closed += (_, _) => net.ClosePairing(session);
            void Refresh()
            {
                if (!Current())
                {
                    if (w.IsVisible)
                        w.Close();
                    return;
                }
                long now = Environment.TickCount64;
                if (addressAt < 0 || now - addressAt > 10000)
                {
                    addressAt = now;
                    try
                    {
                        address = Lan.Display();
                    }
                    catch { address = ""; }
                }
                view.Refresh(session.Remaining, net.OutboundOnly, net.Issue != "", net.DiscoveryIssue != "", address, net.Found);
            }
            Refresh();
            var tick = Timer(500, Refresh);
            try
            {
                w.ShowDialog();
            }
            finally { tick.Stop(); }
        }
        finally { net.ClosePairing(session); }
    }
}
