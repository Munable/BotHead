using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using static BotHead.Ui;

namespace BotHead;

internal sealed class Driver(Link link, string token)
{
    readonly List<Stroke> batch = [];
    long heartbeat;
    int serial;
    bool sending, ended;
    public Link Connection => link;
    public bool Revoked => link.Revoked(token);
    public string EndReason => link.EndedReason(token);
    public bool Active => !ended && link.Live && !Revoked;
    public Task? ReleasePending
    {
        get; private set;
    }
    public event Action<string>? Lost;
    public static async Task<Driver> Start(Link l, string proof, string reviewId)
    {
        var r = await l.Call("acquire", new
        {
            proof,
            reviewId
        }, 5);
        Require(Guid.TryParseExact(r.Str("token"), "N", out _) && !l.Revoked(r.Str("token")), "控制尚未确认或对方已交还");
        return new(l, r.Str("token"));
    }
    public void Queue(Stroke s)
    {
        if (!Active)
            return;
        if (s.Kind == "move" && batch.Count > 0 && batch[^1].Kind == "move")
            batch[^1] = s;
        else
            batch.Add(s);
        if (batch.Count >= 90)
            Stop("输入拥塞，已交还");
    }
    public async Task Flush()
    {
        if (!Active || sending || batch.Count == 0 && Environment.TickCount64 - heartbeat < 1100)
            return;
        sending = true;
        heartbeat = Environment.TickCount64;
        var events = batch.ToArray();
        batch.Clear();
        try
        {
            await link.Call("input", new
            {
                token,
                sequence = ++serial,
                events
            }, 3);
        }
        catch (Exception ex) { Stop("已停止 · " + ex.Message); }
        finally { sending = false; }
    }
    public void Stop(string reason = "已交还，恢复只读")
    {
        if (ended)
            return;
        ended = true;
        batch.Clear();
        ReleasePending = Fire(async () => { if (link.Live) await link.Call("release", new { token }, 2); }, _ => { });
        Lost?.Invoke(reason);
    }
}
// During a drag, WPF routes mouse events to the image. Keep capturing
// until the last button we forwarded is up, even for two-button gestures.
internal sealed class PointerHold
{
    readonly HashSet<int> buttons = [];
    public bool Any => buttons.Count > 0;
    public bool Press(int code) => code is >= 1 and <= 3 && buttons.Add(code);
    public bool Lift(int code) => buttons.Remove(code);
    public void Reset() => buttons.Clear();
}
internal sealed partial class Viewer : Window
{
    readonly Studio studio; readonly string key;
    string DisplayName => studio.Store.Find(key) is Friend f ? PeerNames.Label(studio.Store, f) : "已解除配对";
    readonly MonitorFeed feed;
    internal MonitorFeed Preview => feed;
    readonly ControlEntry entry;
    readonly Button scope, control, switcher, sendEsc, choosePeer;
    readonly Button toMini;
    readonly WeakReference<Mini>? sourcePin;
    readonly HandoffBar handoff;
    Job? paused;
    string receiptSession = "";
    long returnedAt, receivedAt;
    readonly Border frameBorder, watching;
    readonly ViewerScreen screen;
    internal bool BarsHidden => screen.Folded;
    bool returnPending, choosingScope;
    readonly FrameworkElement controllingTitle;
    readonly StackPanel zoomPad;
    bool taking, resuming, expanded;
    bool cancelledTake, confirmingTake, pauseRequested;
    readonly Button cancelTake;
    int transition;
    WindowState initialState;
    Rect normalBounds;
    readonly Button expand, fixBars;
    bool pinnedBars;
    readonly TextBlock status, detail, currentWork;
    readonly DispatcherTimer timer;
    readonly PointerHold held = new();
    Driver? driver;
    bool closing;
    System.Drawing.Point previousCursor;
    internal void RegisterPin(Mini pin)
    {
        if (IsVisible && WindowState != WindowState.Minimized && !closing)
            pin.TrackViewer(studio, key, this, true);
    }
    public Viewer(Studio studio, Friend peer, ViewTarget? target = null, ThreadOpening? opening = null, ViewerRoute? route = null, Mini? origin = null)
    {
        this.studio = studio;
        sourcePin = origin == null ? null : new(origin);
        key = peer.Id;
        var initialName = PeerNames.Label(studio.Store, peer);
        Title = "BotHead  /  " + initialName + "  ·  只读";
        Width = Math.Min(1380, SystemParameters.WorkArea.Width * 0.89);
        Height = Math.Min(900, SystemParameters.WorkArea.Height * 0.88);
        MinWidth = 710;
        MinHeight = 420;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Dark(this);
        feed = new(studio, key, true);
        this.route = route ?? new();
        feed.Quality = this.route.For(key).Quality;
        readSelection = target ?? this.route.For(key).Scope;
        feed.CaptionChanged += selected => readSelection = selected;
        feed.PickWindow = Pick;
        if (readSelection.Hwnd != 0)
            feed.SetTarget(readSelection);
        feed.Begin();
        var view = feed.View;
        feed.AllowsZoom = true;
        scope = AsyncBtn(Short(feed.ScopeLabel, 19) + "  ▾", Choose);
        scope.MaxWidth = 254;
        scope.Padding = new(12, 7, 12, 7);
        scope.ToolTip = "切换观看范围";
        entry = new ControlEntry(studio, peer, feed, false, Toggle, () => returnPending || resuming, () => driver != null);
        control = entry.Button;
        cancelTake = Btn("取消接管  Esc", CancelTake, "Secondary");
        cancelTake.ToolTip = "仅取消这次接管。已经发出的暂停请求不会自动续作。";
        cancelTake.Visibility = Visibility.Collapsed;
        detail = Text("等待画面", 12, "Sub");
        const string defaultHint = "只读  ·  滚轮缩放，Shift 拖框";
        const string zoomHint = "只读  ·  拖动画面查看细节";
        string? notice = opening == null ? null : opening.ThreadSeen ? "只读  ·  已核实原线程，请核对回合" :
            opening.WindowSeen ? "只读  ·  已检测到窗口，请确认当前线程" : "只读  ·  已请求打开，窗口待确认";
        long resetAt = Environment.TickCount64 + 12000;
        status = Text(notice ?? defaultHint, 13, notice == null || opening?.ThreadSeen == true ? "Green" : "Amber", true);
        System.Windows.Automation.AutomationProperties.SetLiveSetting(status, System.Windows.Automation.AutomationLiveSetting.Polite);
        handoff = new(OpenPaused, ResumeAfterReturn);
        switcher = Btn("切换应用", () => RemoteShortcut(true));
        switcher.ToolTip = "在对方电脑按一次 Alt + Tab";
        sendEsc = Btn("发送 Esc", () => RemoteShortcut(false));
        sendEsc.ToolTip = "只对对方窗口按一次 Esc。要交还控制，请直接按键盘 Esc。";
        sendEsc.Visibility = switcher.Visibility = Visibility.Collapsed;
        choosePeer = Btn(PeerNames.ShortName(initialName, 15) + "  ▾", SwitchPeer, "Quiet");
        choosePeer.Foreground = Brush("Ink");
        choosePeer.FontWeight = FontWeights.SemiBold;
        choosePeer.MaxWidth = 208;
        expand = Btn("全屏", Expand, "Quiet").WithIcon("\uE740", "Ink", 14);
        expand.ToolTip = "全屏查看    F11";
        expand.Padding = new(8, 6, 8, 6);
        var minus = Btn("−", () => feed.Magnify(.8), "Quiet");
        minus.ToolTip = "缩小画面    Ctrl + 减号";
        var plus = Btn("＋", () => feed.Magnify(1.25), "Quiet");
        plus.ToolTip = "放大画面    Ctrl + 加号";
        var reset = Btn("适应", () => feed.Magnify(0), "Quiet");
        reset.ToolTip = "恢复适应窗口    Ctrl + 0";
        plus.Padding = minus.Padding = new(10, 5, 10, 5);
        reset.Padding = new(6, 5, 6, 5);
        reset.MinWidth = 62;
        zoomPad = Row(minus, reset, plus);
        zoomPad.VerticalAlignment = VerticalAlignment.Center;
        zoomPad.Background = System.Windows.Media.Brushes.Transparent;
        System.Windows.Automation.AutomationProperties.SetName(minus, "缩小画面");
        System.Windows.Automation.AutomationProperties.SetName(plus, "放大画面");
        System.Windows.Automation.AutomationProperties.SetName(reset, "适应窗口");
        feed.ZoomChanged += () =>
        {
            reset.Content = feed.Zoom == 1 ? "适应" : feed.Zoom.ToString("P0");
            minus.IsEnabled = feed.Zoom > 1;
            plus.IsEnabled = feed.Zoom < 4;
            if (status.Text == defaultHint || status.Text == zoomHint)
                status.Text = feed.Zoom > 1 ? zoomHint : defaultHint;
        };
        minus.IsEnabled = false;
        var machine = Text(initialName, 15, "Ink", true);
        var machineTitle = new FittedName(machine);
        machine.TextTrimming = TextTrimming.CharacterEllipsis;
        machine.ToolTip = PeerNames.Description(peer, initialName);
        controllingTitle = Docked(Tag("接管中", "Amber", "CautionSoft").Space(0, 0, 10).DockAt(Dock.Left), machine);
        controllingTitle.Visibility = Visibility.Collapsed;
        var heading = new Grid();
        watching = Tag("只读", "Green", "SuccessSoft");
        var readBar = Docked(watching.Space(0, 0, 4).DockAt(Dock.Left), choosePeer.Space(0, 0, 8).DockAt(Dock.Left), scope);
        heading.Children.Add(readBar);
        heading.Children.Add(controllingTitle);
        var bar = Docked(Row(switcher.Space(0, 0, 6), sendEsc.Space(0, 0, 10), zoomPad.Space(0, 0, 8), expand.Space(0, 0, 10), control, cancelTake).DockAt(Dock.Right),
            heading.Space(0, 0, 10));
        scope.HorizontalAlignment = HorizontalAlignment.Left;
        var quality = Btn(feed.Quality + "  ▾", () => { }, "Quiet");
        quality.FontSize = 12;
        quality.Padding = new(8, 4, 8, 4);
        quality.ToolTip = "画面质量与更新间隔  ·  自动根据取帧耗时调整，高清最多 2560 像素";
        System.Windows.Automation.AutomationProperties.SetName(quality, "画面质量");
        quality.Click += (_, _) =>
        {
            var levels = new[] { ("自动", "自动  ·  随连接速度调整"), ("高清", "高清  ·  查看细节"), ("节流", "节流  ·  减少带宽占用") };
            void Change(string name)
            {
                if (feed.Quality == name)
                    return;
                feed.Quality = name;
                quality.Content = name + "  ▾";
            }
            if (driver == null && !taking && !resuming && !closing &&
                feed.OpenStats(quality, levels.Select(p => new PreviewPanel.Choice(p.Item1, p.Item2,
                    p.Item1 == feed.Quality, () => Change(p.Item1))).ToArray()))
                return;
            Popup(quality, levels.Select(p => (p.Item2, p.Item1 == feed.Quality, (Action)(() => Change(p.Item1)))));
        };
        fixBars = Btn("", PinTools, "Quiet");
        fixBars.Padding = new(8, 4, 8, 4);
        fixBars.FontSize = 12;
        fixBars.Visibility = Visibility.Collapsed;
        LabelPin();
        Button locate = null!;
        locate = Btn("框选放大", () => feed.Inspect(locate), "Secondary");
        locate.Padding = new(8, 4, 8, 4);
        locate.FontSize = 12;
        System.Windows.Automation.AutomationProperties.SetAcceleratorKey(locate, "Shift + 拖动");
        void Location()
        {
            locate.Visibility = driver == null && !taking && !resuming && !closing ? Visibility.Visible : Visibility.Collapsed;
            locate.IsEnabled = feed.CanInspect;
            var label = feed.Selecting ? "取消框选" : feed.MultiDisplay ? "定位画面  ▾" : "框选放大";
            if (locate.Content as string != label)
                locate.Content = label;
            locate.ToolTip = feed.Selecting ? "取消框选    Esc" : feed.MultiDisplay ?
                "Ctrl + 数字定位显示器，Shift + 拖动框选放大。仍在接收整个桌面。" :
                "按住 Shift 拖动也可放大这块画面。只在本机缩放，Ctrl + 0 还原。";
        }
        feed.SelectionChanged += Location;
        Location();
        status.TextTrimming = detail.TextTrimming = TextTrimming.CharacterEllipsis;
        backToJob = ReceiptButton();
        currentWork = Text("", 13, "Ink", true);
        currentWork.TextTrimming = TextTrimming.CharacterEllipsis;
        currentWork.Visibility = Visibility.Collapsed;
        System.Windows.Automation.AutomationProperties.SetAutomationId(currentWork, "BotHead.Viewer.Work");
        var messages = new Grid();
        messages.Children.Add(currentWork);
        messages.Children.Add(status);
        toMini = Btn("回到小屏", ReturnToMini, "Quiet").WithIcon("\uE73F", "Ink", 12);
        toMini.Padding = new(7, 4, 7, 4);
        toMini.ToolTip = "关闭大图，显示原来的只读小屏，不会继续已暂停的工作。";
        toMini.Visibility = Visibility.Collapsed;
        System.Windows.Automation.AutomationProperties.SetAcceleratorKey(toMini, "Esc");
        var bottom = Docked(toMini.Space(0, 0, 6).DockAt(Dock.Left), backToJob.Space(0, 0, 9).DockAt(Dock.Left), quality.Space(8).DockAt(Dock.Right),
            locate.Space(9).DockAt(Dock.Right), fixBars.Space(9).DockAt(Dock.Right),
            detail.DockAt(Dock.Right), messages.Space(0, 0, 10));
        frameBorder = new Border { Child = view, BorderThickness = new(2), BorderBrush = Brush("Matte") };
        screen = new(frameBorder, bar.Space(14, 10, 16, 10), handoff.Root, bottom.Space(16, 10, 16, 10));
        Content = screen.Layout;
        feed.ZoomChanged += RefreshScreen;
        Activated += (_, _) => screen.Wake();
        int peers = -1;
        bool lostPreview = false;
        long lastTime = 0;
        SizeChanged += (_, _) =>
        {
            bool narrow = ActualWidth < 890;
            choosePeer.MaxWidth = narrow ? 121 : 208;
            scope.MaxWidth = narrow ? 135 : 254;
            scope.Padding = narrow ? new(6, 6, 6, 6) : new(12, 7, 12, 7);
            reset.MinWidth = narrow ? 45 : 62;
            switcher.Padding = sendEsc.Padding = narrow ? new(8, 7, 8, 7) : new(12, 8, 12, 8);
            switcher.FontSize = sendEsc.FontSize = narrow ? 13 : 14;
            expand.Padding = narrow ? new(5, 6, 5, 6) : new(8, 6, 8, 6);
            detail.MaxWidth = narrow ? 205 : 360;
            status.ToolTip = status.Text;
            SetExpandText();
        };
        long displayUntil = 0;
        string lastMessage = "";
        void ViewingNote()
        {
            // Only retire a successful handoff notice. Uncertainty and
            // unresolved pause decisions are never dismissed by a timer.
            if (status.Text != lastMessage)
            {
                lastMessage = status.Text;
                displayUntil = Environment.TickCount64 + 6500;
            }
            if (driver == null && !taking && !resuming && !returnPending && paused == null &&
                feed.Fresh && Environment.TickCount64 >= displayUntil && status.Foreground == Brush("Green") &&
                (lastMessage.StartsWith("键鼠已交还") || lastMessage.StartsWith("已取消接管") ||
                    lastMessage.StartsWith("画面已恢复") || lastMessage.StartsWith("只读  ·  此次暂停")))
            {
                status.Text = feed.Zoom > 1 ? zoomHint : defaultHint;
                status.ToolTip = status.Text;
            }
            // Current work and the selected window are independent. An
            // original receipt or a handoff always takes precedence.
            bool resting = driver == null && !taking && !resuming && !returnPending && paused == null && status.Text == defaultHint;
            bool fromJob = this.route.Receipt?.Peer == key;
            var observed = studio.Observation(key);
            var work = resting && !fromJob ? WorkSignal.Read(observed.Last, observed.Fresh(Now), observed.Link != null) : default;
            bool show = work.HasWork && feed.Fresh && backToJob.IsVisible;
            currentWork.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            currentWork.Text = show ? work.State + "  ·  " + work.Title : "";
            currentWork.Foreground = Brush(show && work.Attention ? "Amber" : "Ink");
            currentWork.ToolTip = show ? "这台电脑的工作    ·    " + work.Context + "\n" + work.Title : null;
            status.Visibility = show ? Visibility.Collapsed : Visibility.Visible;
            // Resolution and timing are still available via the quality
            // button. Transient warnings always get the available space.
            detail.Visibility = resting && screen.Layout.ActualWidth >= 1030 && feed.Fresh ?
                Visibility.Visible : Visibility.Collapsed;
            quality.ToolTip = "画面质量与更新间隔" + (feed.Hint == "" ? "" : "\n" + feed.Hint);
        }
        screen.Layout.SizeChanged += (_, _) => ViewingNote();
        feed.FirstPicture += () =>
        {
            if (driver == null && !closing && !taking && !resuming && !returnPending)
                entry.Refresh();
            ViewingNote();
        };
        timer = Timer(275, () =>
        {
            if (Environment.TickCount64 - lastTime > 250)
            {
                lastTime = Environment.TickCount64;
                var nearby = studio.Previews.Allowed ? studio.Store.Read(s => s.Friends.Keys.Count(k => k != key)) : 0;
                string alias = PeerNames.Label(studio.Store, peer);
                if (nearby != peers || alias != machineTitle.Full)
                {
                    peers = nearby;
                    if (alias != machineTitle.Full)
                    {
                        machineTitle.Set(alias);
                        machine.ToolTip = PeerNames.Description(peer, alias);
                        Title = "BotHead  /  " + alias + (driver == null ? "  ·  只读" : "  ·  接管中");
                    }
                    choosePeer.Content = PeerNames.ShortName(alias, 15) + (peers == 0 ? "" : "  ▾");
                    choosePeer.Cursor = peers == 0 ? Cursors.Arrow : Cursors.Hand;
                    choosePeer.IsHitTestVisible = peers != 0;
                    choosePeer.IsTabStop = peers != 0;
                    choosePeer.ToolTip = PeerNames.Description(peer, alias) + (peers == 0 ? "" : "\n切换到其他电脑    F6");
                    System.Windows.Automation.AutomationProperties.SetName(choosePeer, peers == 0 ? alias : "切换电脑    " + alias);
                }
                if (notice != null && status.Text == notice && Environment.TickCount64 >= resetAt)
                {
                    status.Text = feed.Zoom > 1 ? zoomHint : defaultHint;
                    status.Foreground = Brush("Green");
                    notice = null;
                }
                if (feed.Last > 0 && (!feed.CanWatch || !studio.IsFresh(key)))
                    lostPreview = true;
                if (lostPreview && feed.Fresh && driver == null && !taking && !resuming)
                {
                    lostPreview = false;
                    status.Text = "画面已恢复  ·  当前仅观看";
                    status.Foreground = Brush("Green");
                }
                status.ToolTip = status.Text;
                Location();
                detail.Text = feed.Detail;
                detail.ToolTip = feed.Hint;
                if (driver == null && !taking && !resuming)
                {
                    var device = studio.Remote.GetValueOrDefault(key);
                    entry.Refresh();
                    scope.IsEnabled = feed.CanWatch;
                    scope.Content = Short(feed.ScopeLabel, 19) + "  ▾";
                    scope.ToolTip = feed.CanWatch ? "切换范围 · " + feed.ScopeLabel : feed.DeniedReason;
                    RefreshHandoff(device);
                }
                RefreshScreen();
                ViewingNote();
            }
            if (driver != null)
            {
                if (status.Text == ModifierHint && !held.Any && Keyboard.Modifiers == ModifierKeys.None)
                    status.Text = ActiveHint;
                if (driver.Revoked)
                    driver.Stop(driver.EndReason);
                else if (!feed.Fresh || !driver.Active || studio.Remote.GetValueOrDefault(key)?.Allowed.Control != true)
                    driver.Stop("画面或控制授权中断，已停止输入");
                else
                    _ = driver.Flush();
            }
        });
        void SyncMini(bool visible)
        {
            if (Application.Current is not { } app || app.Dispatcher.HasShutdownStarted)
                return;
            foreach (var m in app.Windows.OfType<Mini>().ToArray())
                m.TrackViewer(studio, key, this, visible && WindowState != WindowState.Minimized);
        }
        IsVisibleChanged += (_, _) => { SyncMini(IsVisible); RefreshScreen(); };
        StateChanged += (_, _) => { HideWork(); SyncMini(IsVisible); };
        LocationChanged += (_, _) => HideWork();
        Closed += (_, _) => SyncMini(false);
        Deactivated += (_, _) =>
        {
            feed.CancelSelection();
            if (!confirmingTake)
                CancelTake();
            driver?.Stop("离开操作窗口，键鼠已交还");
            RefreshScreen();
        };
        void GuardViewing()
        {
            HideWork();
            if (closing || studio.Previews.Allowed)
                return;
            CloseMenu();
            CancelTake();
            driver?.Stop("本机预览已停，已交还控制");
            choosePeer.IsHitTestVisible = choosePeer.IsTabStop = false;
            peers = -1;
            control.IsEnabled = scope.IsEnabled = false;
        }
        studio.Previews.Changed += GuardViewing;
        Closed += (_, _) =>
        {
            closing = true;
            studio.Previews.Changed -= GuardViewing;
            CloseMenu();
            timer.Stop();
            driver?.Stop();
            feed.Dispose();
        };
        PreviewKeyDown += (_, e) => KeyEvent(e, true);

        PreviewKeyUp += (_, e) => KeyEvent(e, false);
        view.MouseMove += (_, e) =>
        {
            if (driver == null || !Screen.GetCursorPos(out var pt) || pt == previousCursor)
                return;
            previousCursor = pt;
            Move(e, view.IsMouseCaptured);
        };
        view.MouseDown += (_, e) =>
        {
            int b = ButtonCode(e);
            var current = driver;
            if (current == null || b == 0 || !Move(e, held.Any))
                return;
            if (!view.IsMouseCaptured && !view.CaptureMouse())
            {
                current.Stop("未取得本机鼠标，已交还");
                return;
            }
            if (!current.Active || current != driver)
            {
                if (view.IsMouseCaptured)
                    view.ReleaseMouseCapture();
                return;
            }
            if (held.Press(b))
                current.Queue(new("press", Code: b));
            e.Handled = true;
        };
        view.MouseUp += (_, e) =>
        {
            int b = ButtonCode(e);
            if (driver == null || !held.Lift(b))
                return;
            Move(e, true);
            driver?.Queue(new("release", Code: b));
            if (!held.Any && view.IsMouseCaptured)
                view.ReleaseMouseCapture();
            e.Handled = true;
        };
        view.LostMouseCapture += (_, _) =>
        {
            if (held.Any && !view.IsMouseCaptured)
                driver?.Stop("鼠标捕获已中断，已交还");
        };
        view.MouseWheel += (_, e) => { if (driver != null && Move(e, false)) { driver?.Queue(new("wheel", Delta: e.Delta)); e.Handled = true; } };
    }
    static int ButtonCode(MouseButtonEventArgs e) => e.ChangedButton switch { MouseButton.Left => 1, MouseButton.Right => 2, MouseButton.Middle => 3, _ => 0 };
    bool Move(MouseEventArgs e, bool clamp)
    {
        if (driver == null || !feed.PointAt(e.GetPosition(feed.View), out int x, out int y, clamp))
            return false;
        driver.Queue(new("move", x, y));
        return driver?.Active == true;
    }
    string ActiveHint => paused == null ? "你正在操作整台电脑  ·  按 Esc 或离开窗口交还" : "原任务已暂停  ·  按 Esc 只交还键鼠";
    const string ModifierHint = "请先松开鼠标和修饰键    ·    Esc 交还";
    void RemoteShortcut(bool switchApp)
    {
        var current = driver;
        if (current == null || !current.Active || !IsActive || closing || taking || resuming)
            return;
        if (!feed.Fresh || current.Connection != feed.LastLink)
        {
            current.Stop("画面或连接已变化，未发送快捷键");
            return;
        }
        if (held.Any || Keyboard.Modifiers != ModifierKeys.None)
        {
            status.Text = ModifierHint;
            return;
        }
        Keyboard.Focus(feed.View);
        int key = switchApp ? 9 : 27;
        if (switchApp)
            current.Queue(new("down", Code: 18));
        current.Queue(new("down", Code: key));
        current.Queue(new("up", Code: key));
        if (switchApp)
            current.Queue(new("up", Code: 18));
        _ = current.Flush();
    }
    void KeyEvent(KeyEventArgs e, bool down)
    {
        var k = e.Key switch
        {
            Key.System => e.SystemKey,
            Key.ImeProcessed => e.ImeProcessedKey,
            Key.DeadCharProcessed => e.DeadCharProcessedKey,
            _ => e.Key
        };
        if (driver == null)
        {
            if (down && studio.Previews.Shortcut(e))
                return;
            if (expanded && down)
                screen.Wake();
            if (down && !taking && !resuming && !e.IsRepeat && k == Key.F6 && Keyboard.Modifiers == ModifierKeys.None)
            {
                e.Handled = true;
                SwitchPeer();
                return;
            }
            if (down && !e.IsRepeat && k == Key.F7 && Keyboard.Modifiers == ModifierKeys.None && ViewWork())
            {
                e.Handled = true;
                return;
            }
            if (taking && k == Key.Escape)
            {
                e.Handled = true;
                if (down)
                    CancelTake();
                return;
            }
            if (down && !taking && !resuming && feed.ZoomKey(k, Keyboard.Modifiers))
            {
                e.Handled = true;
                return;
            }
            if (down && k == Key.Escape && !e.IsRepeat && Keyboard.Modifiers == ModifierKeys.None && CanReturnToMini)
            {
                e.Handled = true;
                if (feed.Zoom > 1)
                    feed.Magnify(0);
                else
                    ReturnToMini();
                return;
            }
            if (down && !taking && !e.IsRepeat && (k == Key.F11 || k == Key.Escape && expanded))
            {
                e.Handled = true;
                Expand();
            }
            return;
        }
        e.Handled = true;
        if (k == Key.Escape && down)
        {
            driver.Stop();
            return;
        }
        int code = KeyInterop.VirtualKeyFromKey(k);
        if (code > 0)
            driver.Queue(new(down ? "down" : "up", Code: code));
    }
    void LabelPin()
    {
        fixBars.Content = pinnedBars ? "取消固定" : "固定工具栏";
        fixBars.Foreground = Brush(pinnedBars ? "Green" : "Sub");
        fixBars.ToolTip = pinnedBars ? "恢复全屏时自动收起工具栏" : "在画面外固定显示工具栏，不遮挡内容";
        System.Windows.Automation.AutomationProperties.SetName(fixBars, pinnedBars ? "取消固定工具栏" : "固定工具栏");
    }
    void PinTools()
    {
        if (!expanded || driver != null || taking || resuming || closing)
            return;
        pinnedBars = !pinnedBars;
        LabelPin();
        if (!pinnedBars)
            Keyboard.Focus(screen.Layout);
        RefreshScreen();
    }
    bool CanReturnToMini => sourcePin != null && sourcePin.TryGetTarget(out var m) && m.CanReturn(this) &&
        driver == null && !resuming && !taking && !returnPending && !closing && !expanded &&
        !PickerVisible && !choosingScope && !WorkVisible && !feed.StatsVisible && !feed.Selecting;
    void ReturnToMini()
    {
        if (CanReturnToMini)
            Close();
    }
    void RefreshScreen()
    {
        ReceiptVisibility();
        toMini.Visibility = CanReturnToMini ? Visibility.Visible : Visibility.Collapsed;
        bool viewing = expanded && !closing && driver == null && !taking && !resuming && !returnPending && paused == null &&
            handoff.Root.Visibility != Visibility.Visible;
        fixBars.Visibility = viewing ? Visibility.Visible : Visibility.Collapsed;
        bool eligible = viewing && !pinnedBars && IsActive && WindowState != WindowState.Minimized && feed.Zoom == 1 && feed.Fresh;
        if (eligible && (choosingScope || PickerVisible || WorkVisible || feed.StatsVisible || feed.Selecting))
            screen.Wake();
        screen.Refresh(eligible, eligible ? DisplayName : "", feed.Target.Hwnd == 0);
    }
    void SetExpandText()
    {
        var caption = expanded ? "退出全屏" : "全屏";
        SetIconText(expand, expanded ? "\uE73F" : "\uE740", caption, "Ink", 14);
        expand.ToolTip = caption + (driver == null ? "    F11" : "") +
            (expanded && driver == null ? "\n移动鼠标或按 Tab 显示工具栏，按 Esc 返回" : "");
    }
    void Expand()
    {
        HideWork();
        if (taking || closing)
            return;
        if (!expanded)
        {
            initialState = WindowState;
            normalBounds = RestoreBounds;
            WindowState = WindowState.Normal;
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            WindowState = WindowState.Maximized;
        }
        else
        {
            WindowState = WindowState.Normal;
            ResizeMode = ResizeMode.CanResize;
            WindowStyle = WindowStyle.SingleBorderWindow;
            if (!normalBounds.IsEmpty)
            {
                Left = normalBounds.Left;
                Top = normalBounds.Top;
                Width = normalBounds.Width;
                Height = normalBounds.Height;
            }
            WindowState = initialState;
        }
        expanded = !expanded;
        SetExpandText();
        screen.Wake();
        if (driver != null)
            Keyboard.Focus(feed.View);
        else if (expanded)
            Keyboard.Focus(screen.Layout);
        RefreshScreen();
    }
    void OpenPaused()
    {
        if (paused != null && driver == null && !closing && studio.Store.Find(key) is { } peer)
            Dialogs.JobInfo(this, studio, paused, peer);
    }
    void ClearHandoff()
    {
        paused = null;
        receiptSession = "";
        handoff.Hide();
    }
    void RefreshHandoff(Device? d)
    {
        if (paused == null || taking || driver != null || resuming || returnPending)
            return;
        bool fresh = studio.IsFresh(key);
        var link = studio.Network.Get(key);
        // The status request following release can arrive before the periodic
        // sample remembers the release. This fence only affects the read-only
        // label. Input and resume still check current authority at the peer.
        if (d != null && fresh && d.Allowed.Jobs && link?.Session == receiptSession &&
            d.At < returnedAt && Environment.TickCount64 - receivedAt < 7500)
            return;
        if (d == null || !fresh || d.Controller != "" || d.Reserved || receiptSession != "" && link?.Session != receiptSession)
        {
            receiptSession = "";
            handoff.Show(paused, HandoffStep.Offline);
            return;
        }
        if (!d.Allowed.Jobs)
        {
            ClearHandoff();
            return;
        }
        var current = d.Jobs.FirstOrDefault(j => j.Id == paused.Id);
        if (current?.Terminal == true)
        {
            ClearHandoff();
            status.Text = "只读  ·  此次暂停已处理，可在工作记录查看";
            status.Foreground = Brush("Green");
            return;
        }
        if (handoff.Step == HandoffStep.Offline && HandoffBar.Matches(current, paused, studio.Identity.Key))
            handoff.Show(paused, HandoffStep.Unconfirmed);
    }
    async Task<bool> CheckPaused(Link link, int step, Job expected, long lastStatus)
    {
        if (closing || step != transition || paused != expected)
            return false;
        receiptSession = link.Session;
        returnedAt = lastStatus;
        receivedAt = Environment.TickCount64;
        handoff.Show(expected, HandoffStep.Checking);
        var proof = await studio.CheckOriginal(expected, link);
        if (closing || step != transition || paused != expected)
            return false;
        if (studio.Network.Get(key) != link || !studio.IsFresh(key))
        {
            handoff.Show(expected, HandoffStep.Offline);
            return false;
        }
        var result = HandoffBar.Read(expected, proof);
        handoff.Show(expected, result, proof.Note);
        status.Text = result == HandoffStep.Paused ? "键鼠已交还  ·  只读观看" : "只读  ·  没有发送续作请求";
        status.Foreground = Brush(result == HandoffStep.Paused ? "Green" : "Amber");
        return result == HandoffStep.Paused;
    }
    async Task VerifyReturn(Driver prior, string message, int step)
    {
        returnPending = true;
        try
        {
            if (prior.ReleasePending != null)
                await prior.ReleasePending;
            if (closing || step != transition)
                return;
            Require(studio.Network.Get(key) == prior.Connection, "连接已断开，等待核对对方状态");
            var d = (await prior.Connection.Call("status", null, 4)).As<Device>();
            if (closing || step != transition)
                return;
            Require(studio.Network.Get(key) == prior.Connection && d.Id == key, "连接已变化，请核对工作记录");
            Require(d.Controller == "", "当前操作方为 " + d.Controller);
            this.entry.Returned(prior.Connection, d.At);
            status.Text = (message == "已交还，恢复只读" ? "键鼠已交还，已恢复只读" : message) + "    ·    对方" + d.State;
            status.Foreground = Brush("Green");
            if (paused == null)
                return;
            var entry = d.Jobs.FirstOrDefault(j => j.Id == paused.Id);
            if (d.Allowed.Jobs && HandoffBar.Matches(entry, paused, studio.Identity.Key))
                await CheckPaused(prior.Connection, step, paused, d.At);
            else
            {
                ClearHandoff();
                status.Text = "已确认交还  ·  原记录有变化，请查看工作详情";
            }
        }
        catch (Exception ex)
        {
            if (closing || step != transition)
                return;
            if (paused != null)
                handoff.Show(paused, HandoffStep.Offline);
            status.Text = "已停止输入  ·  " + Short(ex.Message, 80);
            status.Foreground = Brush("Amber");
        }
        finally
        {
            if (step == transition)
            {
                returnPending = false;
                entry.Refresh();
                screen.Wake();
            }
        }
    }
    async Task ResumeAfterReturn()
    {
        var task = paused;
        if (task == null || resuming || taking || closing)
            return;
        bool verifyOnly = driver == null && handoff.Step == HandoffStep.Unconfirmed;
        if (driver == null && !verifyOnly && handoff.Step != HandoffStep.Paused)
            return;
        resuming = true;
        try
        {
            var owner = driver;
            owner?.Stop();
            int step = ++transition;
            handoff.Show(task, verifyOnly ? HandoffStep.Checking : HandoffStep.Continuing);
            if (owner?.ReleasePending != null)
                await owner.ReleasePending;
            if (closing)
                return;
            var remote = studio.Store.Find(key) ?? throw new IOException("配对已取消");
            var link = studio.Select(key);
            if (owner != null)
                Require(owner.Connection == link, "连接已变化，未继续原任务");
            var d = (await link.Call("status", null, 4)).As<Device>();
            Require(d.Controller == "" && d.Allowed.Jobs && d.Id == key && !d.Reserved, "尚未确认交还和接单权限");
            var entry = d.Jobs.FirstOrDefault(j => j.Id == task.Id);
            Require(HandoffBar.Matches(entry, task, studio.Identity.Key), "原生任务已变化，请查看最新工作记录");
            Require(studio.Network.Get(key) == link && !closing, "连接已变化，未请求续作");
            this.entry.Returned(link, d.At);
            if (!await CheckPaused(link, step, task, d.At) || verifyOnly)
                return;
            Require(studio.Network.Get(key) == link && !closing, "连接已变化，未请求续作");
            handoff.Show(task, HandoffStep.Continuing);
            var reply = await studio.ResumeJob(task, remote);
            ClearHandoff();
            status.Text = "键鼠已交还  ·  同一线程续作" + (reply.State == "queued" ? "已排队" : reply.Label);
            status.Foreground = Brush(Tone(reply));
        }
        catch
        {
            if (!closing && paused != null)
            {
                handoff.Show(paused, HandoffStep.Unconfirmed);
                status.Text = "只读  ·  请核对原线程和工作记录";
                status.Foreground = Brush("Amber");
            }
            throw;
        }
        finally { resuming = false; if (!closing) entry.Refresh(); }
    }
    Task Choose() => Pick(scope);
    async Task Pick(Button anchor)
    {
        if (!CanChange)
            return;
        var p = studio.Store.Find(key) ?? throw new IOException("已解除配对");
        HideWork();
        choosingScope = true;
        try
        {
            await Scopes.Menu(anchor, studio, p, feed, item =>
            {
                if (!CanChange)
                    return;
                readSelection = item;
                feed.SetTarget(item);
                scope.Content = Short(item.Title, 19) + "  ▾";
                scope.ToolTip = item.Title;
            });
        }
        finally { choosingScope = false; screen.Wake(); }
    }
    void ReturnToWindow()
    {
        if (closing || !feed.RestoreWindow())
            return;
        scope.Content = Short(feed.ScopeLabel, 19) + "  ▾";
        scope.ToolTip = feed.CanWatch ? "切换范围 · " + feed.ScopeLabel : feed.DeniedReason;
        control.IsEnabled = false;
    }
    void CancelTake()
    {
        if (!taking || driver != null || cancelledTake)
            return;
        cancelledTake = true;
        ReturnToWindow();
        cancelTake.IsEnabled = false;
        status.Text = pauseRequested ? "已取消接管  ·  正在核对暂停结果" : "已取消接管  ·  等待请求结束";
        status.Foreground = Brush("Amber");
    }
    bool ConfirmTake(string message, bool interrupt)
    {
        if (cancelledTake || closing || !IsActive)
            return false;
        confirmingTake = true;
        try
        {
            var dialog = ControlReview.Create(this, DisplayName, message, interrupt);
            return dialog.ShowDialog() == true;
        }
        finally { confirmingTake = false; }
    }
    public async Task BeginControl(ControlIntent? intent = null)
    {
        if (closing || driver != null || taking || returnPending || resuming)
            return;
        await Toggle(intent ?? ControlIntent.Read(studio, key, feed));
    }
    async Task Toggle(ControlIntent? intent)
    {
        if (driver != null)
        {
            driver.Stop();
            return;
        }
        if (taking || resuming || closing || returnPending)
            return;
        if (intent == null || !intent.Current(studio, key))
        {
            entry.Refresh();
            return;
        }
        Require(feed.CanWatch, feed.DeniedReason);
        Require(!feed.NeedsWindow, "原窗口已变化，请先重新选择观看范围");
        CloseMenu();
        transition++;
        returnPending = false;
        taking = true;
        currentWork.Visibility = Visibility.Collapsed;
        status.Visibility = Visibility.Visible;
        status.Foreground = Brush("Amber");
        detail.Visibility = Visibility.Collapsed;
        RefreshScreen();
        cancelledTake = pauseRequested = false;
        control.IsEnabled = false;
        control.Visibility = Visibility.Collapsed;
        cancelTake.IsEnabled = true;
        cancelTake.Visibility = Visibility.Visible;
        zoomPad.IsEnabled = false;
        scope.IsEnabled = false;
        choosePeer.IsEnabled = false;
        try
        {
            feed.Magnify(0);
            feed.AllowsZoom = false;
            if (feed.Target.Hwnd != 0)
            {
                feed.EnterDesktop();
                scope.Content = "整个桌面  ▾";
                scope.ToolTip = "整个桌面";
            }
            status.Text = "正在核对整机画面和控制权限…";
            for (int n = 0; n < 70 && !feed.Fresh && !closing && !cancelledTake; n++)
                await Task.Delay(80);
            if (closing || cancelledTake)
                return;
            Require(IsActive && feed.Fresh && feed.LastLink != null && intent.Current(studio, key), "请等待实时桌面恢复后接管");
            var original = feed.LastLink!;
            var plan = (await original.Call("controlPlan")).As<TakeoverPlan>();
            if (closing || cancelledTake)
                return;
            string accepted = "";
            if (plan.Kind == "pause")
            {
                string note = plan.Review == "" ? "" : "\n\n" + plan.Review;
                if (!ConfirmTake(plan.Message + note, interrupt: true))
                    return;
                accepted = plan.ReviewId;
                Require(!closing && IsActive && feed.Fresh && original == feed.LastLink && intent.Current(studio, key), "画面或连接已变更，未请求中断");
                status.Text = "正在等待原生回合停止，尚未接管";
                pauseRequested = true;
                plan = (await original.Call("pauseJob", new
                {
                    plan.JobId,
                    plan.Thread,
                    plan.Turn,
                    plan.ReviewId
                }, 38)).As<TakeoverPlan>();
            }
            Require(plan.Ready, plan.Message);
            ClearHandoff();
            if (plan.Kind == "paused" && plan.JobId != "")
                paused = (await original.Call("query", new
                {
                    id = plan.JobId
                })).As<Job>();
            if (closing || cancelledTake)
                return;
            Require(!closing && IsActive && feed.Fresh && original == feed.LastLink, "请核对原生状态并重新查看实时桌面");
            if (plan.ReviewId != "" && plan.ReviewId != accepted)
            {
                if (!ConfirmTake(plan.Review, interrupt: false))
                    return;
                Require(!closing && IsActive && feed.Fresh && original == feed.LastLink, "画面或连接已变更，未接管");
            }
            if (closing || cancelledTake)
                return;
            // A grant consumes all earlier proofs on this connection. A
            // previous grant may have been returned before its frame changed.
            // Acquire only from a new frame after this specific review.
            status.Text = "正在刷新整机画面  ·  尚未接管";
            feed.RequestProof();
            for (int n = 0; n < 42 && !closing && !cancelledTake && IsActive && original.Live && feed.Proof == ""; n++)
                await Task.Delay(65);
            if (closing || cancelledTake)
                return;
            Require(IsActive && feed.Fresh && feed.Proof != "" && original == feed.LastLink && intent.Current(studio, key),
                "未能确认新的整机桌面，保持只读");
            status.Text = "已申请接管  ·  等待对方确认";
            var d = await Driver.Start(original, feed.Proof, plan.ReviewId);
            if (closing || cancelledTake || !IsActive || !feed.Fresh || original != feed.LastLink || !d.Active)
            {
                d.Stop();
                if (d.ReleasePending != null)
                    await d.ReleasePending;
                return;
            }
            Screen.GetCursorPos(out previousCursor);
            driver = d;
            timer.Interval = TimeSpan.FromMilliseconds(19);
            feed.Controlling = true;
            SetExpandText();
            if (paused != null)
                handoff.Show(paused, HandoffStep.Controlling);
            control.ToolTip = "停止转发键鼠并恢复只读    Esc";
            controllingTitle.Visibility = sendEsc.Visibility = switcher.Visibility = Visibility.Visible;
            watching.Visibility = choosePeer.Visibility = scope.Visibility = Visibility.Collapsed;
            InputMethod.SetIsInputMethodEnabled(feed.View, false);
            zoomPad.Visibility = Visibility.Collapsed;
            SetIconText(control, "\uE8D7", "交还  Esc", "#301B05");
            control.Style = (Style)FindResource("Release");
            status.Text = ActiveHint;
            status.Foreground = Brush("Amber");
            frameBorder.BorderBrush = Brush("ControlRing");
            Title = "BotHead  ·  正在接管 " + DisplayName;
            feed.View.Focusable = true;
            Keyboard.Focus(feed.View);
            d.Lost += msg =>
            {
                if (driver != d)
                    return;
                driver = null;
                timer.Interval = TimeSpan.FromMilliseconds(275);
                feed.Controlling = false;
                SetExpandText();
                ReturnToWindow();
                scope.IsEnabled = feed.CanWatch;
                choosePeer.IsEnabled = true;
                feed.AllowsZoom = true;
                held.Reset();
                if (feed.View.IsMouseCaptured)
                    feed.View.ReleaseMouseCapture();
                controllingTitle.Visibility = sendEsc.Visibility = switcher.Visibility = Visibility.Collapsed;
                watching.Visibility = choosePeer.Visibility = scope.Visibility = Visibility.Visible;
                feed.View.ClearValue(InputMethod.IsInputMethodEnabledProperty);
                zoomPad.Visibility = Visibility.Visible;
                SetIconText(control, "\uE962", "接管整机", "Ink");
                control.Style = (Style)FindResource("Take");
                control.IsEnabled = false;
                frameBorder.BorderBrush = Brush("Matte");
                if (paused != null)
                    handoff.Show(paused, HandoffStep.Returning);
                int step = ++transition;
                status.Text = "已停止发送键鼠  ·  等待对方确认交还";
                status.Foreground = Brush("Amber");
                Title = "BotHead  ·  只读  /  " + DisplayName;
                if (!closing && !resuming)
                    _ = VerifyReturn(d, msg, step);
                entry.Refresh();
            };
        }
        catch (Exception) when (closing || cancelledTake)
        {
            // A cancelled request cannot become an active driver. Preserve any
            // paused receipt for manual review. Never submit a continuation.
        }
        finally
        {
            taking = false;
            cancelTake.Visibility = Visibility.Collapsed;
            control.Visibility = Visibility.Visible;
            zoomPad.IsEnabled = true;
            control.IsEnabled = true;
            if (driver != null)
                entry.Refresh();
            if (driver == null)
            {
                ReturnToWindow();
                entry.Refresh();
                status.Text = paused == null ? "只读  ·  尚未接管" : "只读  ·  原任务待核对";
                if (cancelledTake)
                    status.Text = paused != null || pauseRequested
                    ? "已取消接管  ·  请核对原任务" : "已取消接管  ·  当前仅观看";
                if (paused != null)
                    handoff.Show(paused, HandoffStep.Unconfirmed);
                status.Foreground = Brush(paused == null && !pauseRequested ? "Green" : "Amber");
                choosePeer.IsEnabled = feed.AllowsZoom = true;
                scope.IsEnabled = feed.CanWatch;
            }
        }
    }
}
