using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using static BotHead.Ui;

namespace BotHead;

// A menu is scoped to the authenticated connection on which it was
// opened. The filter runs locally. Selecting an item never focuses it.
internal sealed partial class ScopePicker
{
    readonly Action<ViewTarget> select;
    readonly Action close;
    readonly Func<Task<ViewTarget[]>> reload;
    readonly ViewTarget selected;
    ViewTarget[] choices;
    bool reloading, failed;
    readonly StackPanel rows = Stack();
    readonly TextBlock count = Text("", 12, "Sub");
    readonly TextBlock hint = Text("搜索窗口标题或应用", 13, "Sub");
    readonly Button clear, refresh;
    readonly ScrollViewer scroll;
    internal readonly TextBox Search = new()
    {
        Padding = new(32, 7, 30, 7),
        VerticalContentAlignment = VerticalAlignment.Center,
        MaxLength = 120,
        ToolTip = "按标题或应用筛选，结果唯一时按 Enter 选择"
    };
    internal readonly Border Panel;
    internal static bool Same(ViewTarget one, ViewTarget other) =>
        one.Hwnd == other.Hwnd && one.Process == other.Process;
    internal static ViewTarget[] Filter(IEnumerable<ViewTarget> items, string query)
    {
        var parts = query.Trim().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        return items.Where(w => w.Hwnd != 0 && w.Process > 0 && !string.IsNullOrWhiteSpace(w.Title))
            .Where(w => parts.All(s => w.Title.Contains(s, StringComparison.OrdinalIgnoreCase) ||
                (w.App ?? "").Contains(s, StringComparison.OrdinalIgnoreCase)))
            .DistinctBy(w => (w.Hwnd, w.Process)).Take(100).ToArray();
    }
    internal ScopePicker(ViewTarget[] list, ViewTarget current, Action<ViewTarget> choose, Action cancel,
        Func<Task<ViewTarget[]>> update, int extraHeight = 0, string? firstPeer = null)
    {
        reserved = extraHeight;
        choices = Filter(list, "");
        selected = current;
        select = choose;
        close = cancel;
        reload = update;
        var dismiss = Btn("关闭", close, "Quiet");
        dismiss.Content = Icon("\uE8BB", 13);
        dismiss.Padding = new(8, 6, 8, 6);
        dismiss.ToolTip = "关闭    Esc";
        AutomationProperties.SetName(dismiss, "关闭窗口选择器");
        refresh = AsyncBtn("刷新列表", Reload, "Quiet").WithIcon("\uE72C", "Green", 13);
        refresh.Padding = new(7, 4, 7, 4);
        refresh.ToolTip = "重新读取可见窗口    F5";
        var heading = Text(firstPeer == null ? "观看范围" : firstPeer, 16, "Ink", true);
        heading.TextTrimming = TextTrimming.CharacterEllipsis;
        heading.ToolTip = firstPeer;
        var title = Docked(dismiss.DockAt(Dock.Right), refresh.Space(0, 0, 6).DockAt(Dock.Right), heading);
        var desktop = Choice(new(0, 0, "整个桌面"), "包含全部显示器", true);
        AutomationProperties.SetName(Search, "搜索窗口标题或应用");
        var box = new Grid();
        box.Children.Add(Search);
        var glass = Icon("\uE721", 14, "Sub");
        glass.HorizontalAlignment = HorizontalAlignment.Left;
        glass.IsHitTestVisible = false;
        box.Children.Add(glass.Space(9));
        hint.IsHitTestVisible = false;
        box.Children.Add(hint.Space(34));
        clear = Btn("清空", ClearFilter, "Quiet");
        clear.Content = Icon("\uE711", 11);
        clear.Padding = new(5);
        clear.HorizontalAlignment = HorizontalAlignment.Right;
        AutomationProperties.SetName(clear, "清空筛选");
        box.Children.Add(clear.Space(0, 0, 5));
        scroll = Scroll(rows);
        var layout = Stack(title.Space(3, 0, 0, 9), desktop, Rule().Space(2, 12, 2, 12), box, filters.Space(0, 7),
            count.Space(3, 10, 2, 3), scroll, Text(firstPeer == null ? "只切换观看范围，对方的窗口保持原位。" : "选择后才开始观看。不会切换对方的窗口。", 12, "Sub").Space(3, 10, 0, 2));
        Panel = Box(layout, 13);
        Panel.Width = Math.Clamp(SystemParameters.WorkArea.Width - 36, 284, 416);
        Panel.UseLayoutRounding = true;
        Panel.SnapsToDevicePixels = true;
        AutomationProperties.SetName(Panel, "观看范围选择器");
        Search.TextChanged += (_, _) => Render();
        Panel.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                if (Search.Text != "" || program != "")
                    ClearFilter();
                else
                    close();
                e.Handled = true;
            }
            if (e.Key == Key.F5 && refresh.IsEnabled)
            {
                refresh.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                e.Handled = true;
            }
        };
        Search.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Down && rows.Children.OfType<Button>().FirstOrDefault() is Button first)
            {
                first.Focus();
                e.Handled = true;
            }
            if (e.Key != Key.Enter || Search.Text.Trim() == "" && program == "")
                return;
            var matches = Matches();
            if (matches.Length == 1)
                select(matches[0]);
            e.Handled = true;
        };
        Render();
    }
    internal async Task Reload()
    {
        if (reloading)
            return;
        reloading = true;
        failed = false;
        choices = [];
        Render();
        try
        {
            choices = Filter(await reload(), "");
            reloading = false;
            Render();
        }
        catch
        {
            reloading = false;
            failed = true;
            choices = [];
            Render();
        }
    }
    void Render()
    {
        generation++;
        Buttons();
        string query = Search.Text;
        clear.Visibility = query.Length > 0 || program != "" ? Visibility.Visible : Visibility.Collapsed;
        hint.Text = program == "" ? "搜索窗口标题或应用" : "在当前应用中搜索窗口";
        hint.Visibility = query.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        var found = Matches();
        count.Foreground = Brush("Sub");
        count.Text = query.Trim() == "" && program == "" ? $"可见窗口   {choices.Length}" : $"匹配窗口   {found.Length} / {choices.Length}";
        rows.Children.Clear();
        scroll.ScrollToTop();
        if (reloading)
        {
            count.Text = "正在核对可见窗口…";
            return;
        }
        if (failed)
        {
            count.Foreground = Brush("Amber");
            count.Text = "未能读取窗口，请核对观看权限和连接后刷新。";
            return;
        }
        var duplicates = choices.GroupBy(w => w.Title).Where(g => g.Count() > 1).Select(g => g.Key).ToHashSet();
        foreach (var w in found)
        {
            string app = w.App is null or "" ? "应用窗口" : w.App;
            if (duplicates.Contains(w.Title))
                app += "    ·    同名窗口 " + (Array.FindIndex(choices.Where(x => x.Title == w.Title).ToArray(), x => Same(w, x)) + 1);
            rows.Children.Add(Choice(w, app, false).Space(0, 3, 3));
        }
        if (found.Length == 0)
            rows.Children.Add(Text(choices.Length == 0 ? "没有可观看的窗口。最小化和隐藏的窗口不会列出。" :
                program == "" ? "没有匹配的窗口。换个关键词，或刷新列表。" : "没有匹配的窗口。可清空筛选或刷新列表。", 13, "Sub", false, true).Space(4, 10, 4, 10));
    }
    Button Choice(ViewTarget scope, string detail, bool desktop)
    {
        var active = Same(selected, scope);
        int seen = generation;
        var b = Btn("", () => { if (desktop || seen == generation && !reloading && !failed) select(scope); });
        var title = Text(scope.Title, 14, "Ink", true);
        title.TextTrimming = TextTrimming.CharacterEllipsis;
        var mark = Text(active ? "已选" : scope.Foreground ? "前台" : "", 12, active ? "Green" : "Blue", true);
        var top = Docked(mark.Space(8).DockAt(Dock.Right), title);
        var icon = Icon(desktop ? "\uE7F8" : "\uE737", 17, active ? "Green" : "Sub");
        b.Content = Docked(icon.Space(0, 0, 11).DockAt(Dock.Left), Stack(top, Text(detail, 12, "Sub").Space(0, 1)));
        b.Padding = new(11, 7, 11, 7);
        b.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        b.ToolTip = scope.Title + "\n" + detail;
        b.Background = Brush(active ? "AccentSoft" : "Tile");
        AutomationProperties.SetName(b, scope.Title + " · " + detail + (active ? " · 已选" : ""));
        return b;
    }
}
