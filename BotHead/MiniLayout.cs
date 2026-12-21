using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using static BotHead.Ui;

namespace BotHead;

internal sealed partial class Mini
{
    internal bool Compact
    {
        get; private set;
    }
    Size expanded = new(448, 306);
    readonly HashSet<Viewer> enlarged = [];
    internal bool Shelved
    {
        get; private set;
    }
    Action<bool> setCompact = null!;
    readonly Button changeSize = Btn("精简", () => { }, "PinTool");
    internal static readonly Size NormalMin = new(330, 234), CompactMin = new(282, 180);

    internal const int NormalBars = 55, CompactBars = 40;
    internal static double FrameHeight(double width, double ratio, double availableHeight) =>
        Math.Round(Math.Clamp((width - 2) / Math.Clamp(ratio, .6, 4) + NormalBars, NormalMin.Height,
            Math.Max(NormalMin.Height, Math.Min(520, availableHeight - 36))));
    internal static Rect ResizeNearEdge(Rect area, Rect current, Size desired)
    {
        // Keep the nearer pair of edges still. Re-expanding after dragging
        // a compact window should never put its title outside the work area.
        double w = Math.Min(desired.Width, area.Width);
        double h = Math.Min(desired.Height, area.Height);
        double x = current.Left - area.Left < area.Right - current.Right ? current.Left : current.Right - w;
        double y = current.Top - area.Top < area.Bottom - current.Bottom ? current.Top : current.Bottom - h;
        return new Rect(Math.Clamp(x, area.Left, Math.Max(area.Left, area.Right - w)),
            Math.Clamp(y, area.Top, Math.Max(area.Top, area.Bottom - h)), w, h);
    }
    internal static Size Fold(Size full)
    {
        double w = Math.Round(Math.Clamp(full.Width * .75, CompactMin.Width, 420));
        return new(w, Math.Max(CompactMin.Height, Math.Round((w - 2) * 9 / 16 + CompactBars)));
    }

    internal static (string Label, string Tone) CompactActivity(Device? device, bool online)
    {
        if (device == null || !online)
            return ("离线", "Amber");
        var count = Activity.Read(device);
        string badge = Activity.Status(device);
        string N(int n) => n > 99 ? "99+" : n.ToString();
        if (badge is "接管中" or "自用" or "已暂停")
            return (badge, "Amber");
        if (badge == "等待处理")
            return ("待处理", "Amber");
        if (count.Checking > 0)
            return ("待核 " + N(count.Checking), "Amber");
        if (count.Running > 0)
            return ("运行 " + N(count.Running), "Blue");
        if (count.Queued > 0)
            return ("排队 " + N(count.Queued), "Amber");
        return badge == "空闲" ? ("空闲", "Green") : badge == "占用" ? ("占用", "Blue") : ("核对中", "Amber");
    }

    void SetUpSwitch(DockPanel bottom, Button large, FittedName deviceTitle, Func<Button, Task> choose, Button scope)
    {
        changeSize.Padding = new(0);
        void SetMode(bool compact)
        {
            Compact = compact;
            feed.CompactSource(compact, choose);
            compactWork.Visibility = compact ? Visibility.Visible : Visibility.Collapsed;
            large.Visibility = scope.Visibility = activityButton.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
            dot.Margin = new(0, 0, 7, 0);
            deviceTitle.Fit();
            bottom.Height = (compact ? CompactBars : NormalBars) - 2;
            changeSize.Tag = compact ? "\uE8A7" : "\uE73F";
            changeSize.Content = compact ? "展开" : "精简";
            AutomationProperties.SetName(changeSize, compact ? "展开小屏" : "精简小屏");
            changeSize.ToolTip = compact ? "恢复原尺寸和工具栏    Esc" : "切换到精简小屏";
            MinWidth = (compact ? CompactMin : NormalMin).Width;
            MinHeight = (compact ? CompactMin : NormalMin).Height;
        }
        setCompact = SetMode;
        SetMode(false);
        void Toggle()
        {
            HideWork();
            var size = IsVisible ? new Size(ActualWidth, ActualHeight) : new Size(Width, Height);
            var area = SystemParameters.WorkArea;
            var origin = new Point(Left, Top);
            if (IsVisible)
            {
                var dpi = VisualTreeHelper.GetDpi(this);
                var at = PointToScreen(new());
                origin = new(at.X / dpi.DpiScaleX, at.Y / dpi.DpiScaleY);
                area = DetailPlacement.WorkArea(this);
            }
            if (!Compact)
                expanded = size;
            var bounds = ResizeNearEdge(area, new(origin, size), Compact ? expanded : Fold(expanded));
            SetMode(!Compact);
            Width = bounds.Width;
            Height = bounds.Height;
            Left = bounds.Left;
            Top = bounds.Top;
        }
        changeSize.Click += (_, _) => Toggle();
        PreviewKeyDown += (_, e) =>
        {
            if (studio.Previews.Shortcut(e))
                return;
            if (!e.Handled && !e.IsRepeat && e.Key == Key.F7 && Keyboard.Modifiers == ModifierKeys.None)
            {
                ShowWork();
                e.Handled = true;
                return;
            }
            if (!e.Handled && feed.ZoomKey(e.Key, Keyboard.Modifiers))
            {
                e.Handled = true;
                return;
            }
            if (e.Key != Key.Escape || e.Handled)
                return;
            if (feed.Zoom > 1)
                feed.Magnify(0);
            else if (Compact)
                Toggle();
            else
                return;
            e.Handled = true;
        };
    }

    // A separate viewer opened via work history or the dashboard should
    // also move its own pin out of the way. Other PCs remain visible.
    internal void TrackViewer(Studio host, string key, Viewer viewer, bool visible)
    {
        if (closed || studio != host || peer.Id != key)
            return;
        if (visible ? !enlarged.Add(viewer) : !enlarged.Remove(viewer))
            return;
        UpdateVisibility();
    }
    internal bool CanReturn(Viewer viewer) =>
        !closed && !Shelved && enlarged.Count == 1 && enlarged.Contains(viewer);

    internal void SetShelved(bool value)
    {
        if (closed)
            return;
        Shelved = value;
        UpdateVisibility();
    }
    void UpdateVisibility()
    {
        if (closed || Dispatcher.HasShutdownStarted)
            return;
        bool visible = !Shelved && enlarged.Count == 0;
        feed.Active = visible;
        if (visible)
        {
            if (!IsVisible)
                Show();
        }
        else
        {
            HideWork();
            if (IsVisible)
                Hide();
            feed.Pause("等待恢复观看", true);
        }
    }
    internal void DockCompact(Rect bounds)
    {
        if (closed)
            return;
        HideWork();
        if (!Compact)
        {
            expanded = new(Width, Height);
            setCompact(true);
        }
        if (WindowState != WindowState.Normal)
            WindowState = WindowState.Normal;
        Width = bounds.Width;
        Height = bounds.Height;
        Left = bounds.Left;
        Top = bounds.Top;
        SetShelved(false);
    }
}
