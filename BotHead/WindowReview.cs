namespace BotHead;

internal sealed partial class MonitorFeed
{
    // A window handle, even together with its PID, can be reused. Check the
    // current list once before opening or recovering a stream. Never promote
    // an absent, renamed or replaced window to a whole-desktop capture.
    (string Session, long Revision, ViewTarget Target)? checkedWindow;
    internal bool NeedsWindow
    {
        get; private set;
    }
    internal string ScopeLabel => !CanWatch ? "观看范围" : NeedsWindow ? "重新选窗" : Target.Title;
    internal event Action<ViewTarget>? CaptionChanged;

    // Control needs the whole desktop. Leave no image or proof behind when
    // returning to a previous single-window preview, even after cancellation.
    // Preserve only that window's own two timestamps for the offline notice.
    (ViewTarget Window, long Stamp, long Seen)? beforeControl;
    internal void EnterDesktop()
    {
        if (Target.Hwnd == 0)
            return;
        beforeControl = (Target, Last, lastSeen);
        SetTarget(ViewerRoute.Desk);
    }
    internal bool RestoreWindow()
    {
        if (beforeControl is not { } prior || Controlling)
            return false;
        beforeControl = null;
        SetTarget(prior.Window);
        Last = prior.Stamp;
        lastSeen = prior.Seen;
        Pause(CanWatch ? "正在核对原窗口" : DeniedReason, true);
        return true;
    }

    bool AcceptCaption(Link link, long revision, ViewTarget current, string? caption, bool review)
    {
        if (current.Hwnd == 0 || caption == null || caption == current.Title)
            return true;
        // A title change while the list or the first frame was in flight
        // needs a new choice. A running stream follows its selected window
        // as the user switches documents and shows the live caption.
        if (review || LastLink != link)
        {
            NeedsWindow = true;
            Pause("窗口已变化，请重新选择", true);
            return false;
        }
        Target = current with
        {
            Title = caption
        };
        checkedWindow = (link.Session, revision, Target);
        CaptionChanged?.Invoke(Target);
        return true;
    }

    async Task<bool> ReviewWindow(Link link, long revision, ViewTarget current, Func<bool> valid)
    {
        if (NeedsWindow)
        {
            Pause("窗口已变化，请重新选择", true);
            await Next(1200);
            return false;
        }
        var list = (await link.Call("windows", null, 6))["items"].As<ViewTarget[]>();
        if (!valid())
            return false;
        if (ViewerRoute.Recheck(current, list) != null)
        {
            checkedWindow = (link.Session, revision, current);
            return true;
        }
        NeedsWindow = list.Any(w => w.Hwnd == current.Hwnd);
        Pause(NeedsWindow ? "窗口已变化，请重新选择" : "原窗口未显示，恢复后会自动显示", true);
        if (!NeedsWindow)
            await Next(3500);
        return false;
    }
}
