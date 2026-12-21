using System.Windows;
using System.Windows.Controls;
using BotHead;
using static BotHead.Util;

internal static partial class Tests
{
    static void SharingCases(string? folder)
    {
        List<bool> switches = [];
        int released = 0;
        var surface = new SharingPanel(switches.Add, () => released++, () => { });
        var a = new HomeShare("东侧 · 动画机", "MOTION-WS", Hash(Utf("motion")), true, new(true, true, true), ViewScope.Desktop, false);
        var b = new HomeShare("西侧 · 关卡与光照复核电脑", "LEVEL-WS", Hash(Utf("level")), true, new(false, true), ViewScope.Window, false);
        var c = new HomeShare("渲染机", "LIGHT-WS", Hash(Utf("light")), false, new(true), ViewScope.None, false);
        var view = new ShareDetails(false, false, "", [a, b, c]);
        var root = surface.Body;
        root.Background = Ui.Brush("Back");
        void Show(ShareDetails state, string name, int height = 592)
        {
            surface.Update(state);
            root.Measure(new Size(517, height));
            root.Arrange(new Rect(0, 0, 517, height));
            root.UpdateLayout();
            if (folder != null)
                Ui.Snapshot(root, Path.Combine(folder, name + ".png"));
        }
        bool Has(string label) => Elements(root).OfType<TextBlock>().Any(x => x.Text.Contains(label));
        Button Named(string s) => Elements(root).OfType<Button>().Single(x => x.Content as string == s);
        void Press(string label) => Named(label).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Show(view, "sharing-detail");
        Check(Has("2 台查看整机与单窗") && Has("查看整机") && Has("查看单窗") && Has("未授权画面") &&
            Named("立即收回控制").Visibility == Visibility.Collapsed && Elements(root).OfType<Image>().Count() == 5,
            "共享说明中的近期整机、单窗、离线和配对权限各自独立，四种托盘标记均有说明");
        var first = Elements(root).OfType<TextBlock>().First(t => t.Text == a.Name);
        surface.Update(view with
        {
            Devices = [a, b, c]
        });
        Check(Elements(root).Contains(first) && switches.Count == 0 && released == 0, "共享窗口轮询不触发接管、暂停或重建未变化的行");
        var held = view with
        {
            Owner = a.Name,
            Devices = [a with { Control = true }, b, c]
        };
        Show(held, "sharing-held", 506);
        Check(Has("本机正由 " + a.Name) && Has("接管中") && Named("立即收回控制").Visibility == Visibility.Visible &&
            Named("立即收回控制").ActualWidth > 100 && Named("暂停本机共享").ActualWidth > 98,
            "接管时优先显示操作方和两个停止入口");
        Press("立即收回控制");
        Press("暂停本机共享");
        var paused = view with
        {
            Paused = true,
            Reserved = true,
            Devices = [a with { Recent = ViewScope.None }, b with { Recent = ViewScope.None }, c]
        };
        Show(paused, "sharing-paused");
        Check(released == 1 && switches.SequenceEqual(new[] { true }) && Has("本机已暂停共享") && Has("本机已留给自己") &&
            !Has("查看单窗") && !Has("查看整机") && Named("立即收回控制").Visibility == Visibility.Collapsed,
            "暂停后清除查看范围，收回和暂停均只响应一次");
        Press("按原授权恢复共享");
        Show(view with
        {
            Devices = []
        }, "sharing-new", 480);
        Check(switches.SequenceEqual(new[] { true, false }) && Has("还没有配对电脑") && !Has(a.Name), "明确恢复后按原权限提供画面，解除配对后不残留名称");
    }
}
