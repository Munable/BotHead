using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using BotHead;
using static BotHead.Util;

internal static partial class Tests
{
    // Exercise real focus and menu navigation without the real clipboard.
    // No active Studio, local accounts, network or task endpoint is needed.
    static void GuideWindow()
    {
        Exception? error = null;
        var thread = new Thread(() =>
        {
            try
            {
                var app = new Application();
                app.Resources = new ResourceDictionary { Source = new Uri("/BotHead;component/Theme.xaml", UriKind.Relative) };
                var w = Ui.Dialog("派活指南联调", null, 638);
                w.SizeToContent = SizeToContent.Manual;
                w.ResizeMode = ResizeMode.CanResize;
                w.MinWidth = 430;
                w.MinHeight = 425;
                w.Height = 606;
                var a = new Friend(new string('A', 64), "灯光工作站", "", new(), "STUDIO-01");
                var b = new Friend(new string('B', 64), "策划机", "", new(), "STUDIO-02");
                DispatchHints Read(MatchSpec request)
                {
                    TargetMatch Match(Friend f) => TargetMatch.Evaluate(f, Candidate(f.Id, f.Name), f == a, request with
                    {
                        Project = "lab"
                    });
                    return new([a, b], ["lab", "晨雾"], [Match(a), Match(b)], "测试");
                }
                var copies = new List<string>();
                int actions = 0;
                var pane = new DispatchGuide(Read, copies.Add, () => actions++, _ => actions++, w.Close);
                pane.Attach(w);
                var expiry = Ui.Timer(180000, w.Close);
                w.Closed += (_, _) => expiry.Stop();
                app.Run(w);
                Console.WriteLine($"样例计数 {copies.Count}，查询 {copies.Count(s => s.Contains("只查状态"))}，历史 {copies.Count(s => s == DialogueExamples.History)}，其余按钮 {actions}");
                Check(actions == 0 && copies.Count == 1 && copies[0] == DialogueExamples.History, "只把查找回执的提示交给内存中的替身，未修改系统剪贴板");
            }
            catch (Exception ex) { error = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (error != null)
            throw error;
    }
    static void GuideCases(string folder)
    {
        int step = 0;
        var a = new Friend(new string('A', 64), "美术机", "", new(), "A-01");
        var b = new Friend(new string('B', 64), "玩法机", "", new(), "B-02");
        string fine = "灯塔关卡";
        var names = DispatchHints.SafeProjects(["lab", fine, "lab", "你好\n", "  ", "🌊", " test", "a／b"]);
        var one = DispatchHints.Target(a, [a, b], "乙");
        Check(names.SequenceEqual(["lab", fine]) && one == "「美术机」" && DispatchHints.Target(a, [a, b with { MachineName = a.Name }], "乙").Contains(a.Id)
            && DispatchHints.Target(a, [a, b], "美术机").Contains(a.Id) && DispatchHints.Target(a with
            {
                Name = "auto"
            }, [a], "乙").Contains(a.Id),
            "原生派活指南限制项目键，重名、机器名冲突和保留字使用完整标识");
        DispatchHints Read(MatchSpec request)
        {
            var x = step is 3 or 8 ? b with
            {
                Name = "美术机"
            } : b;
            Friend[] friends = step switch
            {
                1 => [b],
                2 => [],
                _ => [a, x]
            };
            var matches = friends.Select(f =>
            {
                var d = Candidate(f.Id, f.Name);
                if (step == 4 && f.Id == a.Id)
                    d = d with
                    {
                        Reserved = true
                    };
                if (step is >= 5 and <= 9 && (f.Id == a.Id || step == 7))
                    d = WorkingCandidate(d);
                if (step == 9)
                    d = d with { Controller = "协作机" };
                return TargetMatch.Evaluate(f, d, true, request with
                {
                    Project = "lab"
                }) with { Session = step == 6 ? "new" : "one" };
            }).OrderByDescending(s => s.Eligible).ToArray();
            return new(friends, step == 2 ? [] : names, matches, "主机", new("查询状态", true, Now, Util.Version), "codex");
        }
        string copied = "", testProject = "";
        int settings = 0;
        var pane = new DispatchGuide(Read, s => copied = s, () => settings++, key => testProject = key, () => { });
        using var surface = new TestSurface(new Window { Content = pane.Body }, 628, 592);
        var content = surface.Content;
        bool Says(string s) => Elements(content).OfType<TextBlock>().Any(t => t.IsVisible && t.Text.Contains(s));
        Button Get(string label) => Elements(content).OfType<Button>().Single(b => b.Content?.ToString() == label);
        void Click(Button b)
        {
            b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            content.UpdateLayout();
        }
        void Tap(string label) => Click(Get(label));
        var copy = Get("复制这句话");
        Check(Says("只查状态") && Says("哪些电脑在线") && pane.Spec.Project == "", "多项目环境首次进入引导查询全部项目，不替用户选定工作目录");
        Check(!Says("当前优先") && !Says("符合条件") && !Get("项目预检").IsVisible, "首次只查状态，不先要求选择项目或客户端");
        var ready = new ClientHealth("1", "current", "当前", true);
        var absent = new ClientHealth("", "missing", "未配置", false);
        Check(DispatchHints.EntryHint(ready, absent).Contains("等待") &&
            DispatchHints.EntryHint(absent, absent).Contains("请先配置") &&
            !DispatchHints.EntryHint(ready, ready).Contains("连通"), "配置完成和实际收到对话请求分别呈现");
        surface.Save(folder, "guide-first");
        Tap("按项目查询");
        pane.SetProject("lab");
        surface.Save(folder, "guide-query");
        Check(copied == "" && Says("先不要派活") && Says("最近调用") && !Elements(content).OfType<TextBox>().Any(),
            "首页指南默认只查状态，不含聊天输入和发送表单");
        Click(copy);
        Check(copied == ProjectReadiness.Example(new("lab")) && copy.Content is "已复制", "复制按钮只提供眼前的原生查询句");
        copied = "";
        Tap("交给电脑");
        Click(copy);
        Check(copied.Contains("空闲电脑") && copied.Contains("只读核对") && copied.Contains("不操作其他应用"),
            "联调项目示例仅在空闲电脑执行只读核对");
        pane.SetProject(fine);
        pane.SetMode(1);
        pane.SetTarget(a.Id);
        surface.Save(folder, "guide-named");
        Check(Says("Codex 持续模式") && Says("「美术机」") && Says("目标不明确时先问我") && Says(fine), "指定电脑、项目和模式，保留执行前的目标确认");
        var order = Elements(content).OfType<Button>().Where(b => b.IsVisible && b.IsTabStop && b.TabIndex < 11)
            .OrderBy(b => b.TabIndex).Select(b => b.Content?.ToString() ?? "").ToArray();
        Check(order.Length == 10 && order[3].StartsWith("项目") && order[4].Contains("持续") &&
            order[5].Contains("美术机") && order[7] == "复制这句话" && order[^1] == "关闭",
            "键盘先通过项目、客户端和电脑，再到复制和关闭");
        Click(copy);
        Check(copied.Contains("「美术机」") && !copied.Contains("空闲电脑") && copied.Contains(fine) && !copied.Contains("只读核对"),
            "实际工程不会沿用联调任务或改为自动选机");
        copied = "";
        step = 1;
        Click(copy);
        Check(copied == "" && !copy.IsEnabled && Says("所选电脑现在不可用"), "复制时取消配对不回退到另一台空闲电脑");
        step = 3;
        pane.Update();
        Click(copy);
        Check(copied.Contains(a.Id) && !copied.Contains(b.Id), "重名时仍指向所选设备");
        step = 4;
        copied = "";
        Click(copy);
        Check(copied == "" && !copy.IsEnabled && Says("已留给本机用户"), "原电脑临时留给自己后停用旧的派活示例");
        step = 5;
        pane.Update();
        surface.Save(folder, "guide-queue-off");
        var queue = Elements(content).OfType<CheckBox>().Single(q => q.IsVisible);
        void Allow()
        {
            queue.IsChecked = true;
            queue.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            content.UpdateLayout();
        }
        Check(queue.IsChecked == false && queue.TabIndex < copy.TabIndex && !copy.IsEnabled &&
            Says("可指定排队") && Says("上一轮效果"), "忙机默认不勾选，不在上一轮效果未知时引导复制");
        Allow();
        surface.Save(folder, "guide-queue");
        Click(copy);
        Check(copied.Contains("只交给「美术机」") && copied.Contains("整机独占") && copied.Contains("有冲突就排队") &&
            copied.Contains("不要改派") && !copied.Contains("空闲电脑") && copied.Contains(fine), "只允许给明确选中的忙机生成排队例句");
        copied = "";
        step = 6;
        Click(copy);
        Check(!copy.IsEnabled && queue.IsChecked == false && copied == "", "复制前发生无缝重连也要重新确认排队");
        step = 5;
        pane.Update();
        Allow();
        step = 8;
        Click(copy);
        Check(queue.IsChecked == false && !copy.IsEnabled && copied == "", "发生名称冲突时停用旧排队例句");
        Allow();
        Click(copy);
        Check(copied.Contains(a.Id) && !copied.Contains(b.Id), "冲突后重新确认仅指向原设备完整身份");
        copied = "";
        step = 9;
        Click(copy);
        Check(queue.IsChecked == false && !queue.IsVisible && !copy.IsEnabled && copied == "" && Says("正在由用户接管"),
            "接管遮断排队提示，旧例句失效");
        step = 7;
        pane.SetTarget("");
        content.UpdateLayout();
        Check(!queue.IsVisible && !copy.IsEnabled && Says("有 2 台已在工作"), "自动选择没有空闲电脑时不会替用户决定排队");
        pane.SetTarget(a.Id);
        Allow();
        pane.SetMode(2);
        Check(queue.IsChecked == false && !copy.IsEnabled, "更换应用后不继承原排队选择");
        Allow();
        pane.SetProject("lab");
        Check(queue.IsChecked == false && !copy.IsEnabled, "更换项目后重新确认排队");
        Allow();
        Tap("先查状态");
        Tap("交给电脑");
        Check(queue.IsChecked == false && !copy.IsEnabled, "重新进入派活引导不继承排队选择");
        content.Width = 418;
        content.Height = 450;
        content.UpdateLayout();
        surface.Save(folder, "guide-narrow-off");
        Allow();
        surface.Save(folder, "guide-queue-narrow");
        Check(queue.TranslatePoint(new(), content).X + queue.ActualWidth <= 419 && Says("只读核对") &&
            Says("Antigravity") && Says("有冲突就排队"), "窄屏允许指定排队的联调仍限制为只读");
        var message = Elements(content).OfType<TextBlock>().Single(t => t.IsVisible && t.Text.Contains("只读核对"));
        var scroller = Elements(content).OfType<ScrollViewer>().First();
        double position = scroller.VerticalOffset;
        pane.Update();
        content.UpdateLayout();
        Check(position > 0 && scroller.VerticalOffset == position && message.TranslatePoint(new(), scroller).Y >= 0 &&
            message.TranslatePoint(new(0, message.ActualHeight), scroller).Y <= scroller.ViewportHeight + 1,
            "窄屏确认后显示整句，后台轮询不抢滚动位置");
        scroller.ScrollToTop();
        step = 4;
        pane.SetProject(fine);
        surface.Save(folder, "guide-blocked");
        step = 0;
        pane.SetMode(3);
        content.UpdateLayout();
        Check(Says("Antigravity Swarm") && Says("模式生效情况") && copy.IsEnabled, "被选设备再次具备条件后使用明确选择的客户端，另行核实模式");
        Tap("项目预检");
        Tap("配置对话入口");
        Check(settings == 1 && testProject == fine && (string)copy.Content == "复制这句话" && copied == "",
            "查看项目预检、配置入口不改剪贴板");
        step = 2;
        pane.Update();
        content.UpdateLayout();
        Check(!copy.IsEnabled && Says("请先选择") && Says("还没有配对"), "项目和配对变更后忽略失效选择");
        Tap("先查状态");
        Click(copy);
        Check(copied == DialogueExamples.Inspect, "未配对时仍可在自己的原生对话查询连接状态");
        Tap("找回工作");
        surface.Save(folder, "guide-history");
        Click(copy);
        Check(copied == DialogueExamples.History && Says("原任务编号") && !Says("当前优先") &&
            Elements(content).OfType<Button>().Where(t => t.IsVisible).All(t => t.TranslatePoint(new(), content).X + t.ActualWidth <= 419),
            "最小宽度也能找回原任务，复制查找句不会操作任务");
    }
}
