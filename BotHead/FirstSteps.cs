using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using static BotHead.Ui;

namespace BotHead;

// Deliberately no Studio, network, clipboard, file, screenshot or input APIs.
// Only the exit callback can navigate away from the illustrated exercise.
internal sealed class FirstSteps
{
    internal enum Stage { Ask, Watch, Pin, Enlarged, Review, Control, Returned, Done }
    internal Stage Current { get; private set; }
    internal readonly FrameworkElement Body;
    readonly Action leave;
    enum Connection { None, Offline, Online }
    Connection connection;
    Button? safeFocus;
    readonly Border scene;
    readonly TextBlock title = Text("", 26, "Ink", true, true);
    readonly TextBlock explain = Text("", 15, "Sub", false, true);
    readonly TextBlock cue = Text("", 14, "Accent", true, true);
    readonly Button back;
    readonly List<Button> steps = [];
    readonly List<(Border disc, TextBlock number, TextBlock label)> captions = [];
    readonly Stack<Stage> trail = new();
    Button? primary;
    int revision;

    internal FirstSteps(Action leave)
    {
        this.leave = leave;
        var strip = new UniformGrid { Rows = 1, Columns = 4 };
        string[] tabs = ["派活", "看小屏", "接管", "交还"];
        Stage[] starts = [Stage.Ask, Stage.Watch, Stage.Pin, Stage.Control];
        for (int i = 0; i < tabs.Length; i++)
        {
            int position = i;
            var step = Btn("", () => Jump(starts[position]), "Quiet");
            step.Padding = new(4, 8, 4, 8);
            var n = Text((i + 1).ToString(), 13, "Sub", true);
            n.TextAlignment = TextAlignment.Center;
            var circle = new Border { Width = 25, Height = 25, CornerRadius = new(13), Child = n };
            var label = Text(tabs[i], 14, "Sub", true);
            step.Content = Row(circle, label.Space(8));
            AutomationProperties.SetName(step, "练习第 " + (i + 1) + " 步，" + tabs[i]);
            steps.Add(step);
            captions.Add((circle, n, label));
            strip.Children.Add(step.Space(3, 0, 3, 0));
        }

        back = Btn("上一步", Back, "Quiet").WithIcon("\uE72B", "Sub", 13);
        back.HorizontalAlignment = HorizontalAlignment.Left;
        var guide = Stack(title, explain.Space(0, 12), cue.Space(0, 19), back.Space(0, 20));
        guide.VerticalAlignment = VerticalAlignment.Center;
        scene = new Border
        {
            Background = Brush("AccentSoft"), CornerRadius = new(12),
            VerticalAlignment = VerticalAlignment.Stretch, Padding = new(18, 25, 18, 25)
        };
        var stages = new Grid();
        stages.ColumnDefinitions.Add(new() { Width = new(.8, GridUnitType.Star) });
        stages.ColumnDefinitions.Add(new() { Width = new(1.2, GridUnitType.Star) });
        stages.Children.Add(guide);
        Grid.SetColumn(scene, 1);
        stages.Children.Add(scene);
        var panel = Box(Docked(Stack(strip, Rule().Space(3, 11, 3, 0)).DockAt(Dock.Top), stages), 18);
        panel.MaxHeight = 586;
        panel.VerticalAlignment = VerticalAlignment.Top;
        panel.MaxWidth = 1150;
        panel.SizeChanged += (_, _) =>
        {
            bool small = panel.ActualWidth < 888;
            panel.Padding = small ? new(13) : new(20);
            guide.Margin = small ? new(13, 8, 18, 8) : new(30, 11, 36, 11);
            scene.Padding = small ? new(11, 17, 11, 17) : new(27, 28, 27, 28);
            stages.Margin = new(0, small ? 13 : 19, 0, 0);
            stages.MinHeight = small ? 296 : 367;
            title.FontSize = small ? 22 : 27;
            title.LineHeight = small ? 32 : 40;
            explain.FontSize = small ? 14 : 16;
            explain.LineHeight = small ? 23 : 27;
        };
        Body = panel;
        AutomationProperties.SetAutomationId(Body, "BotHead.Practice");
        AutomationProperties.SetLiveSetting(title, AutomationLiveSetting.Polite);
        Body.PreviewKeyDown += (_, e) =>
        {
            if (e.IsRepeat && e.Key is Key.Enter or Key.Space)
                e.Handled = true;
        };
        Render(Stage.Ask);
    }

