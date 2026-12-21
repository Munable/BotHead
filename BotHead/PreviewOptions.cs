using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using static BotHead.Ui;

namespace BotHead;

internal sealed partial class MonitorFeed
{
    readonly PreviewTrend trend = new();
    Popup? stats;
    Action? drawStats;
    int stamp;
    internal bool StatsVisible => stats?.IsOpen == true;
    internal Border? StatsPanel => StatsVisible ? stats?.Child as Border : null;
    internal int RecentUpdates => trend.Count;
    long recentRevision;
    void ClearStats()
    {
        trend.Clear();
        if (stats != null)
            stats.IsOpen = false;
    }
    void RecordRefresh(Link link, long revision, LiveFrames.Sample frame)
    {
        if (Controlling)
            return;
        if (link != LastLink || revision != recentRevision)
            ClearStats();
        recentRevision = revision;
        long now = Environment.TickCount64;
        trend.Add(now, frame.Latency, PreviewTiming.Age(frame.Arrived, frame.InitialAge, now), frame.TransferBytes == 0);
        stamp++;
    }

    internal bool OpenSpeeds()
    {
        if (paceButton == null)
            return false;
        var inherited = PaceName(PreviewTiming.Resolve(PreviewPace.Follow, Saving));
        PreviewPanel.Choice Level(string title, string hint, PreviewPace value) =>
            new(title, hint, pace == value, () => SetPace(value));
        return OpenStats(paceButton, [
            Level("跟随", "跟随看板设置    ·    " + inherited, PreviewPace.Follow),
            Level("常速", "约每秒一帧", PreviewPace.Normal),
            Level("流畅", "每秒最多四帧，静止时降频", PreviewPace.Smooth),
            Level("低频", "约每两到三秒一帧", PreviewPace.Low)
        ], [
            Level("只看状态", "仅停止这张预览，照常接收工作状态", PreviewPace.Paused),
            new("常显时间和速度", badgePinned ? "再次选择可取消常显" : "让时间和速度始终显示在此处", badgePinned, () => PinBadge(!badgePinned))
        ]);
    }

    internal bool OpenStats(Button anchor, PreviewPanel.Choice[] levels, PreviewPanel.Choice[]? extra = null)
    {
        // IsOpen becomes false before WPF posts Closed. A keyboard or
        // accessibility invocation in that interval belongs to a new menu.
        if (StatsVisible)
            return true;
        if (Controlling || stop.IsCancellationRequested || !anchor.IsVisible ||
            !anchor.IsEnabled || !Fresh || LastLink is not { } link || trend.Count == 0 || !InViewport(View))
            return false;
        long revision = recentRevision;
        int ticket = epoch;
        ViewTarget source = Target;
        var owner = Window.GetWindow(anchor);
        bool Current() => !stop.IsCancellationRequested && !Controlling && ticket == epoch &&
            owner != null && owner.IsVisible && owner.WindowState != WindowState.Minimized &&
            anchor.IsEnabled && anchor.IsVisible && Window.GetWindow(anchor) == owner &&
            Fresh && LastLink == link && source == Target && InViewport(View) &&
            studio.Remote.GetValueOrDefault(key)?.ViewRevision == revision;
        if (!Current())
            return false;
        CancelSelection();
        var popup = new Popup
        {
            PlacementTarget = anchor, Placement = PlacementMode.Top, VerticalOffset = -6,
            AllowsTransparency = true, StaysOpen = false
        };
        void Close()
        {
            if (stats == popup)
                popup.IsOpen = false;
        }
        void Apply(Action item)
        {
            if (!popup.IsOpen || stats != popup || !Current())
            {
                Close();
                return;
            }
            Close();
            if (Current())
                item();
        }
        void PauseAll() => studio.Previews.Pause(true);
        var content = new PreviewPanel(IsViewer, Target.Hwnd != 0, levels, Close, Apply, extra, IsViewer ? null : PauseAll);
        popup.Child = content.Root;
        popup.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.H && Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift))
            {
                e.Handled = true;
                if (!e.IsRepeat && stats == popup && popup.IsOpen)
                {
                    Close();
                    PauseAll();
                }
            }
        };
        int drawn = stamp - 1;
        void Draw()
        {
            if (!Current() || surface.Source is not BitmapSource img)
            {
                Close();
                return;
            }
            if (drawn == stamp)
                return;
            drawn = stamp;
            if (trend.Read() is { } data)
                content.Draw(data, nativeWidth, nativeHeight, img.PixelWidth, img.PixelHeight);
        }
        void Move(object? _, EventArgs e) => Close();
        void Drop()
        {
            owner!.LocationChanged -= Move;
            owner.StateChanged -= Move;
            if (stats != popup)
                return;
            stats = null;
            drawStats = null;
            if (!stop.IsCancellationRequested && Active)
                RevealBadge();
        }
        owner!.LocationChanged += Move;
        owner.StateChanged += Move;
        popup.Closed += (_, _) => Drop();
        stats = popup;
        drawStats = Draw;
        try
        {
            Draw();
            PopupAnchor.Open(anchor, popup, content.First, true);
            Draw();
        }
        catch { Drop(); throw; }
        return true;
    }
}
