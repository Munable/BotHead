using System.Drawing;
using System.Drawing.Imaging;
using System.Drawing.Drawing2D;
using Encoder = System.Drawing.Imaging.Encoder;

namespace BotHead;

internal record ViewTarget(long Hwnd, int Process, string Title, string App = "", bool Foreground = false, long ProcessBorn = 0);
internal record Frame(byte[] Jpeg, int W, int H, long Captured, long Window, int Pid, string Proof = "", string Unchanged = "", int BufferedMs = 0, string? Caption = null, DisplayPart[]? Displays = null)
{
    [JsonIgnore] internal DisplayStamp Layout { get; init; }
    [JsonIgnore] internal long? Sampled { get; init; }
    // A full capture succeeded. Only its already-known compressed pixel bytes
    // can be omitted. Geometry, time and control proof are always from this frame.
    public Frame ForReader(string? known)
    {
        if (known is not { Length: 64 } || Jpeg.Length == 0 || Hash(Jpeg) != known)
            return this;
        return this with
        {
            Jpeg = [],
            Unchanged = known
        };
    }
}
internal static class Screen
{
    delegate bool EnumProc(nint h, nint l);
    [StructLayout(LayoutKind.Sequential)]
    struct WinRect
    {
        public int left, top, right, bottom;
    }
    [DllImport("user32")] static extern bool GetWindowRect(nint h, out WinRect rect);
    [DllImport("user32", EntryPoint = "GetWindowLongW")] static extern int WindowFlags(nint h, int index);
    [DllImport("user32")] static extern bool EnumWindows(EnumProc cb, nint l);
    [DllImport("user32")] internal static extern bool IsWindowVisible(nint h);
    [DllImport("user32")] internal static extern bool IsIconic(nint h);
    [DllImport("user32")] internal static extern int GetWindowThreadProcessId(nint h, out int pid);
    [DllImport("user32", CharSet = CharSet.Unicode)] static extern int GetWindowText(nint h, StringBuilder text, int size);
    [DllImport("user32")] internal static extern nint GetForegroundWindow();
    [DllImport("user32")] static extern nint OpenInputDesktop(int flags, bool inherit, int access);
    [DllImport("user32")] static extern bool CloseDesktop(nint desktop);
    [DllImport("user32", CharSet = CharSet.Unicode)] static extern bool GetUserObjectInformation(nint obj, int index, StringBuilder info, int length, out int needed);
    [DllImport("user32")] static extern int GetSystemMetrics(int index);
    [DllImport("user32")] internal static extern bool GetCursorPos(out Point pt);
    [DllImport("user32")] static extern bool GetCursorInfo(ref CursorInfo ci);
    [DllImport("dwmapi")] static extern int DwmGetWindowAttribute(nint h, int attr, out int value, int length);
    [StructLayout(LayoutKind.Sequential)]
    struct CursorInfo
    {
        public int size, flags; public nint cursor; public Point p;
    }
    internal static Rectangle Area => new(GetSystemMetrics(76), GetSystemMetrics(77), GetSystemMetrics(78), GetSystemMetrics(79));
    internal static bool Available()
    {
        var desk = OpenInputDesktop(0, false, 1);
        if (desk == 0)
            return false;
        try
        {
            var name = new StringBuilder(256);
            return GetUserObjectInformation(desk, 2, name, 512, out _) && name.ToString().Equals("Default", StringComparison.OrdinalIgnoreCase);
        }
        finally { CloseDesktop(desk); }
    }
    internal static bool Present(nint h) => IsWindowVisible(h) && !IsIconic(h) &&
        (DwmGetWindowAttribute(h, 14, out int hidden, 4) != 0 || hidden == 0);
    internal static string Caption(nint h)
    {
        var text = new StringBuilder(180);
        return GetWindowText(h, text, text.Capacity) > 0 ? text.ToString() : "";
    }
    public static ViewTarget[] Windows()
    {
        Require(Available(), "桌面锁定或不可访问");
        var result = new List<ViewTarget>();
        var names = new Dictionary<int, (string Name, long Born)>();
        var foreground = GetForegroundWindow();
        EnumWindows((h, _) =>
        {
            if (!Present(h) || !GetWindowRect(h, out var r) || r.right - r.left < 90 || r.bottom - r.top < 55)
                return true;
            if ((WindowFlags(h, -20) & 0x08000080) != 0)
                return true;
            string name = Caption(h);
            if (string.IsNullOrWhiteSpace(name))
                return true;
            GetWindowThreadProcessId(h, out int pid);
            if (pid != 0 && name != "Program Manager")
            {
                if (!names.TryGetValue(pid, out var app))
                {
                    app = ("", 0);
                    try
                    {
                        using var process = Process.GetProcessById(pid);
                        app.Name = Short(process.ProcessName, 80);
                        app.Born = process.StartTime.ToFileTimeUtc();
                    }
                    catch { }
                    names[pid] = app;
                }
                result.Add(new(h, pid, name, app.Name, foreground == h, app.Born));
            }
            return result.Count < 100;
        }, 0);
        return result.ToArray();
    }
    [DllImport("user32")] static extern nint GetDC(nint hwnd);
    [DllImport("user32")] static extern int ReleaseDC(nint hwnd, nint dc);
    [DllImport("gdi32")] static extern int SetStretchBltMode(nint dc, int mode);
    [DllImport("gdi32")] static extern bool SetBrushOrgEx(nint dc, int x, int y, nint old);
    [DllImport("gdi32")] static extern bool StretchBlt(nint dc, int x, int y, int w, int h, nint src, int sx, int sy, int sw, int sh, uint op);