    internal void FocusAction()
    {
        if ((safeFocus ?? primary) is { IsVisible: true } b && Window.GetWindow(b)?.IsActive == true)
            b.Focus();
    }

    internal bool Escape()
    {
        if (Current == Stage.Control)
            Move(Stage.Returned);
        else if (Current is Stage.Review or Stage.Enlarged)
            Back();
        else
            return false;
        return true;
    }

    void Back()
    {
        if (trail.TryPop(out var state))
            Move(state, false);
    }

    void Jump(Stage next)
    {
        trail.Clear();
        foreach (var item in Enum.GetValues<Stage>().Where(s => s != Stage.Enlarged && (int)s < (int)next))
            trail.Push(item);
        Move(next, false);
    }

    void Move(Stage target, bool remember = true)
    {
        if (remember)
            trail.Push(Current);
        Render(target);
        FocusAction();
    }

    Button Act(string name, Stage next, string style = "Positive", bool main = true)
    {
        int seen = revision;
        var button = Btn(name, () =>
        {
            if (seen != revision)
                return;
            if (next == Stage.Ask)
                Jump(Stage.Ask);
            else if (next == Stage.Pin && Current is Stage.Review or Stage.Enlarged)
                Escape();
            else
                Move(next);
        }, style);
        button.Padding = new(14, 8, 14, 8);
        button.FontSize = 14;
        button.PreviewMouseLeftButtonDown += (_, e) => { if (e.ClickCount > 1) e.Handled = true; };
        AutomationProperties.SetName(button, "练习 · " + name);
        if (main)
        {
            primary = button;
            AutomationProperties.SetAutomationId(button, "BotHead.Practice.Next");
        }
        return button;
    }

    static T Align<T>(T e, HorizontalAlignment alignment) where T : FrameworkElement
    {
        e.HorizontalAlignment = alignment;
        return e;
    }

    static Border Surface(UIElement item, int width = 427)
    {
        var card = Box(item, 15);
        card.MaxWidth = width;
        card.VerticalAlignment = VerticalAlignment.Center;
        card.CornerRadius = new(11);
        return card;
    }

    // The dashboard already has these counts. Don't poll, reset the exercise,
    // or move keyboard focus when a computer comes online during practice.
    internal void UpdateConnections(int paired, int online)
    {
        var state = paired == 0 ? Connection.None : online > 0 ? Connection.Online : Connection.Offline;
        if (state == connection)
            return;
        connection = state;
        if (Current != Stage.Done)
            return;
        var (_, body, hint) = Completion();
        explain.Text = body;
        cue.Text = hint;
        if (primary != null)
            AutomationProperties.SetHelpText(primary, hint);
    }

    (string title, string body, string hint) Completion() => connection switch
    {
        Connection.None => ("练习完成", "接下来，把两台电脑连到同一局域网，分别打开 BotHead。", "回到工作室，在两边点「添加电脑」。"),
        Connection.Offline => ("练习完成", "已配对的电脑都离线了。在另一台电脑上打开 BotHead，确认两台电脑连到同一局域网。", "回到工作室查看是否已自动重连。"),
        _ => ("练习完成", "已有电脑在线。可以先用一句话查查哪台有空，不会派出任务。", "点工作室左下角「派活」复制例句。")
    };

