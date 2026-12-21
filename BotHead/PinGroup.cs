using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using static BotHead.Ui;

namespace BotHead;

internal static class PinLayout
{
    // Fit one column at the screen edge before using extra columns. Respect
    // taskbar insets and monitors to the left or above the primary screen.
    internal static Rect[] Pack(Rect area, int count, bool left)
    {
        const int edge = 10, gap = 8;
        if (area.IsEmpty || count <= 0 || count > 256)
            return [];
        double width = area.Width - 2 * edge, height = area.Height - 2 * edge;
        int maxRows = (int)((height + gap) / (Mini.CompactMin.Height + gap));
        if (maxRows < 1)
            return [];
        int cols = (count + maxRows - 1) / maxRows;
        int rows = (count + cols - 1) / cols;
        double room = Math.Floor((height - (rows - 1) * gap) / rows);
        double across = Math.Floor((width - (cols - 1) * gap) / cols);
        if (across < Mini.CompactMin.Width || room < Mini.CompactMin.Height)
            return [];
        double w = Math.Min(across, Math.Clamp(Math.Floor((room - Mini.CompactBars) * 16 / 9 + 2), Mini.CompactMin.Width, 352));
        double h = Math.Min(room, Math.Max(Mini.CompactMin.Height, Math.Ceiling((w - 2) * 9 / 16 + Mini.CompactBars)));
        Rect Cell(int i) => new(left ? area.Left + edge + i / rows * (w + gap) :
            area.Right - edge - w - i / rows * (w + gap), area.Bottom - edge - h - i % rows * (h + gap), w, h);
        return Enumerable.Range(0, count).Select(Cell).ToArray();
    }
}

internal sealed partial class Dashboard
{
    Button pinButton = null!, watchPinButton = null!;
    // Pin changes are local UI actions. Synchronize the buttons in the same
    // dispatcher turn, without re-reading the job list or reloading a feed.
    readonly List<Action> pinIndicators = [];
    internal int PinCount => miniatures.Count;
    internal bool PinsHidden => PinCount > 0 && miniatures.Values.All(m => m.Shelved);
    internal string PinAction => PinsHidden ? "恢复置顶小屏" : "暂时隐藏小屏";
    internal void TogglePins()
    {
        bool hide = !PinsHidden;
        foreach (var m in miniatures.Values.ToArray())
            m.SetShelved(hide);
        UpdatePins();
    }
    internal void GatherPins(bool left, bool primary = false)
    {
        var pins = miniatures.Values.ToArray();
        if (pins.Length == 0)
            return;
        var area = primary || !IsVisible || WindowState == WindowState.Minimized ? SystemParameters.WorkArea : DetailPlacement.WorkArea(this);
        var bounds = PinLayout.Pack(area, pins.Length, left);
        if (bounds.Length != pins.Length)
        {
            MessageBox.Show("这块屏幕放不下所有小屏。请先关闭不需要的小屏，再重新排列。", "BotHead · 小屏排列");
            return;
        }
        for (int i = 0; i < pins.Length; i++)
            pins[i].DockCompact(bounds[i]);
        UpdatePins();
    }
    internal void ClosePins()
    {
        foreach (var m in miniatures.Values.ToArray())
            m.Close();
        UpdatePins();
    }
    Button PinButton()
    {
        Button button = null!;
        button = Btn("", () => Popup(button,
        [
            (PinAction+"    Ctrl+H",false,TogglePins),
            (PinsHidden ? "收起工作室" : "收起工作室，保留小屏",false,Hide),
            ("精简显示到当前屏幕右侧",false,()=>GatherPins(false)),
            ("精简显示到当前屏幕左侧",false,()=>GatherPins(true)),
            ("关闭全部置顶小屏",false,ClosePins)
        ]), "Quiet");
        button.FontSize = 13;
        button.Padding = new(9, 6, 9, 6);
        button.Visibility = Visibility.Collapsed;
        return button;
    }
    void UpdatePins()
    {
        foreach (var paint in pinIndicators)
            paint();
        foreach (var button in new[] { pinButton, watchPinButton })
        {
            button.Visibility = PinCount == 0 || page == LearnPage ? Visibility.Collapsed : Visibility.Visible;
            if (PinCount == 0)
                continue;
            string label = "小屏 " + PinCount + (PinsHidden ? " 已隐藏" : "") + "  ▾";
            if (button.Content as string != label)
                button.Content = label;
            button.Foreground = Brush(PinsHidden ? "Amber" : "Green");
            button.ToolTip = PinAction + "    Ctrl+H\n可将全部置顶小屏排列到本屏左右两侧。";
            AutomationProperties.SetName(button, "管理置顶小屏 " + PinCount + (PinsHidden ? "，已隐藏" : ""));
        }
    }
    internal void AttachPin(string key, Mini m)
    {
        miniatures.Add(key, m);
        m.Closed += (_, _) => { miniatures.Remove(key); UpdatePins(); };
        UpdatePins();
    }
    internal void Pin(Friend peer, MonitorFeed feed)
    {
        var key = peer.Id;
        if (miniatures.TryGetValue(key, out var current))
        {
            if (current.Shelved)
            {
                current.SetShelved(false);
                UpdatePins();
            }
            else
                current.Close();
            return;
        }
        Require(feed.Active && feed.CanWatch, "正在核对观看权限");
        Require(!feed.NeedsWindow, "请先重新选择观看范围");
        var m = new Mini(host, peer, feed.Target, feed.Pace);
        m.ShowRecords = thread => RevealRecords(peer.Id, thread);
        var area = IsVisible ? DetailPlacement.WorkArea(this) : SystemParameters.WorkArea;
        var at = Mini.Place(area, new Size(m.Width, m.Height),
            miniatures.Values.Select(v => new Rect(v.Left, v.Top, v.Width, v.Height)));
        m.Top = at.Y;
        m.Left = at.X;
        try
        {
            AttachPin(key, m);
            foreach (var viewer in Application.Current.Windows.OfType<Viewer>().ToArray())
                viewer.RegisterPin(m);
            m.SetShelved(false);
        }
        catch { m.Close(); throw; }
    }
}
