using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using System.Windows.Input;
using static BotHead.Ui;
using Path = System.IO.Path;

namespace BotHead;

internal sealed partial class Dashboard : Window
{
    readonly Studio host;
    readonly Action quit;
    readonly Func<bool> isClosing;
    readonly DockPanel root = new();
    readonly ContentControl content = new();
    readonly TextBlock title = Text("工作室", 24, "Ink", true);
    readonly TextBlock subtitle = Text("", 13, "Sub");
    readonly HeaderHint overviewHint, watchHint;
    readonly TextBlock localName = Text("", 13, "Ink", true);
    readonly TextBlock localStatus = Text("", 12, "Sub");
    readonly TextBlock footer = Text("", 12, "Sub", false, true);
    readonly Button reserve, sharing, addComputer;
    readonly List<Button> nav = [];
    readonly List<MonitorFeed> feeds = [];
    internal IReadOnlyList<MonitorFeed> Previews => feeds;
    readonly Dictionary<string, ViewTarget> scopes = new();
    readonly Dictionary<string, Mini> miniatures = new();
    readonly List<Action> live = [];
    readonly string[] pages = ["工作室", "工作记录", "项目与连接", "活动日志", "新手引导"];
    FirstSteps? lesson;
    internal FirstSteps? Practice => lesson;
    const int LearnPage = 4;
    int priorPage;
    void LeaveLesson() => ShowPage(priorPage);
    readonly DispatcherTimer tick;
    internal bool ClockActive => tick.IsEnabled;
    Device? localSnapshot;
    long addressAt;
    bool checkingAddress;
    string localAddress = "正在核对地址";
    internal Func<string> Addresses { get; init; } = Lan.Display;
    bool slim;
    int pendingRefresh;
    TextBox? historySearch;
    int page = -1;
    string lastKey = "";
    public Dashboard(Studio studio, DesktopApp application) : this(studio, () => application.ShuttingDown, () => application.Quit()) { }
    internal Dashboard(Studio studio, Func<bool> isClosing, Action quit)
    {
        this.quit = quit;
        this.isClosing = isClosing;
        host = studio;
        overviewHint = new(subtitle);
        watchHint = new(watchState);
        Title = "BotHead   ·   机器脑壳";
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Width = Math.Min(1320, SystemParameters.WorkArea.Width * 0.93);
        Height = Math.Min(860, SystemParameters.WorkArea.Height * 0.92);
        MinWidth = 830;
        MinHeight = 560;
        Dark(this);
        UseLayoutRounding = true;
        SnapsToDevicePixels = true;
        var mark = new Viewbox { Child = Mark(), Width = 34, Height = 34, ToolTip = "BotHead   ·   机器脑壳  " + Util.Version };
        var rail = Stack();
        Button RailAction(string name, string glyph, string description, Action action)
        {
            var button = Btn("", action, "Quiet");
            var words = Text(name, 12, "Sub");
            words.TextAlignment = TextAlignment.Center;
            var symbol = Icon(glyph, 19);
            var tab = Stack(symbol, words.Space(0, 3));
            tab.HorizontalAlignment = HorizontalAlignment.Center;
            button.Content = tab;
            button.ToolTip = description;
            button.Width = 56;
            button.Height = 57;
            button.Padding = new(0);
            System.Windows.Automation.AutomationProperties.SetName(button, description.Split("    ")[0]);
            return button;
        }
        string[] icons = ["\uE7F4", "\uE81C", "\uE8B7", "\uE9D9"];
        string[] links = ["电脑", "记录", "设置", "日志"];
        for (int i = 0; i < links.Length; i++)
        {
            int index = i;
            var b = RailAction(links[i], icons[i], pages[i] + "    Ctrl+" + (i + 1), () => ShowPage(index));
            rail.Children.Add(b.Space(0, 5));
            nav.Add(b);
        }
        void OpenResources()
        {
            if (host.Hub!=null && Application.Current is DesktopApp app) app.Workbench();
            else ResourceWindow.Present(this, new ResourceVault(host.Store.Root));
        }
        var resources = RailAction("资源", "\uE968", "工作室资源    Ctrl+5", OpenResources);
        rail.Children.Insert(1, resources.Space(0, 5));
        watchButton = Btn("专注看屏", () => SetWatch(true), "Quiet").WithIcon("\uE740", "Sub", 15);
        watchButton.ToolTip = "只看各台电脑和工作进度    Ctrl+M";
        howTo = RailAction("派活", "\uE8BD", "如何派活    Ctrl+G", HowTo);
        Button appearance = null!;
        void SetTheme(string mode)
        {
            host.Store.Change(s => s.AppTheme = mode);
            Appearance.Shared.Apply(mode);
        }
        appearance = RailAction("外观", "\uE790", "切换外观", () =>
        {
            var mode = Appearance.Shared.Mode;
            Popup(appearance, [
                ("跟随 Windows", mode == "system", () => SetTheme("system")),
                ("浅色", mode == "light", () => SetTheme("light")),
                ("深色", mode == "dark", () => SetTheme("dark"))
            ]);
        });
        var learn = RailAction("入门", "\uE897", "新手引导    F1", () => ShowPage(LearnPage));
        nav.Add(learn);
        System.Windows.Automation.AutomationProperties.SetAcceleratorKey(learn, "F1");
        var railEnd = Stack(howTo, learn.Space(0, 4), appearance.Space(0, 4));
        var heading = new Border
        {
            Background = Brush("Pane"), BorderBrush = Brush("BorderLine"), BorderThickness = new(0, 0, 1, 0),
            Child = Docked(mark.Space(0, 2, 0, 22).DockAt(Dock.Top), railEnd.DockAt(Dock.Bottom), rail)
        };
        reserve = Btn("留给自己", ToggleReserve, "Quiet");
        sharing = Btn("暂停共享画面", ToggleSharing, "Quiet");
        var add = addComputer = Btn("添加电脑", () => Dialogs.Add(this, host), "Positive").WithIcon("\uE710", "OnAccent", 14);
        add.ToolTip = "配对另一台电脑";
        pinButton = PinButton();
        previewButton = PreviewButton();
        localWork = WorkButton();
        localWork.Style = (Style)FindResource("Quiet");
        var local = Docked(Icon("\uE770", 17).Space(0, 0, 11).DockAt(Dock.Left),
            localName.Space(0, 0, 14).DockAt(Dock.Left), localStatus);
        local.VerticalAlignment = VerticalAlignment.Center;
        localName.MaxWidth = 240;
        var localControls = Row(localWork, reserve.Space(6), sharing.Space(6));
        footer.Visibility = Visibility.Collapsed;
        footer.MaxWidth = 212;
        footer.MaxHeight = 38;
        var strip = new Border
        {
            BorderBrush = Brush("BorderLine"), BorderThickness = new(0, 1, 0, 0), Background = Brush("Pane"),
            Child = Docked(localControls.DockAt(Dock.Right), footer.Space(6, 0, 8).DockAt(Dock.Right), local.Space(0,0,12))
        };
        var leave = Btn("退出练习", LeaveLesson, "Quiet").WithIcon("\uE8BB", "Sub", 13);
        leave.ToolTip = "退出练习并返回上一页";
        leave.Visibility = Visibility.Collapsed;
        var utility = Row(pinButton, previewButton, watchButton, add.Space(12), leave);
        var summary = Docked(title.Space(0, 0, 18).DockAt(Dock.Left), subtitle);
        summary.VerticalAlignment = VerticalAlignment.Center;
        var top = Docked(utility.DockAt(Dock.Right), summary);
        top.MinHeight = 40;
        var watch = WatchBar().Space(0, 0, 10, 9);
        watch.Visibility = Visibility.Collapsed;
        var body = Docked(top.DockAt(Dock.Top), watch.DockAt(Dock.Top), content);
        chrome = () =>
        {
            bool tight = root.ActualHeight < 635;
            body.Margin = WatchMode ? new(14, 10, 4, 6) : tight ? new(16, 10, 6, 6) :
                slim ? new(20, 16, 10, 10) : new(30, 23, 20, 12);
            top.Visibility = heading.Visibility = WatchMode ? Visibility.Collapsed : Visibility.Visible;
            strip.Visibility = WatchMode || page == LearnPage && !host.Control.Busy && !host.Audience().Visible ?
                Visibility.Collapsed : Visibility.Visible;
            leave.Visibility = page == LearnPage ? Visibility.Visible : Visibility.Collapsed;
            watch.Visibility = WatchMode ? Visibility.Visible : Visibility.Collapsed;
        };
        root.Children.Add(heading.DockAt(Dock.Left));
        root.Children.Add(strip.DockAt(Dock.Bottom));
        root.Children.Add(body);
        root.SizeChanged += (_, _) =>
        {
            slim = root.ActualWidth < 1035;
            bool shortWindow = root.ActualHeight < 635;
            mark.Width = mark.Height = slim ? 30 : 34;
            mark.Margin = new(0, 2, 0, shortWindow ? 12 : 23);
            heading.Padding = slim ? new(5, 14, 5, 8) : new(11, 20, 11, 16);
            foreach (var item in nav.Append(howTo).Append(appearance).Append(resources))
            {
                item.Width = slim ? 48 : 56;
                item.Height = shortWindow ? 49 : 57;
            }
            strip.Padding = slim ? new(16, 4, 10, 4) : new(28, 9, 20, 9);
            localName.MaxWidth = slim ? 149 : 232;
            reserve.Padding = sharing.Padding = localWork.Padding = slim ? new(9, 5, 9, 5) : new(13, 7, 13, 7);
            reserve.FontSize = sharing.FontSize = 13;
            add.Padding = slim ? new(10, 7, 10, 7) : new(15, 9, 15, 9);
            foreach (var option in new[] { previewButton, watchButton })
                option.Padding = slim ? new(6, 6, 6, 6) : new(11, 7, 11, 7);
            chrome();
            foreach (var fit in arrangeScreens)
                fit();
            title.FontSize = shortWindow ? 21 : 25;
            top.Margin = new(0, 0, 10, shortWindow ? 15 : 19);
            if (IsLoaded)
                Refresh();
            else if (localSnapshot != null)
                Sidebar(localSnapshot, host.Audience());
        };
        PreviewKeyDown += (_, e) =>
        {
            if (host.Previews.Shortcut(e))
                return;
            if (Keyboard.Modifiers == ModifierKeys.None && e.Key == Key.F1)
            {
                if (!e.IsRepeat && page != LearnPage)
                    ShowPage(LearnPage);
                e.Handled = true;
                return;
            }
            if (page == LearnPage && e.Key == Key.Escape && Keyboard.Modifiers == ModifierKeys.None)
            {
                e.Handled = true;
                if (!e.IsRepeat && lesson?.Escape() != true)
                    LeaveLesson();
                return;
            }
            if (WatchKeys(e))
            {
                e.Handled = true;
                return;
            }
            if (page == 0 && e.Key == Key.L && Keyboard.Modifiers == ModifierKeys.Control)
            {
                e.Handled = true;
                if (!e.IsRepeat && (WatchMode ? watchWork : localWork) is { } anchor)
                    OpenWork(anchor, null);
                return;
            }
            if (e.Key == Key.N && Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift))
            {
                e.Handled = true;
                if (!e.IsRepeat)
                    ShowNotices();
                return;
            }
            if (Keyboard.Modifiers != ModifierKeys.Control || e.IsRepeat)
                return;
            if (e.Key == Key.H && PinCount > 0 && Keyboard.FocusedElement is not System.Windows.Controls.Primitives.TextBoxBase)
            {
                TogglePins();
                e.Handled = true;
            }
            else if (e.Key >= Key.D1 && e.Key <= Key.D4)
            {
                ShowPage(e.Key - Key.D1);
                e.Handled = true;
            }
            else if (e.Key == Key.D5)
            {
                OpenResources();
                e.Handled = true;
            }
            else if (e.Key == Key.G)
            {
                HowTo();
                e.Handled = true;
            }
            else if (e.Key == Key.F)
            {
                if (page == 2 && projectSearch != null)
                {
                    settingsGuide?.Jump(1);
                    projectSearch.Focus();
                    projectSearch.SelectAll();
                    e.Handled = true;
                    return;
                }
                if (page != 1)
                    ShowPage(1);
                historySearch?.Focus();
                historySearch?.SelectAll();
                e.Handled = true;
            }
        };
        Content = root;
        root.Background = Brush("Back");
        Loaded += (_, _) => { if (page < 0) ShowPage(0); };
        tick = Timer(1100, Refresh);
        // Refresh on first confirmed status and at hand-off boundaries, even when
        // a tooltip or a slow render delays the background clock.
        void Wake()
        {
            if (Dispatcher.HasShutdownStarted || Interlocked.Exchange(ref pendingRefresh, 1) != 0)
                return;
            Dispatcher.BeginInvoke(DispatcherPriority.Normal, () =>
            {
                Interlocked.Exchange(ref pendingRefresh, 0);
                if (IsLoaded && IsVisible)
                    Refresh();
            });
        }
        tick.Stop();
        Closing += (_, e) =>
        {
            if (isClosing())
                return;
            e.Cancel = true;
            Hide();
        };
        Closed += (_, _) => { host.Updated -= Wake; tick.Stop(); ClearFeeds(); };
        root.IsVisibleChanged += (_, _) =>
        {
            host.Updated -= Wake;
            if (root.IsVisible)
            {
                host.Updated += Wake;
                tick.Start();
                Refresh();
            }
            else
            {
                tick.Stop();
                HideWork();
            }
        };
    }
    internal static Grid Mark()
    {
        var box = new Grid { Width = 45, Height = 45 };
        box.Children.Add(new Border { Background = Brush("Accent"), CornerRadius = new(14) });
        box.Children.Add(new Border { Width = 30, Height = 23, CornerRadius = new(8), Background = Brush("OnAccent") });
        foreach (int x in new[] { -6, 6 })
            box.Children.Add(new Rectangle { Width = 4, Height = 9, RadiusX = 2, RadiusY = 2, Fill = Brush("Accent"), RenderTransform = new TranslateTransform(x, 0) });
        return box;
    }
