using System.Windows;
using System.Windows.Interop;
using Pixel = System.Drawing.Point;

namespace BotHead;

// A bandwidth hint, not a security test. Only read hit-test identities at
// points inside our own preview. Do not enumerate apps or read their titles.
internal sealed class PreviewCover
{
    internal const int Period = 420, Delay = 2400;
    long start, last;
    nint covering;
    bool initialized;
    int observations;
    internal bool Suspended { get; private set; }
    internal bool Due(long now) => !initialized || now < last || now - last >= Period;
    internal void Clear()
    {
        initialized = Suspended = false;
        covering = 0;
        observations = 0;
    }

    internal void Observe(long now, nint candidate)
    {
        if (!Due(now))
            return;
        if (candidate == 0 || candidate != covering || !initialized || now < last || now - last > Period * 3)
        {
            start = now;
            observations = 0;
            covering = candidate;
        }
        last = now;
        initialized = true;
        Suspended = covering != 0 && ++observations >= 4 && now - start >= Delay;
    }

    [DllImport("user32.dll")] static extern nint WindowFromPoint(Pixel point);
    [DllImport("user32.dll")] static extern nint GetAncestor(nint window, uint kind);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")] static extern int WindowStyle(nint window, int kind);
    [DllImport("user32.dll")] static extern int GetWindowRgn(nint window, nint region);
    [DllImport("gdi32.dll")] static extern nint CreateRectRgn(int x1, int y1, int x2, int y2);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(nint handle);

    internal static bool Unambiguous(int style, int region) =>
        // Skip transparent, layered and unredirected surfaces. ERROR (0)
        // is also returned for a normal window without a custom region.
        (style & (0x20 | 0x80000 | 0x200000)) == 0 && region is 0 or 2;

    static nint At(int x, int y)
    {
        nint h = WindowFromPoint(new(x, y));
        return h == 0 ? 0 : GetAncestor(h, 2); // GA_ROOT, not an owner behind a popup.
    }
    internal static nint SingleCover(nint own, Pixel a, Pixel b, Func<int, int, nint> hit)
    {
        if (own == 0 || b.X - a.X < 36 || b.Y - a.Y < 36)
            return 0;
        int x = a.X + (b.X - a.X) / 2, y = a.Y + (b.Y - a.Y) / 2;
        nint center = hit(x, y);
        if (center == 0 || center == own)
            return 0;
        ReadOnlySpan<int> xs = [a.X + 5, x, b.X - 6];
        ReadOnlySpan<int> ys = [a.Y + 5, y, b.Y - 6];
        foreach (var row in ys)
            foreach (var col in xs)
                if ((col != x || row != y) && hit(col, row) != center)
                    return 0;
        return center;
    }
    internal static nint Probe(FrameworkElement surface)
    {
        if (!surface.IsVisible || !surface.IsEnabled ||
            Window.GetWindow(surface) is not { IsEnabled: true, IsVisible: true } ||
            PresentationSource.FromVisual(surface) is not HwndSource source || source.Handle == 0)
            return 0;
        try
        {
            var a = surface.PointToScreen(new(0, 0));
            var b = surface.PointToScreen(new(surface.ActualWidth, surface.ActualHeight));
            var candidate = SingleCover(source.Handle, new((int)Math.Ceiling(a.X), (int)Math.Ceiling(a.Y)),
                new((int)Math.Floor(b.X), (int)Math.Floor(b.Y)), At);
            if (candidate == 0 || !Screen.Present(candidate))
                return 0;
            var region = CreateRectRgn(0, 0, 0, 0);
            if (region == 0)
                return 0;
            try
            {
                return Unambiguous(WindowStyle(candidate, -20), GetWindowRgn(candidate, region)) ? candidate : 0;
            }
            finally { DeleteObject(region); }
        }
        catch (InvalidOperationException) { return 0; }
    }
}

internal sealed partial class MonitorFeed
{
    readonly PreviewCover cover = new();
    internal bool Covered => cover.Suspended;
    void CheckCover()
    {
        if (large)
            return;
        long now = Environment.TickCount64;
        if (!cover.Due(now))
            return;
        bool before = cover.Suspended;
        bool eligible = Active && !Paused && !Controlling && CanWatch && !NeedsWindow &&
            studio.Store.Read(s => s.PauseCovered) && InViewport(View);
        cover.Observe(now, eligible ? PreviewCover.Probe(View) : 0);
        if (before == cover.Suspended)
            return;
        InvalidateStream();
        Pause(!CanWatch ? DeniedReason : Paused ? "仅显示状态" : NeedsWindow ? "请重新选择窗口" :
            cover.Suspended ? "预览被遮挡，已暂停取帧" : "正在核对新画面", true);
        if (cover.Suspended && studio.Network.Get(key) is { } link)
            LiveFrames.Clear(link);
    }
}
