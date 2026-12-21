using System.Drawing;

namespace BotHead;

// GetCursorInfo reports the active point. DrawIconEx takes a top left.
// Keep the two aligned even when a small thumbnail needs a larger cursor.
internal readonly record struct CursorStamp(Size Size, Point Hot)
{
    [StructLayout(LayoutKind.Sequential)]
    struct IconInfo
    {
        public int Icon, X, Y;
        public nint Mask, Color;
    }
    [StructLayout(LayoutKind.Sequential)]
    struct BitmapInfo
    {
        public int Type, Width, Height, Pitch;
        public ushort Planes, BitsPerPixel;
        public nint Bits;
    }
    [DllImport("user32")] static extern bool GetIconInfo(nint cursor, out IconInfo info);
    [DllImport("gdi32", EntryPoint = "GetObjectW")] static extern int GetBitmap(nint bitmap, int size, out BitmapInfo info);
    [DllImport("gdi32")] static extern bool DeleteObject(nint obj);
    [DllImport("user32")] static extern bool DrawIconEx(nint dc, int x, int y, nint cursor, int w, int h, int step, nint brush, int flags);

    internal static CursorStamp? Shape(int width, int height, bool maskOnly, Point hot)
    {
        // A monochrome cursor has stacked AND and XOR planes.
        if (maskOnly)
        {
            if (height % 2 != 0)
                return null;
            height /= 2;
        }
        return width is > 0 and <= 2048 && height is > 0 and <= 2048 &&
            hot.X >= 0 && hot.X < width && hot.Y >= 0 && hot.Y < height ? new(new(width, height), hot) : null;
    }

    internal static CursorStamp? Read(nint cursor)
    {
        if (cursor == 0 || !GetIconInfo(cursor, out var icon))
            return null;
        try
        {
            var handle = icon.Color != 0 ? icon.Color : icon.Mask;
            int bytes = Marshal.SizeOf<BitmapInfo>();
            if (handle == 0 || GetBitmap(handle, bytes, out var bitmap) != bytes)
                return null;
            return Shape(bitmap.Width, bitmap.Height, icon.Color == 0, new(icon.X, icon.Y));
        }
        finally
        {
            // Both bitmaps belong to us. The shared cursor itself does not.
            if (icon.Mask != 0)
                DeleteObject(icon.Mask);
            if (icon.Color != 0 && icon.Color != icon.Mask)
                DeleteObject(icon.Color);
        }
    }

    static int Pixel(int point, int source, int output) => (int)(((long)point * 2 + 1) * output / (2L * source));
    internal Rectangle Place(Point cursor, Rectangle area, Size frame)
    {
        if (!area.Contains(cursor) || frame.Width <= 0 || frame.Height <= 0)
            return Rectangle.Empty;
        int w = Math.Max(8, (int)Math.Round(Size.Width * (double)frame.Width / area.Width));
        int h = Math.Max(8, (int)Math.Round(Size.Height * (double)frame.Height / area.Height));
        int x = Pixel(cursor.X - area.Left, area.Width, frame.Width) - Pixel(Hot.X, Size.Width, w);
        int y = Pixel(cursor.Y - area.Top, area.Height, frame.Height) - Pixel(Hot.Y, Size.Height, h);
        return new(x, y, w, h);
    }

    public static bool Draw(nint dc, nint cursor, Point at, Rectangle area, Size frame)
    {
        if (Read(cursor) is not { } stamp)
            return false;
        var r = stamp.Place(at, area, frame);
        return !r.IsEmpty && DrawIconEx(dc, r.X, r.Y, cursor, r.Width, r.Height, 0, 0, 3);
    }
}
