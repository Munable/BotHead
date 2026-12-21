using System.Windows.Automation;
using System.Windows.Controls;
using static BotHead.Ui;
namespace BotHead;

// A receipt is not permission to start streaming. Even after the user
// requests a foreground switch, open only the scope explicitly selected.
internal static partial class Scopes
{
    internal static bool CurrentView(Studio host, string id, Link link, long? revision)
    {
        var now = host.Observation(id);
        return host.Previews.Allowed && now.Link == link && now.Last?.ViewRevision == revision && now.Watchable(Now);
    }
    internal static Button Observe(Studio host, Friend peer, Job? origin = null)
    {
        bool busy = false;
        var anchor = ViewerReceipt.From(host, peer, origin);
        Button button = new();
        void Refresh()
        {
            var session = host.Previews;
            button.IsEnabled = !busy && session.Allowed;
            button.Content = session.Allowed ? "观看现场  ▾" : "预览已停";
            string help = session.Allowed ? "先选一个可见窗口或整个桌面，只读观看，不切换对方窗口" :
                session.Desktop ? "本机已暂停全部预览。可在看板或托盘中恢复。" : session.Message;
            button.ToolTip = help;
            AutomationProperties.SetName(button, session.Allowed ? "观看现场，先选择窗口或桌面" : session.Message);
            AutomationProperties.SetHelpText(button, help);
        }
        button.Click += async (_, _) =>
        {
            if (busy || !host.Previews.Allowed)
                return;
            busy = true;
            Refresh();
            try
            {
                await Choose(button, host, peer, null, scope =>
                {
                    if (host.Store.Find(peer.Id) is not { } current)
                        return;
                    new Viewer(host, current, scope, route: new() { Receipt = anchor }).Show();
                });
            }
            catch (Exception ex) { Report(ex); }
            finally { busy = false; Refresh(); }
        };
        ToolTipService.SetShowOnDisabled(button, true);
        button.Loaded += (_, _) => { host.Previews.Changed += Refresh; Refresh(); };
        button.Unloaded += (_, _) => host.Previews.Changed -= Refresh;
        Refresh();
        return button;
    }
}
