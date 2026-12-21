using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;
using static BotHead.Ui;

namespace BotHead;

// A local overlay on the running overview. Opening it never changes the
// page, requests a capture or creates a second native client connection.
internal sealed partial class Dashboard
{
    MiniWork? peek;
    Popup? flyout;
    readonly Button localWork;
    Button watchWork = null!;

    Button WorkButton(Friend? peer = null)
    {
        Button button = null!;
        button = Btn(peer == null ? "本机工作  ▾" : "", () => OpenWork(button, peer));
        button.Padding = peer == null ? new(10, 7, 10, 7) : new(8, 2, 8, 2);
        button.FontSize = peer == null ? 13 : 12;
        if (peer == null)
        {
            button.ToolTip = "查看本机的工作与排队情况    Ctrl+L";
            AutomationProperties.SetName(button, "查看本机工作");
            AutomationProperties.SetAcceleratorKey(button, "Ctrl+L");
        }
        return button;
    }
    void HideWork(bool restore = false)
    {
        if (flyout == null)
            return;
        var trigger = flyout.PlacementTarget as Button;
        flyout.IsOpen = false;
        if (!restore || trigger == null)
            return;
        // Keep logical focus for the case where the next action opens a
        // non-modal detail window before an asynchronous refocus can run.
        if (IsActive && trigger.IsVisible && trigger.IsEnabled)
            trigger.Focus();
        else
            Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
            {
                if (flyout == null && IsActive && trigger.IsVisible && trigger.IsEnabled)
                    trigger.Focus();
            });
    }
    internal static Dashboard? ForHost(Studio studio) =>
        Application.Current?.Windows.OfType<Dashboard>().FirstOrDefault(w => w.host == studio);
    internal void RevealRecords(string id, string thread = "")
    {
        if (host.Store.Find(id) == null)
            return;
        ShowRecords(id, thread);
        if (!IsVisible)
            Show();
        if (WindowState == WindowState.Minimized)
            WindowState = WindowState.Normal;
        Activate();
    }
    internal MiniWork WorkPanel(Friend? peer)
    {
        string id = peer?.Id ?? host.Identity.Key;
        return new(host, peer, () => HideWork(true),
            j => { HideWork(true); Dialogs.JobInfo(this, host, j, peer); },
            () => { HideWork(); ShowRecords(id); },
            () => localSnapshot ?? host.Status(), thread => { HideWork(); ShowRecords(id, thread); });
    }
    void OpenWork(Button anchor, Friend? peer)
    {
        if (page != 0 || !anchor.IsVisible || peer != null && host.Store.Find(peer.Id) == null)
            return;
        bool same = flyout?.PlacementTarget == anchor;
        HideWork();
        if (same)
            return;
        var sheet = peek = WorkPanel(peer);
        var window = flyout = new Popup
        {
            Child = sheet.Panel,
            PlacementTarget = anchor,
            StaysOpen = false,
            AllowsTransparency = true,
            Placement = PlacementMode.Bottom,
            VerticalOffset = 5
        };
        window.PreviewKeyDown += (_, e) =>
        {
            if ((e.Key == Key.Escape && Keyboard.Modifiers == ModifierKeys.None) ||
                (e.Key == Key.L && Keyboard.Modifiers == ModifierKeys.Control))
            {
                e.Handled = true;
                HideWork(true);
            }
        };
        window.Closed += (_, _) => { if (flyout == window) { flyout = null; peek = null; } };
        PopupAnchor.Open(anchor, window, sheet.Dismiss);
    }
}
