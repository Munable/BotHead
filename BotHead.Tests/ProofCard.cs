using System.Text.Json;
using System.Text.RegularExpressions;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Input;
using BotHead;
using static BotHead.Util;
using static BotHead.Ui;

internal static partial class Tests
{
    // A foreground target for manual, consented checks on an isolated test
    // machine. Never inject input, access the clipboard or inspect other apps.
    // It only displays a known two-line lab artifact with a matching digest.
    sealed class ProofCard
    {
        internal readonly Grid Body;
        internal readonly Button Open, Exit;
        readonly TextBlock heading = Text("打开本机交班卡", 24, "Ink", true);
        readonly TextBlock first = Text("等待点击", 24, "Sub", true);
        readonly TextBlock second = Text("请先打开交班卡", 17, "Sub");
        readonly TextBlock detail = Text("", 15, "Ink", false, true);
        readonly TextBlock counter = Text("", 14, "Sub", true);
        readonly TextBlock clock = Text("", 17, "Green", true);
        readonly TextBlock end = Text("", 13, "Sub");
        readonly string[] lines;
        internal int Presses
        {
            get; private set;
        }
        internal int Keys
        {
            get; private set;
        }
        internal ProofCard(string machine, string[] lines)
        {
            this.lines = lines;
            Body = new Grid { Background = Brush("Back") };
            var mark = Docked(clock.DockAt(Dock.Right), Row(Tag("双机联调", "Green", "#1C3934"), Text(machine, 16, "Ink", true).Space(12)));
            var header = Stack(mark, Rule().Space(0, 16), Text("验收窗口    /    handoff-17.txt", 14, "Sub").Space(0, 15));
            Open = Btn("点击查看原件", () => { }, "Positive");
            Open.FontSize = 20;
            Open.Width = 430;
            Open.Height = 94;
            Open.HorizontalAlignment = HorizontalAlignment.Center;
            Open.VerticalAlignment = VerticalAlignment.Center;
            var top = Stack(heading, Text("已核对本机文件摘要   ·   仅读", 14, "Sub").Space(0, 10));
            top.HorizontalAlignment = HorizontalAlignment.Center;
            top.VerticalAlignment = VerticalAlignment.Bottom;
            top.Margin = new(0, 0, 0, 76);
            var info = Box(Stack(Docked(second.DockAt(Dock.Right), first), Rule().Space(0, 14, 0, 11), detail), 18);
            info.VerticalAlignment = VerticalAlignment.Top;
            info.HorizontalAlignment = HorizontalAlignment.Center;
            info.Width = 560;
            info.Margin = new(0, 74, 0, 0);
            Exit = Btn("关闭窗口   Esc", () => { }, "Quiet");
            var foot = Docked(Exit.DockAt(Dock.Right), Stack(counter, end.Space(0, 6)));
            var center = new Grid();
            center.RowDefinitions.Add(new RowDefinition());
            center.RowDefinitions.Add(new RowDefinition());
            center.Children.Add(top);
            Grid.SetRow(info, 1);
            center.Children.Add(info);
            Body.Children.Add(center);
            Body.Children.Add(Open);
            header.VerticalAlignment = VerticalAlignment.Top;
            foot.VerticalAlignment = VerticalAlignment.Bottom;
            Body.Children.Add(header.Space(34, 26, 34));
            Body.Children.Add(foot.Space(34, 0, 34, 22));
            Update();
        }
        void Update()
        {
            counter.Text = $"鼠标点击  {Presses}     ·     F8  {Keys}";
            detail.Text = Presses == 0 ? "只在上方按钮验证点击。此窗口不会修改原文件。" :
                Keys == 0 ? "已打开原件。按 F8 核对第二行尺寸。" : "已核对第二行。可在观看端按 Esc 交还控制。";
            if (Presses == 0)
                return;
            heading.Text = "本机交班卡";
            Open.Content = "原件已打开";
            first.Text = lines[0];
            first.Foreground = Brush("Green");
            second.Text = lines[1] + (Keys > 0 ? "   ·   已核对" : "");
            second.Foreground = Brush(Keys > 0 ? "Green" : "Ink");
        }
        internal bool Accept(bool focused, bool localTarget, bool functionKey)
        {
            if (!focused || !localTarget || functionKey && Presses == 0)
                return false;
            if (functionKey)
                Keys++;
            else
                Presses++;
            Update();
            return true;
        }
        internal void Tick(string time, int seconds)
        {
            clock.Text = time;
            end.Text = $"测试窗口还剩 {seconds} 秒，可随时在本机关闭";
        }
    }

