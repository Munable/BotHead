using System.Drawing;

namespace BotHead;

// Relative drawing rectangles only, with no device names, native handles,
// or absolute virtual desktop origin. Only used with whole desktop frames.
internal sealed record DisplayPart(int X, int Y, int W, int H, bool Primary = false)
{
    [JsonIgnore] internal Rectangle Bounds => new(X, Y, W, H);

    internal static bool Valid(int w, int h, DisplayPart[]? parts)
    {
        // Single display and older senders omit this optional extension.
        if (parts == null)
            return true;
        if (parts.Length is < 2 or > 64 || w <= 0 || h <= 0 || (long)w * h > 100_000_000)
            return false;
        int main = 0;
        Rectangle box = default;
        for (int i = 0; i < parts.Length; i++)
        {
            var part = parts[i];
            if (part == null || part.X < 0 || part.Y < 0 || part.W <= 0 || part.H <= 0 ||
                part.X > w - part.W || part.Y > h - part.H)
                return false;
            if (part.Primary)
                main++;
            box = i == 0 ? part.Bounds : Rectangle.Union(box, part.Bounds);
            for (int j = 0; j < i; j++)
                if (part.Bounds.IntersectsWith(parts[j].Bounds))
                    return false;
        }
        return main == 1 && box == new Rectangle(0, 0, w, h);
    }

    internal static int Pixel(int value, int size) => (int)((long)value * size >> 16);
    internal static bool Hit(int x, int y, int w, int h, DisplayPart[]? parts)
    {
        if (x is < 0 or > 65535 || y is < 0 or > 65535)
            return false;
        if (parts == null)
            return true;
        int px = Pixel(x, w), py = Pixel(y, h);
        foreach (var part in parts)
            if (part.Bounds.Contains(px, py))
                return true;
        return false;
    }
}

// A proof also binds the local monitor arrangement. Its signature stays in
// this process. The drawing rectangles in the packet are never authority.
internal readonly record struct DisplayStamp(Rectangle Area, string Arrangement = "")
{
    internal bool Valid => Area.Width > 0 && Area.Height > 0 && (long)Area.Width * Area.Height <= 100_000_000;
}

internal static class DisplayLayout
{
    const int MonitorCount = 80;
    [StructLayout(LayoutKind.Sequential)]
    struct Bounds { public int Left, Top, Right, Bottom; }
    delegate bool MonitorProc(nint monitor, nint dc, ref Bounds rect, nint state);
    [DllImport("user32")] static extern bool EnumDisplayMonitors(nint dc, nint clip, MonitorProc proc, nint state);
    [DllImport("user32")] static extern nint MonitorFromPoint(Point p, uint fallback);
    [DllImport("user32")] static extern int GetSystemMetrics(int index);

    internal static DisplayStamp Build(Rectangle area, (nint Monitor, Rectangle Rect)[] rows, out DisplayPart[]? parts)
    {
        parts = null;
        if (rows.Length is < 2 or > 64 || !new DisplayStamp(area).Valid ||
            rows.Any(r => r.Monitor == 0) || rows.DistinctBy(r => r.Monitor).Count() != rows.Length)
            return default;
        Array.Sort(rows, (a, b) => a.Rect.Left == b.Rect.Left ? a.Rect.Top.CompareTo(b.Rect.Top) : a.Rect.Left.CompareTo(b.Rect.Left));
        var tiles = rows.Select(r => new DisplayPart(r.Rect.Left - area.Left, r.Rect.Top - area.Top,
            r.Rect.Width, r.Rect.Height, r.Rect.Location == Point.Empty)).ToArray();
        if (!DisplayPart.Valid(area.Width, area.Height, tiles))
            return default;
        parts = tiles;
        var id = new StringBuilder();
        foreach (var (handle, rect) in rows)
            id.Append(handle.ToInt64()).Append('/').Append(rect.X).Append('/').Append(rect.Y).Append('/')
                .Append(rect.Width).Append('/').Append(rect.Height).Append('|');
        return new(area, id.ToString());
    }
    internal static DisplayStamp Current => Read(out _);
    internal static DisplayStamp Read(out DisplayPart[]? parts)
    {
        parts = null;
        var area = Screen.Area;
        int count = GetSystemMetrics(MonitorCount);
        if (count == 1 && area.Location == Point.Empty)
            return new(area);
        if (count is < 2 or > 64)
            return default;
        List<(nint, Rectangle)> rows = new(count);
        bool Collect(nint monitor, nint dc, ref Bounds r, nint state)
        {
            var rect = Rectangle.FromLTRB(r.Left, r.Top, r.Right, r.Bottom);
            // Mirroring drivers can add invisible pseudo-monitors. Keep
            // only the visible display owning the centre of this rectangle.
            if (MonitorFromPoint(new(r.Left + rect.Width / 2, r.Top + rect.Height / 2), 0) == monitor)
                rows.Add((monitor, rect));
            return rows.Count <= count;
        }
        return EnumDisplayMonitors(0, 0, Collect, 0) && rows.Count == count && Screen.Area == area ?
            Build(area, rows.ToArray(), out parts) : default;
    }
    internal static bool Hit(int x, int y)
    {
        if (x is < 0 or > 65535 || y is < 0 or > 65535)
            return false;
        if (GetSystemMetrics(MonitorCount) == 1)
            return true;
        var area = Screen.Area;
        return MonitorFromPoint(new(area.Left + DisplayPart.Pixel(x, area.Width),
            area.Top + DisplayPart.Pixel(y, area.Height)), 0) != 0;
    }
}
