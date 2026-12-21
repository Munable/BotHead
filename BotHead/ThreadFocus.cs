using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using static BotHead.Ui;

namespace BotHead;

// Drill into a native conversation without interpreting an id as free
// text. Keep this filter in memory only, and never infer a thread from an
// anonymous writer, a display title, a job description or a tool argument.
internal sealed record ThreadFocus(string Peer, string Thread)
{
    internal static ThreadFocus? ForCodex(string peer, string id) =>
        peer != "" && Guid.TryParseExact(id, "D", out var guid) && guid != Guid.Empty ? new(peer, guid.ToString("D")) : null;

    internal bool Matches(string peer, string thread, string client = "codex") =>
        Peer == peer && client == "codex" && string.Equals(Thread, thread, StringComparison.OrdinalIgnoreCase);
}

internal sealed partial class Dashboard
{
    ThreadFocus? focusThread;

    FrameworkElement NativeTile(Friend peer, NativeThread item, bool online, bool compact, bool featured = false)
    {
        bool known = ThreadFocus.ForCodex(peer.Id, item.Id) != null;
        string detail = (online ? "" : "上次 · ") + item.State;
        string color = !online || item.State != "工作中" ? "Amber" : "Blue";
        var state = Text(detail, 12, color);
        state.TextTrimming = TextTrimming.CharacterEllipsis;
        var name = Text(featured ? "原生对话  ·  " + item.Project : item.Title, compact ? 13 : 14, "Ink", true);
        name.TextTrimming = TextTrimming.CharacterEllipsis;
        string info = item.Title + "\nCodex  ·  " + item.Project + "  ·  " + item.Model + "  ·  " + NativeAttention.Effort(item) + "\n" + detail;
        if (online && NativeAttention.Tip(item) != "")
            info += "\n" + NativeAttention.Tip(item);
        var label = Text("Codex", 12, "Sub");
        var heading = Docked(label.Space(9).DockAt(Dock.Right), name);
        var content = Stack(heading, state.Space(0, compact ? 0 : 2));
        if (!known)
        {
            var fallback = Box(content, compact ? 4 : 10, "Tile");
            fallback.ToolTip = info;
            return fallback;
        }
        var button = Btn("", () => ShowRecords(peer.Id, item.Id));
        button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        button.Background = Brush("Tile");
        button.Padding = compact ? new(10, 5, 10, 5) : new(11, 9, 11, 9);
        button.Content = Docked(Icon("\uE76C", 11, "Sub").Space(8).DockAt(Dock.Right), content);
        button.ToolTip = info + "\n只查看这台电脑上的原线程记录";
        AutomationProperties.SetName(button, "查看原生线程记录 · " + item.Title + " · " + detail);
        return button;
    }

    internal static bool FirstAttention(Job? next, NativeThread thread) =>
        next?.State is not ("waiting" or "hold" or "paused") && NativeAttention.Waiting(thread);
}
