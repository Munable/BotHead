using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using static BotHead.Ui;

namespace BotHead;

internal static class RenderingChoice
{
    internal static void Apply(bool software) =>
        RenderOptions.ProcessRenderMode = software ? RenderMode.SoftwareOnly : RenderMode.Default;

    internal static FrameworkElement Preferences(Store store, CheckBox sound, CheckBox saver, Action showSharing, Button power)
    {
        var software = new CheckBox { Content = "软件渲染界面", IsChecked = store.Read(s => s.SoftwareRendering) };
        var covered = new CheckBox
        {
            Content = "遮挡时暂停预览",
            IsChecked = store.Read(s => s.PauseCovered),
            ToolTip = "估计总览或置顶小屏被同一个窗口完全盖住数秒时，清屏并停止取帧。露出后重新核对。大图与接管不受影响。"
        };
        covered.Click += (_, _) =>
        {
            try { store.Change(s => s.PauseCovered = covered.IsChecked == true); }
            catch (Exception ex)
            {
                covered.IsChecked = store.Read(s => s.PauseCovered);
                Report(ex);
            }
        };
        var privacy = new CheckBox
        {
            Content = "系统通知隐藏工作标题和说明",
            IsChecked = store.Read(s => s.PrivateNotices),
            ToolTip = "系统通知仍显示电脑、应用和状态。按 Ctrl+Shift+N 在看板查看通知。"
        };
        privacy.Click += (_, _) =>
        {
            try
            {
                store.Change(s => s.PrivateNotices = privacy.IsChecked == true);
            }
            catch (Exception ex)
            {
                privacy.IsChecked = store.Read(s => s.PrivateNotices);
                Report(ex);
            }
        };
        var hint = Text("", 12, "Sub", false, true);
        void Note() => hint.Text = software.IsChecked == true ?
            "只影响本机 BotHead。大图刷新时 CPU 占用可能增加。" :
            "显卡繁忙或频繁开关窗口出现异常时，可以试用软件渲染。";
        Note();
        software.Click += (_, _) =>
        {
            bool previous = store.Read(s => s.SoftwareRendering);
            try
            {
                bool next = software.IsChecked == true;
                Apply(next);
                store.Change(s => s.SoftwareRendering = next);
            }
            catch (Exception ex)
            {
                software.IsChecked = previous;
                Apply(previous);
                Report(ex);
            }
            finally { Note(); }
        };
        var link = Btn("本机共享", showSharing, "Secondary");
        link.Padding = new(9, 4, 9, 4);
        link.FontSize = 12;
        link.ToolTip = "查看近期观看范围、控制方和本机保存的配对权限";
        power.Padding = link.Padding;
        power.FontSize = link.FontSize;
        return Box(Stack(Docked(Row(power.Space(0, 0, 6), link).DockAt(Dock.Right), Text("本机偏好", 16, "Ink", true)),
            Row(sound, saver.Space(20)).Space(0, 8), covered, privacy, software, hint));
    }
}

// Keep focus, in-progress text and screen-reader order while changing layout.
internal sealed class SettingsColumns : Panel
{
    internal const double SplitWidth = 890;
    readonly HashSet<UIElement> right = [];
    public SettingsColumns Add(UIElement item, bool projectSide = false)
    {
        Children.Add(item);
        if (projectSide)
            right.Add(item);
        return this;
    }
    Size Layout(double width, bool arrange)
    {
        bool split = width >= SplitWidth;
        const double gutter = 14;
        double topA = 0, topB = 0;
        foreach (UIElement item in Children)
        {
            bool secondary = split && right.Contains(item);
            double left = secondary ? 360 + gutter : 0;
            double w = split && !secondary ? 360 : Math.Max(0, width - left);
            if (!arrange)
                item.Measure(new(w, double.PositiveInfinity));
            double h = item.DesiredSize.Height;
            double y = secondary ? topB : topA;
            if (arrange)
                item.Arrange(new Rect(left, y, w, h));
            if (secondary)
                topB += h + gutter;
            else
                topA += h + gutter;
        }
        return new(width, Math.Max(0, Math.Max(topA, topB) - gutter));
    }
    protected override Size MeasureOverride(Size availableSize) => Layout(double.IsFinite(availableSize.Width) ? availableSize.Width : 1020, false);
    protected override Size ArrangeOverride(Size finalSize)
    {
        Layout(finalSize.Width, true);
        return finalSize;
    }
}
