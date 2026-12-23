using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using static BotHead.Ui;

namespace BotHead;

internal sealed partial class ResourceWindow : Window
{
    readonly ResourceVault vault;
    readonly StackPanel cards = Stack(), side = Stack();
    readonly ScrollViewer left, right;
    readonly TextBlock summary = Text("", 13, "Sub");
    readonly List<Action> readings = [];
    readonly DispatcherTimer heartbeat;
    ResourceBook book;
    MachineMeters meter = MachineMeters.Empty;
    string kind = "compute";
    bool includeOnline, isReading, dead;
    bool Slim => ActualWidth is > 0 and < 1090;
    internal static int Launch(bool practice = false)
    {
        var app = new Application
        {
            Resources = new ResourceDictionary { Source = new Uri("/BotHead;component/Theme.xaml", UriKind.Relative) }
        };
        Appearance.Shared.FollowWindows(app, "system");
        try { return app.Run(new ResourceWindow(practice ? ResourceVault.Rehearsal() : ResourceVault.Local())); }
        catch (Exception e) { Report(e); return 1; }
    }
    internal static void Present(Window owner, ResourceVault vault)
    {
        var win = Application.Current.Windows.OfType<ResourceWindow>().FirstOrDefault();
        if (win == null)
        {
            win = new ResourceWindow(vault) { Owner = owner, WindowStartupLocation = WindowStartupLocation.CenterOwner };
            win.Show();
        }
        else { if (win.WindowState == WindowState.Minimized) win.WindowState = WindowState.Normal; win.Activate(); }
    }

