using System.Windows;
using System.Windows.Controls;
using BotHead;
using static BotHead.Util;

internal static partial class Tests
{
    static void ProjectPaneChecks(string folder)
    {
        int step = 0;
        var second = Candidate("02", "角色设计", "choice");
        var peers = new[]{Candidate("01","灯光工作站"),second with{State="占用",AgyWindow=false,
            AntigravityInfo=new("请打开客户端","",false,false,["lab"],second.At)},Candidate("03","移动工作站")};
        TargetMatch[] Fake(MatchSpec spec)
        {
            if (step == 2)
                return [];
            var devices = peers.ToArray();
            if (step == 1)
                devices[0] = devices[0] with
                {
                    Reserved = true
                };
            if (step == 3)
                devices[0] = WorkingCandidate(devices[0]);
            return devices.Select((d, i) => TargetMatch.Evaluate(new Friend(d.Id, d.Name, "", new(), ""),
                d, i != 2, spec with
                {
                    Project = "lab"
                }) with
            {
                Confirmed = Now - (i == 2 ? 432000 : 0)
            })
                .OrderByDescending(x => x.Eligible).ToArray();
        }
        var pane = new ProjectReadiness("灯塔关卡", Fake, () => { });
        using var surface = new TestSurface(new Window { Content = pane.Body }, 620, 614);
        bool Show(string label) => Elements(pane.Body).OfType<TextBlock>().Any(e => e.IsVisible && e.Text.Contains(label));
        var tabs = Elements(pane.Body).OfType<Button>().ToArray();
        void Tap(string title)
        {
            tabs.Single(b => b.Content.ToString() == title).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            pane.Body.UpdateLayout();
        }
        surface.Save(folder, "project-ready");
        Check(Show("1 / 3 台") && Show("优先选择") && Show("同一目录") && Show("离线") && Show("上次确认") && tabs.Length == 6,
            "项目预检同时展示自动选机、目录冲突原因和离线时间，无发送按钮");
        Tap("Codex 持续");
        var copy = tabs.Single(b => b.Content.ToString() == "复制查询句");
        var previous = Elements(pane.Body).OfType<TextBlock>().First(t => t.Text == "灯光工作站");
        step = 1;
        pane.Update();
        pane.Body.UpdateLayout();
        Check(copy.ToolTip.ToString()!.Contains("Codex 持续") && Show("暂无匹配") && Show("已留给本机用户") &&
            Elements(pane.Body).Contains(previous), "项目状态轮询保留原控件和已选的持续模式");
        step = 3;
        pane.Update();
        surface.Save(folder, "project-queue");
        Check(Show("0 / 3 台可自动选择") && Show("1 台可指定排队") && Show("条件满足就会开始") &&
            Show("同一目录") && !Show("优先选择"), "区分已在忙的电脑和项目冲突，未将可排队计为空闲");
        step = 0;
        Tap("Antigravity Swarm");
        surface.Content.Width = 430;
        surface.Content.Height = 540;
        surface.Save(folder, "project-swarm");
        Check(Show("Swarm 成员") && Show("应用未打开") && !Show("同一目录") && tabs.All(b => b.ActualWidth <= 401),
            "窄屏切换 Antigravity 显示冷启动条件，单列保留成员核对提示");
        step = 2;
        pane.Update();
        pane.Body.UpdateLayout();
        Check(Show("还没有配对") && !Show("灯光工作站") && ProjectReadiness.Example(new("lab\n其他操作")) == "" &&
            ProjectReadiness.Example(new("灯塔关卡")).EndsWith("先不要派活或启动应用。"),
            "移除配对后清理旧项目状态，复制句只允许安全项目键和只读查询");
    }
}