    void Render(Stage next)
    {
        Current = next;
        revision++;
        primary = safeFocus = null;
        int index = next switch
        {
            Stage.Ask => 0, Stage.Watch => 1, Stage.Pin or Stage.Review or Stage.Enlarged => 2, _ => 3
        };
        for (int i = 0; i < steps.Count; i++)
        {
            bool here = i == index;
            bool done = i < index || next == Stage.Done;
            var (disc, number, label) = captions[i];
            disc.Background = Brush(done ? "SuccessSoft" : here ? "Accent" : "Tile");
            number.Foreground = Brush(done ? "Green" : here ? "OnAccent" : "Sub");
            number.Text = done ? "✓" : (i + 1).ToString();
            label.Foreground = Brush(here ? "Accent" : "Sub");
            steps[i].Background = Brush(here && !done ? "AccentSoft" : "Pane");
            AutomationProperties.SetItemStatus(steps[i], here ? "当前步骤" : "");
        }
        back.Visibility = trail.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        var (heading, body, hint) = next switch
        {
            Stage.Ask => ("在对话里派活", "打开 Codex 或 Antigravity，像平时聊天一样说出电脑名和任务。", "点「模拟派活」试一试。"),
            Stage.Watch => ("边工作，边看进度", "回到工作室，找到书房的电脑。你可以只看一个窗口，也可以看整个桌面。", "点「置顶小屏」，把画面留在手边。"),
            Stage.Pin => ("小屏默认只读", "点画面只会放大。把鼠标移到小屏上，就能看到接管按钮。", "现在点「接管」。"),
            Stage.Enlarged => ("放大后依然只读", "只在本机放大画面，不会移动对方的鼠标。按 Esc 可以回到小屏。", "点「接管整机」继续练习。"),
            Stage.Review => ("接管的是整台电脑", "即使刚才只看一个窗口，接管后也能操作整个桌面。遇到需要中断的工作，会先让你确认。", "确认中断这次模拟工作。"),
            Stage.Control => ("现在由你操作", "橙色边框表示你能操作整台电脑。按 Esc 只交还键鼠，任务仍会暂停。", "按 Esc，或点「交还」。"),
            Stage.Returned => ("回到刚才的窗口", "现在只看画面。任务仍然暂停，点继续后，AI 会回到同一条对话接着做。", "点「继续原线程」。"),
            _ => Completion()
        };
        title.Text = heading;
        explain.Text = body;
        cue.Text = hint;
        scene.Background = Brush(next == Stage.Control ? "CautionSoft" : next == Stage.Done ? "SuccessSoft" : "AccentSoft");
        scene.Child = next switch
        {
            Stage.Ask => Request(),
            Stage.Watch => Watch(),
            Stage.Pin => Miniature(),
            Stage.Enlarged => Large(),
            Stage.Review => Review(),
            Stage.Control => Driving(),
            Stage.Returned => Returned(),
            _ => Finish()
        };
        if (primary != null)
            AutomationProperties.SetHelpText(primary, hint);
    }

    FrameworkElement Request()
    {
        var top = Row(Icon("\uE8BD", 17, "Accent"), Text("对话示例", 14, "Ink", true).Space(8));
        var text = Text("让书房的电脑整理本周销售简报。", 16, "Ink", false, true);
        var box = Box(text, 15, "MutedSoft");
        return Surface(Stack(top, box.Space(0, 16, 0, 15),
            Align(Act("模拟派活", Stage.Watch), HorizontalAlignment.Right)));
    }

    static FrameworkElement Machine(string state, string color = "Green")
    {
        return Row(Icon("\uE7F4", 16), Text("书房", 15, "Ink", true).Space(8), Text(state, 13, color).Space(12));
    }

    FrameworkElement Watch()
    {
        var pin = Act("置顶小屏", Stage.Pin);
        var head = Docked(pin.DockAt(Dock.Right), Machine("工作中"));
        var state = Row(Icon("\uE737", 13), Text("单窗 · 销售简报", 12, "Sub").Space(7));
        return Surface(Stack(head, Rule().Space(0, 10), GuideArt.Report(false, false), Rule(),
            state.Space(0, 8)));
    }

