using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using static BotHead.Ui;

namespace BotHead;

internal sealed class ViewerPicker
{
    readonly Func<Destination[]> read;
    readonly Func<Destination, Task<ViewTarget[]>> windows;
    readonly Action<Destination, ViewTarget> choose;
    readonly Action close;
    readonly Func<bool> canFocus;
    readonly StackPanel list = Stack();
    readonly TextBlock feedback = Text("", 12, "Sub", false, true);
    readonly Button dismiss;
    readonly Border home;
    internal readonly ContentControl Panel = new();
    Destination[] items = [];
    Destination? selected;
    string? returnTo;
    long token;
    bool disposed;
    internal FrameworkElement First => list.Children.OfType<DockPanel>().SelectMany(r => r.Children.OfType<Button>())
        .OrderBy(b => b.TabIndex).FirstOrDefault(b => b.IsEnabled) ?? dismiss;
    public ViewerPicker(string here, Func<Destination[]> read, Func<Destination, Task<ViewTarget[]>> windows,
        Action<Destination, ViewTarget> choose, Action close, Func<bool>? canFocus = null)
    {
        this.read = read;
        this.windows = windows;
        this.choose = choose;
        this.close = close;
        this.canFocus = canFocus ?? (() => Panel.IsKeyboardFocusWithin);
        dismiss = Btn("关闭", close, "Quiet");
        dismiss.Content = Icon("\uE8BB", 13);
        dismiss.ToolTip = "关闭    Esc";
        dismiss.Padding = new(8, 6, 8, 6);
        AutomationProperties.SetName(dismiss, "关闭电脑选择器");
        var name = Text("正在看    " + here, 13, "Sub");
        name.TextTrimming = TextTrimming.CharacterEllipsis;
        name.ToolTip = here;
        var head = Docked(dismiss.Space(10).DockAt(Dock.Right), Tag("只读", "Green", "AccentSoft").Space(5).DockAt(Dock.Right), Text("切换电脑", 16, "Ink", true));
        var scroll = Scroll(list);
        scroll.MaxHeight = Math.Clamp(SystemParameters.WorkArea.Height - 255, 175, 420);
        home = Box(Stack(head, name.Space(0, 4), Rule().Space(0, 11, 0, 9), scroll, feedback.Space(2, 11)), 14);
        home.Width = Math.Clamp(SystemParameters.WorkArea.Width - 36, 288, 428);
        Panel.Content = home;
        Panel.UseLayoutRounding = true;
        Panel.SnapsToDevicePixels = true;
        AutomationProperties.SetName(Panel, "只读电脑选择器");
        home.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                e.Handled = true;
                close();
                return;
            }
            if (e.Key is not (Key.Up or Key.Down))
                return;
            var buttons = list.Children.OfType<DockPanel>().SelectMany(c => c.Children.OfType<Button>())
                .Where(b => b.IsEnabled).OrderBy(b => b.TabIndex).ToList();
            if (buttons.Count == 0)
                return;
            int i = buttons.FindIndex(b => b.IsKeyboardFocused);
            e.Handled = true;
            var b = buttons[(i + (e.Key == Key.Up ? buttons.Count - 1 : 1)) % buttons.Count];
            b.Focus();
            b.BringIntoView();
        };
        Home();
    }
    void Home(string text = "")
    {
        long seq = ++token;
        bool back = Panel.Content != home;
        selected = null;
        Panel.Content = home;
        feedback.Text = text == "" ? "点电脑看标明的范围，或先选一个窗口。不会转交控制。" : text;
        feedback.Foreground = Brush(text == "" ? "Sub" : "Amber");
        Rows(read());
        if (back)
            Refocus(seq, returnTo);
    }
    void Refocus(long seq, string? previous)
    {
        _ = Panel.Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
        {
            if (disposed || token != seq || Panel.Content != home || !home.IsVisible || !canFocus())
                return;
            var restore = list.Children.OfType<DockPanel>().SelectMany(c => c.Children.OfType<Button>())
                .FirstOrDefault(b => b.IsEnabled && previous != null && previous.Equals(b.Tag));
            var target = restore ?? First;
            Keyboard.Focus(target);
            target.BringIntoView();
        });
    }
    void Rows(Destination[] peers)
    {
        bool focus = Panel.IsKeyboardFocusWithin;
        string? previous = list.Children.OfType<DockPanel>().SelectMany(r => r.Children.OfType<Button>())
            .FirstOrDefault(b => b.IsKeyboardFocused)?.Tag as string;
        list.Children.Clear();
        items = peers;
        if (items.Length == 0)
            list.Children.Add(Text("尚无其他配对电脑", 14, "Sub").Space(4, 12, 0, 10));
        int index = 0;
        foreach (var item in peers)
        {
            var name = Text(item.Name, 14, "Ink", true);
            name.TextTrimming = TextTrimming.CharacterEllipsis;
            var where = Text(item.Ready ? item.Label : "暂不可看", 12, "Sub");
            where.TextTrimming = TextTrimming.CharacterEllipsis;
            var state = Text(item.State, 12, item.Ready ? "Green" : "Amber", true);
            var body = Stack(Docked(state.Space(7).DockAt(Dock.Right), name), where.Space(0, 3));
            if (!item.Ready)
            {
                var note = Box(body, 10, "Tile");
                name.Foreground = Brush("Sub");
                AutomationProperties.SetName(note, item.Name + "    ·    " + item.State);
                list.Children.Add(note.Space(0, 3, 4, 3));
                continue;
            }
            var open = Btn("", () => FireChoice(item, false));
            open.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            open.Content = body;
            open.Padding = new(11, 8, 11, 8);
            open.Tag = "view" + item.Id;
            open.TabIndex = ++index;
            open.ToolTip = item.Name + "    ·    " + item.State + (item.Ready ? "\n" + item.Label + "    ·    " + item.Last!.Quality : "");
            ToolTipService.SetShowOnDisabled(open, true);
            AutomationProperties.SetName(open, item.Name + "    ·    " + item.State + "    ·    " + where.Text);
            var scope = Btn("选单窗", () => FireChoice(item, true), "Secondary");
            scope.Padding = new(10, 8, 10, 8);
            scope.FontSize = 12;
            scope.TabIndex = ++index;
            scope.Tag = "window" + item.Id;
            scope.ToolTip = "查看 " + item.Name + " 的可见窗口，选定后才开始取帧";
            AutomationProperties.SetName(scope, "选择单窗    " + item.Name);
            list.Children.Add(Docked(scope.Space(6).DockAt(Dock.Right), open).Space(0, 3, 4, 3));
        }
        if (focus && selected == null)
            Refocus(token, previous);
    }
    Destination? Find(string id) => read().FirstOrDefault(p => p.Id == id);
    internal void Refresh()
    {
        if (disposed)
            return;
        var next = read();
        if (selected != null)
        {
            if (!selected.Current(next.FirstOrDefault(p => p.Id == selected.Id)))
                Home("对方的状态或连接已变更，请重新选择。");
            return;
        }
        if (!items.SequenceEqual(next))
            Rows(next);
    }
    internal void Dismiss()
    {
        disposed = true;
        token++;
        selected = null;
    }
    async void FireChoice(Destination item, bool single)
    {
        try
        {
            await Open(item, single);
        }
        catch { if (!disposed) Home("无法显示电脑选项，请重新选择。"); }
    }
    internal async Task Open(Destination item, bool pickWindow)
    {
        if (disposed || selected != null)
            return;
        if (!item.Current(Find(item.Id)))
        {
            Home("连接或权限已变化，保持当前画面。");
            return;
        }
        selected = item;
        returnTo = (pickWindow ? "window" : "view") + item.Id;
        var seq = ++token;
        bool Valid() => !disposed && seq == token && item.Current(Find(item.Id));
        void Send(ViewTarget scope)
        {
            if (Valid())
                choose(item, scope);
            else if (!disposed && seq == token)
                Home("对方的状态已变化，保持当前画面。");
        }
        var prior = item.Last!.Scope;
        pickWindow |= item.Last.ChooseFirst;
        if (!pickWindow && prior.Hwnd == 0)
        {
            Send(ViewerRoute.Desk);
            return;
        }
        try
        {
            feedback.Text = "正在核对对方的可见窗口…";
            feedback.Foreground = Brush("Sub");
            async Task<ViewTarget[]> Read()
            {
                if (!Valid())
                    return [];
                var all = await windows(item);
                if (!Valid())
                    return [];
                return all;
            }
            var options = await Read();
            if (!Valid())
            {
                if (!disposed && seq == token)
                    Home("已停止读取。请重新选择电脑。");
                return;
            }
            var restored = ViewerRoute.Recheck(prior, options);
            if (!pickWindow && restored != null)
            {
                Send(restored);
                return;
            }
            void Back()
            {
                Home();
            }
            var picker = new ScopePicker(options, new ViewTarget(-1, -1, ""), Send, Back, Read, 90);
            var back = Btn("‹  电脑", Back, "Quiet");
            back.Padding = new(10, 5, 10, 5);
            var status = Text(PeerNames.ShortName(item.Name, 22), 14, "Ink", true);
            status.TextTrimming = TextTrimming.CharacterEllipsis;
            string title = pickWindow ? "选择后才开始观看。" : "原单窗已变化，请重新选择范围。";
            var header = Box(Stack(Docked(back.Space(0, 0, 6).DockAt(Dock.Left), status),
                Text(title, 12, pickWindow ? "Sub" : "Amber", false, true).Space(8, 3)), 10);
            var sheet = Stack(header.Space(0, 0, 0, 5), picker.Panel);
            Panel.Content = sheet;
            // Wait until the replacement popup subtree has a presentation
            // source. Focusing during Content replacement can give an edit
            // accessible focus without a functioning keyboard caret.
            _ = Panel.Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
            {
                if (canFocus() && Panel.Content == sheet && picker.Search.IsVisible && Valid() &&
                    (!sheet.IsKeyboardFocusWithin || picker.Search.IsKeyboardFocused))
                    Keyboard.Focus(picker.Search);
            });
        }
        catch
        {
            if (!disposed && seq == token)
                Home("无法读取对方窗口。保持当前画面，请检查连接与权限。");
        }
    }
}
