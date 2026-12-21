using BotHead;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using static BotHead.Util;
internal static partial class Tests
{
    static async Task EntryPanelChecks(string folder, string root)
    {
        using var station = new Studio(Path.Combine(root, "entry"), Free());
        station.Codex.Info = new("1.0", "已登录", true, [], ["bothead"], [], Now);
        station.Service.Codex = new("1.0", "current", "已关联当前版本", true);
        station.Service.Agy = new("2.0", "moved", "入口仍指向其他版本", false);
        var owner = new Window();
        int n = 0;
        var entry = new ServicePanel(owner, station, localProbe: client =>
        {
            Require(client == "codex", "意外的自检对象");
            Interlocked.Increment(ref n);
            return Task.FromResult(new McpCheck(true, "complete", $"入口 {Util.Version} 已响应，7 项工具与本机状态已核对", Now));
        });
        var here = station.Status() with
        {
            Agy = true,
            CodexWindow = true,
            AgyWindow = false
        };
        entry.Update(here);
        owner.Content = Ui.Box(entry.Body, 20);
        using var pane = new TestSurface(owner, 641, 443);
        bool Text(string value) => Elements(pane.Content).OfType<TextBlock>().Any(t => t.IsVisible && t.Text.Contains(value));
        var run = Elements(pane.Content).OfType<Button>().Single(b => b.IsVisible && AutomationProperties.GetName(b).StartsWith("自检 "));
        Check(AutomationProperties.GetName(run) == "自检 Codex 入口" && Text("还没收到来自 Codex") &&
            Text("原生核心已列出") && Text("其他版本"), "入口自检只对本机当前配置可用，区分核心清单和真实调用");
        run.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await Until(() => Text("上次自检"));
        Check(run.IsEnabled && n == 1 && Text("还没收到来自 Codex") && Text("7 项工具") &&
            station.Dialogue.Latest("codex") == null, "模拟自检通过后仍提示原生客户端尚无调用");
        pane.Save(folder, "entry-check");
        station.Dialogue.Record("codex", "bothead_status", true, Util.Version);
        station.Dialogue.Record("antigravity", "bothead_history", false, "0.0.1");
        entry.Update(here);
        pane.Save(folder, "entry-older");
        Check(Text("查询状态已响应") && Text("查找记录未成功") && Text("请重连 MCP") && !Text("还没收到来自 Codex"),
            "收到工具回执后同时显示最近结果和入口版本差异");
        var remote = new ServicePanel(owner, station, new Friend("other", "对方", "192.168.1.9", new(true, true, false), "test"));
        remote.Update(here);
        Check(!Elements(remote.Body).OfType<Button>().Any(b => AutomationProperties.GetName(b).StartsWith("自检 ")) && n == 1,
            "对方维护面板不能启动本机自检");
        var order = new ServiceOrder(Id(), "other", "antigravity", "restart", "queued", "等待本机原生会话结束或状态核实", Now);
        var queued = here with
        {
            ClientsInfo = here.ClientsInfo! with
            {
                Order = order
            }
        };
        remote.Update(queued);
        var remoteCancel = Elements(remote.Body).OfType<Button>().Single(b => b.Content is "撤回维护");
        Check(!remoteCancel.IsEnabled && Elements(remote.Body).OfType<TextBlock>().Any(t => t.Text.Contains("上次记录") && t.Text.Contains("等待中")),
            "维护状态离线时标为上次记录，不允许发出撤回请求");
        pane.Content.Height = 550;
        entry.Update(queued);
        pane.Content.UpdateLayout();
        var cancel = Elements(pane.Content).OfType<Button>().Single(b => b.Content is "撤回维护");
        pane.Save(folder, "entry-service");
        Check(Text("等待中") && Text("等待本机原生会话") && cancel.IsVisible && cancel.IsEnabled &&
            cancel.TranslatePoint(new(cancel.ActualWidth, cancel.ActualHeight), pane.Content).Y < pane.Content.ActualHeight,
            "本机维护面板同时显示等待阶段、原因和撤回操作");
        entry.Update(here with
        {
            ClientsInfo = here.ClientsInfo! with
            {
                Order = order with
                {
                    State = "check",
                    Message = "维护条件变化，后续操作已停止。"
                }
            }
        });
        Check(!cancel.IsVisible && Text("待核对") && Text("后续操作已停止") && !Text("等待中") && !Text("上次记录"),
            "复核失败需现场确认，不显示完成或遗留撤回按钮");
    }
}
