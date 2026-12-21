using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using static BotHead.Ui;
namespace BotHead;

// A preference belongs to one surface. It is never sent to the other PC,
// and pausing a preview must not change permissions or a separate viewer.
internal enum PreviewPace
{
    Follow, Normal, Smooth, Low, Paused
}

internal readonly record struct PreviewTiming(int WaitMs, int ReuseMs)
{
    internal static PreviewPace Resolve(PreviewPace pace, bool save) =>
        pace == PreviewPace.Follow ? save ? PreviewPace.Low : PreviewPace.Normal : pace;
    // Include the local request duration. Reusing a sample from another
    // surface must not restart the freshness or scheduling clock.
    internal const int FreshMs = 3200, AcceptMs = 2800;
    internal static long Age(long arrival, long latency, long now) =>
        now < arrival || latency < 0 ? long.MaxValue : now - arrival + latency;
    internal static int NextPoll(int desired, long age) => age >= 2600 ? 25 :
        Math.Max(25, Math.Min(desired, 2600 - (int)Math.Max(0, age)));
    internal static PreviewTiming For(PreviewPace pace, int still)
    {
        // Leave a margin for the next frame to arrive before Fresh expires.
        return pace switch
        {
            PreviewPace.Low => new(2350, 1850),
            PreviewPace.Smooth => still >= 4 ? new(720, 520) : new(250, 165),
            PreviewPace.Normal => new(1100, 880),
            _ => throw new ArgumentOutOfRangeException(nameof(pace))
        };
    }
}

