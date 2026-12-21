using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;

namespace BotHead;

internal static class PopupAnchor
{
    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Button, Popup> owners = new();
    internal static void Open(Button anchor, Popup window, FrameworkElement first, bool returnOnKeyboard = false)
    {
        KeyboardNavigation.SetTabNavigation(window.Child, KeyboardNavigationMode.Cycle);
        // Native popup capture dismisses on the outside mouse-down, before
        // Button.Click fires on release. Keep this anchor out of hit testing
        // until the dismissal event is complete, or that click will reopen it.
        owners.AddOrUpdate(anchor, window);
        anchor.IsHitTestVisible = false;
        bool Current() => owners.TryGetValue(anchor, out var active) && active == window;
        bool Restore()
        {
            // A second keyboard invocation may have opened another popup
            // on this button before the previous Closed callback ran.
            if (!Current())
                return false;
            owners.Remove(anchor);
            anchor.IsHitTestVisible = true;
            return true;
        }
        window.Opened += (_, _) =>
        {
            if (Current() && window.IsOpen)
                first.Focus();
        };
        window.Closed += (_, _) =>
        {
            var owner = Window.GetWindow(anchor);
            bool viaKey = returnOnKeyboard && InputManager.Current.MostRecentInputDevice is KeyboardDevice;
            anchor.Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
            {
                if (!Restore())
                    return;
                // Selecting a window or pressing Esc can leave keyboard focus
                // on the window itself. Avoid displacing a clicked control, a
                // newly opened viewer or the application the user switched to.
                if (!viaKey || window.IsOpen || owner?.IsActive != true ||
                    owner != Window.GetWindow(anchor) || !anchor.IsEnabled || !anchor.IsVisible ||
                    !anchor.Focusable || InputManager.Current.MostRecentInputDevice is not KeyboardDevice)
                    return;
                if (Keyboard.FocusedElement is null || Keyboard.FocusedElement == owner || window.Child.IsKeyboardFocusWithin)
                    anchor.Focus();
            });
        };
        try
        {
            window.IsOpen = true;
        }
        catch { Restore(); throw; }
    }
}
