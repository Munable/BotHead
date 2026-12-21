using System.Windows;
using System.Windows.Controls;
using System.Windows.Automation;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using static BotHead.Ui;

namespace BotHead;

internal sealed partial class Mini : Window
{
    readonly MonitorFeed feed;
    internal MonitorFeed Preview => feed;
    readonly DispatcherTimer clock;
    readonly Friend peer;
    readonly Studio studio;
    readonly TextBlock workTitle = Text("", 13, "Sub");
    readonly TextBlock workNote = Text("", 12, "Sub");
    readonly TextBlock workState = Text("", 12, "Green", true);
    readonly TextBlock dot = Text("●", 9, "Sub");

    bool closed;
    public Action<string>? ShowRecords;
    readonly Button activityButton, compactWork;
    MiniWork? work;
    System.Windows.Controls.Primitives.Popup? panel;
    internal MiniWork WorkPanel() => new(studio, peer, HideWork,
        j => { HideWork(); Dialogs.JobInfo(this, studio, j, peer); },
        ShowRecords == null ? null : () => { HideWork(); ShowRecords?.Invoke(""); },
        find: ShowRecords == null ? null : thread => { HideWork(); ShowRecords?.Invoke(thread); });
    void HideWork()
    {
        if (panel != null)
            panel.IsOpen = false;
    }
    void ShowWork()
    {
        if (panel?.IsOpen == true)
        {
            HideWork();
            return;
        }
        work = WorkPanel();
        var window = panel = new System.Windows.Controls.Primitives.Popup
        {
            Child = work.Panel,
            PlacementTarget = (FrameworkElement)Content,
            StaysOpen = false,
            AllowsTransparency = true,
            Placement = System.Windows.Controls.Primitives.PlacementMode.Left,
            HorizontalOffset = -6
        };
        window.Closed += (_, _) => { if (panel == window) { work = null; panel = null; } };
        window.PreviewKeyDown += (_, e) =>
        {
            if (e.Key is Key.Escape or Key.F7)
            {
                e.Handled = true;
                HideWork();
                (Compact ? compactWork : activityButton).Focus();
            }
        };
        PopupAnchor.Open(Compact ? compactWork : activityButton, window, work.Dismiss);
    }
    internal static Point Place(Rect area, Size size, IEnumerable<Rect> occupied)
    {
        var existing = occupied.ToArray();
        int cols = Math.Max(1, (int)((area.Width - 12) / (size.Width + 12)));
        int rows = Math.Max(1, (int)((area.Height - 12) / (size.Height + 12)));
        Point best = area.TopLeft;
        double score = double.MaxValue;
        for (int col = 0; col < cols; col++)
            for (int row = 0; row < rows; row++)
            {
                double x = Math.Max(area.Left, area.Right - 18 - size.Width - col * (size.Width + 12));
                double y = Math.Max(area.Top, area.Bottom - 18 - size.Height - row * (size.Height + 12));
                var bounds = new Rect(new Point(x, y), size);
                double covered = existing.Select(r => Rect.Intersect(r, bounds)).Where(r => !r.IsEmpty).Sum(r => r.Width * r.Height);
                if (covered < score)
                {
                    score = covered;
                    best = bounds.TopLeft;
                }
                if (covered == 0)
                    return best;
            }
        return best;
    }
    public Mini(Studio host, Friend friend, ViewTarget target, PreviewPace pace = PreviewPace.Follow)
    {
        peer = friend;
        studio = host;
        Title = "BotHead · 小屏 / " + PeerNames.Label(studio.Store, peer);
        ShowActivated = false;
        Topmost = true;
        ResizeMode = ResizeMode.CanResizeWithGrip;
        WindowStyle = WindowStyle.None;
        ShowInTaskbar = true;
        Width = 448;
        Height = 306;
        MinWidth = 330;
        MinHeight = 234;
        Left = SystemParameters.WorkArea.Right - Width - 18;
        Top = SystemParameters.WorkArea.Bottom - Height - 18;
        Dark(this);
        feed = new(host, peer.Id, false)
        {
            Target = target,
            AllowsZoom = true
        };
        feed.SetPace(pace);
        feed.PickWindow = anchor => Scopes.Menu(anchor, host, peer, feed, feed.SetTarget);
        feed.Begin();
        var close = Btn("关闭", Close, "PinTool");
        close.Tag = "\uE8BB";
        AutomationProperties.SetName(close, "关闭小屏");
        close.ToolTip = "关闭小屏";
        var entry = new ControlEntry(host, peer, feed, true, intent => View(true, intent));
        var take = entry.Button;
        take.Padding = new(9, 5, 9, 5);
        take.FontSize = 13;
        take.MinWidth = 46;
        var large = AsyncBtn("放大", () => View(false), "PinTool");
        large.Tag = "\uE740";
        AutomationProperties.SetName(large, "放大");
        compactWork = Btn("", ShowWork, "Quiet");
        compactWork.Padding = new(6, 3, 6, 3);
        compactWork.FontSize = 12;
        compactWork.MaxWidth = 65;
        var title = Text(PeerNames.Label(studio.Store, peer), 14, "Ink", true);
        var deviceTitle = new FittedName(title);
        activityButton = Btn("", ShowWork, "Quiet");
        Task Choose(Button anchor) => feed.PickWindow!(anchor);
        Button scope = null!;
        scope = AsyncBtn("", () => Choose(scope), "Quiet");
        scope.Padding = new(4, 1, 4, 1);
        scope.FontSize = 12;
        scope.HorizontalContentAlignment = HorizontalAlignment.Left;
        scope.MaxWidth = 134;
        AutomationProperties.SetName(scope, "切换小屏观看范围");
        var tools = Row(changeSize, large, take.Space(5, 0, 3), close);
        tools.VerticalAlignment = VerticalAlignment.Center;
        var speedSlot = new Border { VerticalAlignment = VerticalAlignment.Center };
        var top = Docked(speedSlot.DockAt(Dock.Right), dot.Space(0, 0, 7).DockAt(Dock.Left), title.DockAt(Dock.Left),
            compactWork.Space(7, 0, 0).DockAt(Dock.Left), scope.Space(6, 0, 1));
        scope.HorizontalAlignment = HorizontalAlignment.Left;
        top.Background = Brushes.Transparent;
        top.Cursor = Cursors.SizeAll;
        top.MouseLeftButtonDown += (_, e) =>
        {
            if (e.LeftButton == MouseButtonState.Pressed && !scope.IsMouseOver && !compactWork.IsMouseOver && !speedSlot.IsMouseOver)
                DragMove();
        };
        var reset = Btn("还原", () => feed.Magnify(0), "Quiet");
        reset.Background = Brush("Glass");
        reset.HorizontalAlignment = HorizontalAlignment.Right;
        reset.VerticalAlignment = VerticalAlignment.Top;
        reset.Padding = new(9, 4, 9, 4);
        reset.FontSize = 12;
        reset.Visibility = Visibility.Collapsed;
        feed.ZoomChanged += () =>
        {
            reset.Content = feed.Zoom.ToString("0.##") + "× 还原";
            reset.Visibility = feed.Zoom > 1 ? Visibility.Visible : Visibility.Collapsed;
        };
        workTitle.TextTrimming = TextTrimming.CharacterEllipsis;
        AutomationProperties.SetAutomationId(workTitle, "BotHead.Mini.Headline");
        var line = Docked(workState.Space(0,0,7).DockAt(Dock.Left), workNote.Space(6).DockAt(Dock.Right), workTitle);
        activityButton.Content = line;
        activityButton.Padding = new(1, 0, 1, 0);
        activityButton.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        AutomationProperties.SetName(activityButton, "查看工作列表");
        AutomationProperties.SetAcceleratorKey(activityButton, "F7");
        var captions = Stack(top, activityButton);
        captions.VerticalAlignment = VerticalAlignment.Center;
        var bottom = Docked(tools.Space(5).DockAt(Dock.Right), captions);
        feed.DockMiniPace(speedSlot, bottom);
        var picture = new Grid { ClipToBounds = true };
        picture.Children.Add(feed.View);
        picture.Children.Add(reset.Space(0, 8, 9));
        picture.SizeChanged += (_, _) => picture.Clip = new RectangleGeometry(
            new Rect(0, 0, picture.ActualWidth, picture.ActualHeight + 10), 9, 9);
        var shell = Box(Docked(bottom.DockAt(Dock.Bottom), picture), 0);
        shell.CornerRadius = new(10);
        shell.BorderBrush = Brush("Outline");
        Content = shell;
        SetUpSwitch(bottom, large, deviceTitle, Choose, scope);
        AutomationProperties.SetHelpText(feed.View, "单击放大，只读。滚轮缩放，Shift 拖框，Esc 还原，F7 查看工作。");
        feed.OpenOnClick(() => { _ = Fire(() => View(false), Report); });
        bool? quiet = null;
        long revealedAt = 0;
        // The first tap over the previous caption can only reveal controls.
        shell.PreviewMouseDown += (_, e) =>
        {
            if ((take.IsMouseOver || close.IsMouseOver || changeSize.IsMouseOver) && ViewerScreen.WakingClick(quiet == true, revealedAt, Environment.TickCount64))
                e.Handled = true;
        };
        // Keep the view, captions and control target in place when the
        // pointer crosses the border. Tab can always recover every action.
        void QuietTools()
        {
            bool hide = !shell.IsMouseOver && !(shell.IsKeyboardFocusWithin && InputManager.Current.MostRecentInputDevice is KeyboardDevice) &&
                !feed.ToolsAwake && feed.Fresh && feed.Zoom == 1 && panel?.IsOpen != true && !feed.StatsVisible;
            if (quiet == hide)
                return;
            if (quiet == true)
                revealedAt = Environment.TickCount64;
            quiet = hide;
            foreach (var item in new FrameworkElement[] { changeSize, large, take, close })
            {
                item.Opacity = hide ? 0 : 1;
                item.IsHitTestVisible = !hide;
            }
            // Give idle text the freed width without resizing the picture.
            tools.Width = hide ? 0 : double.NaN;
            tools.ClipToBounds = hide;
            SizeText();
        }
        shell.MouseEnter += (_, _) => { feed.RevealBadge(); QuietTools(); };
        shell.MouseLeave += (_, _) => QuietTools();
        shell.IsKeyboardFocusWithinChanged += (_, _) => QuietTools();
        feed.ZoomChanged += QuietTools;
        feed.View.Cursor = Cursors.Hand;
        void SizeText()
        {
            bool small = feed.View.ActualWidth < 386 || Compact;
            title.FontSize = small ? 13 : 14;
            // Leave room for hover tools even at rest. A scope picker must
            // never move under the pointer when the control button wakes.
            title.MaxWidth = Math.Clamp(feed.View.ActualWidth - (Compact ? 183 : feed.View.ActualWidth < 405 ? 279 : 332), 57, 295);
            title.LineHeight = small ? 19 : 21;
            workTitle.FontSize = small ? 12 : 13;
            workTitle.LineHeight = small ? 18 : 20;
            deviceTitle.Fit();
            workNote.Visibility = !small && quiet == true && feed.View.ActualWidth > 410 ? Visibility.Visible : Visibility.Collapsed;
            double iconSize = small ? 26 : 30;
            close.Width = changeSize.Width = large.Width = iconSize;
            bottom.Height = (Compact ? CompactBars : NormalBars) - 2;
            bottom.Margin = new(small ? 9 : 14, 0, small ? 7 : 10, 0);
            scope.MaxWidth = small ? 79 : 128;
        }
        feed.View.SizeChanged += (_, _) => SizeText();
        void Update()
        {
            feed.Saving = studio.Store.Read(s => s.SaveBandwidth);
            var d = studio.Remote.GetValueOrDefault(peer.Id);
            bool online = studio.IsFresh(peer.Id);
            var signal = WorkSignal.Read(d, online, studio.Network.Get(peer.Id) != null);
            dot.Foreground = Brush(!online || signal.Attention ? "Amber" : feed.Fresh ? "Green" : "Sub");
            dot.ToolTip = !online ? "等待确认连接" : feed.Fresh ? "只读观看" : "无实时画面";
            const string separator = "  ·  ";
            var parts = signal.Context.Split(separator, StringSplitOptions.RemoveEmptyEntries);
            var prompt = WorkSignal.Join(signal.State, signal.Context);
            workTitle.Text = signal.HasWork || !online || d?.Controller != "" || d?.Reserved == true ? signal.Title :
                feed.Fresh ? "只读观看" : feed.Paused ? "已暂停观看" : "等待画面";
            workTitle.Foreground = Brush(signal.Attention ? "Ink" : "Sub");
            workState.Text = signal.HasWork ? signal.State : "";
            workState.Foreground = Brush(signal.Color);
            workState.Visibility = signal.HasWork ? Visibility.Visible : Visibility.Collapsed;
            workNote.Text = signal.HasWork && parts.Length > 1 ? parts[^1] : "";
            workNote.MaxWidth = 89;
            workNote.ToolTip = prompt;
            bool tight = feed.View.ActualWidth < 370 || feed.Zoom > 1;
            string alias = PeerNames.Label(studio.Store, peer);
            if (deviceTitle.Full != alias)
            {
                deviceTitle.Set(alias);
                Title = "BotHead · 小屏 / " + alias;
            }
            title.ToolTip = PeerNames.Description(peer, alias) + "\n" + feed.ScopeLabel +
                "\n拖动标题移动小屏    ·    滚轮缩放画面\nShift + 拖动框选放大" +
                (feed.MultiDisplay ? "    ·    Ctrl+数字定位屏幕" : "") +
                (feed.Zoom > 1 ? "\n点放大画面显示定位图，Esc 还原" : "\n单击画面放大，只读");
            activityButton.ToolTip = signal.Title + "\n" + prompt + "\n查看这台电脑的工作和排队情况    F7";
            AutomationProperties.SetHelpText(activityButton, signal.Title + "，" + prompt);
            var (compactLabel, compactTone) = CompactActivity(d, online);
            if (compactWork.Content as string != compactLabel)
            {
                compactWork.Content = compactLabel;
                compactWork.Foreground = Brush(compactTone);
                compactWork.Background = Brush(compactTone == "Amber" ? "CautionSoft" : compactTone == "Green" ? "SuccessSoft" : "AccentSoft");
                System.Windows.Automation.AutomationProperties.SetName(compactWork, compactLabel + "，查看工作列表");
            }
            compactWork.ToolTip = activityButton.ToolTip;
            scope.Content = (!feed.CanWatch ? "范围" : feed.NeedsWindow ? "重新选窗" :
                feed.Target.Hwnd == 0 ? "整个桌面" : tight ? (feed.Target.App is "" ? "单窗" : PeerNames.ShortName(feed.Target.App, 7)) : "单窗 · " +
                PeerNames.ShortName(feed.Target.App != "" ? feed.Target.App : feed.ScopeLabel, 10)) + "  ▾";
            scope.MaxWidth = tight ? 79 : 128;
            shell.BorderBrush = Brush(signal.Attention ? "ControlRing" : "Outline");
            QuietTools();
            work?.Refresh();
            scope.ToolTip = feed.CanWatch ? "切换范围 · " + feed.ScopeLabel : feed.DeniedReason;
            scope.IsEnabled = feed.CanWatch;
            large.IsEnabled = feed.CanWatch && !feed.Paused && !feed.NeedsWindow;
            large.ToolTip = !feed.CanWatch ? feed.DeniedReason : feed.NeedsWindow ? "请先重新选择窗口" : feed.Paused ? "请先恢复观看" : "放大画面，保持只读";
            ToolTipService.SetShowOnDisabled(large, true);
            entry.Refresh();
        }
        Deactivated += (_, _) => feed.CancelSelection();
        void FirstSize()
        {
            feed.SourceResized -= FirstSize;
            if (!IsVisible || Compact || Math.Abs(ActualHeight - 306) > 2 || Math.Abs(ActualWidth - 448) > 2)
                return;
            var area = DetailPlacement.WorkArea(this);
            double h = FrameHeight(ActualWidth, feed.SourceRatio, area.Height);
            var bounds = ResizeNearEdge(area, new(Left, Top, ActualWidth, ActualHeight), new(ActualWidth, h));
            Top = bounds.Top;
            Height = bounds.Height;
        }
        feed.SourceResized += FirstSize;
        feed.FirstPicture += Update;
        feed.PreferenceChanged += Update;
        clock = Timer(650, Update);
        Update();
        Closed += (_, _) => { closed = true; HideWork(); feed.Dispose(); clock.Stop(); };
        LocationChanged += (_, _) => HideWork();
        if (!feed.View.IsVisible)
            clock.Stop();
        feed.View.IsVisibleChanged += (_, _) =>
        {
            if (closed)
                return;
            if (feed.View.IsVisible)
            {
                clock.Start();
                Update();
            }
            else
            {
                clock.Stop();
                HideWork();
            }
        };
    }
    async Task View(bool control, ControlIntent? intent = null)
    {
        if (control)
            Require(feed.Fresh, "请先恢复观看并等待新画面");
        var v = new Viewer(studio, peer, feed.Target, origin: this);
        v.Show();
        if (control)
            try
            {
                await v.BeginControl(intent);
            }
            catch (Exception ex) { Report(ex); }
    }
}
internal static partial class Scopes
{
    internal static bool Valid(Studio host, string key, Link link, MonitorFeed feed, long? revision) =>
        feed.Active && !feed.Controlling && CurrentView(host, key, link, revision);
    public static Task Menu(Button button, Studio host, Friend peer, MonitorFeed feed, Action<ViewTarget> onSelect)
        => Choose(button, host, peer, feed, onSelect);
    internal static async Task Choose(Button button, Studio host, Friend peer, MonitorFeed? feed, Action<ViewTarget> onSelect)
    {
        if (!host.Previews.Allowed)
            return;
        long viewing = host.Previews.Revision;
        var start = host.Observation(peer.Id);
        var link = start.Link ?? throw new IOException("对方离线");
        long? revision = start.Last?.ViewRevision;
        string label = PeerNames.Label(host.Store, peer);
        var owner = Window.GetWindow(button);
        bool Current() => host.Previews.Current(viewing) && button.IsVisible && (feed != null ? Valid(host, peer.Id, link, feed, revision) :
            CurrentView(host, peer.Id, link, revision) && host.Store.Find(peer.Id) is { } active &&
            PeerNames.Label(host.Store, active) == label);
        async Task<ViewTarget[]> Windows()
        {
            Require(Current(), "请核对观看权限");
            try
            {
                var result = (await link.Call("windows"))["items"].As<ViewTarget[]>();
                return Current() ? result : [];
            }
            catch (Exception) when (!host.Previews.Current(viewing)) { return []; }
        }
        var list = await Windows();
        if (!Current() || owner?.IsActive == false)
            return;
        var popup = new System.Windows.Controls.Primitives.Popup
        {
            PlacementTarget = button,
            StaysOpen = false,
            AllowsTransparency = true,
            Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom,
            VerticalOffset = 5
        };
        void Close() => popup.IsOpen = false;
        var picker = new ScopePicker(list, feed is { NeedsWindow: false } ? feed.Target : new(-1, -1, ""), t =>
        {
            if (!popup.IsOpen)
                return;
            Close();
            if (Current())
                onSelect(t);
        }, Close, Windows, firstPeer: feed == null ? label : null);
        popup.Child = picker.Panel;
        var tick = Timer(200, () => { if (!Current()) Close(); });
        void Cleanup()
        {
            tick.Stop();
            host.Previews.Changed -= Close;
        }
        host.Previews.Changed += Close;
        popup.Closed += (_, _) => Cleanup();
        try
        {
            PopupAnchor.Open(button, popup, picker.Search, returnOnKeyboard: true);
        }
        catch { Cleanup(); throw; }
    }
}