    internal static Size OutputSize(int width, Size source)
    {
        Require(source.Width > 0 && source.Height > 0 && (long)source.Width * source.Height <= 100_000_000, "无法读取桌面尺寸");
        double scale = Math.Min(1, Math.Min(Math.Clamp(width, 320, 2560) / (double)source.Width, 1600.0 / source.Height));
        return new Size(Math.Max(1, (int)(source.Width * scale)), Math.Max(1, (int)(source.Height * scale)));
    }

    // GDI scales directly into a preview-sized surface. Do not allocate a full
    // 4K bitmap for each tiny tile. A driver may reject a scaled screen blit.
    static bool CopyScaled(Bitmap dest, Rectangle area)
    {
        var source = GetDC(0);
        if (source == 0)
            return false;
        try
        {
            var dims = dest.Size;
            using var graphics = Graphics.FromImage(dest);
            var dc = graphics.GetHdc();
            try
            {
                const int Halftone = 4;
                const uint SourceCopy = 0x00CC0020;
                if (SetStretchBltMode(dc, Halftone) == 0 || !SetBrushOrgEx(dc, 0, 0, 0) ||
                    !StretchBlt(dc, 0, 0, dims.Width, dims.Height, source, area.Left, area.Top, area.Width, area.Height, SourceCopy))
                    return false;
                DrawCursor(dc, area, dims);
                return true;
            }
            finally { graphics.ReleaseHdc(dc); }
        }
        finally { ReleaseDC(0, source); }
    }
    static void DrawCursor(nint dc, Rectangle area, Size size)
    {
        var cursor = new CursorInfo { size = Marshal.SizeOf<CursorInfo>() };
        if (!GetCursorInfo(ref cursor) || cursor.flags != 1)
            return;
        CursorStamp.Draw(dc, cursor.cursor, cursor.p, area, size);
    }
    internal static Frame Desktop(int width)
    {
        Require(Available(), "锁屏、UAC 或桌面不可访问，画面已暂停");
        var layout = DisplayLayout.Read(out var displays);
        var r = layout.Valid ? layout.Area : Area;
        var dims = OutputSize(width, r.Size);
        long sampled = Environment.TickCount64, captured = Now;
        using var dest = new Bitmap(dims.Width, dims.Height, PixelFormat.Format32bppRgb);
        if (!CopyScaled(dest, r))
        {
            using var bmp = new Bitmap(r.Width, r.Height, PixelFormat.Format32bppRgb);
            using (var g = Graphics.FromImage(bmp))
            {
                g.CopyFromScreen(r.Location, Point.Empty, r.Size, CopyPixelOperation.SourceCopy);
                var dc = g.GetHdc();
                try
                {
                    DrawCursor(dc, r, r.Size);
                }
                finally { g.ReleaseHdc(dc); }
            }
            Scale(bmp, dest);
        }
        Require(r == Area && (!layout.Valid || layout == DisplayLayout.Current) && Available(), "桌面已变化，请重新观看");
        return Jpeg(dest, width, r.Size, 0, 0, captured) with { Layout = layout, Sampled = sampled, Displays = displays };
    }
    static readonly ImageCodecInfo jpeg = ImageCodecInfo.GetImageEncoders().Single(c => c.FormatID == ImageFormat.Jpeg.Guid);
    internal static Frame Encode(Bitmap src, int width, long window, int pid)
    {
        var time = Now;
        var dims = OutputSize(width, src.Size);
        if (src.Size == dims)
            return Jpeg(src, width, src.Size, window, pid, time);
        using var dest = new Bitmap(dims.Width, dims.Height, PixelFormat.Format24bppRgb);
        Scale(src, dest);
        return Jpeg(dest, width, src.Size, window, pid, time);
    }
    static void Scale(Bitmap src, Bitmap dest)
    {
        using var g = Graphics.FromImage(dest);
        g.InterpolationMode = InterpolationMode.Bilinear;
        g.CompositingMode = CompositingMode.SourceCopy;
        g.DrawImage(src, new Rectangle(Point.Empty, dest.Size));
    }
    static Frame Jpeg(Bitmap dest, int width, Size source, long window, int pid, long captured)
    {
        using var par = new EncoderParameters(1);
        par.Param[0] = new EncoderParameter(Encoder.Quality, width < 950 ? 56L : 78L);
        using var ms = new MemoryStream();
        dest.Save(ms, jpeg, par);
        return new(ms.ToArray(), source.Width, source.Height, captured, window, pid);
    }
}
