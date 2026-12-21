using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using static BotHead.Ui;

namespace BotHead;

// The registration, native sign-in and actual tool receipt are different
// signals. Do not infer one from the others, or refresh a client on navigation.
internal sealed record WelcomeEntry(string Status, string Tone, string Detail)
{
    internal static WelcomeEntry Read(ClientHealth? health, DialogueEvidence.Entry? call)
    {
        var label = health?.Registration switch
        {
            "current" when call != null && !call.Current => "重连 MCP",
            "current" when call is { Returned: false } => "调用未成功",
            "current" when call != null => "已收到调用",
            "current" => "MCP 已关联",
            "unavailable" => "未检测到入口",
            "missing" => "待连接 MCP",
            "conflict" => "已有同名入口",
            "moved" => "待更新入口",
            "disabled" => "入口已停用",
            _ => "待核对"
        };
        var tone = label switch
        {
            "已收到调用" => "Green",
            "MCP 已关联" => "Blue",
            "待核对" or "未检测到入口" => "Sub",
            _ => "Amber"
        };
        var info = health?.Message ?? "正在核对本机入口";
        if (call != null)
            info += "\n" + Clock(call.At) + "    " + call.Action + (call.Returned ? "已响应" : "未成功") + "    ·    " + call.Hint;
        else if (health?.Registration == "current")
            info += "\n本次启动后还没收到原生对话调用。请在原生对话里用 BotHead 查一次状态。";
        return new(label, tone, info);
    }
}

internal sealed partial class Dashboard
{
    // Put one decision before configuration. The same introduction is useful
    // on a laptop that still has a pairing but no other PC currently online.
    FrameworkElement StartPanel(bool waiting, FrameworkElement main, TextBlock? last = null, TextBlock? offlineNote = null)
    {
        var practice = Btn("练习派活和接管", () => ShowPage(LearnPage), "Secondary").WithIcon("\uE768", "Accent", 14);
        practice.Padding = new(16, 10, 16, 10);
        AutomationProperties.SetAutomationId(practice, "BotHead.Welcome.Practice");
        practice.ToolTip = "本机演示派活、小屏、接管和交还，按 F1 也能打开";
        AutomationProperties.SetHelpText(practice, practice.ToolTip.ToString());
        var title = Text(waiting ? "等这台电脑上线" : "让另一台电脑帮你工作", 27, "Ink", true, true);
        var detail = offlineNote ?? Text("在 Codex 或 Antigravity 里交代任务。\n在这里看进度，需要时接管对方的桌面。", 15, "Sub", false, true);
        var illustration = GuideArt.Devices(waiting);
        var actions = Row(main, practice.Space(10));
        var copy = Stack(title, detail.Space(0, 9), actions.Space(0, 23));
        copy.VerticalAlignment = VerticalAlignment.Center;
        if (last != null)
            copy.Children.Add(last.Space(0, 14));
        var grid = new Grid { MaxWidth = 960 };
        grid.ColumnDefinitions.Add(new() { Width = new(1.17, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });
        grid.Children.Add(copy);
        Grid.SetColumn(illustration, 1);
        grid.Children.Add(illustration.Space(14, 0, 0, 0));
        var outer = new Border { Child = grid };
        outer.SizeChanged += (_, _) =>
        {
            bool small = outer.ActualWidth < 825;
            title.FontSize = small ? 23 : 28;
            detail.FontSize = small ? 14 : 15;
            outer.Padding = waiting ? small ? new(20, 10, 24, 23) : new(42, 25, 42, 36) :
                small ? new(31, 26, 31, 28) : new(52, 45, 52, 48);
            illustration.MaxHeight = small ? 159 : 209;
        };
        return outer;
    }

    FrameworkElement Welcome()
    {
        void Configure(int page)
        {
            ShowPage(2);
            settingsGuide?.Jump(page);
        }
        var pair = Btn("添加电脑", () => Dialogs.Add(this, host), "Positive").WithIcon("\uE710", "OnAccent");
        pair.Padding = new(17, 10, 17, 10);
        var guide = Text("", 13, "Sub", false, true);
        var link = Box(StartPanel(false, pair, guide), 0);
        var code = Text("", 13, "Sub", true);
        var agy = Text("", 13, "Sub", true);
        var project = Text("", 13, "Sub");
        var configure = Btn("配置原生对话", () => Configure(2), "Secondary");
        var folders = Btn("管理项目目录", () => Configure(1));
        foreach (var button in new[] { configure, folders })
            button.VerticalAlignment = VerticalAlignment.Center;
        var separator = new Border { Width = 1, Height = 13, Background = Brush("BorderLine"), VerticalAlignment = VerticalAlignment.Center };
        var appRow = Docked(configure.DockAt(Dock.Right), Stack(Text("从本机对话派活", 16, "Ink", true),
            Row(code, separator.Space(14, 0, 14), agy).Space(0, 6)).Space(0, 0, 12));
        var location = Docked(folders.DockAt(Dock.Right), Stack(Text("让本机执行工作", 16, "Ink", true),
            project.Space(0, 6)).Space(0, 0, 12));
        var setup = Box(Stack(appRow, Rule().Space(0, 15, 0, 15), location), 20);
        setup.Visibility = Visibility.Collapsed;
        var more = Btn("", () => { }, "Quiet");
        more.HorizontalAlignment = HorizontalAlignment.Left;
        more.Padding = new(10, 8, 10, 8);
        void Expand(bool value)
        {
            setup.Visibility = value ? Visibility.Visible : Visibility.Collapsed;
            SetIconText(more, value ? "\uE70E" : "\uE70D", value ? "收起本机设置" : "查看本机设置", "Sub", 12);
            AutomationProperties.SetHelpText(more, "检查本机对话连接和项目目录");
            AutomationProperties.SetAutomationId(more, "BotHead.Welcome.Setup");
        }
        Expand(false);
        more.Click += (_, _) => Expand(setup.Visibility != Visibility.Visible);
        void UpdateClient(TextBlock label, string client, ClientHealth? health)
        {
            var state = WelcomeEntry.Read(health, host.Dialogue.Latest(client));
            string contents = AppName(client) + "    " + state.Status;
            if (label.Text != contents)
            {
                label.Text = contents;
                label.Foreground = Brush(state.Tone);
            }
            if (label.ToolTip as string == state.Detail)
                return;
            label.ToolTip = state.Detail;
            AutomationProperties.SetHelpText(label, state.Detail);
        }
        live.Add(() =>
        {
            var d = localSnapshot ?? host.Status();
            string instruction = host.Network.OutboundOnly || host.Network.Issue != ""
                ? "两边点「添加电脑」，从本机发起连接。"
                : "两边点「添加电脑」，再核对三组验证码。";
            if (guide.Text != instruction)
                guide.Text = instruction;
            UpdateClient(code, "codex", d.ClientsInfo?.Codex);
            UpdateClient(agy, "antigravity", d.ClientsInfo?.Antigravity);
            int linked = host.Store.Read(s => s.Projects.Count);
            int ready = d.Projects.Length;
            string summary = linked == 0 ? "尚未关联项目目录" :
                ready < linked ? $"{linked - ready} 个目录需要核对    ·    {ready} 个可用" :
                ready == 1 && d.Projects.Contains("lab") ? "已准备联调目录 lab，可先用它试一次" :
                $"{ready} 个本机目录可用    ·    派活时使用同一个项目键";
            if (project.Text != summary)
            {
                project.Text = summary;
                project.Foreground = Brush(linked == 0 || ready < linked ? "Amber" : "Sub");
            }
        });
        return Stack(link, more.Space(0, 8), setup.Space(0, 4));
    }
}
