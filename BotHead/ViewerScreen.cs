using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using static BotHead.Ui;

namespace BotHead;

// Keep the same live view in the visual tree throughout. The bars overlap
// a read-only full-screen image, so pointer movement never resizes it.
// During acquisition, handoff and control, reserve the toolbar's height.
internal sealed class ViewerScreen
{
    internal readonly Grid Layout = new() { Background = Brush("Back"), Focusable = true };
    readonly Border image, header, footer;
    readonly TextBlock label = Text("", 12, "Ink", true);
    readonly Button reveal;
    long until, uncoveredAt;
    internal static bool WakingClick(bool folded, long shown, long now) => folded || shown > 0 && now - shown is >= 0 and < 300;
    Point? pointer;
    bool edgeToEdge;
    internal bool Folded => header.Visibility == Visibility.Hidden;
    internal const int Delay = 3600;
    internal static bool MayFold(bool eligible, bool focused, bool busy, long at, long until) =>
        eligible && !focused && !busy && at >= until;

    public ViewerScreen(Border picture, FrameworkElement top, FrameworkElement handover, FrameworkElement bottom)
    {
        image = picture;
        header = new()
        {
            Child = top
        };
        footer = new()
        {
            Child = bottom
        };
        foreach (int i in Enumerable.Range(0, 4))
            Layout.RowDefinitions.Add(new()
            {
                Height = i == 2 ? new GridLength(1, GridUnitType.Star) : GridLength.Auto
            });
        Grid.SetRow(picture, 2);
        Grid.SetRow(handover, 1);
        Grid.SetRow(footer, 3);
        reveal = Btn("", Wake);
        reveal.Background = Brush("Glass");
        reveal.Padding = new(10, 4, 10, 4);
        reveal.HorizontalAlignment = HorizontalAlignment.Center;
        reveal.VerticalAlignment = VerticalAlignment.Top;
        reveal.Margin = new(0, 9, 0, 0);
        reveal.ToolTip = "移动鼠标或按 Tab 显示工具栏，按 Esc 退出全屏";
        reveal.Content = Row(Icon("\uE890", 13, "Green"), Text("只读", 12, "Green", true).Space(6),
            label.Space(10), Icon("\uE70D", 10).Space(9));
        reveal.Visibility = Visibility.Collapsed;
        reveal.IsTabStop = false;
        Grid.SetRowSpan(reveal, 4);
        foreach (var child in new FrameworkElement[] { picture, header, handover, footer, reveal })
            Layout.Children.Add(child);
        Layout.PreviewMouseMove += (_, e) =>
        {
            if (!edgeToEdge)
                return;
            var point = e.GetPosition(Layout);
            if (pointer == null || (point - pointer.Value).LengthSquared > 4)
            {
                pointer = point;
                Wake();
            }
        };
        Layout.PreviewMouseDown += (_, e) =>
        {
            if (!edgeToEdge)
                return;
            // A tap may arrive with an emulated move that reveals the
            // toolbar under a finger. The first tap must only wake it.
            if (WakingClick(Folded, uncoveredAt, Environment.TickCount64))
                e.Handled = true;
            Wake();
            if (image.IsMouseOver)
                Keyboard.Focus(Layout);
        };
    }
    internal void Wake()
    {
        var now = Environment.TickCount64;
        until = now + Delay;
        if (Folded)
            uncoveredAt = now;
        header.Visibility = footer.Visibility = Visibility.Visible;
        reveal.Visibility = Visibility.Collapsed;
    }
    internal void Refresh(bool eligible, string alias, bool desktop)
    {
        if (eligible != edgeToEdge)
        {
            edgeToEdge = eligible;
            pointer = null;
            Wake();
            Grid.SetRow(image, eligible ? 0 : 2);
            Grid.SetRowSpan(image, eligible ? 4 : 1);
            image.BorderThickness = new(eligible ? 0 : 2);
            header.Background = footer.Background = eligible ? Brush("Glass") : null;
        }
        if (!edgeToEdge)
            return;
        string text = PeerNames.ShortName(alias, 23) + (desktop ? "   ·   整机" : "   ·   单窗");
        if (label.Text != text)
        {
            label.Text = text;
            AutomationProperties.SetName(reveal, "全屏只读 · " + text + " · 显示工具栏");
        }
        if (Folded)
            return;
        bool focused = header.IsKeyboardFocusWithin || footer.IsKeyboardFocusWithin ||
            header.IsMouseOver || footer.IsMouseOver;
        if (!MayFold(eligible, focused, Mouse.Captured != null, Environment.TickCount64, until))
            return;
        header.Visibility = footer.Visibility = Visibility.Hidden;
        reveal.Visibility = Visibility.Visible;
    }
}
