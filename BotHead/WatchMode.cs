using System.Windows;
using System.Windows.Controls;
using System.Windows.Automation;
using System.Windows.Input;
using static BotHead.Ui;
namespace BotHead;

// Select complete phrases in narrower layouts. Keep the full description for
// hover and accessibility without remeasuring it on every status heartbeat.
internal sealed class HeaderHint
{
    readonly TextBlock label;
    (string Full, string Short, string Brief) choices = ("", "", "");
    internal HeaderHint(TextBlock target)
    {
        label = target;
        label.SizeChanged += (_, _) => Fit();
    }
    internal void Set(string full, string? compact = null, string? brief = null)
    {
        var next = (full, compact ?? full, brief ?? compact ?? full);
        if (next == choices)
            return;
        choices = next;
        label.ToolTip = full;
        AutomationProperties.SetName(label, full);
        Fit();
    }
    void Fit()
    {
        double width = label.ActualWidth - 2;
        string value = width <= 0 || choices.Short == choices.Full || FittedName.Width(label, choices.Full) <= width ? choices.Full :
            FittedName.Width(label, choices.Short) <= width ? choices.Short : choices.Brief;
        if (label.Text != value)
            label.Text = value;
    }
}

// A change of layout must not create a second subscription, forget a
// window selection or unpause an intentionally hidden screen.
internal readonly record struct WatchLayout(int Columns, double TileWidth, double ImageHeight)
{
    // Spread the same number of rows across equally wide columns. Avoid
    // a lone fourth device below a row of three when two by two will fit.
    internal static WatchLayout Status(double width, int count)
    {
        int max = Math.Clamp((int)(width / 326), 2, Math.Max(2, count));
        int rows = Math.Max(1, (count + max - 1) / max);
        int cols = Math.Max(1, (count + rows - 1) / rows);
        return new(cols, Math.Max(287, Math.Floor(width / cols) - 13), 0);
    }
    internal static WatchLayout Fit(double width, double height, int count, bool focus)
    {
        count = Math.Max(count, 1);
        width = Math.Max(0, width);
        if (count == 1)
            return new(1, width, focus ? Math.Max(175, height - 204) : 610);
        int normal = Math.Clamp((int)(width / 335), 2, count);
        int max = Math.Clamp((int)(width / 308), 2, count);
        double Cell(int n) => Math.Max(287, Math.Floor(width / n) - 13);
        if (!focus)
        {
            int idealRows = (count + normal - 1) / normal;
            // Keep four computers in two balanced rows rather than 3+1.
            // Reserve space for every caption so controls cannot shift.
            int balanced = count == 4 ? 2 : (count + idealRows - 1) / idealRows;
            int rows = (count + balanced - 1) / balanced;
            bool small = height < 635;
            double room = Math.Floor((height - (small ? 114 : 155)) / rows) - (small ? 84 : 118);
            double ideal = (Cell(balanced) - 26) * 9 / 16;
            return new(balanced, Cell(balanced), rows > 1 && room >= (small ? 108 : 130) ? Math.Min(ideal, room) : Math.Clamp(ideal, 130, 524));
        }
        int cols = max;
        double best = 0;
        double Free(int n) => Math.Floor((height - 68) / Math.Ceiling(count / (double)n)) - 144;
        for (int i = 2; i <= max; i++)
        {
            // Maximize the usable height of a 16:9 image. If all rows
            // cannot fit, keep the controls usable and allow scrolling.
            double h = Math.Min(Free(i), (Cell(i) - 26) * 9 / 16);
            if (h >= 132 && h > best)
            {
                best = h;
                cols = i;
            }
        }
        return new(cols, Cell(cols), best > 0 ? best : Math.Max(150, Math.Min(360, (Cell(cols) - 26) * 9 / 16)));
    }
}