    static string[] ValidateCard(byte[] source, string expected)
    {
        Require(source.Length <= 120 && Hash(source) == expected, "交班文件与指定摘要不一致");
        string[] lines = System.Text.Encoding.UTF8.GetString(source).TrimStart('\uFEFF').Replace("\r\n", "\n").TrimEnd('\n').Split('\n');
        Require(lines.Length == 2 && Regex.IsMatch(lines[0], @"\A[A-Z]{2,12}-[0-9]{2,6}\z") &&
            Regex.IsMatch(lines[1], @"\A[1-9]\d{0,3}x[1-9]\d{0,3}\z"), "只支持两行联调交班卡");
        return lines;
    }
    static void ProofCardChecks(string? folder)
    {
        var raw = Utf("LIGHT-312\r\n36x36\r\n");
        var invalid = Utf("OTHER-311\r\n36x36\r\n未授权内容");
        Check(Denied(() => ValidateCard(raw, Hash(invalid))) && Denied(() => ValidateCard(invalid, Hash(invalid))),
            "交班卡摘要不同或有额外内容时拒绝显示");
        var panel = new ProofCard("联调工作站", ValidateCard(raw, Hash(raw)));
        panel.Tick("09:05:17.2", 119);
        void Render(int width, int height, string name)
        {
            panel.Body.Measure(new Size(width, height));
            panel.Body.Arrange(new Rect(0, 0, width, height));
            panel.Body.UpdateLayout();
            if (folder != null)
                Ui.Snapshot(panel.Body, Path.Combine(folder, name + ".png"));
        }
        Render(960, 620, "proof-idle");
        var hit = panel.Open.TranslatePoint(new Point(panel.Open.ActualWidth / 2, panel.Open.ActualHeight / 2), panel.Body);
        Check(Math.Abs(hit.X - 480) < 1 && Math.Abs(hit.Y - 310) < 1 && !panel.Accept(true, true, true) &&
            !panel.Accept(false, true, false) && !panel.Accept(true, false, false) && panel.Presses == 0 && panel.Keys == 0,
            "交班卡目标居中，首次点击前、失焦时或光标在按钮外时不记成功");
        Check(panel.Accept(true, true, false) && !panel.Accept(false, true, true) && !panel.Accept(true, false, true) &&
            panel.Accept(true, true, true) && panel.Presses == 1 && panel.Keys == 1,
            "打开后只计入焦点和位置均匹配的 F8 验证");
        Render(1160, 680, "proof-open");
    }
    [DllImport("user32.dll", EntryPoint = "WindowFromPoint")] static extern nint CardAtPoint(System.Drawing.Point p);
    [DllImport("user32.dll", EntryPoint = "GetSystemMetrics")] static extern int CardSystemMetric(int code);