internal sealed partial class MonitorFeed
{
    readonly SemaphoreSlim wake = new(0, 1);
    readonly TextBlock paceLabel = Text("", 12, "Green", true);
    Button? paceButton;
    Border? scopeSlot;
    Border? miniSlot;
    FrameworkElement? miniFooter;
    object? overlayContent;
    readonly TextBlock compactPace = Text("", 12, "Sub");
    bool reducedPace;
    // Dock the existing control below a live picture. No duplicate action,
    // keyboard shortcut or menu. Keep explicit pins and stale times legible.
    internal void DockMiniPace(Border slot, FrameworkElement footer)
    {
        miniSlot = slot;
        miniFooter = footer;
        View.SizeChanged += (_, _) => UpdateBadge();
        UpdateBadge();
    }
    void PositionPace(bool live, string rate)
    {
        if (miniSlot == null || paceButton == null)
            return;
        bool dock = live && !showScope && !badgePinned;
        if (dock != (miniSlot.Child != null))
        {
            bool focus = paceButton.IsKeyboardFocusWithin;
            if (dock)
            {
                View.Children.Remove(paceButton);
                overlayContent = paceButton.Content;
                reducedPace = false;
                paceButton.Content = compactPace;
                paceButton.Margin = new(0);
                paceButton.Padding = new(3, 1, 3, 1);
                paceButton.VerticalAlignment = VerticalAlignment.Center;
                paceButton.Background = Brushes.Transparent;
                miniSlot.Child = paceButton;
            }
            else
            {
                miniSlot.Child = null;
                paceButton.Content = overlayContent;
                paceButton.Padding = new(9, 3, 7, 3);
                paceButton.Margin = new(9, 0, 0, 9);
                paceButton.VerticalAlignment = VerticalAlignment.Bottom;
                paceButton.Background = Brush("Glass");
                View.Children.Add(paceButton);
            }
            if (focus && paceButton.IsVisible)
                paceButton.Focus();
        }
        if (dock)
        {
            bool reduced = View.ActualWidth < 405;
            if (reducedPace != reduced)
            {
                reducedPace = reduced;
                paceButton.Content = reduced ? Icon("\uE916", 13, "Sub") : compactPace;
            }
            compactPace.Text = rate + "  ▾";
        }
    }
    Button? compactScope;
    bool showScope;
    ViewTarget? scopeCaption;
    bool reselectCaption;
    bool badgePinned;
    long badgeUntil;
    internal bool ToolsAwake => Environment.TickCount64 < badgeUntil;
    Point? lastPointer;
    readonly TextBlock unavailableStamp = Text("", 12, "Amber");
    Border? stamped;
    Button? resumeButton;
    PreviewPace pace = PreviewPace.Follow;
    PreviewPace previousPace = PreviewPace.Follow;
    public PreviewPace Pace => pace;
    public bool Paused => !IsViewer && pace == PreviewPace.Paused;
    public event Action<PreviewPace>? PaceChanged;
    PreviewPace Resolved => PreviewTiming.Resolve(pace, Saving);
    int epoch;
    bool newFrame;
    void InvalidateStream()
    {
        ClearStats();
        CancelSelection();
        ++epoch;
        newFrame = true;
        stillSamples = 0;
        if (wake.CurrentCount == 0)
            wake.Release();
    }
    async Task Next(int ms)
    {
        await wake.WaitAsync(ms, stop.Token);
    }
    internal void SetPace(PreviewPace next)
    {
        if (IsViewer || pace == next || stop.IsCancellationRequested)
            return;
        bool wasPaused = Paused;
        if (next == PreviewPace.Paused)
            previousPace = pace;
        pace = next;
        InvalidateStream();
        RevealBadge();
        if (Paused)
        {
            Magnify(0);
            Pause(CanWatch ? "仅显示状态" : DeniedReason, true);
        }
        else if (wasPaused)
            Pause("正在恢复画面", true);
        UpdateBadge();
        PaceChanged?.Invoke(pace);
        PreferenceChanged?.Invoke();
    }
    internal static string PaceName(PreviewPace rate) => rate switch
    {
        PreviewPace.Smooth => "流畅",
        PreviewPace.Low => "低频",
        PreviewPace.Paused => "仅状态",
        _ => "常速"
    };
    void Options()
    {
        if (paceButton == null || !CanWatch || !Active)
            return;
        if (OpenSpeeds())
            return;
        var inherited = PaceName(PreviewTiming.Resolve(PreviewPace.Follow, Saving));
        Popup(paceButton, new (string, bool, Action)[]{
            ("跟随看板设置    ·    "+inherited,pace==PreviewPace.Follow,()=>SetPace(PreviewPace.Follow)),
            ("常速    ·    约每秒一帧",pace==PreviewPace.Normal,()=>SetPace(PreviewPace.Normal)),
            ("流畅    ·    每秒最多四帧，静止时降频",pace==PreviewPace.Smooth,()=>SetPace(PreviewPace.Smooth)),
            ("低频    ·    约每两到三秒一帧",pace==PreviewPace.Low,()=>SetPace(PreviewPace.Low)),
            ("只看状态    ·    停止此处的画面",Paused,()=>SetPace(PreviewPace.Paused)),
            ("常显时间和速度",badgePinned,()=>PinBadge(!badgePinned)),
            ("暂停全部预览并交还键鼠    Ctrl+Shift+H",false,()=>studio.Previews.Pause(true))
        });
    }
    internal void PinBadge(bool enabled)
    {
        badgePinned = enabled;
        RevealBadge();
        UpdateBadge();
        PreferenceChanged?.Invoke();
    }
    // Hide only a healthy, read-only overlay. Keep it in the tab order,
    // but never let a hidden button intercept a click on the image.
    internal void RevealBadge()
    {
        if (paceButton == null)
            return;
        badgeUntil = Environment.TickCount64 + 3500;
        ShowBadges(true);
    }
    void ShowBadges(bool show)
    {
        static void Set(FrameworkElement? u, bool visible)
        {
            if (u == null || visible == (u.Opacity != 0))
                return;
            u.IsHitTestVisible = visible;
            u.Opacity = visible ? 1 : 0;
        }
        Set(paceButton, show);
        Set(scopeSlot, show);
    }
    // In a folded mini the full toolbar is gone. Keep the same source
    // picker at the top left, separate from the pan map and the time.
    internal void CompactSource(bool enabled, Func<Button, Task> choose)
    {
        showScope = enabled;
        if (enabled && compactScope == null)
        {
            var button = compactScope = AsyncBtn("", () => choose(compactScope!));
            button.Padding = new(9, 3, 7, 3);
            button.Background = Brush("Glass");
            button.FontSize = 12;
            button.MaxWidth = 144;
            button.GotKeyboardFocus += (_, _) => RevealBadge();
            button.PreviewKeyDown += (_, _) => RevealBadge();
            ToolTipService.SetShowsToolTipOnKeyboardFocus(button, false);
            ToolTipService.SetInitialShowDelay(button, 800);
            // The picker controls hit testing of its own button while open.
            // The wrapper can independently be hidden by the idle timer.
            scopeSlot = new Border
            {
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Top,
                Child = button
            };
            View.Children.Add(scopeSlot.Space(9, 8));
        }
        if (compactScope == null)
            return;
        RevealBadge();
        UpdateBadge();
    }
    void SourceCaption(bool allowed)
    {
        if (compactScope == null || scopeSlot == null)
            return;
        bool visible = showScope && allowed;
        scopeSlot.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        var target = visible ? Target : null;
        if (scopeCaption == target && reselectCaption == NeedsWindow)
            return;
        scopeCaption = target;
        reselectCaption = NeedsWindow;
        var title = target == null ? "" : NeedsWindow ? "重新选窗" : target.Hwnd == 0 ? "整个桌面" :
            string.IsNullOrWhiteSpace(target.App) ? "单窗" : "单窗 · " + PeerNames.ShortName(target.App, 8);
        compactScope.Content = visible ? title + "  ▾" : "";
        var hint = visible ? "切换观看范围 · " + ScopeLabel : "";
        AutomationProperties.SetName(compactScope, hint);
        compactScope.ToolTip = hint;
    }
    void BadgeVisibility(bool live)
    {
        if (paceButton == null)
            return;
        if (!live)
        {
            RevealBadge();
            return;
        }
        bool show = StatsVisible || badgePinned || Environment.TickCount64 < badgeUntil ||
            miniSlot?.Child != null && (View.IsMouseOver || miniFooter?.IsMouseOver == true) ||
            paceButton.IsMouseOver || scopeSlot?.IsMouseOver == true ||
            (paceButton.IsKeyboardFocusWithin || scopeSlot?.IsKeyboardFocusWithin == true) &&
            InputManager.Current.MostRecentInputDevice is KeyboardDevice;
        ShowBadges(show);
    }
    void AddBadge()
    {
        var split = new Border { Width = 1, Height = 12, Background = Brush("#765B6A7B") };
        paceButton = Btn("", Options);
        paceButton.Background = Brush("Glass");
        paceButton.Content = Row(time, split.Space(9, 0, 9), paceLabel, Icon("\uE70D", 10, "Sub").Space(4));
        paceButton.Padding = new(9, 3, 7, 3);
        paceButton.HorizontalAlignment = HorizontalAlignment.Left;
        paceButton.VerticalAlignment = VerticalAlignment.Bottom;
        paceButton.ToolTip = "更改此处的预览速度或只看状态";
        ToolTipService.SetShowsToolTipOnKeyboardFocus(paceButton, false);
        ToolTipService.SetInitialShowDelay(paceButton, 800);
        ToolTipService.SetShowDuration(paceButton, 4000);
        View.Children.Add(paceButton.Space(9, 0, 0, 9));
        paceButton.GotKeyboardFocus += (_, _) => RevealBadge();
        paceButton.PreviewKeyDown += (_, _) => RevealBadge();
        View.MouseEnter += (_, _) => RevealBadge();
        View.MouseLeave += (_, _) => lastPointer = null;
        View.PreviewMouseMove += (_, e) =>
        {
            var point = e.GetPosition(View);
            if (lastPointer == point || e.LeftButton == MouseButtonState.Pressed)
                return;
            lastPointer = point;
            RevealBadge();
        };
        RevealBadge();
        stamped = new Border
        {
            CornerRadius = new(5),
            Padding = new(9, 4, 9, 4),
            Child = unavailableStamp,
            Background = Brush("Glass"),
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Bottom,
            IsHitTestVisible = false
        };
        View.Children.Add(stamped.Space(9, 0, 0, 9));
        resumeButton = Btn("恢复观看", () => SetPace(previousPace), "Secondary").WithIcon("\uE768", "Green", 13);
        resumeButton.HorizontalAlignment = HorizontalAlignment.Center;
        resumeButton.VerticalAlignment = VerticalAlignment.Center;
        resumeButton.Padding = new(12, 7, 12, 7);
        View.Children.Add(resumeButton);
        UpdateBadge();
    }
    void UpdateBadge()
    {
        if (paceButton == null || resumeButton == null || stamped == null)
            return;
        bool ok = Active && CanWatch;
        bool resting = Paused && ok;
        if (permissionTip != null)
        {
            string tip = ok || !studio.Previews.Allowed || !studio.IsFresh(key) ? "" :
                studio.Remote.GetValueOrDefault(key) is { SharingPaused: true } ? "需要恢复时，在对方电脑底部点「恢复共享」。" :
                studio.Remote.GetValueOrDefault(key) is { Allowed.View: false } ? "在对方电脑上找到本机，点「…」→「修改权限」。\n勾选「允许观看本机画面」。" : "";
            if (permissionTip.Text != tip)
            {
                permissionTip.Text = tip;
                permissionTip.Visibility = tip.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
            }
        }
        if (chooseAgain != null)
            chooseAgain.Visibility = NeedsWindow && ok && !resting ? Visibility.Visible : Visibility.Collapsed;
        var name = PaceName(Resolved);
        var nextText = ok ? name : "未观看";
        // UI Automation can read the button description between hovers.
        // Never leave an old resolution, timestamp or prior source there.
        string source = ok ? ScopeLabel : "";
        bool live = ok && !resting && arrived > 0 && Fresh;
        var help = !ok ? DeniedReason : resting ? "仅显示状态，已停止取帧" :
            Covered ? "预览被遮挡，已暂停取帧" : NeedsWindow ? "等待重新选择观看范围，未取帧" : live ? "仅观看，画面正在更新" : "等待新画面";
        var text = help + (source == "" ? "" : "    ·    " + source);
        if (AutomationProperties.GetHelpText(paceButton) != text)
            AutomationProperties.SetHelpText(paceButton, text);
        PositionPace(live, nextText);
        var hint = (miniSlot?.Child == null ? "" : time.Text + "    ·    " + nextText + "\n") + text + (ok ? "\n查看更新间隔、更改预览速度或只看状态" : "") +
            (ok && Hint != "" ? "\n" + Hint : "");
        if (!Equals(paceButton.ToolTip, hint))
            paceButton.ToolTip = hint;
        if (paceLabel.Text != nextText)
        {
            paceLabel.Text = nextText;
            AutomationProperties.SetName(paceButton, "预览速度 · " + nextText);
        }
        paceButton.Visibility = ok ? Visibility.Visible : Visibility.Collapsed;
        SourceCaption(ok);
        BadgeVisibility(live);
        stamped.Visibility = !ok && Last > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (!ok && Last > 0)
            unavailableStamp.Text = "最后画面  " + When(Last);
        paceLabel.Foreground = Brush(!ok || resting ? "Sub" : Resolved == PreviewPace.Smooth ? "Blue" : "Green");
        resumeButton.Visibility = resting ? Visibility.Visible : Visibility.Collapsed;
        note.Visibility = resting ? Visibility.Collapsed : Visibility.Visible;
    }
    // WPF IsVisible remains true outside a ScrollViewer's clipped viewport.
    internal static bool InViewport(FrameworkElement view)
    {
        if (!view.IsVisible || view.ActualWidth <= 0 || view.ActualHeight <= 0)
            return false;
        for (DependencyObject? node = VisualTreeHelper.GetParent(view); node != null; node = VisualTreeHelper.GetParent(node))
        {
            if (node is not ScrollContentPresenter clip)
                continue;
            var bounds = view.TransformToAncestor(clip).TransformBounds(new Rect(view.RenderSize));
            var visible = Rect.Intersect(bounds, new Rect(clip.RenderSize));
            if (visible.IsEmpty || visible.Width < 1 || visible.Height < 1)
                return false;
        }
        return true;
    }
}
