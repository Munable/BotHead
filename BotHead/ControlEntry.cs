using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using static BotHead.Ui;

namespace BotHead;

// A click belongs to the same session, visible device name, sharing revision,
// and local viewing period. It never grants input. The destination still
// checks its own work, permissions and an independent fresh desktop proof.
internal sealed record ControlIntent(string Id, string Alias, string Session, long Sharing, long Preview)
{
    internal static ControlIntent? Read(Studio studio, string key, MonitorFeed feed)
    {
        var state = studio.Observation(key);
        return feed.Fresh && feed.LastLink == state.Link && state.Watchable(Now) &&
            state.Last is { } d && d.Id == key && ControlReason.Block(d) == null &&
            studio.Store.Find(key) is { } peer ?
            new(key, PeerNames.Label(studio.Store, peer), state.Link!.Session, d.ViewRevision, studio.Previews.Revision) : null;
    }

    internal bool Current(Studio studio, string key)
    {
        var peer = studio.Store.Find(key);
        var state = studio.Observation(key);
        return Id == key && studio.Previews.Current(Preview) && peer != null && PeerNames.Label(studio.Store, peer) == Alias &&
            state.Link?.Session == Session && state.Watchable(Now) && state.Last is { } d && d.Id == key &&
            d.ViewRevision == Sharing && ControlReason.Block(d) == null;
    }
}

internal sealed record ControlReason(string Short, string Label, string Help)
{
    internal static ControlReason? Block(Device d) =>
        !d.Allowed.View || d.SharingPaused ? new("暂停", "共享已停", "对方已停止提供画面。") :
        !d.Allowed.Control ? new("只读", "仅可观看", "对方未授权接管。请在对方电脑上找到本机，点「…」→「修改权限」，勾选允许接管。") :
        d.Reserved ? new("自用", "对方自用", "对方已留给自己，须在那台电脑上解除自用。") :
        d.Controller != "" ? new("占用", "正在操作", "当前由 " + d.Controller + " 操作，交还后可再申请。") :
        d.State == "维护中" ? new("维护", "正在维护", "等本次维护结束后再接管。") : null;
}

// One presentation for the card, mini and viewer. Do not restore an earlier
// enabled state after an async action or allow a double-click to open twice.
internal sealed class ControlEntry
{
    readonly Studio studio;
    readonly string key;
    readonly MonitorFeed feed;
    readonly bool compact;
    readonly Func<bool>? returning;
    readonly Func<bool>? release;
    readonly Func<ControlIntent?, Task> run;
    ControlIntent? shown;
    ViewTarget? source;
    bool opening;
    (string Session, long At, long Tick)? returned;

    // A release receipt can arrive ahead of the periodic device sample.
    // Keep a stale occupied button disabled without claiming control is still active.
    internal void Returned(Link link, long at) => returned = (link.Session, at, Environment.TickCount64);

