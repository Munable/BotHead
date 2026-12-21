using BotHead;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Automation;

internal static partial class Tests
{
    static async Task EndpointUi(string root, string folder)
    {
        using var conflict = new TcpListener(IPAddress.Loopback, 0);
        conflict.Server.ExclusiveAddressUse = true;
        conflict.Start();
        using var studio = new Studio(Path.Combine(root, "local-port"), ((IPEndPoint)conflict.LocalEndpoint).Port);
        studio.Network.Start();
        await Until(() => studio.Network.RetryPending);
        var events = new EventPanel(studio);
        var page = new Grid { Width = 614, Height = 446, Background = Ui.Brush("Back"), ClipToBounds = true };
        page.Children.Add(events.Body.Space(14));
        void Draw(string file)
        {
            events.Refresh();
            page.Measure(new Size(page.Width, page.Height));
            page.Arrange(new Rect(new Point(), page.DesiredSize));
            page.UpdateLayout();
            Ui.Snapshot(page, Path.Combine(folder, file + ".png"));
        }
        bool Has(string value) => Elements(page).OfType<TextBlock>().Any(t => t.Text.Contains(value));
        Draw("events-port-wait");
        var search = Elements(page).OfType<TextBox>().Single(t => AutomationProperties.GetName(t) == "搜索活动");
        search.Text = "已恢复";
        Check(Has("接收连接") && Has("重试") && Has("仍可从本机发起连接") && Has("复制诊断摘要") && studio.Network.RetryPending, "窄活动页上的本机端口重试不依赖已配对设备");
        conflict.Stop();
        await Until(() => studio.Network.Listening, 6600);
        await Until(() => { events.Refresh(); return Has("监听已恢复"); });
        Draw("events-port-restored");
        Check(search.Text == "已恢复" && !Has("重试") && Has("已监听") && Has("监听已恢复") &&
            !studio.Network.PairingOpen && !studio.Network.Discovering, "恢复后自动刷新端口状态和对应日志，保留活动筛选，不启动配对或发现");
    }
}