    static void RunProofCard(string expected, int seconds, string output)
    {
        Require(seconds is >= 30 and <= 300 && !Directory.Exists(output), "联调窗口限时 30 到 300 秒，需要全新输出目录");
        var root = Path.Combine(Home, "Projects", "BotHead-Lab");
        var file = new FileInfo(Path.Combine(root, "handoff-17.txt"));
        Require(file.Exists && file.Length <= 120 && !file.Attributes.HasFlag(FileAttributes.ReparsePoint), "请核对本机联调文件");
        var lines = ValidateCard(File.ReadAllBytes(file.FullName), expected);
        Directory.CreateDirectory(output);
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                var app = new Application();
                app.Resources = new ResourceDictionary { Source = new Uri("/BotHead;component/Theme.xaml", UriKind.Relative) };
                Require(CardSystemMetric(80) == 1 && SystemParameters.PrimaryScreenWidth >= 820 && SystemParameters.PrimaryScreenHeight >= 600,
                    "仅在单屏联调桌面显示交班卡");
                var view = new ProofCard(Machine, lines);
                var w = new Window
                {
                    Title = "BotHead · 交班卡联调",
                    Topmost = true,
                    WindowStyle = WindowStyle.None,
                    ResizeMode = ResizeMode.NoResize,
                    Left = 0,
                    Top = 0,
                    Width = SystemParameters.PrimaryScreenWidth,
                    Height = SystemParameters.PrimaryScreenHeight,
                    WindowStartupLocation = WindowStartupLocation.Manual,
                    ShowActivated = true,
                    Content = view.Body
                };
                Dark(w);
                var timer = System.Diagnostics.Stopwatch.StartNew();
                nint handle = 0;
                int changes = 0;
                bool observed = false;
                bool OnTop() => handle != 0 && BotHead.Screen.IsWindowVisible(handle) && !BotHead.Screen.IsIconic(handle);
                bool Front() => OnTop() && BotHead.Screen.GetForegroundWindow() == handle;
                bool Covered()
                {
                    if (!OnTop() || CardSystemMetric(80) != 1)
                        return false;
                    var r = BotHead.Screen.Area;
                    return new[]{new System.Drawing.Point(r.Left+4,r.Top+4),new(r.Right-5,r.Top+4),
                        new(r.Left+4,r.Bottom-5),new(r.Right-5,r.Bottom-5),new(r.Left+r.Width/2,r.Top+r.Height/2)}
                        .All(pt => CardAtPoint(pt) == handle);
                }
                bool OnButton()
                {
                    if (!OnTop() || !BotHead.Screen.GetCursorPos(out var p) || CardAtPoint(p) != handle)
                        return false;
                    var q = view.Open.PointFromScreen(new Point(p.X, p.Y));
                    return new Rect(view.Open.RenderSize).Contains(q);
                }
                long recorded = -1;
                void Record(bool final = false)
                {
                    bool active = Front();
                    if (active != observed)
                    {
                        changes++;
                        observed = active;
                    }
                    recorded = timer.ElapsedMilliseconds;
                    var proof = new
                    {
                        at = Now,
                        elapsedMs = recorded,
                        screen = Covered(),
                        foreground = active,
                        pointer = OnButton(),
                        changes,
                        clicks = view.Presses,
                        keys = view.Keys,
                        matched = true,
                        final
                    };
                    Atomic(Path.Combine(output, final ? "complete.json" : "status.json"), JsonSerializer.SerializeToUtf8Bytes(proof, Json));
                }
                bool down = false;
                view.Open.PreviewMouseLeftButtonDown += (_, _) => down = OnButton();
                view.Open.Click += (_, _) =>
                {
                    if (down && view.Accept(Front(), OnButton(), false))
                        Record();
                    down = false;
                };
                w.PreviewKeyDown += (_, e) =>
                {
                    if (e.Key == Key.Escape)
                    {
                        e.Handled = true;
                        w.Close();
                    }
                    else if (e.Key == Key.F8 && !e.IsRepeat && Keyboard.Modifiers == ModifierKeys.None)
                    {
                        e.Handled = true;
                        if (view.Accept(Front(), OnButton(), true))
                            Record();
                    }
                };
                view.Exit.Click += (_, _) => w.Close();
                w.SourceInitialized += (_, _) => handle = new WindowInteropHelper(w).Handle;
                w.ContentRendered += (_, _) => Record();
                var pulse = Timer(100, () =>
                {
                    if (timer.Elapsed.TotalSeconds >= seconds || File.Exists(Path.Combine(output, "close.request")))
                    {
                        w.Close();
                        return;
                    }
                    view.Tick(DateTime.Now.ToString("HH:mm:ss.f"), seconds - (int)timer.Elapsed.TotalSeconds);
                    if (timer.ElapsedMilliseconds - recorded >= 450 || observed != Front())
                        Record();
                });
                w.Closing += (_, _) => { pulse.Stop(); Record(true); };
                app.Run(w);
            }
            catch (Exception ex) { failure = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (failure != null)
            throw new InvalidOperationException("交班卡窗口失败", failure);
    }
}
