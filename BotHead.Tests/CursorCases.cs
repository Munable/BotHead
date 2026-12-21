using BotHead;
using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;

internal static partial class Tests
{
    [DllImport("user32", EntryPoint = "LoadCursorW")] static extern nint SharedCursor(nint instance, nint id);

    static void CursorCases()
    {
        var shape = new CursorStamp(new(32, 32), new(15, 15));
        Check(CursorStamp.Shape(32, 64, true, shape.Hot) == shape && CursorStamp.Shape(32, 32, false, shape.Hot) == shape &&
            CursorStamp.Shape(32, 63, true, shape.Hot) == null && CursorStamp.Shape(16, 16, false, new(16, 1)) == null &&
            CursorStamp.Read(0) == null, "按单色蒙版和彩图的实际尺寸解释指针热点，忽略无效坐标");
        var area = new Rectangle(-3840, -2160, 6400, 3600);
        Check(shape.Place(new(-640, -360), area, area.Size) == new Rectangle(3185, 1785, 32, 32) &&
            shape.Place(new(-640, -360), area, new(640, 360)) == new Rectangle(317, 177, 8, 8) &&
            shape.Place(area.Location, area, new(640, 360)) == new Rectangle(-3, -3, 8, 8) &&
            shape.Place(new(area.Right, 0), area, new(640, 360)).IsEmpty, "负坐标、最小图标和边缘裁切不改变真实点击位置");
        var random = new Random(457);
        int valid = 0;
        foreach (var source in new[] { area, new(0, 0, 7680, 4320), new(-1080, 0, 1080, 1920), new(0, -900, 1366, 900) })
            foreach (int width in new[] { 320, 683, 940, 1216, 1920, 2560 })
                for (int n = 0; n < 160; n++)
                {
                    var size = Screen.OutputSize(width, source.Size);
                    int w = random.Next(8, 129), h = random.Next(8, 129);
                    var cursor = new CursorStamp(new(w, h), new(random.Next(w), random.Next(h)));
                    Point p = new(random.Next(source.Left, source.Right), random.Next(source.Top, source.Bottom));
                    var r = cursor.Place(p, source, size);
                    int px = r.X + (int)Math.Floor((cursor.Hot.X + .5) * r.Width / w);
                    int py = r.Y + (int)Math.Floor((cursor.Hot.Y + .5) * r.Height / h);
                    if (px == (int)Math.Floor((p.X - source.X + .5) * size.Width / source.Width) &&
                        py == (int)Math.Floor((p.Y - source.Y + .5) * size.Height / source.Height) &&
                        Coordinate.TryMap(px + .5, py + .5, size.Width, size.Height, size.Width, size.Height, false, out int x, out int y) &&
                        Math.Abs((double)x / 65535 - (p.X - source.X + .5) / source.Width) <= .5 / size.Width + .5 / 65535 &&
                        Math.Abs((double)y / 65535 - (p.Y - source.Y + .5) / source.Height) <= .5 / size.Height + .5 / 65535)
                        valid++;
                }
        Check(valid == 3840, "3840 组桌面、竖屏、异形光标和缩放落点误差在半个预览像素与归一化精度内");
        Check(!Coordinate.TryMap(10, 10, double.PositiveInfinity, 50, 20, 20, false, out _, out _) &&
            !Coordinate.TryMap(10, 10, 50, 50, double.NaN, 20, true, out _, out _),
            "拖动也不能把无穷大或未完成布局换成输入坐标");

        // Offscreen bitmaps and shared cursor resources only. No global
        // cursor change, pointer movement, desktop image or input action.
        var cursors = new int[] { 32512, 32513, 32515, 32646 }.Select(id => SharedCursor(0, id)).ToArray();
        var stamps = cursors.Select(CursorStamp.Read).ToArray();
        Check(stamps.All(s => s.HasValue), "Windows 箭头、文本、十字和移动光标均能读取热点");
        using var bmp = new Bitmap(320, 180, System.Drawing.Imaging.PixelFormat.Format32bppRgb);
        using var g = Graphics.FromImage(bmp);
        using var current = Process.GetCurrentProcess();
        var canvas = bmp.Size;
        g.Clear(Color.FromArgb(73, 104, 130));
        var dc = g.GetHdc();
        try
        {
            uint start = GetGuiResources(current.Handle, 0);
            int drawn = 0;
            var clock = Stopwatch.StartNew();
            for (int i = 0; i < 2048; i++)
                if (CursorStamp.Draw(dc, cursors[i % 4], new(-640, -360), area, canvas))
                    drawn++;
            uint end = GetGuiResources(current.Handle, 0);
            Console.WriteLine($"Cursor draws {drawn}, GDI {start} to {end}, elapsed {clock.ElapsedMilliseconds} ms");
            Check(drawn == 2048 && end <= start + 2, "连续 2048 次内存光标绘制后，图标的 GDI 位图已释放");
        }
        finally { g.ReleaseHdc(dc); }
    }
}
