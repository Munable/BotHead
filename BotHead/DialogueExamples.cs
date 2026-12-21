using System.Windows;
using System.Windows.Controls;
using static BotHead.Ui;

namespace BotHead;

// Copy-only examples. Never send a chat or dispatch a task from the panel.
// A selected test stays on the exact peer and client, even if the inventory changes.
internal sealed class DialogueExamples
{
    internal const string Inspect = "请用 BotHead 只查状态，告诉我哪些电脑在线、哪些能接活。";
    internal const string History = "请用 BotHead 找出我最近派出的三项工作，列出电脑、标题和最近状态。先不取回答，也不追加要求。";
    const string NoPeer = "暂无可使用 lab 的在线电脑。请核对接单权限、联调目录和客户端登录。";
    readonly Studio host;
    readonly TextBlock body = Text("", 13, "Ink", false, true);
    readonly TextBlock help = Text("", 12, "Sub", false, true);
    readonly Button copy;
    readonly Button[] tabs;
    int selected, generation;
    string device = "", client = "";
    public StackPanel Body
    {
        get;
    }
    internal static string Client(Device d)
    {
        if (!d.Allowed.Jobs || d.Reserved || !d.Projects.Contains("lab") || d.Controller != "" || d.State is "维护中" or "核对中")
            return "";
        var hint = d.ProjectHints?.FirstOrDefault(h => h.Key == "lab");
        if (d.Codex.LoggedIn && !Availability.Unknown(d.Codex, d.At) &&
            (d.ProjectHints == null || hint?.Codex is "linked" or "found" or "new") &&
            (d.ProjectHints == null || d.Codex.Models.Any(m => m.Default)))
            return "codex";
        if (d.Agy && d.AntigravityInfo is { Available: true } info && info.Projects.Contains("lab") &&
            !Availability.Unknown(info, d.At) && (d.ProjectHints == null || hint?.AntigravityLinked == true))
            return "antigravity";
        return "";
    }
    Device[] Targets() => host.Remote.Values.Where(d => host.IsFresh(d.Id) && Client(d) != "").OrderBy(d => d.State != "空闲").ThenBy(d => d.Name).ToArray();
    internal static string Dispatch(Device d, bool unique)
    {
        var app = Client(d);
        Require(app != "", "请先选择已获接单授权的联调设备");
        var target = unique && Regex.IsMatch(d.Name, @"^[\p{L}\p{Nd} _.-]{1,36}\z") &&
            !string.Equals(d.Name, "auto", StringComparison.OrdinalIgnoreCase) ? "“" + d.Name + "”" : "编号为 " + d.Id + " 的电脑";
        var via = app == "codex" ? "用 Codex 后台执行" : "用 Antigravity 独占执行";
        return $"请用 BotHead 把这次联调交给{target}，在 lab 项目中{via}。只读核对电脑名和项目目录，不改文件，不操作其他应用。告诉我是否已启动。";
    }
    public DialogueExamples(Studio studio)
    {
        host = studio;
        var heading = Text("在原生对话中试试", 14, "Green", true);
        copy = Btn("复制示例", Copy, "Secondary");
        copy.FontSize = 12;
        copy.Padding = new(9, 4, 9, 4);
        tabs = new[] { Btn("查状态", () => Pick(0), "Quiet"), Btn("派个测试  ▾", Choose, "Quiet"), Btn("找记录", () => Pick(2), "Quiet") };
        foreach (var tab in tabs)
        {
            tab.Padding = new(9, 4, 9, 4);
            tab.FontSize = 13;
        }
        var row = Row(tabs[0], tabs[1].Space(3), tabs[2].Space(3));
        Body = Stack(Docked(copy.DockAt(Dock.Right), heading), row.Space(0, 11), body.Space(0, 9), help.Space(0, 7));
        Pick(0);
    }
    void Pick(int index, Device? peer = null)
    {
        generation++;
        selected = index;
        device = peer?.Id ?? "";
        client = peer == null ? "" : Client(peer);
        copy.Content = "复制示例";
        for (int i = 0; i < tabs.Length; i++)
        {
            tabs[i].Background = Brush(i == index ? "AccentSoft" : "Tile");
            tabs[i].Foreground = Brush(i == index ? "Accent" : "Sub");
        }
        Update();
    }
    void Choose()
    {
        var choices = Targets();
        if (choices.Length == 0)
        {
            Pick(1);
            return;
        }
        if (choices.Length == 1)
        {
            Pick(1, choices[0]);
            return;
        }
        Popup(tabs[1], choices.Select(d => (d.Name + "   ·   " + d.State + "   ·   " + AppName(Client(d)) + "   ·   " + Short(d.Id, 8),
            device == d.Id, (Action)(() => Pick(1, d)))));
    }
    public void Update()
    {
        bool valid = true;
        var text = selected == 0 ? Inspect : History;
        var note = "复制后到已连接的原生对话中发送。";
        if (selected == 1)
        {
            var current = host.Remote.GetValueOrDefault(device);
            if (current == null || !host.IsFresh(device) || client == "" || Client(current) != client)
            {
                valid = false;
                text = device == "" ? NoPeer : "所选电脑或客户端状态已变，请重新选择。";
                note = "可先查状态，或点“派个测试”重新选择。";
            }
            else
            {
                int candidates = host.Store.Read(s => s.Friends.Values.Count(p => p.Name.Equals(current.Name, StringComparison.OrdinalIgnoreCase) ||
                    p.MachineName.Equals(current.Name, StringComparison.OrdinalIgnoreCase)));
                text = Dispatch(current, candidates == 1);
                note = current.State == "空闲" ? "发送后将在所选电脑执行一项真实联调。" : "对方当前" + current.State + "，发送后可能排队。";
            }
        }
        if (body.Text != text)
        {
            ++generation;
            copy.Content = "复制示例";
            body.Text = text;
        }
        copy.IsEnabled = valid;
        body.Foreground = Brush(valid ? "Ink" : "Amber");
        help.Text = note;
    }
    async void Copy()
    {
        try
        {
            string prior = body.Text;
            Update();
            if (!copy.IsEnabled || prior != body.Text)
                return;
            Clipboard.SetText(prior);
            int sequence = ++generation;
            copy.Content = "已复制";
            await Task.Delay(1400);
            if (generation == sequence)
                copy.Content = "复制示例";
        }
        catch (Exception ex) { Report(ex); }
    }
}
