using System.Windows;
using System.Windows.Input;

namespace BotHead;

internal sealed partial class MonitorFeed
{
    // A click enlarges a read-only picture. Range pickers, speed buttons,
    // Shift selections, drags and the second click of a double-click must
    // never open a viewer or pass through to a control action.
    internal void OpenOnClick(Action open)
    {
        Point? down = null;
        ViewTarget? target = null;
        int generation = 0;
        bool Picture(RoutedEventArgs e) => e.OriginalSource == View || e.OriginalSource == surface;
        bool Ready() => !large && !Controlling && Fresh && !Selecting && Zoom == 1 &&
            Keyboard.Modifiers == ModifierKeys.None;
        View.MouseLeftButtonDown += (_, e) =>
        {
            down = null;
            if (e.ClickCount != 1 || !Picture(e) || !Ready())
                return;
            down = e.GetPosition(View);
            generation = epoch;
            target = Target;
        };
        View.MouseLeave += (_, _) => down = null;
        View.MouseMove += (_, e) =>
        {
            if (down is Point at && !WithinTap(at, e.GetPosition(View)))
                down = null;
        };
        View.MouseLeftButtonUp += (_, e) =>
        {
            var start = down;
            down = null;
            if (start is Point at && target == Target && generation == epoch && Picture(e) &&
                Ready() && WithinTap(at, e.GetPosition(View)))
            {
                e.Handled = true;
                open();
            }
        };
    }
    internal static bool WithinTap(Point a, Point b) =>
        Math.Abs(b.X - a.X) < SystemParameters.MinimumHorizontalDragDistance &&
        Math.Abs(b.Y - a.Y) < SystemParameters.MinimumVerticalDragDistance;
}