    FrameworkElement Miniature()
    {
        var take = Act("接管", Stage.Review, "Take");
        var image = Act("放大画面", Stage.Enlarged, "Quiet", false);
        image.Padding = new(0);
        image.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        image.Content = GuideArt.Report(false, true);
        image.ToolTip = "单击放大，保持只读";
        var info = Stack(Row(Text("书房", 14, "Ink", true), Text("单窗 · 销售简报", 12, "Sub").Space(9)),
            Row(Text("工作中", 12, "Green", true), Text("整理销售简报", 12, "Sub").Space(6)));
        var mini = Surface(Stack(image, Rule().Space(0, 7, 0, 9), Docked(take.DockAt(Dock.Right), info)), 322);
        mini.Padding = new(12, 8, 12, 11);
        return mini;
    }

    FrameworkElement Large()
    {
        var take = Act("接管整机", Stage.Review, "Take");
        var head = Docked(take.DockAt(Dock.Right), Machine("只读"));
        var restore = Act("回到小屏", Stage.Pin, "Quiet", false);
        return Surface(Stack(head, Rule().Space(0, 8), GuideArt.Report(false, false), Rule(),
            Align(restore, HorizontalAlignment.Left).Space(0, 4)));
    }

    FrameworkElement Review()
    {
        var accept = Act("中断本轮并接管", Stage.Control, "Release");
        var cancel = safeFocus = Act("保持只读", Stage.Pin, "Quiet", false);
        var buttons = Align(Row(cancel, accept.Space(7)), HorizontalAlignment.Right);
        return Surface(Stack(Text("接管会中断当前工作", 19, "Ink", true),
            Box(Stack(Machine("工作中"), Text("整理销售简报", 14, "Sub").Space(0, 7)), 14, "MutedSoft").Space(0, 14, 0, 11),
            Text("按 Esc 交还键鼠，工作不会自动继续。", 13, "Sub", false, true), buttons.Space(0, 17)));
    }

    FrameworkElement Driving()
    {
        var give = Act("交还  Esc", Stage.Returned, "Release");
        var top = Docked(give.DockAt(Dock.Right), Row(Tag("接管中", "Amber", "CautionSoft"), Text("书房", 15, "Ink", true).Space(10)));
        var desktop = new Grid { Height = 141, Background = Brush("Matte"), ClipToBounds = true };
        desktop.Children.Add(Align(Stack(Icon("\uE8B7", 23, "Blue"), Icon("\uE8A5", 22).Space(0, 17)), HorizontalAlignment.Left).Space(15, 23));
        var doc = Box(GuideArt.Report(false, true), 2);
        doc.Margin = new(52, 9, 14, 9);
        desktop.Children.Add(doc);
        var frame = new Border { Child = desktop, BorderBrush = Brush("ControlRing"), BorderThickness = new(2) };
        var both = Act("交还并继续", Stage.Done, "Secondary", false);
        both.Padding = new(11, 6, 11, 6);
        var bottom = Docked(both.DockAt(Dock.Right), Text("销售简报已暂停", 13, "Amber", true));
        return Surface(Stack(top, frame.Space(0, 10, 0, 10), bottom));
    }

    FrameworkElement Returned()
    {
        var top = Docked(Act("继续原线程", Stage.Done).DockAt(Dock.Right), Machine("只读"));
        return Surface(Stack(top, Rule().Space(0, 9), GuideArt.Report(false, false), Rule(),
            Row(Text("键鼠已交还", 13, "Green", true), Text("工作仍暂停", 13, "Amber").Space(14)).Space(0, 9)));
    }

    FrameworkElement Finish()
    {
        int token = revision;
        primary = Btn("返回工作室", () => { if (token == revision) leave(); }, "Positive");
        AutomationProperties.SetAutomationId(primary, "BotHead.Practice.Next");
        var again = Act("再练一次", Stage.Ask, "Quiet", false);
        var buttons = Align(Row(again, primary.Space(10)), HorizontalAlignment.Center);
        return Surface(Stack(Align(Icon("\uE73E", 35, "Green"), HorizontalAlignment.Center),
            Align(Text("已回到原来的对话", 19, "Ink", true), HorizontalAlignment.Center).Space(0, 10),
            Align(Text("模拟任务「整理销售简报」已继续", 13, "Sub"), HorizontalAlignment.Center).Space(0, 5),
            buttons.Space(0, 24)));
    }
}