    bool Updating(Link? link, Device current)
    {
        if (returned is not { } mark)
            return false;
        if (link?.Session != mark.Session || current.At >= mark.At || Environment.TickCount64 - mark.Tick >= 7500)
        {
            returned = null;
            return false;
        }
        return current.Controller != "" && current.Allowed.Control && !current.Reserved;
    }
    sealed record Press(bool Returning, ControlIntent? Intent, ViewTarget? Target);
    Press? held;
    internal readonly Button Button;
    internal ControlEntry(Studio studio, Friend peer, MonitorFeed feed, bool compact, Func<ControlIntent?, Task> run,
        Func<bool>? returning = null, Func<bool>? release = null)
    {
        this.studio = studio;
        key = peer.Id;
        this.feed = feed;
        this.compact = compact;
        this.run = run;
        this.returning = returning;
        this.release = release;
        Button = Btn("", Click, "Take");
        Button.PreviewMouseLeftButtonDown += (_, e) =>
        {
            if (!BeginPress(e.ClickCount > 1))
                e.Handled = true;
        };
        Button.PreviewKeyDown += (_, e) =>
        {
            if (e.Key is Key.Space or Key.Return && !BeginPress(e.IsRepeat))
                e.Handled = true;
        };
        Button.LostMouseCapture += (_, _) => ExpirePress();
        Button.LostKeyboardFocus += (_, _) => ExpirePress();
        Button.PreviewMouseLeftButtonUp += (_, _) => ExpirePress();
        Button.PreviewKeyUp += (_, e) => { if (e.Key is Key.Space or Key.Return) ExpirePress(); };
        AutomationProperties.SetAutomationId(Button, "BotHead.Takeover");
        ToolTipService.SetShowOnDisabled(Button, true);
        Refresh();
    }
    // The action may change from return to request while the mouse or
    // spacebar is still held. Preserve the intent across render ticks.
    internal bool BeginPress(bool repeat)
    {
        if (repeat)
            return false;
        held = new(release?.Invoke() == true, shown, source);
        return true;
    }
    void ExpirePress()
    {
        var token = held;
        if (token == null)
            return;
        // A normal release may lose capture before WPF raises Click.
        Button.Dispatcher.InvokeAsync(() => { if (ReferenceEquals(held, token)) held = null; });
    }
    async void Click()
    {
        var down = held;
        held = null;
        if (opening || !Button.IsEnabled)
            return;
        // Returning control is always local and must also work offline.
        if (release?.Invoke() == true)
        {
            try { await run(null); }
            catch (Exception ex) { Report(ex); }
            return;
        }
        if (down != null && (down.Returning || down.Intent != shown || down.Target != source) ||
            returning?.Invoke() == true || shown == null || !studio.Previews.Allowed ||
            source != feed.Target || shown != ControlIntent.Read(studio, key, feed))
        {
            Refresh();
            return;
        }
        opening = true;
        Button.IsEnabled = false;
        try { await run(shown); }
        catch (Exception ex) { Report(ex); }
        finally
        {
            opening = false;
            Refresh();
        }
    }
    internal void Refresh()
    {
        if (release?.Invoke() == true)
        {
            Button.IsEnabled = true;
            AutomationProperties.SetHelpText(Button, "交还整机键鼠，恢复只读    Esc");
            return;
        }
        var peer = studio.Store.Find(key);
        var state = studio.Observation(key);
        var device = state.Last;
        string alias = peer == null ? "已解除配对" : PeerNames.Label(studio.Store, peer);
        var reason = returning?.Invoke() == true ? new ControlReason("核对", "核对交还", "等待核对交还状态。") :
            !studio.Previews.Allowed ? new("暂停", "预览已停", studio.Previews.Message) :
            peer == null || device == null || device.Id != key || !state.Fresh(Now) ? new("等待", "等待连接", "等待重新确认对方状态。") :
            !state.Watchable(Now) ? new("暂停", "共享已停", feed.DeniedReason) :
            Updating(state.Link, device) ? new("同步", "同步状态", "键鼠已交还，收到最新状态后才能再次接管。") :
            ControlReason.Block(device) ?? (feed.Paused ? new("暂停", "预览已停", "请先恢复观看。") :
            feed.NeedsWindow ? new("选窗", "请先选窗", "请先重新选择观看范围。") :
            !feed.Fresh || feed.LastLink != state.Link ? new("等待", "等待画面", "收到新画面后才可接管。") : null);
        shown = reason == null ? new(key, alias, state.Link!.Session, device!.ViewRevision, studio.Previews.Revision) : null;
        source = shown == null ? null : feed.Target;
        string label = reason == null ? compact ? "接管" : "接管整机" : compact ? reason.Short : reason.Label;
        string help = reason?.Help ?? (feed.Target.Hwnd == 0 ? "接管整台电脑" : "从单窗切换到整个桌面再接管") +
            "，按 Esc 只交还键鼠。需要暂停独占工作时会先询问。";
        string name = reason == null ? "接管整机" : "接管不可用，" + reason.Label;
        if (AutomationProperties.GetName(Button) != name)
        {
            if (compact)
                Button.Content = label;
            else
                SetIconText(Button, reason == null ? "\uE962" : "\uE72E", label, reason == null ? "Ink" : "Sub");
            Button.Style = (Style)Button.FindResource(reason == null ? "Take" : "ControlReason");
            AutomationProperties.SetName(Button, name);
        }
        if (AutomationProperties.GetHelpText(Button) != help)
            AutomationProperties.SetHelpText(Button, help);
        Button.ToolTip = peer == null ? alias : PeerNames.Description(peer, alias) + "\n" + help;
        Button.IsEnabled = shown != null && !opening;
    }
}
