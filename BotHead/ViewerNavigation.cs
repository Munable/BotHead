using System.Windows;
using System.Windows.Controls.Primitives;
using static BotHead.Ui;

namespace BotHead;

internal sealed partial class Viewer
{
    readonly ViewerRoute route;
    ViewTarget readSelection;
    Popup? peerMenu;
    internal bool PickerVisible => peerMenu?.IsOpen == true;
    void CloseMenu()
    {
        HideWork();
        if (peerMenu != null)
            peerMenu.IsOpen = false;
    }
    bool CanChange => studio.Previews.Allowed && driver == null && !taking && !resuming && !closing && choosePeer.IsVisible;
    void SwitchPeer()
    {
        if (!CanChange || peerMenu?.IsOpen == true)
            return;
        HideWork();
        Destination[] Choices() => route.Others(studio, key);
        if (Choices().Length == 0)
            return;
        var menu = new Popup
        {
            PlacementTarget = choosePeer,
            StaysOpen = false,
            AllowsTransparency = true,
            Placement = PlacementMode.Bottom,
            VerticalOffset = 5
        };
        void Dismiss() => menu.IsOpen = false;
        bool Valid(Destination d) => menu.IsOpen && CanChange && d.Current(Choices().FirstOrDefault(p => p.Id == d.Id));
        async Task<ViewTarget[]> Windows(Destination d)
        {
            var link = studio.Network.Get(d.Id);
            Require(Valid(d) && link?.Session == d.Session, "对方的连接或观看权限已变化");
            var current = await link!.Call("windows", null, 6);
            return Valid(d) ? current["items"].As<ViewTarget[]>() : [];
        }
        void Choose(Destination d, ViewTarget scope)
        {
            if (!Valid(d) || studio.Store.Find(d.Id) is not { } peer)
                return;
            Dismiss();
            if (!CanChange || !d.Current(Choices().FirstOrDefault(p => p.Id == d.Id)))
                return;
            // Never inherit a live driver, a proof, or an implicit desktop
            // switch made while entering control mode.
            route.Remember(key, readSelection, feed.Quality);
            var next = new Viewer(studio, peer, scope, route: route)
            {
                WindowStartupLocation = WindowStartupLocation.Manual
            };
            var bounds = expanded ? normalBounds : RestoreBounds;
            if (!bounds.IsEmpty && bounds.Width > 0 && bounds.Height > 0)
            {
                next.Left = bounds.Left;
                next.Top = bounds.Top;
                next.Width = bounds.Width;
                next.Height = bounds.Height;
            }
            next.WindowState = expanded ? initialState : WindowState;
            try
            {
                next.Show();
                if (expanded)
                    next.Expand();
            }
            catch { next.Close(); throw; }
            Close();
        }
        var picker = new ViewerPicker(DisplayName, Choices, Windows, Choose, Dismiss, () => menu.IsOpen && IsActive && CanChange);
        menu.Child = picker.Panel;
        var clock = Timer(410, () => { if (!CanChange) Dismiss(); else picker.Refresh(); });
        void Cleanup()
        {
            clock.Stop();
            picker.Dismiss();
            if (peerMenu == menu)
                peerMenu = null;
        }
        menu.Closed += (_, _) => Cleanup();
        peerMenu = menu;
        try
        {
            PopupAnchor.Open(choosePeer, menu, picker.First);
        }
        catch { Cleanup(); throw; }
    }
}