#if BOTHEAD_LAB
    internal object LabLayout(string size)
    {
        if (size == "image")
        {
            Require(page == 0 && feeds.Count == 1 && feeds[0].Target.Hwnd != 0 &&
                feeds[0].LastLink?.Peer.MachineName is { Length: > 0 } machine &&
                feeds[0].Target.Title == "BotHead • LAN TEST / " + machine && feeds[0].Fresh, "仅可保留联调窗口卡片");
            string file = Path.Combine(host.Store.Root, "lab-dashboard.png");
            Snapshot(root, file);
            return new
            {
                file
            };
        }
        if (size == "wide")
        {
            Width = 1308;
            Height = 836;
        }
        else if (size == "compact")
        {
            Width = 835;
            Height = 580;
        }
        else if (size == "tablet")
        {
            Width = 1030;
            Height = 710;
        }
        else
            Require(size == "status", "未知尺寸");
        UpdateLayout();
        return new
        {
            ActualWidth,
            ActualHeight,
            page,
            feeds = feeds.Count,
            IsVisible,
            ticking = tick.IsEnabled,
            summary = page == 0 ? subtitle.Text : null,
            active = feeds.Select(f => new { f.Active, f.Fresh, f.Last }).ToArray()
        };
    }
#endif
    void ClearFeeds()
    {
        HideWork();
        foreach (var f in feeds)
            f.Dispose();
        historySearch = null;
        settingsGuide = null;
        lesson = null;
        projectSearch = null;
        arrangeScreens.Clear();
        pinIndicators.Clear();
        feeds.Clear();
        live.Clear();
    }
    internal void ShowPage(int index)
    {
        if (index == LearnPage)
        {
            if (page == LearnPage)
                return;
            priorPage = Math.Max(0, page);
        }
        if (page != index)
        {
            projectQuery = "";
            projectReviewOnly = false;
            settingsSection = -1;
        }
        if (WatchMode)
        {
            WatchMode = false;
            chrome?.Invoke();
        }
        page = index;
        UpdatePins();
        chrome?.Invoke();
        title.Text = pages[page];
        title.Visibility = Visibility.Visible;
        lastKey = "";
        for (int i = 0; i < nav.Count; i++)
        {
            nav[i].Background = Brush(i == page ? "AccentSoft" : "#0016191D");
            var row = (StackPanel)nav[i].Content;
            foreach (TextBlock t in row.Children)
                t.Foreground = Brush(i == page ? "Accent" : "Sub");
        }
        Refresh();
    }
    void Sidebar(Device local, ShareAudience audience)
    {
        localName.Text = "本机   " + local.Name;
        localName.ToolTip = local.Name + "\nBotHead " + Util.Version + "   ·   " + localAddress;
        string info = local.Codex.LoggedIn ? "Codex 已登录" : local.Codex.Status;
        string localInfo = local.State == "核对中" && info == "正在核对" ? "正在核对本机状态" : local.State + "   ·   " + info;
        localStatus.Text = host.Control.Busy ? slim ? "被接管" : "本机正被接管" :
            audience.Visible ? slim ? "被查看" : audience.Caption : slim ? local.State : localInfo;
        if (!host.Control.Busy && !audience.Visible)
            localStatus.Text = local.Reserved ? "已留给自己" : local.State == "核对中" ? "正在核对状态" : local.State;
        localStatus.ToolTip = local.Name + "\n" + localInfo + (audience.Visible ? "\n" + audience.Detail : "");
        localStatus.Foreground = Brush(host.Control.Busy ? "Red" : audience.Visible ? "Amber" : "Sub");
        reserve.Content = local.Reserved ? slim ? "接单" : "恢复接单" : slim ? "自用" : "留给自己";
        reserve.ToolTip = local.Reserved ? "恢复接单" : "留给自己，暂停接收和启动新工作，立即收回控制";
        reserve.Foreground = Brush(local.Reserved ? "Green" : "Ink");
        sharing.Content = local.SharingPaused ? (slim ? "恢复共享" : "恢复本机共享") : (slim ? "暂停共享" : "暂停本机共享");
        System.Windows.Automation.AutomationProperties.SetName(sharing, local.SharingPaused ? "恢复本机共享" : "暂停本机共享");
        sharing.Foreground = Brush(local.SharingPaused ? "Amber" : audience.Visible ? "Green" : "Sub");
        sharing.ToolTip = local.SharingPaused ? "已暂停。恢复后只按原授权提供观看，不自动接管" : "立即停止共享本机的窗口、桌面与键鼠，派活和状态同步不受影响";
        if (local.SharingPaused)
        {
            localStatus.Text = slim ? "未共享" : "画面共享已暂停";
            localStatus.Foreground = Brush("Amber");
        }
    }
    async void UpdateAddress()
    {
        if (checkingAddress || addressAt > Environment.TickCount64)
            return;
        checkingAddress = true;
        try
        {
            string addresses = await Task.Run(Addresses);
            localAddress = string.IsNullOrWhiteSpace(addresses) ? "未找到局域网地址" : addresses;
        }
        catch { localAddress = "局域网地址待核对"; }
        finally
        {
            checkingAddress = false;
            addressAt = Environment.TickCount64 + 15000;
        }
    }
    bool statusOnly;
    internal void Refresh()
    {
        if (page < 0 || !IsVisible && IsLoaded)
            return;
        var local = localSnapshot = host.Status();
        var friends = host.Store.Read(s => s.Friends.Values.ToArray());
        var count = friends.Count(f => host.IsFresh(f.Id));
        var audience = host.Audience();
        Sidebar(local, audience);
        UpdateWatch(local, count, friends.Length, audience);
        localWork.Visibility = page == 0 ? Visibility.Visible : Visibility.Collapsed;
        howTo.Visibility = page == 0 ? Visibility.Visible : Visibility.Collapsed;
        addComputer.Visibility = page == LearnPage || page == 0 && friends.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        if (page == LearnPage)
            chrome?.Invoke();
        bool optionalAdd = friends.Length != 0;
        var addStyle = (Style)FindResource(optionalAdd ? "Quiet" : "Positive");
        if (addComputer.Style != addStyle)
        {
            addComputer.Style = addStyle;
            SetIconText(addComputer, "\uE710", "添加电脑", optionalAdd ? "Sub" : "OnAccent", 14);
        }
        footer.Visibility = !slim && (host.Network.RetryPending || audience.Visible) ? Visibility.Visible : Visibility.Collapsed;
        UpdateAddress();
        if (footer.Visibility == Visibility.Visible)
        {
            footer.Text = audience.Visible ? Short(audience.Labels, 21) : host.Network.Issue != "" ? host.Network.Issue :
                host.Network.DiscoveryIssue != "" ? "发现电脑暂不可用，将重试" : localAddress + "\n版本 " + Util.Version;
            footer.Foreground = Brush(host.Network.RetryPending && !audience.Visible ? "Amber" : "Sub");
            footer.ToolTip = audience.Visible ? audience.Detail : host.Network.RetryPending ?
                host.Network.Remedy + "\n前往活动日志查看重试进度。" : null;
        }
        string fullTitle = page switch
        {
            0 when friends.Length == 0 => "",
            LearnPage => "本机模拟练习，不会发出任务或控制电脑",
            0 => $"{count} / {friends.Length} 台远端在线    ·    " + (host.Control.Busy ? "本机正由 " + host.Control.Owner + " 接管" : !host.Previews.Allowed ? host.Previews.Message + "，仍可查看工作" : "默认只读"),
            1 => "按任务跟踪执行状态，点击记录可回到原生会话",
            2 => "管理项目映射、对话入口与本机权限",
            _ => "连接状况、原生工作与共享记录"
        };
        if (page == 0 && friends.Length > 0 && (count == 0 || friends.Length == 1) && !host.Control.Busy && host.Previews.Allowed)
            overviewHint.Set("");
        else if (page == 0 && friends.Length > 0)
        {
            string view = host.Control.Busy ? "本机正被接管" : !host.Previews.Allowed ? "预览已停" : "默认只读";
            overviewHint.Set(fullTitle, $"{count} / {friends.Length} 台远端在线    ·    {view}", $"{count} / {friends.Length} 在线  ·  {view}");
        }
        else
            overviewHint.Set(fullTitle);
        string marker = page switch
        {
            0 => string.Join('|', friends.Select(f => f.Id + f.Grant + f.Address + f.MachineName)) + "|" + local.Id,
            1 => "history",
            LearnPage => "practice",
            2 => string.Join('|', host.Store.Read(s => s.Projects.Values.Select(p => p.Key + p.Root + p.AgyProject + p.CodexProject))) + string.Join('|', local.Projects) + local.Name + local.Codex.LoggedIn + local.Agy + string.Join("|", host.Codex.Available.Select(p => p.CodexProject + p.Root)),
            _ => "events|" + string.Join("|", friends.Select(f => f.Id + f.Name))
        };
        if (marker != lastKey)
        {
            lastKey = marker;
            ClearFeeds();
            var body = page switch
            {
                0 => Overview(friends),
                1 => History(),
                2 => Settings(),
                LearnPage => (lesson = new FirstSteps(() => ShowPage(0))).Body,
                _ => Events()
            };
            content.Content = page is 1 or 2 ? body : Scroll(body.Space(0, 0, 10, 0));
            if (page == LearnPage && IsActive)
                lesson?.FocusAction();
        }
        lesson?.UpdateConnections(friends.Length, count);
        if (statusOnly != host.Previews.Paused)
        {
            statusOnly = host.Previews.Paused;
            foreach (var fit in arrangeScreens)
                fit();
        }
        foreach (var refresh in live)
            refresh();
        peek?.Refresh();
    }
    // Keep the scope selector and pin action in reach at high desktop scaling.
    int CardRows => root.ActualWidth >= 1235 && root.ActualHeight >= 740 ? 4 :
        (root.ActualWidth >= 1105 || slim && root.ActualWidth >= 940) && root.ActualHeight >= 645 ? 3 : 2;
    FrameworkElement Overview(Friend[] friends)
    {
        var panel = Stack();
        if (friends.Length == 0)
            panel.Children.Add(Welcome());
        if (friends.Length == 1)
            panel.Children.Add(Card(friends[0], true, 1));
        if (friends.Length > 1)
        {
            var wrap = new WrapPanel();
            foreach (var friend in friends)
                wrap.Children.Add(Card(friend, false, friends.Length).Space(0, 0, 12, 12));
            void SizeGrid()
            {
                var layout = host.Previews.Paused ? WatchLayout.Status(wrap.ActualWidth, friends.Length) :
                    WatchLayout.Fit(wrap.ActualWidth, root.ActualHeight, friends.Length, WatchMode);
                foreach (FrameworkElement tile in wrap.Children)
                    if (tile.Width != layout.TileWidth)
                        tile.Width = layout.TileWidth;
            }
            wrap.SizeChanged += (_, _) => SizeGrid();
            arrangeScreens.Add(SizeGrid);
            panel.Children.Add(wrap);
        }

        return panel;
    }
    FrameworkElement Card(Friend peer, bool wide, int howMany)
    {
        string key = peer.Id;
        var feed = new MonitorFeed(host, key, false) { Overview = true };
        ConnectPreview(feed, peer);
        feed.Begin();
        feeds.Add(feed);
        var preview = feed.View;
        bool Dense() => !wide && !host.Previews.Paused && howMany > 2;
        bool ShortGrid() => Dense() && root.ActualHeight < 635 && !WatchMode;
        preview.MinHeight = wide ? 175 : ShortGrid() ? 108 : 130;
        bool hasWork = false, remembered = false, linked = host.Network.Get(key) != null;
        Action? changeBounds = null;
        void SizeImage()
        {
            var layout = WatchLayout.Fit(Math.Max(0, root.ActualWidth - (WatchMode ? 45 : slim ? 105 : 150)), root.ActualHeight, howMany, WatchMode);
            if (!wide)
                preview.MinHeight = ShortGrid() ? 108 : 130;
            double ratio = wide ? Math.Clamp(feed.SourceRatio, 1.05, 3.5) : 16d / 9;
            double limit = wide && !WatchMode ? Math.Max(preview.MinHeight, root.ActualHeight - (root.ActualHeight < 635 ? 214 : 274)) :
                Math.Max(preview.MinHeight, layout.ImageHeight);
            double height = Math.Floor(Math.Clamp((wide ? preview.ActualWidth : layout.TileWidth - 26) / ratio, preview.MinHeight, limit));
            if (preview.Height != height)
                preview.Height = height;
        }
        feed.SourceResized += SizeImage;
        preview.SizeChanged += (_, _) => SizeImage();
        preview.Cursor = System.Windows.Input.Cursors.Hand;
        System.Windows.Automation.AutomationProperties.SetHelpText(preview, "单击放大，仍为只读");
        feed.OpenOnClick(() => new Viewer(host, peer, feed.Target, route: new(scopes)).Show());
        var label = Text(peer.Name, wide ? 19 : 16, "Ink", true);
        var headline = Text("", wide ? 19 : 14, "Ink", true);
        headline.TextTrimming = TextTrimming.CharacterEllipsis;
        System.Windows.Automation.AutomationProperties.SetAutomationId(headline, "BotHead.WorkHeadline");
        var workState = Text("", 12, "Green", true);
        var elapsed = Text("", 12, "Sub");
        elapsed.Visibility = Visibility.Collapsed;
        var headlineRow = Docked(elapsed.Space(7,0,1).DockAt(Dock.Right), workState.Space(0, 1, 9).DockAt(Dock.Left), headline);
        var deviceTitle = new FittedName(label);
        label.ToolTip = PeerNames.Description(peer, peer.Name);
        var badge = WorkButton(peer);
        var badgeText = Text("连接中", 12, "Sub");
        var led = new Ellipse { Width = 7, Height = 7, Fill = Brush("Sub"), VerticalAlignment = VerticalAlignment.Center };
        badge.Content = Row(led, badgeText.Space(7), Icon("\uE70D", 9).Space(5));
        badge.Background = Brushes.Transparent;
        badge.Padding = new(6, 5, 6, 5);
        var info = Text("", 12, "Sub");
        var settings = Btn("管理", () => Permissions(peer), "Quiet");
        settings.Content = Icon("\uE712", 16);
        settings.Padding = new(8, 7, 8, 7);
        settings.ToolTip = "管理这台电脑及权限";
        System.Windows.Automation.AutomationProperties.SetName(settings, "管理");
        var view = Btn("放大", () => new Viewer(host, peer, feed.Target, route: new(scopes)).Show(), "Quiet").WithIcon("\uE740");
        var entry = new ControlEntry(host, peer, feed, !wide, async intent =>
        {
            var viewer = new Viewer(host, peer, feed.Target, route: new(scopes));
            viewer.Show();
            await viewer.BeginControl(intent);
        });
        var take = entry.Button;
        var mini = Btn("置顶小屏", () => Pin(peer, feed), "Secondary");
        (bool pinned, bool hidden)? pinMode = null;
        Button scope = null!;
        scope = AsyncBtn("观看范围", () => feed.PickWindow!(scope), "Quiet");
        scope.Padding = new(8, 5, 8, 5);
        scope.FontSize = 13;
        var source = Text(feed.ScopeLabel, 13, "Sub");
        void ShowSource(bool connected)
        {
            bool selected = connected && feed.CanWatch && !feed.NeedsWindow;
            bool window = selected && feed.Target.Hwnd != 0;
            source.Visibility = window ? Visibility.Visible : Visibility.Collapsed;
            source.Text = window ? wide || feed.Target.App == "" ? feed.Target.Title : feed.Target.App : "";
            source.ToolTip = selected ? feed.Target.Title : null;
            scope.Content = !selected ? (feed.NeedsWindow && feed.CanWatch ? wide ? "重新选窗" : "选窗" : "范围") + "  ▾" :
                window ? "单窗  ▾" : wide ? "整个桌面  ▾" : "整机  ▾";
            scope.ToolTip = selected ? "切换范围 · " + feed.Target.Title : feed.CanWatch ? "选择窗口或整个桌面" : feed.DeniedReason;
            System.Windows.Automation.AutomationProperties.SetName(scope, "观看范围，" + (selected ? feed.ScopeLabel : "选择窗口"));
        }
        preview.SizeChanged += (_, _) => ShowSource(host.Network.Get(key) != null);
        DockPanel bar, quick;
        var records = Btn("工作记录", () => ShowRecords(key), "Quiet");
        records.Visibility = Visibility.Collapsed;
        records.ToolTip = "查看这台电脑的全部工作";
        var inlineTitle = Stack();
        inlineTitle.VerticalAlignment = VerticalAlignment.Center;
        var machineGlyph = Icon("\uE7F4", wide ? 19 : 16, "Sub");
        if (wide)
        {
            quick = Docked(Icon("\uE8B4", 14).Space(2, 0, 1).DockAt(Dock.Left), scope.Space(0, 0, 4).DockAt(Dock.Left),
                info.Space(10).DockAt(Dock.Right), source);
            var names = Row(machineGlyph, label.Space(11), badge.Space(12));
            names.VerticalAlignment = VerticalAlignment.Center;
            var actions = Row(records, mini.Space(6), view.Space(5), take.Space(5), settings.Space(6));
            actions.VerticalAlignment = VerticalAlignment.Center;
            bar = Docked(actions.DockAt(Dock.Right), names.Space(0, 0, 8));
        }
        else
        {
            foreach (var b in new[] { scope, mini, view, take })
            {
                b.Padding = new(9, 6, 9, 6);
                b.FontSize = 13;
            }
            view.Content = "放大";
            var commands = Row(mini, view.Space(5), take.Space(5));
            quick = Docked(commands.DockAt(Dock.Right), scope.Space(0, 0, 5).DockAt(Dock.Left), source.Space(0, 0, 3));
            var identity = Docked(settings.Space(2).DockAt(Dock.Right), badge.Space(6).DockAt(Dock.Right),
                info.Space(6, 0, 4).DockAt(Dock.Right), machineGlyph.Space(1, 0, 8).DockAt(Dock.Left), label.DockAt(Dock.Left), inlineTitle.Space(10));
            bar = Docked(identity);
        }
        var offline = Text("等待这台电脑上线", wide ? 19 : 15, "Ink", true);
        var endpoint = Text("", wide ? 14 : 12, "Sub");
        var again = Btn("恢复连接", () => Dialogs.Reconnect(this, host, peer), "Quiet").WithIcon("\uE72C", "Accent", 14);
        again.ToolTip = "重试连接或更新这台电脑的局域网地址";
        again.Padding = new(13, 7, 13, 7);
        var offlinePanel = Stack(Icon("\uE968", wide ? 39 : 23, "Sub"), offline.Space(0, wide ? 18 : 6), endpoint.Space(0, wide ? 6 : 3), again.Space(0, wide ? 18 : 10));
        foreach (FrameworkElement c in offlinePanel.Children)
            c.HorizontalAlignment = HorizontalAlignment.Center;
        offlinePanel.VerticalAlignment = VerticalAlignment.Center;
        var layers = new Grid();
        layers.Children.Add(preview);
        layers.Children.Add(offlinePanel);
        var previewWrap = new Border
        {
            Background = Brush("Matte"),
            Child = layers,
            CornerRadius = new(9),
            ClipToBounds = true,
            BorderThickness = new(1),
            BorderBrush = Brush("BorderLine")
        };
        preview.SizeChanged += (_, _) => preview.Clip = new RectangleGeometry(new Rect(new Size(preview.ActualWidth, preview.ActualHeight)), 8, 8);
        var visual = Stack(previewWrap, quick.Space(0, wide ? 8 : 7));
        var lastPreview = Text("", 12, "Sub");
        var origin = Text("", 12, "Sub");
        var originLine = Row(Icon("\uE769", 12, "Sub"), origin.Space(7));
        var statusSlot = Stack(originLine);
        var pausedInfo = Docked(lastPreview.DockAt(Dock.Right), statusSlot.Space(0, 0, 8));
        pausedInfo.Margin = new(0, 0, 0, 10);
        var offlineSlot = Stack();
        var waitLabel = Text("", 13, "Sub", false, true);
        var restartNote = Text("", 15, "Sub", false, true);
        var reconnect = wide ? StartPanel(true, offlineSlot, waitLabel, restartNote) : new Border();
        offlineSlot.VerticalAlignment = VerticalAlignment.Center;
        reconnect.Visibility = Visibility.Collapsed;
        var taskPanel = Stack();
        var watchRows = Stack();
        var clocks = new List<Action>();
        string was = "";
        void PaintPin()
        {
            bool pin = miniatures.TryGetValue(key, out var placed);
            bool hidden = placed?.Shelved == true;
            quick.Visibility = !wide && pin || host.Network.Get(key) != null ? Visibility.Visible : Visibility.Collapsed;
            mini.IsEnabled = feed.Active && !feed.NeedsWindow || pin;
            mini.Visibility = (pin || host.Network.Get(key) != null) && !host.Previews.Paused ? Visibility.Visible : Visibility.Collapsed;
            if (pinMode == (pin, hidden))
                return;
            string caption = hidden ? "显示小屏" : pin ? "收起小屏" : "置顶小屏";
            if (wide)
                SetIconText(mini, "\uE8A7", caption, "Accent");
            else
            {
                mini.Content = hidden ? "显示" : pin ? "收起" : "小屏";
                System.Windows.Automation.AutomationProperties.SetName(mini, caption);
            }
            mini.ToolTip = hidden ? "恢复这台电脑的置顶小屏，保留观看范围和速度" :
                pin ? "关闭这张置顶小屏。要临时隐藏全部小屏，请按 Ctrl+H" : "置顶小屏，打开同一台的大图时小屏会自动让位";
            pinMode = (pin, hidden);
        }
        pinIndicators.Add(PaintPin);
        live.Add(() =>
        {
            var profile = host.Store.Find(key);
            if (profile != null)
                peer = profile;
            string alias = PeerNames.Label(host.Store, peer);
            deviceTitle.Set(alias);
            label.ToolTip = PeerNames.Description(peer, alias);
            feed.Saving = host.Store.Read(s => s.SaveBandwidth);
            bool connected = host.Network.Get(key) != null;
            bool online = host.IsFresh(key);
            bool hidden = host.Previews.Paused;
            host.Remote.TryGetValue(key, out var d);
            feed.Active = feed.CanWatch;
            if (hidden)
            {
                string region = feed.NeedsWindow ? "待选窗" : feed.Target.Hwnd == 0 ? "整机" : "单窗";
                string pace = MonitorFeed.PaceName(PreviewTiming.Resolve(feed.Pace, feed.Saving));
                originLine.Visibility = connected ? Visibility.Visible : Visibility.Collapsed;
                again.Visibility = connected ? Visibility.Collapsed : Visibility.Visible;
                origin.Text = feed.Paused ? "保持只看状态" : region + "  ·  " + pace;
                lastPreview.Text = feed.Last == 0 ? "尚无画面" : "最后画面  " + When(feed.Last);
                pausedInfo.ToolTip = feed.Paused ? "恢复全部预览后，这台电脑仍只显示状态。" :
                    "仅保留上次观看范围和速度。恢复时会重新核对授权和窗口。";
            }
            scope.IsEnabled = feed.Active;
            view.IsEnabled = feed.Active && !feed.Paused && !feed.NeedsWindow;
            view.ToolTip = !feed.CanWatch ? feed.DeniedReason : feed.NeedsWindow ? "请先选择观看范围" : feed.Paused ? "请先恢复观看" : "放大画面，保持只读";
            ToolTipService.SetShowOnDisabled(view, true);
            endpoint.Text = feed.Last == 0 ? wide ? "在对方电脑上打开 BotHead，连接会自动恢复。" : "打开对方的 BotHead 即可自动重连" : "最后画面    " + When(feed.Last, true);
            endpoint.ToolTip = "上次地址    " + peer.Address;
            offlinePanel.Visibility = connected ? Visibility.Collapsed : Visibility.Visible;
            preview.Opacity = connected ? 1 : 0;
            preview.IsHitTestVisible = connected;
            bool noView = online && !hidden && host.Previews.Allowed && d is { Allowed.View: false } or { SharingPaused: true };
            view.Visibility = take.Visibility = connected && !hidden && !noView ? Visibility.Visible : Visibility.Collapsed;
            scope.Visibility = connected ? Visibility.Visible : Visibility.Collapsed;
            ShowSource(connected);
            PaintPin();
            if (noView && !miniatures.ContainsKey(key))
            {
                mini.Visibility = Visibility.Collapsed;
                quick.Visibility = Visibility.Collapsed;
            }
            entry.Refresh();
            var orders = d?.Jobs ?? [];
            var status = online && d != null ? Activity.Status(d) :
                connected ? "连接中" : "离线";
            var signal = WorkSignal.Read(d, online, connected);
            bool showTitle = signal.HasWork;
            bool showHistory = !online && d != null && (orders.Length > 0 || d.Codex.External.Length > 0);
            if (hasWork != showTitle || remembered != showHistory || linked != connected)
            {
                linked = connected;
                hasWork = showTitle;
                remembered = showHistory;
                changeBounds?.Invoke();
            }
            headline.Text = signal.HasWork ? signal.Title : !online ? "自动重连中" :
                d?.Controller is { Length: > 0 } ? d.Controller + " 正在操作" :
                feed.NeedsWindow ? "待选择窗口" : feed.Target.Hwnd != 0 ? feed.ScopeLabel : "整个桌面";
            System.Windows.Automation.AutomationProperties.SetName(headline, signal.Title);
            headline.ToolTip = WorkSignal.Join(signal.Title, signal.State, signal.Context);
            if (!wide && !Dense() && !WatchMode && !hidden && signal.Assignment is { State: "running" } running && d != null)
            {
                elapsed.Text = WorkHistory.Elapsed(running, online, d.At);
                elapsed.Visibility = Visibility.Visible;
            }
            else
                elapsed.Visibility = Visibility.Collapsed;
            workState.Text = wide && !WatchMode && !hidden ? "当前工作" :
                signal.HasWork && signal.Assignment is { } activeJob ? AppName(activeJob.Request.Client) :
                signal.Writer != null ? "Codex" : "";
            if (!wide && !online && !connected && !hidden && d != null && orders.FirstOrDefault(j => j.State == "running") is { } lastRun)
            {
                workState.Text = WorkHistory.Badge(lastRun, false);
                headline.Text = WorkHistory.Elapsed(lastRun, false, d.At);
                System.Windows.Automation.AutomationProperties.SetName(headline, headline.Text);
                headline.ToolTip = "上次记录  ·  " + lastRun.Request.Title + "\n" + headline.Text;
            }
            workState.Foreground = Brush("Sub");
            workState.Visibility = workState.Text == "" || Dense() ? Visibility.Collapsed : Visibility.Visible;
            var indicator = online && d?.Controller != "" ? "接管中" : !online || d?.Reserved == true ? status :
                signal.HasWork ? signal.State : status == "空闲" ? "在线" : status;
            badgeText.Text = indicator;
            badge.ToolTip = (online && d != null && d.Controller != "" ? d.Controller + " 正在操作" : status) + "\n查看工作与排队情况";
            System.Windows.Automation.AutomationProperties.SetName(badge, alias + "，" + status + "，查看工作列表");
            bool warn = signal.Attention || indicator is "接管中" or "自用" or "工作暂停" or "待核对";
            led.Fill = Brush(!online ? "ScrollThumb" : warn ? "Amber" : "Green");
            badgeText.Foreground = Brush(warn ? "Amber" : "Sub");
            info.Text = online ? string.Join("    ·    ", new[]{d?.Codex.LoggedIn==true?d.CodexWindow?"Codex":"Codex 未打开":null,d?.Agy==true?d.AgyWindow?"Antigravity":"Antigravity 未打开":null,
                Confirmed(host.Seen.GetValueOrDefault(key))}.Where(x => x != null)) : connected ? "正在核对状态" : host.Seen.GetValueOrDefault(key) > 0 ? "最后确认  " + When(host.Seen.GetValueOrDefault(key)) : "尚未连接";
            label.ToolTip = PeerNames.Description(peer, alias) + "\n" + info.Text;
            info.ToolTip = peer.Address + "    ·    " + peer.MachineName + "    ·    " + (d?.Codex.Status ?? "未核对") + (d?.Agy == true ? "\nAntigravity    " + d.AntigravityInfo?.Status : "");
            if (!wide)
                badge.ToolTip += "\n" + info.Text + (signal.HasWork ? "\n" + signal.Title + "\n" + signal.Context : "");
            int spare = WatchMode && !wide ? ExtraRows(Math.Max(0, root.ActualWidth - 45), root.ActualHeight, howMany) : 0;
            if (WatchMode && !hidden)
            {
                var summary = WatchLine(d, online, info.Text, spare > 0 ? Confirmed(host.Seen.GetValueOrDefault(key)) : "");
                info.ToolTip = summary + "\n" + info.Text + "\n" + info.ToolTip;
                info.Text = summary;
            }
            if (!wide)
            {
                bool room = WatchMode && preview.ActualWidth >= 475 && (!Dense() || preview.ActualWidth > 670);
                info.Visibility = room ? Visibility.Visible : Visibility.Collapsed;
                info.MaxWidth = Math.Clamp(preview.ActualWidth - 342, 110, 315);
            }
            if (wide && !WatchMode)
                info.Text = !online ? "" : !feed.CanWatch ? "未共享" : feed.Paused ? "预览已停" : feed.NeedsWindow ? "待选窗" : feed.Fresh ? "只读观看" : "等待画面";
            if (!feed.Active)
                feed.Pause(feed.DeniedReason, true);
            var receipt = wide && !hidden ? ViewerReceipt.From(host, peer, signal.Assignment) : null;
            bool away = wide && !connected && !WatchMode && !hidden;
            if (away)
            {
                long seen = host.Seen.GetValueOrDefault(key);
                restartNote.Text = "在「" + PeerNames.ShortName(alias, 15) + "」上打开 BotHead。\n两台电脑连到同一局域网后会自动重连。";
                restartNote.ToolTip = alias;
                waitLabel.Text = seen > 0 ? "上次在线  " + When(seen, true) : "等待首次连接";
                waitLabel.ToolTip = "上次地址  " + peer.Address + "\n" + peer.MachineName;
            }
            string hash = away + "|" + alias + "|" + receipt?.Digest + "|" + d?.SharingPaused + "|" + signal.State + "|" + signal.Assignment?.Id + "|" + signal.Writer?.Id + "|" + d?.Allowed + "|" + d?.Controller + "|" + d?.Reserved + "|" + hidden + "|" + spare + "|" + CardRows + "|" + online + string.Join('|', orders.Select(j => j.Id + j.Thread + j.Turn + j.Request.Title + j.State + j.Reason + j.Started + j.InitialModel + j.Model + j.Interaction)) + string.Join('|', d?.Codex.External.Select(n => n.Id + n.State + n.Title + n.Project + n.Mode + n.Model) ?? []) + d?.AntigravityInfo?.OtherWork;
            if (hash == was)
            {
                foreach (var update in clocks)
                    update();
                return;
            }
            was = hash;
            clocks.Clear();
            WatchRows(watchRows, peer, d, online, spare, clocks);
            taskPanel.Children.Clear();
            if (away)
            {
                if (remembered && d != null)
                    taskPanel.Children.Add(OfflineHistory(peer, d));
                return;
            }
            var activity = d == null ? default : Activity.Read(d);
            int active = activity.Occupied;
            int queued = activity.Queued;
            var counts = Text(online ? activity.Threads : "上次记录", 13, "Sub", true);
            counts.ToolTip = (online ? "" : "上次记录    ·    ") + activity.Breakdown;
            if (hidden || !online || active > 1 || signal.Assignment == null && signal.Writer == null)
                taskPanel.Children.Add(Docked(Text(online && queued > 0 ? $"排队  {queued}" : "", 13, "Sub", true).DockAt(Dock.Right),
                    counts).Space(4, 0, 4, 6));
            if (!online)
                taskPanel.Children.Add(Text("离线期间状态可能已变化", 13, "Amber", false, true).Space(0, 4, 0, 6));
            var native = d?.Codex.External ?? [];
            if (signal.Assignment != null && d != null)
                taskPanel.Children.Add(FocusRow(peer, signal.Assignment, d, wide && !hidden, clocks, receipt).Space(0, 5));
            foreach (var n in native.OrderByDescending(NativeAttention.Waiting).Take(2))
                taskPanel.Children.Add(NativeTile(peer, n, online, false, signal.Writer == n).Space(0, 5));
            if (d?.AntigravityInfo?.OtherWork == true)
                taskPanel.Children.Add(Text("Antigravity  ·  本机工作待核对", 13, "Amber", false, true));
            var jobs = VisibleThreads(orders.Where(j => !Activity.Listed(j, native, hidePast: true)));
            int count = wide ? CardRows : 2;
            if (active + queued == 0 && jobs.Length > 0)
                taskPanel.Children.Add(Text("最近会话", 13, "Sub").Space(0, 1, 0, 2));
            if (wide && online && !hidden && jobs.Any(j => j.Id != signal.Assignment?.Id))
                taskPanel.Children.Add(Rule().Space(4, 17, 4, 7));
            foreach (var j in jobs.Where(j => j.Id != signal.Assignment?.Id).Take(Math.Max(1, count - Math.Min(native.Length, 2))))
            {
                var button = JobButton(j, peer, true, orders.Count(o => HistoryKey.Of(peer, o) == HistoryKey.Of(peer, j)), clocks, hidden);
                if (wide && !hidden)
                {
                    button.Background = Brushes.Transparent;
                    button.Padding = new(4, 6, 4, 6);
                }
                int waiting = orders.Count(o => HistoryKey.Of(peer, o) == HistoryKey.Of(peer, j) && o.State == "queued");
                if (j.Busy && waiting > 0)
                    ((StackPanel)button.Content).Children.Add(Text($"另有 {waiting} 条补充要求排队", 12, "Amber").Space(0, 4));
                taskPanel.Children.Add(button.Space(0, 6));
            }
            if (jobs.Length == 0 && active == 0)
                taskPanel.Children.Add(Box(Stack(Icon("\uE8B7", 23, "Sub").Space(0, 4), Text(online ? "等待派活" : "暂时没有记录", 15, "Ink", true).Space(0, 12),
                Text(online ? "在原生对话中指定这台电脑即可派活。" : "连上这台电脑后，可查看任务与画面。", 13, "Sub", false, true).Space(0, 6)), 16, "Tile").Space(0, 8));
            if (wide || jobs.Length + native.Length > count || native.Length > 0 || queued > 0)
                taskPanel.Children.Add(Btn("全部工作记录", () => ShowRecords(peer.Id), "Quiet").WithIcon("\uE81C", "Sub", 13).Space(0, 7));
        });
        var body = new Grid();
        var inspector = Stack();
        var wideHeading = Stack();
        if (wide)
        {
            body.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });
            body.ColumnDefinitions.Add(new() { Width = new(0) });
            body.Children.Add(visual);
            inspector.Children.Add(wideHeading);
            inspector.Children.Add(taskPanel);
            Grid.SetColumn(inspector, 1);
            body.Children.Add(inspector);
        }
        else
            body.Children.Add(Stack(visual, watchRows, taskPanel));
        var subline = Stack();
        var card = Box(Stack(bar, pausedInfo, reconnect, subline, body), wide ? 18 : 13);
        card.CornerRadius = new(14);
        void ArrangeCard()
        {
            bool hidden = host.Previews.Paused;
            bool imagesOnly = WatchMode && !hidden;
            bool details = wide && !imagesOnly && (hidden || hasWork || remembered);
            taskPanel.Visibility = hidden || details ? Visibility.Visible : Visibility.Collapsed;
            watchRows.Visibility = imagesOnly && !wide ? Visibility.Visible : Visibility.Collapsed;
            records.Visibility = wide && !hidden && !details && root.ActualWidth > 1000 ? Visibility.Visible : Visibility.Collapsed;
            pausedInfo.Visibility = hidden ? Visibility.Visible : Visibility.Collapsed;
            bool offlineStrip = wide && !linked && !WatchMode && !hidden;
            reconnect.Visibility = offlineStrip ? Visibility.Visible : Visibility.Collapsed;
            visual.Visibility = hidden || offlineStrip ? Visibility.Collapsed : Visibility.Visible;
            var slot = hidden ? statusSlot : offlineStrip ? offlineSlot : offlinePanel;
            if (again.Parent != slot)
            {
                (again.Parent as Panel)?.Children.Remove(again);
                slot.Children.Add(again);
                again.Style = (Style)FindResource(offlineStrip ? "Positive" : "Quiet");
                SetIconText(again, "\uE72C", "恢复连接", offlineStrip ? "OnAccent" : "Accent", 14);
                again.HorizontalAlignment = hidden ? HorizontalAlignment.Left : HorizontalAlignment.Center;
                again.Margin = hidden || offlineStrip ? new(0) : new(0, wide ? 18 : 10, 0, 0);
                again.Padding = hidden ? new(6, 3, 6, 3) : offlineStrip ? new(16, 10, 16, 10) : new(13, 7, 13, 7);
                again.Visibility = Visibility.Visible;
            }
            // The same label moves with the layout. It must not imply that
            // the chosen window is the current job's native thread.
            bool side = details && !hidden && !offlineStrip;
            bool inline = Dense();
            var holder = side ? wideHeading : inline ? inlineTitle : subline;
            if (headlineRow.Parent != holder)
            {
                (headlineRow.Parent as Panel)?.Children.Remove(headlineRow);
                holder.Children.Add(headlineRow);
            }
            headlineRow.Visibility = hasWork || !wide && !WatchMode && !hidden && !inline ? Visibility.Visible : Visibility.Collapsed;
            DockPanel.SetDock(workState, side ? Dock.Top : Dock.Left);
            workState.Margin = side ? new(0, 0, 0, 7) : new(0, 0, 9, 0);
            headlineRow.Margin = side ? new(4, 0, 2, 11) : new(1, 0, 0, 9);
            headline.FontSize = side ? slim ? 16 : 19 : 13;
            headline.FontWeight = side ? FontWeights.SemiBold : FontWeights.Normal;
            headline.Foreground = Brush(side ? "Ink" : "Sub");
            headline.LineHeight = Math.Ceiling(headline.FontSize * 1.42);
            headline.TextWrapping = side ? TextWrapping.Wrap : TextWrapping.NoWrap;
            headline.MaxHeight = headline.LineHeight * (side ? 3 : 1);
            bar.Margin = new(0, 0, 0, !wide && !WatchMode ? 1 : WatchMode || hidden || root.ActualHeight < 635 ? 8 : 16);
            if (!wide)
            {
                bool tight = ShortGrid();
                card.Padding = tight ? new(8, 3, 8, 4) : WatchMode ? new(10, 7, 10, 8) : new(12, 8, 12, 10);
                label.MaxWidth = inline ? slim ? 112 : 176 : slim ? 180 : 305;
                label.FontSize = tight ? 14 : 16;
                deviceTitle.Fit();
                machineGlyph.Visibility = tight ? Visibility.Collapsed : Visibility.Visible;
                bar.Margin = new(0, 0, 0, inline ? tight ? 1 : 7 : !WatchMode ? 1 : 8);
                headlineRow.Margin = inline ? new(0) : new(1, 1, 1, 10);
                quick.Margin = new(0, tight ? 2 : 7, 0, 0);
                foreach (var cmd in new[] { mini, view, take, scope })
                    cmd.Padding = tight ? new(8, 3, 8, 3) : new(9, 6, 9, 6);
                if (inline)
                    workState.Visibility = Visibility.Collapsed;
            }
            if (wide)
            {
                inspector.Visibility = details ? Visibility.Visible : Visibility.Collapsed;
                inspector.Margin = side ? new(slim ? 12 : 23, 0, 0, 0) : new(0);
                var right = body.ColumnDefinitions[1];
                right.MinWidth = side ? slim ? 215 : 265 : 0;
                right.Width = side ? new(0.38, GridUnitType.Star) : new(0);
                Grid.SetColumn(inspector, side ? 1 : 0);
                card.Padding = WatchMode ? new(10) : slim ? new(14, 11, 14, 9) : new(20, 17, 20, 11);
                label.MaxWidth = Math.Clamp(root.ActualWidth - (records.Visibility == Visibility.Visible ? 730 : 655), 118, 410);
                label.FontSize = slim ? 16 : 19;
                deviceTitle.Fit();
                label.LineHeight = Math.Ceiling(label.FontSize * 1.5);
                foreach (var cmd in new[] { mini, view, take })
                    cmd.Padding = slim ? new(9, 7, 9, 7) : new(13, 8, 13, 8);
            }
            SizeImage();
        }
        changeBounds = ArrangeCard;
        arrangeScreens.Add(ArrangeCard);
        ArrangeCard();
        return card;
    }
    internal static Job[] VisibleThreads(IEnumerable<Job> orders) => orders
        .GroupBy(j => HistoryKey.Of(null, j))
        .Select(g => g.OrderByDescending(j => j.Busy).ThenBy(j => j.Terminal).ThenByDescending(j => j.Terminal ? j.Updated : j.Created).ThenByDescending(j => j.Created).First())
        .OrderByDescending(j => j.Busy).ThenBy(j => j.Terminal).ThenByDescending(j => j.Terminal ? j.Updated : j.Created).ToArray();

    Button JobButton(Job j, Friend? peer, bool compact, int turns = 1, List<Action>? refreshers = null, bool inline = false)
    {
        var btn = Btn("", () => Dialogs.JobInfo(this, host, j, peer));
        bool online = peer == null || host.IsFresh(peer.Id);
        string color = !online && !j.Terminal ? "Amber" : Tone(j);
        string status = WorkHistory.Badge(j, online);
        var task = Text(j.Request.Title, compact ? 15 : 14, "Ink", true, compact);
        if (compact)
            task.MaxHeight = task.LineHeight * 2;
        var heading = Docked(Text(status, 12, color, true).Space(7).DockAt(Dock.Right), task);
        var display = Stack(heading);
        string appName = AppName(j.Request.Client);
        string mode = j.Request.Mode == "default" ? "" : j.Request.Mode == "persistent" ? (j.NativeMode.StartsWith("persistent") ? "持续参数" : "请求持续") : j.SwarmActivity ? "Swarm 活动" : "请求 Swarm";
        string secondary = appName + (mode == "" ? "" : "  /  " + mode);
        if (compact)
        {
            var meta = Text(j.Terminal ? When(j.Updated) : j.Reason, 12, j.State is "hold" or "waiting" or "queued" ? "Amber" : "Sub");
            if (j.State == "running")
            {
                void TickTime()
                {
                    long at = peer == null ? 0 : host.Remote.GetValueOrDefault(peer.Id)?.At ?? 0;
                    meta.Text = WorkHistory.Elapsed(j, online, at);
                    if (j.Started > 0)
                        meta.ToolTip = "开始于 " + When(j.Started, true);
                }
                TickTime();
                if (online)
                    refreshers?.Add(TickTime);
            }
            if (turns > 1)
                secondary += "   ·   " + turns + " 条记录";
            if (inline)
            {
                var app = Text(secondary, 12, "Sub");
                app.MaxWidth = 132;
                app.ToolTip = secondary;
                display.Children.Add(Docked(app.Space(0, 0, 12).DockAt(Dock.Left), meta).Space(0, 3));
            }
            else
            {
                display.Children.Add(Text(secondary, 12, "Sub").Space(0, 3));
                display.Children.Add(meta.Space(0, 2));
            }
        }
        else
        {
            string prefix = string.Join("   ·   ", new[] { secondary, j.Request.Project, j.Model == "" ? "模型待核对" : j.Model, "收件 " + When(j.Created) }) + "   ·   ";
            var summary = Text("", 13, "Sub");
            void RunningTime()
            {
                bool connected = peer == null || host.IsFresh(peer.Id);
                long at = peer == null ? 0 : host.Remote.GetValueOrDefault(peer.Id)?.At ?? 0;
                summary.Text = prefix + WorkHistory.Elapsed(j, connected, at);
                summary.ToolTip = summary.Text;
            }
            RunningTime();
            if (j.Started != 0 && !j.Terminal)
                refreshers?.Add(RunningTime);
            display.Children.Add(summary.Space(0, 5));
            display.Children.Add(Text(j.Reason, 13, j.State is "hold" or "waiting" or "queued" ? "Amber" : "Sub").Space(0, 2));
        }
        System.Windows.Automation.AutomationProperties.SetName(btn, j.Request.Title + " " + status);
        btn.Content = display;
        btn.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        btn.Background = Brush(j.Busy && online ? "SuccessSoft" : "Tile");
        btn.ToolTip = j.Request.Title + "\n" + j.Reason + "\n" + j.Request.Project + "  ·  " + appName + "  ·  " + (j.Model != "" ? j.Model : "模型待确认");
        btn.Padding = inline ? new(12, 7, 12, 7) : compact ? new(12, 9, 12, 9) : new(15, 12, 15, 12);
        return btn;
    }
    void Permissions(Friend p)
    {
        var w = Dialog(p.Name + "  ·  设备管理", this, 590);
        var edit = Btn("修改权限", () =>
        {
            w.Close();
            if(host.Hub is {} hub)
            {
                Require(hub.IsController(p.Id),"请在执行端的设置中指定主机，再为它开放原生 AI 和桌面。");
                var rights=Dialogs.Confirm(this,new(p.Name,p.MachineName,p.Address,"",p.Id),hub.Effective(p.Id,p.Grant));
                if(rights!=null)hub.Permissions(p,rights);
                Refresh();
                return;
            }
            var a = Dialogs.Confirm(this, new(p.Name, p.MachineName, p.Address, "", p.Id), p.Grant);
            if (a != null)
            {
                host.Store.Change(s =>
                {
                    var current = s.Friends.GetValueOrDefault(p.Id) ?? throw new InvalidOperationException("设备已解除配对");
                    Require(current.Grant == p.Grant, "配对权限已变化，请重新打开管理核对");
                    s.Friends[p.Id] = current with
                    {
                        Grant = a
                    };
                });
                host.Network.Get(p.Id)?.Dispose();
                Refresh();
            }
        }, "Positive");
        var forget = Btn("解除配对", () =>
        {
            if (MessageBox.Show(w, "该设备将立即离线，未完成的原生工作会保留。确认解除？", "BotHead", MessageBoxButton.YesNo) != MessageBoxResult.Yes)
                return;
            host.Network.Forget(p.Id);
            scopes.Remove(p.Id);
            previewChoices.Remove(p.Id);
            if (miniatures.TryGetValue(p.Id, out var pinned))
                pinned.Close();
            host.ForgetObservation(p.Id);
            host.Trace.Forget(p.Id);
            w.Close();
            Refresh();
        }, "Danger");
        var service = new ServicePanel(w, host, p);
        var access = Text("", 13, "Sub", false, true);
        var projects = Text("", 13, "Sub", false, true);
        var inspect = Btn("按项目查电脑", () => { }, "Secondary");
        inspect.FontSize = 12;
        inspect.Padding = new(9, 4, 9, 4);
        inspect.Click += (_, _) =>
        {
            var keys = host.Remote.GetValueOrDefault(p.Id)?.Projects.Distinct().ToArray() ?? [];
            if (keys.Length == 1)
                ProjectReadiness.Show(w, host, keys[0]);
            else if (keys.Length > 0)
                Popup(inspect, keys.Select(key => (key, false, (Action)(() => ProjectReadiness.Show(w, host, key)))));
        };
        void UpdatePeer()
        {
            var remote = host.Remote.GetValueOrDefault(p.Id);
            bool verified = host.IsFresh(p.Id);
            string note = verified ? "" : "上次记录    ·    ";
            access.Text = remote == null ? "尚未核对" : note + Rights(remote.Allowed) + (remote.SharingPaused ? "    ·    对方已暂停共享" : "");
            access.Foreground = Brush(verified && remote?.SharingPaused == false ? "Sub" : "Amber");
            inspect.Visibility = remote?.Projects.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            projects.Text = remote == null ? "尚未核对" : note + (remote.Projects.Length == 0 ? "还没有可用目录" : string.Join("    /    ", remote.Projects));
            service.Update(remote);
        }
        UpdatePeer();
        var timer = Timer(1100, UpdatePeer);
        w.Content = Scroll(Stack(Text(p.Name, 21, "Ink", true), Text(p.Address + "   ·   " + p.Id[..12], 13, "Sub"),
            Text("本机授予对方", 14, "Ink", true).Space(0, 16), Text(Rights(host.Hub?.Effective(p.Id,p.Grant)??p.Grant), 13, "Sub"),
            Text("对方授予本机", 14, "Ink", true).Space(0, 16), access,
            Docked(inspect.DockAt(Dock.Right), Text("可用项目键", 14, "Ink", true)).Space(0, 16), projects.Space(0, 3),
            Row(edit, forget.Space(10)).Space(0, 16), Box(service.Body).Space(0, 20)).Space(24, 22, 24, 22));
        try
        {
            w.ShowDialog();
        }
        finally { timer.Stop(); }
    }
    static string Rights(Access a) => "状态" + (a.Jobs ? "    接单" : "") + (a.View ? "    观看" : "") + (a.Control ? "    接管" : "") + (a.Maintain ? "    维护" : "") + (a.Updates ? "    更新" : "");
    string query = "", historyPeer = "";
    int historyFilter;
    RecordSource historySource;
    internal void FilterRecords(RecordSource source, string? machine = null)
    {
        var peer = machine ?? historyPeer;
        historySource = source;
        historyPeer = source is RecordSource.Sent or RecordSource.Received && peer == host.Identity.Key ? "" : peer;
        focusThread = null;
        Refresh();
    }
    internal void ShowNotices()
    {
        query = historyPeer = "";
        historySource = RecordSource.All;
        focusThread = null;
        historyFilter = WorkNotice.Filter;
        if (!IsVisible)
            ClearFeeds();
        ShowPage(1);
    }
    internal void ShowRecords(string id, string thread = "")
    {
        if (id != host.Identity.Key && host.Store.Find(id) == null)
            return;
        var selected = ThreadFocus.ForCodex(id, thread);
        if (thread != "" && selected == null)
            return;
        historySource = RecordSource.All;
        focusThread = selected;
        historyPeer = id;
        query = "";
        historyFilter = 0;
        ShowPage(1);
    }
    FrameworkElement History()
    {
        var panel = Stack();
        var search = historySearch = new TextBox
        {
            Text = query,
            MinWidth = 142,
            MaxWidth = 300,
            VerticalContentAlignment = VerticalAlignment.Center,
            ToolTip = "搜索标题、项目、客户端或任务号"
        };
        System.Windows.Automation.AutomationProperties.SetName(search, "搜索工作记录");
        var hint = Text("搜索记录  ·  Ctrl+F", 13, "Sub");
        hint.IsHitTestVisible = false;
        var searchBox = new Grid { Width = 190, VerticalAlignment = VerticalAlignment.Center };
        searchBox.Children.Add(search);
        searchBox.Children.Add(hint.Space(13));
        var clear = Btn("", () => { search.Clear(); search.Focus(); }, "Quiet");
        clear.Content = Icon("\uE711", 12, "Sub");
        clear.Padding = new(6);
        clear.ToolTip = "清空搜索   Esc";
        clear.HorizontalAlignment = HorizontalAlignment.Right;
        System.Windows.Automation.AutomationProperties.SetName(clear, "清空搜索");
        search.Padding = new(12, 7, 34, 7);
        search.KeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Escape) { search.Clear(); e.Handled = true; } };
        searchBox.Children.Add(clear.Space(0, 0, 4));
        var filters = new WrapPanel();
        var title = Text("", 13, "Sub");
        title.TextTrimming = TextTrimming.CharacterEllipsis;
        var combine = Btn("按线程合并", () => { }, "Quiet");
        combine.Padding = new(10, 5, 10, 5);
        combine.FontSize = 13;
        combine.ToolTip = "按电脑、发起方、客户端、项目和原线程合并派活记录。本机直接开始的原生回合逐条显示。";
        var header = Docked(searchBox.DockAt(Dock.Right), filters);
        Button machine = null!, source = null!;
        var more = Btn("显示更多", () => { });
        var viewport = new HistoryViewport(more);
        int limit = 35, lastLimit = 0;
        (string query, HistoryScope scope, int filter, bool grouped, ThreadFocus? focus)? prior = null;
        string previousName = "";
        (Friend Peer, bool Online, bool View)[] lastPeers = [];
        List<(Friend? Peer, Job Job)> lastJobs = [];
        List<(Friend? Peer, NativeThread Thread)> lastNative = [];
        LocalResult[] lastLocal = [];
        IReadOnlyDictionary<string, Outgoing>? lastSent = null;
        string[] names = ["全部", "工作中", "排队", "需处理", "已结束", "通知"];
        var timers = new List<Action>();
        Border focusBar = null!;
        void Unfocus()
        {
            focusThread = null;
            limit = 35;
            Populate();
        }
        var focusLabel = Text("", 13, "Ink", true);
        focusLabel.TextTrimming = TextTrimming.CharacterEllipsis;
        var removeFocus = Btn("清除线程筛选", Unfocus, "Quiet");
        removeFocus.Padding = new(9, 5, 9, 5);
        removeFocus.FontSize = 13;
        focusBar = Box(Docked(removeFocus.DockAt(Dock.Right), Tag("只看原线程", "Green", "SuccessSoft").Space(4, 0, 12).DockAt(Dock.Left), focusLabel), 6);
        focusBar.Visibility = Visibility.Collapsed;
        void Populate()
        {
            var me = localSnapshot ?? host.Status();
            var targets = host.Store.Read(s => s.Friends.Values.ToArray());
            if (historyPeer != "" && historyPeer != me.Id && !targets.Any(t => t.Id == historyPeer))
                historyPeer = "";
            if (focusThread?.Peer != historyPeer)
                focusThread = null;
            string peerName = historyPeer == "" ? "所有电脑" : historyPeer == me.Id ? "本机" : PeerNames.Label(targets.First(f => f.Id == historyPeer), targets, me.Name);
            machine.Content = PeerNames.ShortName(peerName, 12) + "  ▾";
            var scope = new HistoryScope(historySource, historyPeer);
            machine.ToolTip = scope.Role + "    ·    " + peerName;
            System.Windows.Automation.AutomationProperties.SetName(machine, scope.Role + " · " + peerName);
            source.Visibility = focusThread == null ? Visibility.Visible : Visibility.Collapsed;
            source.Content = HistoryScope.Label(historySource) + "  ▾";
            source.ToolTip = scope.Meaning;
            source.Foreground = Brush(historySource == RecordSource.All ? "Sub" : "Green");
            System.Windows.Automation.AutomationProperties.SetName(source, "筛选工作来源 · " + HistoryScope.Label(historySource));
            var sent = host.Store.Read(s => s.Sent);
            var all = new List<(Friend? Peer, Job Job)>();
            var external = new List<(Friend? Peer, NativeThread Thread)>();
            void Add(Friend? f, Job[] jobs, NativeThread[] threads)
            {
                var device = f?.Id ?? me.Id;
                all.AddRange(jobs.Where(j => scope.Include(me.Id, f, j, sent) &&
                    focusThread?.Matches(device, j.Thread, j.Request.Client) != false).Select(j => (f, j)));
                if (scope.NativeOn(device))
                    external.AddRange(threads.Where(t => focusThread?.Matches(device, t.Id) != false).Select(t => (f, t)));
            }
            Add(null, WorkHistory.On(host, null), me.Codex.External);
            foreach (var f in targets)
            {
                var remote = host.Remote.GetValueOrDefault(f.Id);
                var jobs = historySource == RecordSource.Sent ?
                    sent.Values.Where(x => x.Peer == f.Id && x.Snapshot != null).Select(x => x.Snapshot!).ToArray() :
                    WorkHistory.On(host, f);
                Add(f, jobs, remote?.Codex.External ?? []);
            }
            var peers = targets.Select(f => (f, host.IsFresh(f.Id), host.Remote.GetValueOrDefault(f.Id)?.Allowed.View == true)).ToArray();
            var recent = me.Codex.LoggedIn && scope.NativeOn(me.Id) ? host.Codex.Journal.Results : [];
            if (focusThread != null)
                recent = recent.Where(r => focusThread.Matches(me.Id, r.Run.Thread)).ToArray();
            var current = (query, scope, historyFilter, combineHistory, focusThread);
            bool reset = prior != current;
            bool notices = historyFilter == WorkNotice.Filter;
            long Receipt((Friend? Peer, Job Job) v) => WorkNotice.At(v.Peer, v.Job, sent);
            if (!reset && lastLimit == limit && previousName == me.Name && lastPeers.SequenceEqual(peers) &&
                WorkHistory.SameRows(lastJobs, all) && lastNative.SequenceEqual(external) && lastLocal.SequenceEqual(recent) &&
                (lastSent == sent || lastSent != null && all.All(v => v.Peer == null || Receipt(v) == WorkNotice.At(v.Peer, v.Job, lastSent))))
            {
                lastSent = sent;
                foreach (var refresh in timers)
                    refresh();
                return;
            }
            prior = current;
            focusBar.Visibility = focusThread == null ? Visibility.Collapsed : Visibility.Visible;
            if (focusThread != null)
            {
                var lastTitle = external.Select(t => t.Thread.Title).FirstOrDefault() ??
                    recent.OrderByDescending(r => r.Run.Started).Select(r => r.Title).FirstOrDefault() ??
                    all.OrderByDescending(j => j.Job.Created).Select(j => j.Job.Request.Title).FirstOrDefault();
                focusLabel.Text = "Codex   ·   …" + focusThread.Thread[^8..] +
                    (string.IsNullOrEmpty(lastTitle) ? "" : "     " + lastTitle);
                focusLabel.ToolTip = peerName + "   ·   Codex\n" + focusThread.Thread + (string.IsNullOrEmpty(lastTitle) ? "" : "\n" + lastTitle);
            }
            else
            {
                focusLabel.Text = "";
                focusLabel.ToolTip = null;
            }
            lastSent = sent;
            lastLimit = limit;
            previousName = me.Name;
            lastPeers = peers;
            viewport.Begin(reset);
            timers.Clear();
            clear.Visibility = search.Text == "" ? Visibility.Collapsed : Visibility.Visible;
            hint.Visibility = search.Text == "" ? Visibility.Visible : Visibility.Hidden;
            bool Matches(string s) => s.Contains(query.Trim(), StringComparison.OrdinalIgnoreCase);
            bool Online(Friend? peer) => peer == null || host.IsFresh(peer.Id);
            var found = all.Where(v => Matches(string.Join(" ", v.Peer?.Name ?? me.Name, v.Job.Id, v.Job.Thread, v.Job.Request.Title,
                v.Job.Request.Project, targets.FirstOrDefault(f => f.Id == v.Job.Owner)?.Name, AppName(v.Job.Request.Client), v.Job.Request.Key, v.Job.Label, v.Job.Model, v.Job.Request.Goal, v.Job.Turn, v.Job.Reason))).ToList();
            var others = external.Where(v => Matches(string.Join(" ", v.Peer?.Name ?? me.Name, v.Thread.Id, v.Thread.Title, v.Thread.Project, v.Thread.Model, v.Thread.Mode, v.Thread.State, "Codex"))).ToList();
            var finished = recent.Where(r => Matches(string.Join(" ", me.Name, "本机 Codex 原生对话", r.Title, r.Project, r.Run.Thread, r.Run.Turn, r.Run.Label))).ToArray();
            bool In((Friend? Peer, Job Job) v, int filter) => filter == WorkNotice.Filter ? Receipt(v) > 0 : WorkHistory.InFilter(v.Job, filter, Online(v.Peer));
            for (int i = 0; i < filters.Children.Count; i++)
            {
                var b = (Button)filters.Children[i];
                var count = found.Count(t => In(t, i)) + others.Count(t => WorkHistory.InFilter(t.Thread, i, Online(t.Peer))) + finished.Count(t => HistoryEntry.Matches(t, i));
                b.Content = names[i] + (count == 0 ? "" : "  " + count);
                b.Foreground = Brush(i == historyFilter ? "Accent" : "Sub");
                b.Background = Brush(i == historyFilter ? "AccentSoft" : "Tile");
            }
            var matching = found.Where(t => In(t, historyFilter));
            int matchesInScope = found.Count + others.Count + finished.Length;
            var visible = notices ? matching.OrderByDescending(Receipt).ToList() :
                matching.OrderBy(t => t.Job.Terminal).ThenByDescending(t => t.Job.Busy)
                    .ThenByDescending(t => t.Job.Terminal ? t.Job.Updated : t.Job.Created).ToList();
            others = others.Where(t => WorkHistory.InFilter(t.Thread, historyFilter, Online(t.Peer)))
                .OrderByDescending(t => Online(t.Peer)).ThenByDescending(t => NativeAttention.Waiting(t.Thread))
                .ThenByDescending(t => t.Thread.State == "工作中").ToList();
            var here = finished.Where(r => HistoryEntry.Matches(r, historyFilter)).ToArray();
            viewport.Observe(visible, others, here, notices, reset);
            lastJobs = all;
            lastNative = external;
            lastLocal = recent;
            int extra = others.Count + here.Length;
            var sets = HistorySet.Collect(visible, combineHistory && !notices);
            var grouped = LocalHistory.Collect(here, others.Where(x => x.Peer == null).Select(x => x.Thread), combineHistory && !notices);
            var rows = HistoryEntry.Merge(sets, grouped.Groups, notices, (peer, job) => Receipt((peer, job)));
            combine.Visibility = notices ? Visibility.Collapsed : Visibility.Visible;
            title.Text = notices ? $"{visible.Count + extra} 条通知   ·   按本机收到时间排列" : combineHistory ? $"{visible.Count + extra} 条记录   ·   {rows.Length + others.Count} 组" : $"{visible.Count + extra} 条记录   ·   离线时只显示上次记录";
            title.ToolTip = notices ? "本机执行或派出的工作与本机 Codex 直接开始的回合。每项只列最新状态，按本机确认时间排列。" : title.Text;
            combine.Content = combineHistory ? "✓  按线程合并" : "按线程合并";
            combine.Foreground = Brush(combineHistory ? "Accent" : "Sub");
            combine.Background = Brush(combineHistory ? "AccentSoft" : "Tile");
            System.Windows.Automation.AutomationProperties.SetName(combine, combineHistory ? "按线程合并，已开启" : "按线程合并，已关闭");
            if (extra > 0)
            {
                foreach (var item in others)
                {
                    var n = item.Thread;
                    bool online = item.Peer == null || host.IsFresh(item.Peer.Id);
                    var label = Text((item.Peer == null ? "本机" : PeerNames.Label(item.Peer, targets, me.Name)) + "   /   " + n.Project, 13, "Sub");
                    var status = Text(online ? n.State : "离线快照  ·  " + n.State, 13, online && n.State == "工作中" ? "Blue" : "Amber", true);
                    var info = Text("", 13, "Sub");
                    info.TextTrimming = TextTrimming.CharacterEllipsis;
                    var advice = Text("", 12, "Sub", false, true);
                    string tip = NativeAttention.Tip(n);
                    advice.Visibility = !online || tip == "" ? Visibility.Collapsed : Visibility.Visible;
                    void UpdateNative()
                    {
                        var current = item.Peer == null ? localSnapshot : host.Remote.GetValueOrDefault(item.Peer.Id);
                        var last = item.Peer == null ? 0 : current?.At ?? 0;
                        long stamp = current?.Codex.Checked ?? 0;
                        string duration = n.Review != null ? "上次启动 " + When(n.Review.Started, true) + "   ·   结束时间未知" :
                            n.Since == 0 || !online && last <= 0 ? "开始时间未知" :
                            When(n.Since) + " 开始   ·   " + Duration(n.Since, last) + (online ? "" : "（最后记录）");
                        info.Text = "Codex   ·   " + n.Model + "   ·   " + NativeAttention.Effort(n) + "   ·   " + duration;
                        string checkedAt = stamp > 0 ? "上次检查  " + When(stamp) : "检查时间未知";
                        info.ToolTip = info.Text + "\n" + checkedAt + (Guid.TryParseExact(n.Id, "D", out _) ? "\n原生线程  " + n.Id : "\n未确认原生编号，不据此释放占用。");
                        if (advice.Visibility == Visibility.Visible)
                            advice.Text = tip + "    " + checkedAt;
                    }
                    UpdateNative();
                    if (online)
                        timers.Add(UpdateNative);
                    var body = Stack(Docked(status.DockAt(Dock.Right), label),
                        Text(n.Title, 15, "Ink", true).Space(0, 6),
                        info.Space(0, 5), advice.Space(0, 5));
                    if (item.Peer == null)
                        viewport.Add(null, n, NativePending(n, body, grouped.Active.GetValueOrDefault((n.Id, n.Project)) ?? []));
                    else if (item.Peer != null && online && host.Remote.GetValueOrDefault(item.Peer.Id)?.Allowed.View == true)
                        viewport.Add(item.Peer, n, Box(Docked(Scopes.Observe(host, item.Peer).Space(14).DockAt(Dock.Right), body), 16).Space(0, 0, 0, 10));
                    else
                        viewport.Add(item.Peer, n, Box(body, 16).Space(0, 0, 0, 10));
                }
            }
            foreach (var row in rows.Take(limit))
            {
                if (row.Local is { } local)
                    viewport.Add(local[0], combineHistory && !notices, EndedHere(local, notices));
                else if (row.Set is { } set)
                    viewport.Add(set, HistoryRows(set, me, timers, notices ? row.Order : 0));
            }
            if (visible.Count + extra == 0)
            {
                void Change(Action action)
                {
                    limit = 35;
                    action();
                    Populate();
                    search.Focus();
                    search.SelectAll();
                }
                viewport.Empty(HistoryEmpty.View(scope, focusThread != null, historyPeer == me.Id,
                    !string.IsNullOrWhiteSpace(query), names[historyFilter], all.Count + external.Count + recent.Length,
                    matchesInScope, () => Change(() => historyFilter = 0), () => Change(search.Clear),
                    () => Change(() => historyPeer = ""),
                    () => Change(() => { historySource = RecordSource.All; historyPeer = ""; })));
            }
            more.Visibility = rows.Length > limit ? Visibility.Visible : Visibility.Collapsed;
            viewport.End();
        }
        source = Btn("", () => Popup(source, Enum.GetValues<RecordSource>().Select(key =>
            (HistoryScope.Label(key), key == historySource, (Action)(() => { limit = 35; FilterRecords(key); })))), "Quiet");
        source.Padding = new(9, 5, 9, 5);
        source.FontSize = 13;
        machine = Btn("所有电脑  ▾", () =>
        {
            var choices = new List<(string, bool, Action)>{
                ("所有电脑",historyPeer=="",()=>{historyPeer="";limit=35;Populate();})};
            if (!new HistoryScope(historySource, historyPeer).ByCounterpart)
                choices.Add(("本机", historyPeer == host.Identity.Key, () => { historyPeer = host.Identity.Key; limit = 35; Populate(); }
                ));
            foreach (var p in host.Store.Read(s => s.Friends.Values.ToArray()))
                choices.Add((PeerNames.Label(host.Store, p), historyPeer == p.Id, () => { historyPeer = p.Id; limit = 35; Populate(); }
                ));
            Popup(machine, choices);
        }, "Quiet");
        for (int i = 0; i < names.Length; i++)
        {
            int index = i;
            var tab = Btn(names[i], () => { historyFilter = index; limit = 35; Populate(); });
            if (i == WorkNotice.Filter)
                tab.ToolTip = "查看本机的工作结果、撤回和待处理提示    Ctrl+Shift+N";
            tab.Padding = new(10, 8, 10, 8);
            tab.FontSize = 13;
            filters.Children.Add(tab.Space(0, 0, 6, 4));
        }
        search.TextChanged += (_, _) => { query = search.Text; limit = 35; Populate(); };
        more.Click += (_, _) => { limit += 35; Populate(); };
        panel.Children.Add(header.Space(0, 0, 0, 4));
        panel.Children.Add(focusBar.Space(0, 2, 0, 6));
        machine.MaxWidth = 173;
        machine.FontSize = 13;
        combine.Click += (_, _) => { combineHistory = !combineHistory; limit = 35; Populate(); };
        panel.Children.Add(Docked(machine.DockAt(Dock.Right), source.Space(5, 0, 3).DockAt(Dock.Right), combine.Space(4, 0, 8).DockAt(Dock.Right), viewport.Top.Space(4).DockAt(Dock.Right), title).Space(0, 0, 0, 8));
        live.Add(Populate);
        return Docked(panel.Space(0, 0, 10).DockAt(Dock.Top), viewport.Results);
    }
    string? draftAlias;
    int settingsSection = -1;
    string projectQuery = "";
    bool projectReviewOnly;
    TextBox? projectSearch;
    SettingsGuide? settingsGuide;
    FrameworkElement Settings()
    {
        var local = host.Status();
        var edit = new TextBox { Text = draftAlias ?? local.Name, Width = 233, MaxLength = 36, ToolTip = "最多 36 字。按 Esc 还原已保存名称" };
        edit.TextChanged += (_, _) => draftAlias = edit.Text == local.Name ? null : edit.Text;
        edit.KeyDown += (_, e) => { if (e.Key == Key.Escape) { draftAlias = null; edit.Text = local.Name; e.Handled = true; } };
        System.Windows.Automation.AutomationProperties.SetName(edit, "本机名称");
        var sound = new CheckBox { Content = "工作结束时播放提示音", IsChecked = host.Store.Read(s => s.Sound) };
        sound.Click += (_, _) => host.Store.Change(s => s.Sound = sound.IsChecked == true);
        var saver = new CheckBox { Content = "低频预览", IsChecked = host.Store.Read(s => s.SaveBandwidth), ToolTip = "跟随设置的预览约每两到三秒更新。单独选择的速度、放大与接管不受影响" };
        saver.Click += (_, _) => host.Store.Change(s => s.SaveBandwidth = saver.IsChecked == true);
        var address = Text("", 13, "Green", false, true);
        live.Add(() => address.Text = "本机地址    " + localAddress);
        var prompts = new DialogueExamples(host);
        live.Add(prompts.Update);
        var alias = Box(Stack(Text("本机名称", 17, "Ink", true), Row(edit, Btn("保存", () =>
        {
            string next = Lan.Clean(edit.Text);
            Require(next.Length > 0 && next == edit.Text.Trim() && !next.Equals("auto", StringComparison.OrdinalIgnoreCase),
                "请输入 1 到 36 字的设备名称，可用中英文、数字、空格、括号、点、短横线和下划线。auto 用于自动选机。");
            if (next != local.Name)
                host.Store.Change(s => s.Alias = next);
            edit.Text = next;
            draftAlias = null;
            Refresh();
        }).Space(10)).Space(0, 12), address.Space(0, 11),
            Text(Machine + "    ·    设备指纹 " + host.Identity.Key[..12], 12, "Sub", false, true).Space(0, 6)));
        var paths = host.Store.Read(s => s.Projects.Values.ToArray());
        var native = host.Codex.Available.Where(p => !paths.Any(q => NativeProjects.Same(q.Root, p.Root))).ToArray();
        var import = Btn("从 Codex 选择", () => { }, "Quiet");
        import.Visibility = native.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        import.Click += (_, _) => Popup(import, native.Select(p => (
            p.Key + "    ·    " + p.Root + "    ·    " + p.CodexProject, false, (Action)(() => Dialogs.Map(this, host, p)))));
        var add = Btn("关联目录", () => Dialogs.Map(this, host)).WithIcon("\uE710");
        var bindings = Stack(Docked(Row(import.Space(0, 0, 6), add).DockAt(Dock.Right), Text("项目映射", 17, "Ink", true)),
            Text("派活使用项目键，各机可以指向不同的本地目录。", 13, "Sub", false, true).Space(0, 5));
        if (paths.Length < 3)
        {
            projectQuery = "";
            projectReviewOnly = false;
        }
        var index = new ProjectIndex(paths.Length, local, projectQuery, projectReviewOnly,
            (text, review) => { projectQuery = text; projectReviewOnly = review; });
        if (paths.Length >= 3)
            projectSearch = index.Search;
        bindings.Children.Add(index.Body);
        foreach (var p in paths)
        {
            var remove = Btn("取消关联", () =>
            {
                if (MessageBox.Show(this, "要取消项目「" + p.Key + "」的关联吗？原目录、文件和原生会话都会保留。", "项目映射", MessageBoxButton.YesNo) != MessageBoxResult.Yes)
                    return;
                host.Store.Change(s =>
                {
                    Require(!s.Jobs.Values.Any(j => j.Request.Project == p.Key && !j.Terminal), "此项目还有工作");
                    s.Projects.Remove(p.Key);
                });
                Refresh();
            }, "Quiet");
            var available = Directory.Exists(p.Root);
            var path = Text(p.Root, 13, "Sub", false, true);
            path.ToolTip = p.Root;
            var labels = Row();
            var badge = Tag("");
            labels.Children.Add(badge.Space(6));
            if (p.AgyProject != "")
            {
                var agyBadge = Tag("Antigravity", "Blue", "AccentSoft");
                agyBadge.ToolTip = "原生项目    " + p.AgyProject;
                labels.Children.Add(agyBadge.Space(6));
            }
            var actions = new WrapPanel();
            var codex = AsyncBtn(p.CodexProject == "" ? "关联 Codex" : "核对 Codex", async () =>
            {
                await Dialogs.LinkCodex(this, host, p);
                Refresh();
            }, "Secondary");
            codex.IsEnabled = available && local.Codex.LoggedIn;
            codex.ToolTip = !available ? "请检查本机目录是否存在且可访问" :
                local.Codex.LoggedIn ? "选择与本机目录完全一致的原生项目" : "请先安装并登录 Codex";
            ToolTipService.SetShowOnDisabled(codex, true);
            actions.Children.Add(codex.Space(0, 0, 8, 6));
            if (local.Agy)
                actions.Children.Add(AsyncBtn(p.AgyProject == "" ? "关联 Antigravity" : "核对 Antigravity", async () =>
                {
                    Require(!host.Queue.Active && !host.Control.Busy && !host.ServiceBusy, "请等本机工作或接管结束后操作");
                    if (MessageBox.Show(this, "将在 Antigravity 中选择或新建本机项目。请确认目录已获准使用。\n" + p.Root, "关联本机目录", MessageBoxButton.OKCancel) != MessageBoxResult.OK)
                        return;
                    host.BeginProjectBinding();
                    try
                    {
                        string projectId = await Task.Run(() => host.Agy.Prepare(p, true));
                        if (MessageBox.Show(this, "请在 Antigravity 中核对项目文件夹。确认与以下目录一致后再关联。\n" + p.Root + "\n项目编号 " + projectId, "核对原生项目", MessageBoxButton.OKCancel) != MessageBoxResult.OK)
                            return;
                        host.Agy.Bind(p, projectId);
                        Refresh();
                    }
                    finally { host.EndProjectBinding(); }
                }, "Secondary").Space(0, 0, 8, 6));
            if (available)
                actions.Children.Add(Btn("打开目录", () => Reveal(p.Root)).Space(0, 0, 5, 6));
            actions.Children.Add(Btn("查看可用电脑", () => ProjectReadiness.Show(this, host, p.Key), "Secondary").Space(0, 0, 5, 6));
            actions.Children.Add(remove.Space(0, 0, 0, 6));
            foreach (Button button in actions.Children)
            {
                button.Padding = new(11, 6, 11, 6);
                button.FontSize = 13;
            }
            var project = Text(p.Key, 17, "Ink", true, true);
            index.Add(p, Stack(Rule().Space(0, 15, 0, 13), Docked(labels.DockAt(Dock.Right), project),
                path.Space(0, 6), actions.Space(0, 13)), badge);
        }
        live.Add(() => index.Update(localSnapshot ?? local));
        if (paths.Length == 0)
            bindings.Children.Add(Text("选择一个本机工作目录，创建或关联项目。", 14, "Ink", false, true).Space(0, 20));
        var apps = new ServicePanel(this, host);
        live.Add(() => apps.Update(localSnapshot));
        var power = Btn("保持唤醒", () => PowerPanel.Show(host.Power), "Secondary");
        live.Add(() =>
        {
            var state = host.Power.View;
            power.ToolTip = "保持唤醒 · " + state.Label + "。仅在本机接通电源时生效。";
            power.Foreground = Brush(state.Failed || state.Wanted && !state.Applied ? "Amber" : state.Applied ? "Green" : "Ink");
        });
        var localPrefs = RenderingChoice.Preferences(host.Store, sound, saver, () => SharingPanel.Show(host), power);
        var controls = Row(Btn("打开数据目录", () => Reveal(host.Store.Root)), Btn("退出 BotHead", quit, "Danger").Space(8));
        var projects = Box(bindings);
        var dialogue = Box(prompts.Body);
        var clients = Box(apps.Body);
        var columns = new SettingsColumns().Add(alias).Add(projects, true).Add(dialogue)
            .Add(clients, true).Add(localPrefs).Add(controls);
        settingsGuide = new SettingsGuide(columns, [("本机信息",alias),("项目目录",projects),("对话入口",clients),
            ("派活示例",dialogue),("偏好与退出",localPrefs)], settingsSection, i => settingsSection = i);
        return settingsGuide.Body;
    }
    FrameworkElement Events()
    {
        var eventsPage = new EventPanel(host);
        live.Add(eventsPage.Refresh);
        return eventsPage.Body;
    }
}
