using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using BotHead;

internal static partial class Tests
{
    static void ScopeCases(string? folder)
    {
        ViewTarget[] windows = [
            new(31,5,"灯塔海岸 · 关卡预览","UnrealEditor",true),
            new(32,7,"灯塔海岸 · 镜头清单","Codex"),
            new(33,8,"试验_2.blend","Blender"),
            new(34,8,"试验_2.blend","Blender"),
            new(35,9,"会议记录（草稿） - 编辑器",""),
            new(33,8,"试验_2.blend","Blender"),
            new(0,0,"伪桌面"),
            new(36,0,"不可用"),
        ];
        Check(ScopePicker.Filter(windows, "").Length == 5 &&
            ScopePicker.Filter(windows, " 灯塔  unREAL ").Single() == windows[0] &&
            ScopePicker.Filter(windows, "灯塔").Length == 2,
            "窗口列表排除重复与无效项，按应用与标题组合筛选");
        Check(!ScopePicker.Same(windows[2], windows[3]) &&
            !ScopePicker.Same(windows[0], windows[0] with
            {
                Process = 33
            }) &&
            ScopePicker.Same(windows[0], windows[0] with
            {
                Title = "标题已变"
            }),
            "同名窗口按窗口句柄与进程区分，标题改变不误切");
        ViewTarget? selected = null;
        int calls = 0;
        var picker = new ScopePicker(windows, windows[2], w => selected = w, () => { },
            () => ++calls == 1 ? Task.FromResult<ViewTarget[]>([windows[4]]) : Task.FromException<ViewTarget[]>(new IOException()));
        void Show(string file)
        {
            var view = picker.Panel;
            view.Measure(new(view.Width, double.PositiveInfinity));
            view.Arrange(new Rect(view.DesiredSize));
            view.UpdateLayout();
            if (folder != null)
                Ui.Snapshot(view, Path.Combine(folder, file + ".png"));
        }
        IEnumerable<string> Labels() => Elements(picker.Panel).OfType<TextBlock>().Select(t => t.Text);
        Show("scope-all");
        Check(Labels().Any(t => t.Contains("同名窗口 2")) && Labels().Contains("前台") && Labels().Contains("已选"),
            "窗口选择器区分前台、已选和同名的多个实例");
        picker.Search.Text = "试验_2";
        Show("scope-filtered");
        var second = Elements(picker.Panel).OfType<Button>().Single(b => AutomationProperties.GetName(b).Contains("同名窗口 2"));
        Check(selected == null && calls == 0 && Labels().Contains("整个桌面") && !Labels().Any(t => t.Contains("灯塔")),
            "搜索只在本地筛选，桌面入口始终保留，不自动切窗");
        second.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(selected == windows[3] && calls == 0, "选定重名窗口时切到指定实例");
        picker.Search.Clear();
        picker.Reload().GetAwaiter().GetResult();
        Show("scope-reload");
        Check(calls == 1 && Labels().Any(t => t.Contains("会议记录")) && !Labels().Any(t => t.Contains("同名窗口")),
            "刷新窗口列表移除旧项");
        picker.Reload().GetAwaiter().GetResult();
        Show("scope-failed");
        Check(calls == 2 && !Labels().Any(t => t.Contains("会议记录")) && Labels().Any(t => t.Contains("未能读取")),
            "读取窗口失败后不显示旧列表");
        selected = null;
        var originalChoices = windows.Append(new ViewTarget(67, 12, "Codex 记录 · 只读", "Editor")).ToArray();
        picker = new ScopePicker(originalChoices, new(-1, -1, ""), w => selected = w, () => { },
            () => Task.FromResult<ViewTarget[]>([windows[0], windows[2], windows[4]]), firstPeer: "西侧 · 玩法机");
        Show("scope-before");
        var all = Elements(picker.Panel).OfType<Button>().ToArray();
        Check(Labels().Contains("西侧 · 玩法机") && Labels().Any(t => t.StartsWith("选择后才开始观看")) &&
            !Labels().Contains("已选") && selected == null && all.Count(b => AutomationProperties.GetName(b).StartsWith("按进程筛选")) == 3,
            "从工作记录观看时明确电脑和范围，没有默认桌面或单窗，优先显示三个应用入口");
        var old = all.Single(b => AutomationProperties.GetName(b).StartsWith("灯塔海岸 · 关卡预览"));
        var filter = all.Single(b => AutomationProperties.GetName(b) == "按进程筛选 Codex");
        filter.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Show("scope-program");
        Check(selected == null && Labels().Any(t => t.Contains("匹配窗口   1 / 6")) &&
            Labels().Contains(windows[1].Title) && !Labels().Contains("Codex 记录 · 只读") && !Labels().Contains(windows[0].Title),
            "点应用只筛进程名，同名标题不会混入，选择前不请求画面");
        old.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(selected == null, "先前已从筛选结果移除的按钮不能切换画面");
        var previous = Elements(picker.Panel).OfType<Button>().Single(b => AutomationProperties.GetName(b).StartsWith(windows[1].Title));
        picker.Search.Text = "灯塔";
        Show("scope-combined");
        Check(Labels().Contains(windows[1].Title) && !Labels().Contains(windows[0].Title), "关键词可以在当前应用中继续筛选");
        picker.Reload().GetAwaiter().GetResult();
        Show("scope-without");
        previous.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(selected == null && !Labels().Contains(windows[0].Title) && !Labels().Contains(windows[1].Title)
            && Labels().Any(t => t.Contains("没有匹配的窗口")), "刷新后应用消失时不自动扩大筛选范围，旧窗口不可选");
        Elements(picker.Panel).OfType<Button>().Single(b => AutomationProperties.GetName(b) == "清空筛选")
            .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Show("scope-reset");
        Check(selected == null && Labels().Contains(windows[0].Title) && !Labels().Contains(windows[1].Title) &&
            Labels().Any(t => t.Contains("可见窗口   3")), "清空筛选后只恢复最新的窗口列表");
    }
}
