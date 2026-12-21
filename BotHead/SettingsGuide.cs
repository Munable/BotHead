using System.Windows;
using System.Windows.Controls;
using System.Windows.Automation;
using System.Windows.Input;
using static BotHead.Ui;

namespace BotHead;

// Keep the destinations accessible above a long, scrollable project list.
// All sections remain in one tab order as the two columns wrap to one.
internal sealed class SettingsGuide
{
    readonly (string Title, FrameworkElement View)[] stops;
    readonly ScrollViewer scroll;
    readonly StackPanel bar = Row();
    readonly Button[] buttons;
    readonly Action<int> remember;
    int requested, selected = -1;
    public DockPanel Body
    {
        get;
    }
    internal SettingsGuide(FrameworkElement columns, (string, FrameworkElement)[] items, int start, Action<int> remember)
    {
        stops = items;
        this.remember = remember;
        requested = start;
        scroll = Scroll(columns.Space(0, 0, 10));
        AutomationProperties.SetName(scroll, "项目与连接内容");
        buttons = items.Select((_, i) =>
        {
            var b = Btn(stops[i].Title, () => Jump(i), "Quiet");
            b.Padding = new(11, 6, 11, 6);
            b.FontSize = 13;
            AutomationProperties.SetName(b, "定位到" + stops[i].Title);
            bar.Children.Add(b.Space(0, 0, 6));
            return b;
        }).ToArray();
        Select(-1, false);
        bar.Visibility = Visibility.Collapsed;
        Body = Docked(bar.Space(0, 0, 0, 10).DockAt(Dock.Top), scroll);
        scroll.ScrollChanged += (_, e) =>
        {
            if (e.OriginalSource != scroll)
                return;
            bool changed = e.ExtentHeightChange != 0 || e.ViewportHeightChange != 0 || e.ViewportWidthChange != 0;
            if (changed && requested < 0)
                requested = selected;
            Update(!changed && e.VerticalChange != 0);
        };
        Body.SizeChanged += (_, _) => Update();
        columns.SizeChanged += (_, _) => Update();
    }
    public void Jump(int i)
    {
        requested = i;
        Update();
    }
    void Update(bool moved = false)
    {
        if (Body.ActualHeight <= 0 || scroll.ViewportHeight <= 0 || scroll.ExtentHeight <= 0)
            return;
        bool show = scroll.ExtentHeight > Body.ActualHeight + 1;
        if (show != (bar.Visibility == Visibility.Visible))
        {
            bar.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            return;
        }
        // An explicit destination survives responsive reflow. Ordinary
        // scrolling away from it must not snap the reader back.
        double Top(int i) => stops[i].View.TranslatePoint(new Point(), (UIElement)scroll.Content).Y;
        if (requested >= 0)
        {
            int i = requested;
            requested = -1;
            Select(i);
            var value = Math.Clamp(Top(i), 0, scroll.ScrollableHeight);
            if (Math.Abs(value - scroll.VerticalOffset) > 1)
                scroll.ScrollToVerticalOffset(value);
            return;
        }
        if (selected < 0)
            return;
        var near = Math.Clamp(Top(selected), 0, scroll.ScrollableHeight);
        if (moved && Math.Abs(near - scroll.VerticalOffset) > 8)
            Select(-1);
    }
    void Select(int index, bool record = true)
    {
        selected = index;
        if (record)
            remember(index);
        for (int i = 0; i < buttons.Length; i++)
        {
            buttons[i].Background = Brush(i == index ? "AccentSoft" : "Tile");
            buttons[i].Foreground = Brush(i == index ? "Accent" : "Sub");
        }
    }
}

internal sealed record ProjectState(string Label, string Tone, string Help, bool Review)
{
    internal static ProjectState Describe(Project p, Device d)
    {
        if (!d.Projects.Contains(p.Key))
            return new("目录不存在", "Amber", "请核对本机目录与访问权限", true);
        var code = d.Codex;
        string match = code.LoggedIn && !Availability.Unknown(code, d.At)
            ? d.ProjectHints?.FirstOrDefault(h => h.Key == p.Key)?.Codex ?? "unknown" : "unknown";
        var label = match switch
        {
            "linked" => "Codex 匹配",
            "found" => "Codex 可关联",
            "choice" => "请选择 Codex 项目",
            "changed" => "Codex 关联有变化",
            "new" => "首次派活时核对",
            _ => p.CodexProject != "" ? "Codex 待核对" : ""
        };
        bool review = match is "changed" or "choice" || match == "unknown" && p.CodexProject != "";
        string help = ProjectHint.Describe(match);
        if (p.CodexProject != "")
            help += "\n关联编号  " + p.CodexProject + "\n桌面侧栏单独管理，可从「核对 Codex」打开目录";
        return new(label, review ? "Amber" : match == "linked" ? "Green" : "Sub", help, review);
    }
}