internal sealed partial class Dashboard
{
    internal bool WatchMode
    {
        get; private set;
    }
    readonly List<Action> arrangeScreens = [];
    readonly TextBlock watchName = Text("", 14, "Ink", true);
    readonly TextBlock watchState = Text("", 13, "Sub");
    Button watchButton = null!, returnButton = null!, quickShare = null!, quickReserve = null!;
    Button previewButton = null!, watchPreview = null!;
    Action? chrome;
    Button PreviewButton()
    {
        var b = Btn("", () =>
        {
            try { host.Previews.Pause(!host.Previews.Paused); }
            finally { Refresh(); }
        }, "Quiet");
        b.Padding = new(10, 7, 10, 7);
        AutomationProperties.SetAcceleratorKey(b, "Ctrl+Shift+H");
        SetPreviewButton(b);
        return b;
    }
    void SetPreviewButton(Button b)
    {
        var views = host.Previews;
        if (AutomationProperties.GetName(b) == views.ActionLabel)
            return;
        string title = views.Paused ? "恢复预览" : "暂停预览";
        var hint = views.Paused ?
            "恢复总览、小屏和大图的只读画面。单独设置的“只看状态”保持不变。" :
            "清除总览、小屏和大图的画面，停止取帧并交还键鼠。不会中断任务或关闭对外共享。";
        SetIconText(b, views.Paused ? "\uE768" : "\uE769", title, views.Paused ? "Green" : "Sub", 13);
        AutomationProperties.SetName(b, views.ActionLabel);
        AutomationProperties.SetHelpText(b, hint);
        b.ToolTip = views.ActionLabel + "    Ctrl+Shift+H\n" + hint;
        b.Style = (Style)FindResource(views.Paused ? "Secondary" : "Quiet");
    }
    void ToggleReserve()
    {
        host.SetReserved(!host.Store.Read(s => s.Reserved));
        Refresh();
    }
    void ToggleSharing()
    {
        host.PauseSharing(!host.Store.Read(s => s.SharingPaused));
        Refresh();
    }
    FrameworkElement WatchBar()
    {
        var back = returnButton = Btn("返回总览", () => SetWatch(false), "Secondary").WithIcon("\uE72B", "Green", 14);
        back.ToolTip = "返回设备和任务    Esc 或 Ctrl+M";
        var hold = quickReserve = Btn("留给自己", ToggleReserve);
        var pause = quickShare = Btn("暂停本机共享", ToggleSharing, "Quiet");
        foreach (var b in new[] { back, hold, pause })
        {
            b.Padding = new(12, 7, 12, 7);
            b.FontSize = 13;
        }
        watchWork = WorkButton();
        watchPinButton = PinButton();
        watchPreview = PreviewButton();
        var local = Row(watchPreview.Space(0, 0, 8), watchPinButton, watchWork, hold.Space(6), pause.Space(6));
        var name = Docked(watchName.Space(20, 0, 14).DockAt(Dock.Left), watchState.Space(0, 0, 8));
        bool compact = false;
        root.SizeChanged += (_, _) =>
        {
            bool small = root.ActualWidth < 958;
            if (compact == small)
                return;
            compact = small;
            SetIconText(back, "\uE72B", small ? "总览" : "返回总览", "Green", 14);
            AutomationProperties.SetName(back, "返回总览");
            watchName.Margin = small ? new(10, 0, 10, 0) : new(20, 0, 14, 0);
            back.Padding = hold.Padding = pause.Padding = small ? new(7, 7, 7, 7) : new(12, 7, 12, 7);
            watchPreview.Padding = small ? new(6, 7, 6, 7) : new(10, 7, 10, 7);
            watchPreview.Margin = new(0, 0, small ? 3 : 8, 0);
        };
        return Docked(back.DockAt(Dock.Left), local.DockAt(Dock.Right), name);
    }
    internal void SetWatch(bool enabled)
    {
        if (enabled == WatchMode || enabled && (page != 0 || feeds.Count == 0))
            return;
        HideWork();
        WatchMode = enabled;
        foreach (var f in feeds)
            f.RevealBadge();
        chrome?.Invoke();
        foreach (var f in arrangeScreens)
            f();
        Refresh();
        if (IsActive && IsVisible)
            (enabled ? returnButton : watchButton).Focus();
    }
    bool WatchKeys(KeyEventArgs e)
    {
        if (page != 0 || e.IsRepeat || feeds.Count == 0)
            return false;
        if (e.Key == Key.M && Keyboard.Modifiers == ModifierKeys.Control)
        {
            SetWatch(!WatchMode);
            return true;
        }
        if (e.Key == Key.Escape && Keyboard.Modifiers == ModifierKeys.None && WatchMode)
        {
            SetWatch(false);
            return true;
        }
        return false;
    }
    void UpdateWatch(Device here, int count, int total, ShareAudience audience)
    {
        watchButton.Visibility = page == 0 && (count > 0 || host.Previews.Paused) ? Visibility.Visible : Visibility.Collapsed;
        previewButton.Visibility = page != LearnPage && (page == 0 && count > 0 || PinCount > 0 || host.Previews.Paused) ?
            Visibility.Visible : Visibility.Collapsed;
        SetPreviewButton(previewButton);
        SetPreviewButton(watchPreview);
        if (!WatchMode)
            return;
        if (total == 0 || page != 0)
        {
            WatchMode = false;
            chrome?.Invoke();
            return;
        }
        watchName.Text = $"{count} / {total} 台在线";
        string watcher = audience.Labels;
        if (host.Control.Busy)
            watchHint.Set("本机由 " + host.Control.Owner + " 接管", "本机正被接管");
        else if (here.SharingPaused)
            watchHint.Set("本机已停止共享画面", "本机已暂停共享");
        else if (watcher != "")
            watchHint.Set("近 4 秒查看本机    " + watcher, "近 4 秒已共享画面");
        else if (!host.Previews.Allowed)
            watchHint.Set(host.Previews.Message + "    ·    仍可查看工作", host.Previews.Message, "预览已停");
        else if (here.Reserved)
            watchHint.Set("本机已留给自己");
        else
            watchHint.Set("仅观看    ·    单击放大，按 Esc 返回", "仅观看  ·  单击放大  ·  Esc 返回", "仅观看  ·  单击放大");
        watchState.Foreground = Brush(host.Control.Busy || here.SharingPaused || watcher != "" ? "Amber" : "Sub");
        quickReserve.Content = here.Reserved ? "本机恢复接单" : "本机自用";
        quickReserve.ToolTip = reserve.ToolTip;
        quickReserve.Foreground = reserve.Foreground;
        quickShare.Content = here.SharingPaused ? "恢复本机共享" : "暂停本机共享";
        quickShare.ToolTip = sharing.ToolTip;
        quickShare.Foreground = sharing.Foreground;
    }
    static string WatchLine(Device? d, bool online, string fallback, string stamp)
    {
        if (!online || d == null)
            return fallback;
        if (d.Controller != "")
            return d.Controller + " 正在接管";
        var activity = Activity.Read(d);
        var job = d.Jobs.FirstOrDefault(j => j.Busy);
        var urgent = d.Codex.External.FirstOrDefault(NativeAttention.Waiting);
        if (urgent != null && FirstAttention(job, urgent))
            return urgent.State + "    ·    " + urgent.Title;
        var name = job?.Request.Title ?? d.Codex.External.FirstOrDefault()?.Title ??
            d.Jobs.FirstOrDefault(j => j.State == "queued")?.Request.Title;
        if (activity.Occupied == 0 && activity.Queued == 0)
            return fallback;
        var text = activity.Occupied > 0 ? activity.Threads : "";
        if (activity.Queued > 0)
            text += (text == "" ? "" : "    ·    ") + "排队 " + activity.Queued;
        return stamp != "" ? text + "    ·    " + stamp : text + (string.IsNullOrWhiteSpace(name) ? "" : "     " + name);
    }
    // Use only spare space below the images, so a busy machine can never
    // push its neighbor or the watch controls out of the visible area.
    internal static int ExtraRows(double width, double height, int count)
    {
        if (count < 2)
            return 0;
        var fit = WatchLayout.Fit(width, height, count, true);
        int rows = (int)Math.Ceiling(count / (double)fit.Columns);
        double room = (height - 62) / rows - fit.ImageHeight - 142;
        return Math.Clamp((int)(room / 61), 0, 2);
    }
    void WatchRows(StackPanel box, Friend peer, Device? d, bool online, int slots, List<Action> clocks)
    {
        box.Children.Clear();
        if (!online || d == null || slots <= 0)
            return;
        // Give a person the reasons that require attention first. Include
        // queued work on the same thread even if its parent is still active.
        var ordered = d.Jobs.Where(j => !j.Terminal && !Activity.Listed(j, d.Codex.External)).OrderBy(j => j.State switch
        {
            "waiting" or "hold" or "paused" => 0,
            "running" => 1,
            "queued" => 2,
            _ => 1
        }).ThenBy(j => j.Created).ToList();
        var first = ordered.FirstOrDefault();
        var urgent = d.Codex.External.Where(NativeAttention.Waiting).ToArray();
        void ShowNative(NativeThread native)
        {
            if (box.Children.Count < slots)
                box.Children.Add(NativeTile(peer, native, true, true).Space(0, 7));
        }
        bool putFirst = urgent.Length > 0 && FirstAttention(first, urgent[0]);
        if (putFirst)
            ShowNative(urgent[0]);
        if (first != null && box.Children.Count < slots)
            Add(first);
        foreach (var native in urgent.Skip(putFirst ? 1 : 0))
            ShowNative(native);
        var queued = ordered.FirstOrDefault(j => j.State == "queued" && j != first);
        if (queued != null && box.Children.Count < slots)
            Add(queued);
        foreach (var native in d.Codex.External.Where(n => !NativeAttention.Waiting(n)))
            ShowNative(native);
        foreach (var extra in ordered.Where(j => j != first && j != queued))
        {
            if (box.Children.Count >= slots)
                break;
            Add(extra);
        }
        void Add(Job j)
        {
            var item = Btn("", () => Dialogs.JobInfo(this, host, j, peer));
            var state = Text(WorkHistory.Badge(j, true), 12, Tone(j), true);
            var title = Text(j.Request.Title, 13, "Ink", true);
            var line = Text("", 12, j.State is "waiting" or "hold" or "queued" ? "Amber" : "Sub");
            var heading = Docked(state.Space(8).DockAt(Dock.Right), title);
            var check = AppName(j.Request.Client) + "    ·    ";
            void UpdateLine()
            {
                string detail = j.State == "running" ? WorkHistory.Elapsed(j, true, host.Remote.GetValueOrDefault(peer.Id)?.At ?? 0) : j.Reason;
                line.Text = check + detail;
                line.ToolTip = line.Text;
            }
            UpdateLine();
            if (j.State == "running")
                clocks.Add(UpdateLine);
            item.Content = Stack(heading, line);
            item.Padding = new(10, 5, 10, 5);
            item.Background = Brush(j.Busy ? "AccentSoft" : "Tile");
            item.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            item.ToolTip = j.Request.Title + "\n" + j.Reason + "\n点击查看工作详情";
            AutomationProperties.SetName(item, j.Request.Title + " " + state.Text);
            box.Children.Add(item.Space(0, 7));
        }
    }
}
