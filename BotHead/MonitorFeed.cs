using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using static BotHead.Ui;
namespace BotHead;

// The card and a pinned view of the same window share one decode and one LAN request.
// The cache lives with this exact TLS session and holds no saved image files.
internal sealed class LiveFrames
{
    internal record Sample(BitmapImage Image, int Width, int Height, long Captured, string Proof, long Arrived, long Latency, string Digest, int TransferBytes, int BufferedMs = 0, string? Caption = null, DisplayPart[]? Displays = null)
    {
        public long InitialAge => Latency + BufferedMs;
    }
    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Link, LiveFrames> all = new();
    readonly Dictionary<(long, int, int, long), (long Time, Task<Sample> Fetch)> frames = [];
    internal static void Clear(Link link) => all.Remove(link);
    internal static void Trim(Link link)
    {
        if (!all.TryGetValue(link, out var pool))
            return;
        lock (pool.frames)
        {
            long now = Environment.TickCount64;
            foreach (var k in pool.frames.Where(v => now - v.Value.Time > 5200 && v.Value.Fetch.IsCompleted).Select(v => v.Key).ToArray())
                pool.frames.Remove(k);
        }
    }
    internal static bool Reusable(Frame frame, Sample? prior) => prior != null && frame.Jpeg.Length == 0 &&
        frame.Unchanged.Length == 64 && frame.Unchanged == prior.Digest && prior.Width == frame.W && prior.Height == frame.H;
    static async Task<Sample> Read(Link link, ViewTarget target, int width, Sample? prior)
    {
        var stats = target.Hwnd == 0 ? link.Desktops : link.Windows;
        var start = Stopwatch.GetTimestamp();
        try
        {
            var packet = await link.Call("frame", new
            {
                hwnd = target.Hwnd,
                pid = target.Process,
                width,
                known = prior?.Digest
            }, 3).ConfigureAwait(false);
            var sample = DecodeSample(packet.As<Frame>(), target, prior, start);
            stats.Complete(sample.TransferBytes, sample.Latency, Now, sample.BufferedMs);
            return sample;
        }
        catch { stats.Miss(); throw; }
    }
    internal static Sample DecodeSample(Frame frame, ViewTarget target, Sample? prior, long start)
    {
        Require(frame.Window == target.Hwnd && frame.Pid == target.Process, "来源已改变");
        Require(frame.Displays == null || frame.Window == 0 && DisplayPart.Valid(frame.W, frame.H, frame.Displays), "显示器布局无效，正在重新核对");
        bool same = Reusable(frame, prior);
        Require(same || frame.Jpeg.Length > 0 && frame.Unchanged == "", "画面需要完整刷新");
        var image = same ? prior!.Image : Decode(frame.Jpeg);
        string digest = same ? prior!.Digest : Hash(frame.Jpeg);
        long elapsed = (long)Math.Ceiling(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
        Require(frame.BufferedMs is >= 0 and <= 1000 && elapsed + frame.BufferedMs < 3000, "画面延迟，正在重连");
        string? caption = target.Hwnd == 0 ? null : frame.Caption;
        Require(caption == null || caption.Length <= 179 && !string.IsNullOrWhiteSpace(caption), "窗口标题无效");
        return new(image, frame.W, frame.H, frame.Captured, target.Hwnd == 0 ? frame.Proof : "", Environment.TickCount64, elapsed,
            digest, frame.Jpeg.Length, frame.BufferedMs, caption, frame.Displays);
    }
    // Small read-only views may consume a newer picture requested at greater
    // resolution, including a still-pending request. The original timing and
    // authority stay on the sample. Large / explicit refreshes use shareMs=0.
    Task<Sample>? Borrow(Link link, ViewTarget target, int width, int shareMs, long revision, long tick)
    {
        long newest = long.MinValue;
        int chosen = 0;
        Task<Sample>? hit = null;
        foreach (var ((window, pid, size, version), entry) in frames)
        {
            if (window != target.Hwnd || pid != target.Process || version != revision || size < width ||
                entry.Time < newest || entry.Time == newest && size <= chosen)
                continue;
            bool inflight = !entry.Fetch.IsCompleted;
            bool exact = inflight && size == width;
            if (!exact && (shareMs <= 0 || tick - entry.Time >= shareMs))
                continue;
            if (!inflight && (!entry.Fetch.IsCompletedSuccessfully ||
                PreviewTiming.Age(entry.Fetch.Result.Arrived, entry.Fetch.Result.InitialAge, tick) > PreviewTiming.AcceptMs))
                continue;
            hit = entry.Fetch;
            newest = entry.Time;
            chosen = size;
        }
        if (hit != null)
            (target.Hwnd == 0 ? link.Desktops : link.Windows).Shared(chosen > width);
        return hit;
    }
    public static Task<Sample> Get(Link link, ViewTarget target, int width, int shareMs, long revision, bool dedicated = false)
    {
        var pool = all.GetValue(link, _ => new());
        var key = (target.Hwnd, target.Process, width, revision);
        long tick = Environment.TickCount64;
        lock (pool.frames)
        {
            foreach (var id in pool.frames.Where(x => tick - x.Value.Time > 5200).Select(x => x.Key).ToArray())
                pool.frames.Remove(id);
            if (!dedicated && pool.Borrow(link, target, width, shareMs, revision, tick) is { } shared)
                return shared;
            pool.frames.TryGetValue(key, out var old);
            var prior = old.Fetch?.IsCompletedSuccessfully == true ? old.Fetch.Result : null;
            var next = Task.Run(() => Read(link, target, width, prior));
            pool.frames[key] = (tick, next);
            return next;
        }
    }
}

internal sealed partial class MonitorFeed(Studio studio, string key, bool large) : IDisposable
{
    bool IsViewer => large;
    readonly Image surface = new() { Stretch = Stretch.Uniform, SnapsToDevicePixels = true };
    readonly TextBlock note = Text("正在请求只读画面", 14, "Ink", true, true);
    readonly TextBlock time = Text("等待画面", 12, "Sub");
    TextBlock? permissionTip;
    readonly TextBlock lastCaption = Text("", 13, "Amber", false, true);
    Button? chooseAgain;
    internal bool Overview { get; init; }
    Button? resumeAll;
    internal Func<Button, Task>? PickWindow;
    long lastSeen;
    void Stamp()
    {
        if (!large || lastCaption.Visibility != Visibility.Visible || Last == 0)
            return;
        long elapsed = Math.Max(0, Environment.TickCount64 - lastSeen) / 1000;
        string age = elapsed < 60 ? elapsed + " 秒" : elapsed < 3600 ? elapsed / 60 + " 分钟" : elapsed / 3600 + " 小时";
        string label = "最后画面  " + When(Last) + "    ·    " + (!studio.Previews.Allowed ? "已停止取帧" :
            elapsed == 0 ? "未收到新帧" : "已等待新帧 " + age);
        if (lastCaption.Text != label)
            lastCaption.Text = label;
    }
    readonly CancellationTokenSource stop = new();
    public readonly Grid View = new() { Background = Brush("Matte"), ClipToBounds = true };
    public ViewTarget Target = new(0, 0, "整个桌面");
    public Link? LastLink;
    public long Last;
    public bool Active = true;
    bool controlling;
    public bool Controlling
    {
        get => controlling;
        set
        {
            if (controlling != value)
                ClearStats();
            controlling = value;
        }
    }
    int nativeWidth, nativeHeight;
    internal double SourceRatio => nativeWidth > 0 && nativeHeight > 0
        ? (double)nativeWidth / nativeHeight : 16d / 9;
    internal event Action? SourceResized;
    DisplayPart[]? displays;
    long arrived, fetchMs;
    public string Proof { get; private set; } = "";
    bool needProof;
    internal void RequestProof()
    {
        Require(large && !Controlling && Target.Hwnd == 0 && Active && CanWatch, "请重新核对整机桌面");
        Proof = "";
        needProof = true;
        InvalidateStream();
    }
    public bool Fresh => Active && !Paused && !Covered && !NeedsWindow && CanWatch && arrived != 0 && PreviewTiming.Age(arrived, fetchMs, Environment.TickCount64) < PreviewTiming.FreshMs && LastLink != null && studio.Network.Get(key) == LastLink;
    DispatcherTimer? privacy;
    internal bool ClockActive => privacy?.IsEnabled == true;
    public bool CanWatch => studio.Previews.Allowed && studio.Observation(key).Watchable(Now);
    public string DeniedReason => !studio.Previews.Allowed ? studio.Previews.Message :
        !studio.IsFresh(key) ? "连接中断，等待核对" : studio.Remote.GetValueOrDefault(key) is { SharingPaused: true } ||
        studio.Network.Get(key)?.AwaitingViewStatus(studio.Remote.GetValueOrDefault(key)?.ViewRevision ?? 0) == true ? "对方已暂停共享画面" : "对方未授权观看";
    public string Detail = "";
    public string Hint { get; private set; } = "";
    public bool Saving;
    public string Quality = "自动";
    int stillSamples;
    long latency;
    int autoWidth = 1600;
    int TargetWidth()
    {
        if (!large)
        {
            if (Zoom > 1)
                return 1600;
            if (Resolved == PreviewPace.Low)
                return 640;
            if (Resolved == PreviewPace.Smooth)
                return 800;
            double width = View.ActualWidth * VisualTreeHelper.GetDpi(View).DpiScaleX;
            return width > 1180 ? 1280 : width > 880 ? 1024 : 800;
        }
        if (Quality == "节流")
            return Zoom > 1 ? 1600 : 1024;
        if (Quality == "高清")
            return Zoom > 1 ? 2560 : Controlling ? 2048 : 1920;
        return Zoom > 1 ? 2560 : Controlling && autoWidth >= 1600 ? 1920 : autoWidth;
    }
    void Adapt(long sample)
    {
        if (Quality != "自动")
            return;
        latency = latency == 0 ? sample : (latency * 4 + sample) / 5;
        if (latency > 300)
            autoWidth = 1024;
        else if (latency > 190 && autoWidth > 1280)
            autoWidth = 1280;
        else if (latency < 105)
            autoWidth = 1600;
        else if (latency < 155 && autoWidth < 1280)
            autoWidth = 1280;
    }
    public double Zoom { get; private set; } = 1;
    Vector offset;
    Point? dragging;
    public event Action? ZoomChanged;
    internal event Action? FirstPicture;
    public bool AllowsZoom;
    void ViewingChanged()
    {
        if (stop.IsCancellationRequested)
            return;
        InvalidateStream();
        needProof = false;
        cover.Clear();
        if (studio.Network.Get(key) is { } link)
            LiveFrames.Clear(link);
        Pause(!CanWatch ? DeniedReason : Paused ? "仅显示状态" : "正在恢复只读预览", true);
    }
    public void Begin()
    {
        studio.Previews.Changed += ViewingChanged;
        if (!Overview)
        {
            resumeAll = Btn("恢复全部预览", () => studio.Previews.Pause(false), "Secondary").WithIcon("\uE768", "Green", 13);
            resumeAll.Padding = new(11, 6, 11, 6);
            resumeAll.ToolTip = "只恢复原本可见的只读画面。单独设置的“只看状态”保持不变，不会恢复键鼠。";
            resumeAll.HorizontalAlignment = HorizontalAlignment.Center;
            resumeAll.Visibility = Visibility.Collapsed;
        }
        privacy = Timer(220, () =>
        {
            position?.Expire();
            CheckCover();
            UpdateBadge();
            Stamp();
            if (!CanWatch && (surface.Source != null || LastLink != null || note.Text != DeniedReason))
                Pause(DeniedReason, true);
            else if (arrived != 0 && !large && !InViewport(View))
                Pause("预览已移出可见区域", true);
            else if (arrived != 0 && !Fresh)
                Pause("画面已过期，正在请求新帧", true);
            drawStats?.Invoke();
        });
        note.HorizontalAlignment = HorizontalAlignment.Center;
        note.TextAlignment = TextAlignment.Center;
        surface.RenderTransformOrigin = new(.5, .5);
        RenderOptions.SetBitmapScalingMode(surface, BitmapScalingMode.LowQuality);
        View.Children.Add(surface);
        if (large)
        {
            lastCaption.Visibility = Visibility.Collapsed;
            lastCaption.TextAlignment = TextAlignment.Center;
            var message = Stack(note, lastCaption.Space(0, 8));
            message.VerticalAlignment = VerticalAlignment.Center;
            note.IsHitTestVisible = lastCaption.IsHitTestVisible = false;
            if (PickWindow is { } select)
            {
                chooseAgain = AsyncBtn("重新选择窗口", () => select(chooseAgain!), "Positive").WithIcon("\uE8B4", "OnAccent", 14);
                chooseAgain.HorizontalAlignment = HorizontalAlignment.Center;
                chooseAgain.Visibility = Visibility.Collapsed;
                chooseAgain.ToolTip = "先查看可见窗口，选定后再看画面";
                message.Children.Add(chooseAgain.Space(0, 16));
            }
            if (resumeAll != null)
                message.Children.Add(resumeAll.Space(0, 10));
            View.Children.Add(message.Space(16, 12, 16, 12));
        }
        else
        {
            var group = Stack(note);
            note.IsHitTestVisible = false;
            if (Overview)
            {
                permissionTip = Text("", 13, "Sub", false, true);
                permissionTip.MaxWidth = 404;
                permissionTip.TextAlignment = TextAlignment.Center;
                permissionTip.IsHitTestVisible = false;
                permissionTip.Visibility = Visibility.Collapsed;
                group.Children.Add(permissionTip.Space(0, 7));
            }
            if (PickWindow is { } select)
            {
                chooseAgain = AsyncBtn("重新选窗", () => select(chooseAgain!), "Secondary").WithIcon("\uE8B4", "Green", 13);
                chooseAgain.HorizontalAlignment = HorizontalAlignment.Center;
                chooseAgain.Padding = new(12, 6, 12, 6);
                chooseAgain.Visibility = Visibility.Collapsed;
                chooseAgain.ToolTip = "选择窗口或整个桌面，选定后才开始观看";
                group.Children.Add(chooseAgain.Space(0, 9));
            }
            if (resumeAll != null)
                group.Children.Add(resumeAll.Space(0, 9));
            group.VerticalAlignment = VerticalAlignment.Center;
            View.Children.Add(group.Space(12, 9, 12, 9));
            AddBadge();
        }
        View.SizeChanged += (_, _) =>
        {
            CancelSelection();
            UpdateTransform();
        };
        if (!View.IsVisible)
            privacy.Stop();
        View.IsVisibleChanged += (_, _) =>
        {
            if (stop.IsCancellationRequested)
                return;
            InvalidateStream();
            cover.Clear();
            if (View.IsVisible)
            {
                privacy.Start();
                if (!large)
                    RevealBadge();
            }
            else
            {
                privacy.Stop();
                Pause(Paused ? "仅显示状态" : "正在恢复画面", true);
            }
        };
        View.MouseWheel += (_, e) =>
        {
            if (!AllowsZoom || Controlling || !Fresh)
                return;
            Magnify(e.Delta > 0 ? 1.25 : .8, e.GetPosition(View));
            e.Handled = true;
        };
        View.MouseLeftButtonDown += (_, e) =>
        {
            if (CanInspect && (Selecting || Keyboard.Modifiers == ModifierKeys.Shift))
            {
                e.Handled = true;
                if (StartSelection(e.GetPosition(View)) && !View.CaptureMouse())
                    CancelSelection();
                return;
            }
            if (!Controlling && Zoom > 1 && AllowsZoom && Fresh)
            {
                UpdateTransform();
                dragging = e.GetPosition(View);
                View.CaptureMouse();
                e.Handled = true;
            }
        };
        View.MouseMove += (_, e) =>
        {
            if (start.HasValue)
            {
                if (e.LeftButton == MouseButtonState.Pressed)
                    DragSelection(e.GetPosition(View));
                else
                    CancelSelection();
                e.Handled = true;
                return;
            }
            if (Controlling || dragging == null)
                return;
            if (e.LeftButton != MouseButtonState.Pressed)
            {
                EndDrag();
                return;
            }
            var pt = e.GetPosition(View);
            offset += pt - dragging.Value;
            dragging = pt;
            UpdateTransform();
        };
        View.MouseLeftButtonUp += (_, e) =>
        {
            if (start.HasValue)
            {
                e.Handled = true;
                FinishSelection(e.GetPosition(View));
            }
            else if (dragging != null)
                EndDrag();
        };
        View.LostMouseCapture += (_, _) =>
        {
            dragging = null;
            CancelSelection();
        };
        if (!studio.Previews.Allowed)
            ViewingChanged();
        _ = View.Dispatcher.InvokeAsync(() => Fire(Pump, ex => { if (!stop.IsCancellationRequested) studio.Store.Note("画面 · " + ex.Message); }));
    }
    void EndDrag()
    {
        dragging = null;
        if (View.IsMouseCaptured)
            View.ReleaseMouseCapture();
    }
    public void Magnify(double factor, Point? pivot = null)
    {
        if (Controlling || factor != 0 && (!AllowsZoom || !Fresh || !double.IsFinite(factor)))
            return;
        CancelSelection();
        double next = factor == 0 ? 1 : Math.Round(Math.Clamp(Zoom * factor, 1, 4), 3);
        var center = new Point(View.ActualWidth * .5, View.ActualHeight * .5);
        var delta = (pivot ?? center) - center;
        offset = delta - (delta - offset) * (next / Zoom);
        Zoom = next;
        if (Zoom == 1)
        {
            offset = new Vector();
            EndDrag();
        }
        UpdateTransform();
        ZoomChanged?.Invoke();
    }
    void UpdateTransform()
    {
        if (Zoom == 1 || surface.Source is not { } image)
        {
            position?.Clear();
            surface.RenderTransform = Transform.Identity;
            if (AllowsZoom)
                View.Cursor = Cursors.Arrow;
            return;
        }
        var box = GeometryAt(image);
        offset = box.Offset;
        surface.RenderTransform = new MatrixTransform(Zoom, 0, 0, Zoom, offset.X, offset.Y);
        View.Cursor = Cursors.Hand;
        ShowPosition(box, image);
    }
    public void Pause(string why, bool clear = false)
    {
        ClearStats();
        if (!studio.Previews.Allowed)
        {
            why = studio.Previews.Message;
            clear = true;
        }
        if (resumeAll != null)
            resumeAll.Visibility = studio.Previews.Paused && studio.Previews.Desktop && Active ?
                Visibility.Visible : Visibility.Collapsed;
        CancelSelection();
        LastLink = null;
        Proof = "";
        displays = null;
        arrived = 0;
        position?.Clear();
        if (clear)
        {
            checkedWindow = null;
            newFrame = true;
            surface.Source = null;
            EndDrag();
        }
        surface.Opacity = 0.16;
        note.Text = why;
        time.Text = Paused ? Last == 0 ? "预览已关" : "最后画面  " + When(Last) :
            Last != 0 ? "最后画面  " + When(Last) : NeedsWindow ? "待选窗" : CanWatch ? "等待画面" : "等待连接";
        time.Foreground = Brush("Amber");
        if (large)
        {
            if (chooseAgain != null)
                chooseAgain.Visibility = NeedsWindow && CanWatch && Active && !Controlling ? Visibility.Visible : Visibility.Collapsed;
            lastCaption.Visibility = Last > 0 ? Visibility.Visible : Visibility.Collapsed;
            Stamp();
        }
        Detail = large ? time.Text : note.Text + "    ·    " + time.Text;
        Hint = Detail;
        UpdateBadge();
    }
    public void SetTarget(ViewTarget t)
    {
        Target = t;
        needProof = false;
        MissingSelection = false;
        NeedsWindow = false;
        checkedWindow = null;
        InvalidateStream();
        Last = latency = 0;
        autoWidth = 1600;
        surface.Source = null;
        Magnify(0);
        Pause(Paused ? "仅显示状态" : "正在连接 " + Short(t.Title, 36));
        PreferenceChanged?.Invoke();
    }
    async Task Pump()
    {
        while (!stop.IsCancellationRequested)
        {
            wake.Wait(0);
            // Hidden WPF windows keep their visual trees, including pinned cards.
            // Wait for a visible transition or disposal without a background poll.
            if (!View.IsVisible)
            {
                await wake.WaitAsync(stop.Token);
                continue;
            }
            if (!Active || Paused || Covered || !CanWatch || !InViewport(View) || Window.GetWindow(View)?.WindowState == WindowState.Minimized)
            {
                if (LastLink != null)
                    Pause("已暂停观看", true);
                await Next(300);
                continue;
            }
            if (MissingSelection)
            {
                Pause("上次只看单窗，请重新选择", true);
                await Next(1000);
                continue;
            }
            var current = Target;
            var ticket = epoch;
            var link = studio.Network.Get(key);
            try
            {
                if (link == null)
                    throw new IOException("连接中断，正在等待重连");
                var width = TargetWidth();
                long revision = studio.Remote.GetValueOrDefault(key)?.ViewRevision ?? 0;
                bool Current() => ticket == epoch && !Paused && !Covered && Active && CanWatch && studio.Remote.GetValueOrDefault(key)?.ViewRevision == revision &&
                    current == Target && studio.Network.Get(key) == link && InViewport(View) &&
                    Window.GetWindow(View)?.WindowState != WindowState.Minimized && !stop.IsCancellationRequested;
                bool review = current.Hwnd != 0 && checkedWindow != (link.Session, revision, current);
                if (review && !await ReviewWindow(link, revision, current, Current))
                    continue;
                int reuse = large || newFrame ? 0 : PreviewTiming.For(Resolved, stillSamples).ReuseMs;
                newFrame = false;
                var frame = await LiveFrames.Get(link, current, width, reuse, revision, needProof || review);
                if (!Current() || current.Hwnd != 0 && checkedWindow != (link.Session, revision, current))
                    continue;
                if (PreviewTiming.Age(frame.Arrived, frame.InitialAge, Environment.TickCount64) > PreviewTiming.AcceptMs)
                    throw new IOException("画面过期，正在请求新帧");
                if (!AcceptCaption(link, revision, current, frame.Caption, review))
                    continue;
                Adapt(frame.Latency);
                stillSamples = frame.TransferBytes == 0 ? Math.Min(6, stillSamples + 1) : 0;
                bool reshape = surface.Source == null ||
                    Math.Abs(surface.Source.Width / surface.Source.Height - frame.Image.Width / frame.Image.Height) > .001;
                if (Selecting && (reshape || nativeWidth != frame.Width || nativeHeight != frame.Height ||
                    !(displays ?? []).SequenceEqual(frame.Displays ?? [])))
                    CancelSelection();
                if (!ReferenceEquals(surface.Source, frame.Image))
                    surface.Source = frame.Image;
                surface.Opacity = 1;
                RecordRefresh(link, revision, frame);
                bool firstPicture = arrived == 0;
                LastLink = link;
                Last = frame.Captured;
                Proof = frame.Proof;
                bool sizeChanged = nativeWidth != frame.Width || nativeHeight != frame.Height;
                nativeWidth = frame.Width;
                nativeHeight = frame.Height;
                displays = frame.Displays;
                needProof = false;
                lastSeen = arrived = frame.Arrived;
                fetchMs = frame.InitialAge;
                if (Zoom > 1 && reshape)
                    UpdateTransform();
                else
                    position?.Refresh(frame.Image);
                if (large && lastCaption.Visibility == Visibility.Visible)
                {
                    lastCaption.Text = "";
                    lastCaption.Visibility = Visibility.Collapsed;
                }
                note.Text = "";
                if (chooseAgain != null)
                    chooseAgain.Visibility = Visibility.Collapsed;
                Detail = $"{frame.Width} × {frame.Height}    ·    {Clock(frame.Captured)}    ·    {frame.Latency} ms";
                Hint = $"原始画面  {frame.Width} × {frame.Height}    采集于对方时间 {Clock(frame.Captured)}\n取帧与解码 {frame.Latency} ms" +
                    (frame.BufferedMs > 0 ? $"    ·    请求前已缓存 {frame.BufferedMs} ms" : "") +
                    (frame.TransferBytes > 0 ? $"    ·    {frame.TransferBytes / 1024d:0.0} KiB JPEG" : "    ·    画面未变，省去重复传图");
                time.Text = (Controlling ? "接管" : "只读") + "   " + Clock(frame.Captured);
                time.Foreground = Brush("Ink");
                // A wall of clocks should not obscure newly connected desktops.
                // Explicitly pinned indicators and stale notices remain visible.
                if (firstPicture && Overview && !View.IsMouseOver && !View.IsKeyboardFocusWithin)
                    badgeUntil = 0;
                if (!large)
                    UpdateBadge();
                // Keep fine text legible on a downscaled window in the mini.
                // Overview tiles, live desktops and the control path retain fast sampling.
                if (firstPicture && !large && !Overview)
                    RenderOptions.SetBitmapScalingMode(surface, Target.Hwnd == 0 ? BitmapScalingMode.LowQuality : BitmapScalingMode.HighQuality);
                if (sizeChanged)
                    SourceResized?.Invoke();
                if (firstPicture)
                    FirstPicture?.Invoke();
            }
            catch (Exception ex)
            {
                if (ticket != epoch || current != Target || Paused || !Active || !CanWatch || stop.IsCancellationRequested)
                    continue;
                Pause(Short(ex.GetBaseException().Message, 90), true);
                await Next(1160);
                continue;
            }
            int interval = Controlling ? 26 : large ? Quality == "节流" ? 420 : 210 : PreviewTiming.For(Resolved, stillSamples).WaitMs;
            if (large && !Controlling && stillSamples >= 3)
                interval = Math.Max(interval, Quality == "节流" ? 950 : 550);
            await Next(PreviewTiming.NextPoll(interval, PreviewTiming.Age(arrived, fetchMs, Environment.TickCount64)));
        }
    }
    public bool PointAt(Point pt, out int x, out int y, bool clamp = false)
    {
        x = y = 0;
        if (surface.Source == null || !Fresh || Zoom != 1 || Target.Hwnd != 0)
            return false;
        return Coordinate.TryMap(pt.X, pt.Y, View.ActualWidth, View.ActualHeight, surface.Source.Width, surface.Source.Height, clamp, out x, out y) &&
            DisplayPart.Hit(x, y, nativeWidth, nativeHeight, displays);
    }
    public void Dispose()
    {
        CancelSelection();
        Active = false;
        studio.Previews.Changed -= ViewingChanged;
        LastLink = null;
        Proof = "";
        needProof = false;
        checkedWindow = null;
        cover.Clear();
        stop.Cancel();
        ClearStats();
        privacy?.Stop();
        position?.Clear();
        EndDrag();
        surface.Source = null;
    }
}
internal static class Coordinate
{
    public static bool TryMap(double px, double py, double boxWidth, double boxHeight, double imageWidth, double imageHeight, bool clamp, out int x, out int y)
    {
        x = y = 0;
        if (imageWidth <= 0 || imageHeight <= 0 || boxWidth <= 0 || boxHeight <= 0 ||
            !double.IsFinite(px) || !double.IsFinite(py) || !double.IsFinite(boxWidth) || !double.IsFinite(boxHeight) ||
            !double.IsFinite(imageWidth) || !double.IsFinite(imageHeight))
            return false;
        double scale = Math.Min(boxWidth / imageWidth, boxHeight / imageHeight);
        double dx = (px - (boxWidth - imageWidth * scale) / 2) / (imageWidth * scale);
        double dy = (py - (boxHeight - imageHeight * scale) / 2) / (imageHeight * scale);
        if (!double.IsFinite(dx) || !double.IsFinite(dy) || !clamp && (dx < 0 || dx > 1 || dy < 0 || dy > 1))
            return false;
        x = (int)Math.Round(Math.Clamp(dx, 0, 1) * 65535);
        y = (int)Math.Round(Math.Clamp(dy, 0, 1) * 65535);
        return true;
    }
}