    static Button Small(string text, Action action, string style = "Quiet")
    {
        var b = Btn(text, action, style);
        b.FontSize = 13;
        b.Padding = new Thickness(10, 6, 10, 6);
        return b;
    }
    static FrameworkElement RoundIcon(string symbol, string tone = "Blue", string back = "AccentSoft", int size = 34) =>
        new Border { Width = size, Height = size, Background = Brush(back), CornerRadius = new(9),
            Child = Icon(symbol, size > 30 ? 17 : 14, tone), VerticalAlignment = VerticalAlignment.Center };
    static Button Switch(bool on, string label, Action change)
    {
        var b = Btn("", change, "Quiet");
        b.Width = 49;
        b.Height = 38;
        b.Padding = new(2);
        b.ToolTip = on ? "关闭后，BotHead 不再向工作 AI 提供这项资源" : "允许工作流按用途使用现有额度";
        AutomationProperties.SetName(b, label + (on ? "，已开启，点击关闭" : "，已关闭，点击开启"));
        b.Content = new Border
        {
            Width = 38, Height = 22, Background = Brush(on ? "Accent" : "Outline"), CornerRadius = new(11),
            Child = new Border { Width = 16, Height = 16, Background = Brush(on ? "OnAccent" : "#FFFFFF"),
                CornerRadius = new(8), Margin = new(3), HorizontalAlignment = on ? HorizontalAlignment.Right : HorizontalAlignment.Left }
        };
        return b;
    }
    static Grid Columns(FrameworkElement first, FrameworkElement second, double secondWidth, int gap = 0)
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(gap) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(secondWidth) });
        Grid.SetColumn(second, 2);
        grid.Children.Add(first);
        grid.Children.Add(second);
        return grid;
    }
    readonly Studio? station;
    readonly Action? advanced;
    readonly bool training;
    internal bool IsStation=>station?.Hub!=null;
    internal ResourceWindow(ResourceVault vault, bool automatic = true, bool priorLayout = false, Studio? station=null, Action? advanced=null, bool training=false)
    {
        this.vault = vault;
        this.station = station;
        this.training = training;
        this.advanced = advanced;
        book = vault.Read();
        if (!vault.Practice && !priorLayout)
        {
            modern = true;
            left = Scroll(cards);
            right = Scroll(side);
            heartbeat = new DispatcherTimer { Interval = TimeSpan.FromSeconds(IsStation?1:3) };
            StudioLayout(automatic);
            return;
        }
        if (vault.Practice) { kind = "music"; includeOnline = true; }
        Title = (vault.Practice ? "练习模式   ·   " : "") + "工作室资源   ·   BotHead";
        Width = Math.Min(1184, SystemParameters.WorkArea.Width * .94);
        Height = Math.Min(864, SystemParameters.WorkArea.Height * .94);
        MinWidth = 880;
        MinHeight = 558;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Dark(this);
        var mark = new Viewbox { Child = Dashboard.Mark(), Width = 36, Height = 36 };
        var add = Small("添加资源", Add, "Positive").WithIcon("\uE710", "OnAccent", 14);
        var connect = Small("连接对话", Connect, "Take").WithIcon("\uE71B", "Ink", 14);
        var help = Small("怎么用", Guide).WithIcon("\uE897", "Sub", 15);
        var actions = vault.Practice ? Row(Tag("独立练习 · 关闭即清空","Amber","CautionSoft"),
            Small("退出练习", Close, "Take").Space(12)) : Row(help, connect.Space(8), add.Space(9));
        actions.VerticalAlignment = VerticalAlignment.Center;
        var title = Row(Text("工作室资源", 22, "Ink", true), Text("BotHead", 13, "Sub").Space(12,4));
        var top = new Border { Background = Brush("Pane"), BorderBrush = Brush("BorderLine"),
            BorderThickness = new(0,0,0,1), Child = Docked(actions.DockAt(Dock.Right),
                mark.Space(0,0,15).DockAt(Dock.Left), Stack(title, summary)) };
        left = Scroll(cards);
        right = Scroll(side);
        left.CanContentScroll = right.CanContentScroll = false;
        var center = Columns(left, right, 345);
        void Fit(double width)
        {
            bool narrow = width < 1090;
            int pad = narrow ? 17 : 28;
            top.Padding = new(pad, 14, pad, 14);
            center.ColumnDefinitions[2].Width = new GridLength(narrow ? 311 : 360);
            center.Margin = new(pad, 0, pad - 11, 0);
            cards.Margin = new(0, 18, narrow ? 14 : 21, 24);
            side.Margin = new(0, 18, 10, 24);
        }
        Fit(Width);
        Content = Docked(top.DockAt(Dock.Top), center);
        SizeChanged += (_, args) =>
        {
            if (!args.WidthChanged) return;
            Fit(args.NewSize.Width);
            if (args.PreviousSize.Width < 1090 != (args.NewSize.Width < 1090)) Render();
        };
        heartbeat = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
        heartbeat.Tick += (_,_) => RefreshLocal();
        if (automatic)
        {
            Loaded += (_,_) => { heartbeat.Start(); RefreshLocal(); };
            Activated += (_,_) => RefreshLocal();
        }
        Closed += (_,_) => { dead = true; heartbeat.Stop(); };
        PreviewKeyDown += (_, e) =>
        {
            if (e.IsRepeat || Keyboard.Modifiers != ModifierKeys.None) return;
            if (e.Key == Key.F1) { e.Handled = true; Guide(); }
            if (e.Key == Key.F5) { e.Handled = true; RefreshLocal(); }
        };
        Render();
    }
    internal void ShowSample(MachineMeters sample, string use, bool online)
    {
        (meter, kind, includeOnline) = (sample, use, online);
        book = vault.Read();
        Render();
    }

    async void RefreshLocal()
    {
        if (modern) { await RefreshStudio(); return; }
        if (isReading || dead || WindowState == WindowState.Minimized) return;
        isReading = true;
        try
        {
            var update = await Task.Run(() =>
            {
                var b = vault.Read();
                if (b.Work.Any(w => ResourcePolicy.Expired(w, Now)))
                {
                    vault.Change(ResourcePolicy.Expire);
                    b = vault.Read();
                }
                return (b, MeterReader.Poll());
            });
            if (dead) return;
            meter = update.Item2;
            if (update.b.Sequence != book.Sequence || !cards.IsEnabled)
            {
                // Re-read after an asynchronous sample: a switch could have changed in the meantime.
                book = vault.Read();
                cards.IsEnabled = side.IsEnabled = true;
                Render();
            }
            else { foreach (var read in readings) read(); updateChoice?.Invoke(); }
        }
        catch
        {
            if (dead) return;
            summary.Text = "暂时无法核对本机数据，已暂停操作。按 F5 重试。";
            cards.IsEnabled = side.IsEnabled = false;
        }
        finally { isReading = false; }
    }
    void Edit(Action<ResourceBook> update)
    {
        vault.Change(update);
        book = vault.Read();
        Render();
    }
    void Render()
    {
        if (modern) { RenderStudio(); return; }
        readings.Clear();
        int n = book.All.Count(book.Enabled);
        summary.Text = vault.Practice ? "练习环境    ·    余额为示例，电脑状态来自本机。不会修改你的设置。" :
            n == 0 ? "还没有向 AI 开放资源。可以先在右侧练习。" :
            $"已开启 {n} 项    ·    工作流按授权范围使用资源";
        cards.Children.Clear();
        var machine = Group("这台电脑", Tag("实时状态", "Green", "SuccessSoft"),
            ResourceBook.Stock.Where(s => s.Local), null);
        cards.Children.Add(machine);
        bool off = book.UltraHidden;
        var manage = vault.Practice ? null : Small("管理", Plan).WithIcon("\uE713", "Sub", 14);
        cards.Children.Add(Group("Google AI Ultra", Tag(off ? "已关闭" : book.Tier + "×  参考套餐"),
            off ? [] : ResourceBook.Stock.Where(ResourceBook.IsUltra), manage, true).Space(0,16));
        if (book.Added.Count > 0)
            cards.Children.Add(Group("自己添加的资源", Tag(book.Added.Count + " 项"), book.Added, null).Space(0,16));
        RenderSide();
    }

    Border Group(string title, FrameworkElement label, IEnumerable<ResourceItem> items, Button? action, bool ultra = false)
    {
        var tools = Row();
        if (action != null) tools.Children.Add(action);
        if (!ultra || !book.UltraHidden) tools.Children.Add(Text("允许 AI", 12, "Sub", true).Space(12));
        var header = Docked(tools.DockAt(Dock.Right), Row(Text(title, 16, "Ink", true), label.Space(10)));
        header.MinHeight = 36;
        var list = Stack(header.Space(16, 7, 18, 6));
        if (ultra && book.UltraHidden)
            list.Children.Add(Text("已从工作 AI 隐藏整个订阅。在管理中恢复后，逐项重新允许。", 13, "Sub", false, true).Space(16,4,16,16));
        foreach (var s in items)
        {
            list.Children.Add(Rule().Space(16,0,16));
            list.Children.Add(ResourceRow(s));
        }
        if (ultra && !book.UltraHidden)
        {
            var hint = Docked(Icon("\uE946", 13, "Sub").Space(0,0,8).DockAt(Dock.Left),
                Text(vault.Practice ? "练习中的余额和申请仅保留到关闭窗口，网页入口已关闭。" :
                    "套餐仅供参考。点击项目核对实际余额，BotHead 不会自动消费。",12,"Sub",false,true));
            list.Children.Add(new Border { Background = Brush("MutedSoft"), Padding = new(16,10,16,10),
                CornerRadius = new(0,0,12,12), Child = hint });
        }
        return Box(list, 0);
    }

    FrameworkElement ResourceRow(ResourceItem s)
    {
        bool on = book.Enabled(s);
        var a = book.Rule(s);
        var use = string.Join(" · ", s.Kinds.Select(k => ResourceBook.Kinds[k]));
        var glyph = s.Key switch
        {
            "workstation" => "\uE7F4", "drive-c" => "\uEDA2", "colab" => "\uE943", "flow" => "\uEB9F",
            "music" => "\uE8D6", "cloud" => "\uE753", "drive" => "\uE8B7", "agy" => "\uE943", _ => "\uE74C"
        };
        var (tone, bg) = s.Key switch
        {
            "colab" => ("Amber","CautionSoft"), "music" => ("#A765DC", "MutedSoft"),
            "drive" or "workstation" => ("Green","SuccessSoft"),
            "cloud" => ("Sub","Tile"), _ => ("Blue","AccentSoft")
        };
        var name = Text(s.Name,14,"Ink",true);
        var subtitle = Text(s.Local && !s.Custom ? "" : (s.Custom ? use + "  ·  " + s.Fee :
            s.Key == "agy" ? "开发  ·  按模型限额" : use + "  ·  " + book.Grant(s)),12,"Sub");
        bool hardware = s.Local && !s.Custom;
        var values = Text("",13,"Sub",true);
        var source = Text("",12,"Sub");
        values.HorizontalAlignment = source.HorizontalAlignment = HorizontalAlignment.Right;
        var column = Stack(values,source);
        column.VerticalAlignment = VerticalAlignment.Center;
        var fill = new Border { CornerRadius = new(3), HorizontalAlignment = HorizontalAlignment.Left };
        var gauge = new Border { Width = 93, Height = 6, CornerRadius = new(3), Background = Brush("Tile"),
            HorizontalAlignment = HorizontalAlignment.Left, Child = fill };
        var gaugeLabel = Text("",12,"Sub");
        var level = Stack(gauge, gaugeLabel.Space(0,3));
        level.VerticalAlignment = VerticalAlignment.Center;
        void RefreshRow()
        {
            var active = book.Work.FirstOrDefault(w => w.Active && w.Booking && w.Route == s.Key);
            string detail = on ? "顺序 " + book.Rank(s) : "";
            string amount = a.Left is decimal left ? QuotaReading.Show(left) + " " + ResourceBook.Unit(s) :
                s.Key == "agy" ? "查看说明" : s.Custom ? "使用设置" : s.Key == "drive" ? "核对空间" : "核对余额";
            double? ratio = null;
            if (s.Key == "workstation")
            {
                name.Text = meter.Card;
                subtitle.Text = meter.Fresh ?
                    (Slim ? $"内存可用 {MachineMeters.Space(meter.RamFree)}" :
                    $"显存可用 {MachineMeters.Space(meter.VideoFree)}   ·   内存可用 {MachineMeters.Space(meter.RamFree)}") :
                    "等待读取本机状态";
                amount = meter.Thermal;
                detail = meter.Heavy && meter.Load != null ? $"GPU {meter.Load}%" :
                    meter.Fresh && meter.Cpu is int cpu ? $"CPU {cpu}%" : "正在采样";
                if (meter.VideoTotal > 0) ratio = 1 - meter.VideoFree / (double?)meter.VideoTotal;
            }
            else if (s.Key == "drive-c")
            {
                name.Text = "系统盘  " + System.IO.Path.GetPathRoot(Environment.SystemDirectory)!.TrimEnd('\\');
                subtitle.Text = meter.Fresh ? $"总容量 {MachineMeters.Space(meter.DiskTotal)}" : "等待读取磁盘";
                amount = meter.Fresh ? MachineMeters.Space(meter.DiskFree) : "—";
                detail = "可用空间";
                if (meter.DiskTotal > 0) ratio = 1 - meter.DiskFree / (double?)meter.DiskTotal;
            }
            else if (a.Left != null)
                detail = vault.Practice ? "示例余额" : ResourceBook.Fresh(a, Now) ? "核对于 " + When(a.AsOf) : "记录已过期";
            if (s.Key == "cloud" && a.Left == null) detail = "另计费风险";
            level.Visibility = !Slim && meter.Fresh && ratio is >= 0 and <= 1 ? Visibility.Visible : Visibility.Collapsed;
            if (level.Visibility == Visibility.Visible)
            {
                fill.Width = gauge.Width * ratio.GetValueOrDefault();
                fill.Background = Brush(ratio >= .9 ? "Amber" : s.Key == "workstation" ? "Green" : "Blue");
                gaugeLabel.Text = (s.Key == "workstation" ? "显存" : "磁盘") + $"已用 {ratio:P0}";
            }
            values.Text = active != null ? (active.State == "review" ? "等你确认" : "已接手") : a.Busy ? "占用中" : amount;
            source.Text = active != null ? Short(active.Title, 16) : detail;
            source.Visibility = source.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
            values.Foreground = Brush(active != null || a.Busy || s.Key == "workstation" && meter.Heavy ? "Amber" :
                hardware || a.Left != null ? "Ink" : "Blue");
        }
        RefreshRow();
        readings.Add(RefreshRow);
        void Configure() => Details(s);
        var leftPart = Docked(RoundIcon(glyph,tone,bg).DockAt(Dock.Left),
            Stack(name,subtitle).Space(12));
        var b = Btn("", Configure,"Quiet");
        b.Padding = new(9,5,9,5);
        b.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        b.HorizontalAlignment = HorizontalAlignment.Stretch;
        b.Content = Docked(Icon("\uE76C",11,"Sub").Space(9,0,0).DockAt(Dock.Right),
            Columns(leftPart, Docked(column.DockAt(Dock.Right), level), hardware && !Slim ? 205 : Slim ? 109 : 150, 5));
        b.ToolTip = s.Name + "  ·  " + (s.Site == null ? "使用设置" : "打开官方页面、核对额度与设置优先顺序");
        AutomationProperties.SetName(b,s.Name + "，资源设置");
        var toggle = Switch(on, "允许 AI 使用" + s.Name, () => Toggle(s,on));
        return Docked(toggle.Space(4,0,10).DockAt(Dock.Right), b.Space(5,2,0,2));
    }

    void Toggle(ResourceItem s, bool wasOn)
    {
        if (wasOn && book.Work.Any(w => w.Active && w.Route == s.Key) &&
            !Confirm("关闭这项资源？", "待确认的申请会失效。已经打开的页面和正在运行的工作需要你自行核对。")) return;
        Edit(b =>
        {
            Require(b.Enabled(s) == wasOn && b.Rule(s)==book.Rule(s) && b.Find(s.Key)?.Site==s.Site,
                "设置已更新，请重试。");
            b.Set(s, b.Rule(s) with { Enabled = !wasOn, Workflow = !wasOn });
        });
        if (!wasOn && !modern)
        {
            if (!s.Kinds.Contains(kind)) kind = s.Kinds.First();
            includeOnline = !s.Local;
            RenderSide();
        }
    }
}