internal sealed class ProjectIndex
{
    readonly List<(Project Project, FrameworkElement Body, Border Badge)> rows = [];
    readonly TextBlock tally = Text("", 12, "Sub");
    readonly TextBlock empty = Text("", 13, "Sub", false, true);
    readonly Button review, clear;
    readonly TextBlock hint = Text("搜索项目键或目录  ·  Ctrl+F", 13, "Sub");
    readonly Action<string, bool> remember;
    readonly StackPanel slot = Stack();
    readonly bool many;
    Device current;
    bool check;
    public TextBox Search { get; } = new() { Padding = new(10, 6, 32, 6), MaxLength = 230, FontSize = 13 };
    public StackPanel Body { get; } = Stack();
    public ProjectIndex(int count, Device initial, string query, bool reviewOnly, Action<string, bool> remember)
    {
        current = initial;
        this.remember = remember;
        many = count >= 3;
        check = many && reviewOnly;
        Search.Text = many ? query : "";
        AutomationProperties.SetName(Search, "搜索项目键或本机目录");
        clear = Btn("", () => { Search.Clear(); Search.Focus(); }, "Quiet");
        clear.Content = Icon("\uE711", 12, "Sub");
        clear.ToolTip = "清空搜索    Esc";
        clear.Padding = new(6);
        clear.HorizontalAlignment = HorizontalAlignment.Right;
        AutomationProperties.SetName(clear, "清空项目搜索");
        var box = new Grid();
        hint.IsHitTestVisible = false;
        box.Children.Add(Search);
        box.Children.Add(hint.Space(11));
        box.Children.Add(clear.Space(0, 0, 3));
        review = Btn("只看待核对", () => { check = !check; Change(); }, "Quiet");
        review.ToolTip = "仅显示本机目录缺失、原生关联有变化或尚需核对的项目";
        review.Padding = new(9, 6, 9, 6);
        review.FontSize = 13;
        if (many)
        {
            Body.Children.Add(Docked(review.Space(10).DockAt(Dock.Right), tally.Space(12).DockAt(Dock.Right), box).Space(0, 13));
            Body.Children.Add(empty.Space(0, 12));
        }
        Body.Children.Add(slot);
        Search.TextChanged += (_, _) => Change();
        Search.KeyDown += (_, e) => { if (e.Key == Key.Escape) { Search.Clear(); e.Handled = true; } };
    }
    public void Add(Project project, FrameworkElement row, Border badge)
    {
        rows.Add((project, row, badge));
        slot.Children.Add(row);
    }
    void Change()
    {
        remember(Search.Text, check);
        Update(current);
    }
    public void Update(Device d)
    {
        current = d;
        string[] words = Search.Text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        int seen = 0, need = 0, matched = 0;
        foreach (var (p, row, badge) in rows)
        {
            var state = ProjectState.Describe(p, d);
            var label = (TextBlock)badge.Child;
            if (label.Text != state.Label)
            {
                label.Text = state.Label;
                label.Foreground = Brush(state.Tone);
                badge.Background = Brush(state.Tone == "Green" ? "AccentSoft" : state.Review ? "CautionSoft" : "Tile");
            }
            badge.ToolTip = state.Help;
            badge.Visibility = state.Label == "" ? Visibility.Collapsed : Visibility.Visible;
            if (!words.All(t => p.Key.Contains(t, StringComparison.OrdinalIgnoreCase) || p.Root.Contains(t, StringComparison.OrdinalIgnoreCase)))
            {
                row.Visibility = Visibility.Collapsed;
                continue;
            }
            matched++;
            if (state.Review)
                need++;
            bool show = !check || state.Review;
            row.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            if (show)
                seen++;
        }
        if (!many)
            return;
        hint.Visibility = Search.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        clear.Visibility = Search.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        tally.Text = seen + " / " + rows.Count + " 项";
        empty.Visibility = seen == 0 ? Visibility.Visible : Visibility.Collapsed;
        empty.Text = check ? "当前筛选下没有待核对的项目。" : "未找到匹配的项目，请核对项目键或本机目录。";
        review.Content = (check ? "查看全部" : "只看待核对") + "  " + (check ? matched : need);
        review.Foreground = Brush(check ? "Green" : need > 0 ? "Amber" : "Sub");
        review.Background = Brush(check ? "AccentSoft" : "Tile");
    }
}
