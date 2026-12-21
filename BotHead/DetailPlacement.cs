using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace BotHead;

internal static class DetailPlacement
{
    // Mini is topmost. A centered dialog can put important controls behind
    // the miniature. Prefer a side with enough usable width, then try above
    // or below. Inputs/outputs are in device independent units.
    internal static Rect? Beside(Rect area, Rect mini, Size preferred)
    {
        const double gap = 12, minWidth = 504, minHeight = 442;
        if (area.IsEmpty || mini.IsEmpty || !area.IntersectsWith(mini) ||
            area.Width < minWidth || area.Height < minHeight)
            return null;
        var left = mini.Left - area.Left - gap;
        var right = area.Right - mini.Right - gap;
        if (Math.Max(left, right) >= minWidth)
        {
            bool toLeft = left >= preferred.Width || left >= right;
            double width = Math.Min(preferred.Width, toLeft ? left : right);
            double height = Math.Min(area.Height, preferred.Height);
            double x = toLeft ? mini.Left - gap - width : mini.Right + gap;
            double y = Math.Clamp(mini.Top + (mini.Height - height) / 2, area.Top, area.Bottom - height);
            return new Rect(x, y, width, height);
        }
        var above = mini.Top - area.Top - gap;
        var below = area.Bottom - mini.Bottom - gap;
        if (Math.Max(above, below) >= minHeight)
        {
            bool up = above >= preferred.Height || above >= below;
            double width = Math.Min(preferred.Width, area.Width);
            double height = Math.Min(preferred.Height, up ? above : below);
            double x = Math.Clamp(mini.Left + (mini.Width - width) / 2, area.Left, area.Right - width);
            double y = up ? mini.Top - gap - height : mini.Bottom + gap;
            return new Rect(x, y, width, height);
        }
        return null;
    }
    internal static Rect WorkArea(Window owner)
    {
        var dpi = VisualTreeHelper.GetDpi(owner);
        var screen = System.Windows.Forms.Screen.FromHandle(new WindowInteropHelper(owner).Handle);
        var bounds = screen.WorkingArea;
        return new Rect(bounds.X / dpi.DpiScaleX, bounds.Y / dpi.DpiScaleY,
            bounds.Width / dpi.DpiScaleX, bounds.Height / dpi.DpiScaleY);
    }
    internal static void Place(Mini owner, Window detail)
    {
        if (!owner.IsVisible || owner.WindowState == WindowState.Minimized)
            return;
        var dpi = VisualTreeHelper.GetDpi(owner);
        var area = WorkArea(owner);
        var position = owner.PointToScreen(new Point());
        var mini = new Rect(position.X / dpi.DpiScaleX, position.Y / dpi.DpiScaleY, owner.ActualWidth, owner.ActualHeight);
        var placement = Beside(area, mini, new(detail.Width, detail.Height));
        if (placement is { } rectangle)
        {
            detail.WindowStartupLocation = WindowStartupLocation.Manual;
            detail.Left = rectangle.Left;
            detail.Top = rectangle.Top;
            detail.Width = rectangle.Width;
            detail.Height = rectangle.Height;
        }
        else
        {
            // If there is no usable space beside the miniature, ownership
            // keeps this non-modal window above it without moving it.
            detail.Owner = owner;
            detail.WindowStartupLocation = WindowStartupLocation.CenterOwner;
        }
    }
}
