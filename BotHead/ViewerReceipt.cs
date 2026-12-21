using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using static BotHead.Ui;

namespace BotHead;

// A local route back to the receipt where the viewer was opened. Do not
// keep the goal, native content, peer alias, an image or a reference to the
// details window. A title or the newest round of a thread is not a key.
internal sealed record ViewerReceipt(string Peer, string Id, string Digest, string Thread, string Turn)
{
    internal static ViewerReceipt? From(Studio studio, Friend peer, Job? job)
    {
        if (job == null || job.Owner != studio.Identity.Key || job.Id == "" || job.Digest == "")
            return null;
        var route = new ViewerReceipt(peer.Id, job.Id, job.Digest, job.Thread, job.Turn);
        return route.Read(studio, peer.Id) is { } found && found.Job.Request.Key == job.Request.Key ? route : null;
    }
    internal (Friend Peer, Job Job)? Read(Studio studio, string key)
    {
        if (key != Peer)
            return null;
        return studio.Store.Read<(Friend, Job)?>(s =>
        {
            if (!s.Friends.TryGetValue(Peer, out var machine) || machine.Id != Peer ||
                !s.Sent.TryGetValue(Id, out var sent) || sent.Id != Id || sent.Peer != Peer || sent.Digest != Digest ||
                sent.Snapshot is not { } job || job.Id != Id || job.Owner != studio.Identity.Key || job.Digest != Digest ||
                WorkQueue.RequestId(job.Owner, job.Request.Key) != Id ||
                Thread != "" && Thread != job.Thread || Turn != "" && Turn != job.Turn)
                return null;
            return (machine, job);
        });
    }
}

internal sealed partial class Viewer
{
    readonly Button backToJob;
    bool AllowReceipt => studio.Previews.Desktop && !closing && !taking && !resuming && !returnPending && driver == null &&
        paused == null && !choosingScope && !PickerVisible;
    Button ReceiptButton()
    {
        var b = Btn("返回详情", () => ViewWork(), "Secondary");
        b.FontSize = 12;
        b.Padding = new(8, 4, 8, 4);
        b.ToolTip = "回到打开画面时的那一轮工作详情    F7\n只打开本机记录，不切换对方窗口。";
        AutomationProperties.SetAcceleratorKey(b, "F7");
        AutomationProperties.SetName(b, "返回详情");
        b.Visibility = Visibility.Collapsed;
        return b;
    }
    void ReceiptVisibility()
    {
        bool enabled = AllowReceipt && studio.Store.Find(key) != null;
        if (!enabled)
        {
            HideWork();
            backToJob.Visibility = Visibility.Collapsed;
            return;
        }
        if (route.Receipt is { } anchor && key == anchor.Peer && anchor.Read(studio, key) == null)
            route.Receipt = null;
        bool origin = route.Receipt?.Peer == key;
        string title = origin ? "返回详情" : "查看工作";
        if (AutomationProperties.GetName(backToJob) != title)
        {
            backToJob.Content = origin ? title : title + "  ▾";
            backToJob.ToolTip = origin ? "回到打开画面时的那一轮工作详情    F7\n只打开本机记录，不切换对方窗口。" :
                "查看这台电脑的工作、排队和最近结果    F7\n只打开本机记录，不切换对方窗口。";
            AutomationProperties.SetName(backToJob, title);
        }
        backToJob.Visibility = Visibility.Visible;
        viewerWork?.Refresh();
    }
    Popup? workPopup;
    MiniWork? viewerWork;
    internal bool WorkVisible => workPopup?.IsOpen == true;
    internal Border? WorkContent => WorkVisible ? viewerWork?.Panel : null;
    void HideWork(bool restore = false)
    {
        if (workPopup == null)
            return;
        workPopup.IsOpen = false;
        if (restore && IsActive && backToJob.IsVisible)
            backToJob.Focus();
    }
    internal bool ViewWork()
    {
        if (!AllowReceipt || !backToJob.IsVisible || studio.Store.Find(key) is not { } peer)
            return false;
        if (WorkVisible)
        {
            HideWork(true);
            return true;
        }
        if (AutomationProperties.GetName(backToJob) == "返回详情")
            return ReturnToReceipt();
        feed.CancelSelection();
        screen.Wake();
        var dashboard = Dashboard.ForHost(studio);
        var popup = new Popup
        {
            PlacementTarget = backToJob,
            StaysOpen = false,
            AllowsTransparency = true,
            Placement = PlacementMode.Top,
            VerticalOffset = -5
        };
        bool Valid() => popup.IsOpen && workPopup == popup && AllowReceipt && studio.Store.Find(key) != null;
        void All(string thread)
        {
            if (!Valid())
                return;
            HideWork();
            dashboard?.RevealRecords(key, thread);
        }
        var panel = new MiniWork(studio, peer, () => HideWork(true), selected =>
        {
            if (!Valid())
                return;
            var job = studio.Observation(key).Last?.Jobs.FirstOrDefault(j => j.Id == selected.Id && j.Owner == selected.Owner &&
                j.Request.Key == selected.Request.Key && j.Digest == selected.Digest &&
                (selected.Thread == "" || j.Thread == selected.Thread) && (selected.Turn == "" || j.Turn == selected.Turn));
            if (job == null)
            {
                viewerWork?.Refresh();
                return;
            }
            HideWork(true);
            Dialogs.JobInfo(this, studio, job, peer);
        }, dashboard == null ? null : () => All(""), find: dashboard == null ? null : All);
        viewerWork = panel;
        popup.Child = panel.Panel;
        AutomationProperties.SetName(panel.Panel, "大图工作列表");
        AutomationProperties.SetName(panel.Dismiss, "收起大图工作列表");
        popup.PreviewKeyDown += (_, e) =>
        {
            if (Keyboard.Modifiers == ModifierKeys.None && e.Key is Key.Escape or Key.F7)
            {
                e.Handled = true;
                if (!e.IsRepeat)
                    HideWork(true);
            }
        };
        void Closed()
        {
            if (workPopup != popup)
                return;
            workPopup = null;
            viewerWork = null;
            screen.Wake();
        }
        workPopup = popup;
        popup.Closed += (_, _) => Closed();
        try { PopupAnchor.Open(backToJob, popup, panel.Dismiss, true); }
        catch { Closed(); throw; }
        return true;
    }
    internal bool ReturnToReceipt()
    {
        if (!AllowReceipt || !backToJob.IsVisible || route.Receipt?.Read(studio, key) is not { } match)
            return false;
        feed.CancelSelection();
        Dialogs.JobInfo(this, studio, match.Job, match.Peer);
        return true;
    }
}
