using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices.WindowsRuntime;
using Windows.Graphics.Capture;
using Windows.Graphics.DirectX;
using Windows.Graphics.DirectX.Direct3D11;
using Windows.Graphics.Imaging;
using WinRT;

namespace BotHead;

// A missing or minimized target never falls back to a desktop image.
internal sealed class WindowFeed : IDisposable
{
    [DllImport("d3d11.dll")] static extern int D3D11CreateDevice(nint adapter, int driver, nint software, uint flags, nint levels, uint count, uint sdk, out nint device, out int feature, out nint context);
    [DllImport("d3d11.dll")] static extern int CreateDirect3D11DeviceFromDXGIDevice(nint dxgi, out nint device);
    [ComImport, Guid("3628E81B-3CAC-4C60-B7F4-23CE0E0C3356"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IGraphicsCaptureItemInterop
    {
        nint CreateForWindow(nint handle, ref Guid iid);
        nint CreateForMonitor(nint handle, ref Guid iid);
    }
    static IDirect3DDevice Device()
    {
        Marshal.ThrowExceptionForHR(D3D11CreateDevice(0, 1, 0, 0x20, 0, 0, 7, out var d3d, out _, out var ctx));
        Guid iid = new("54ec77fa-1377-44e6-8c32-88fd5f44c84c");
        nint dxgi = 0, obj = 0;
        try
        {
            Marshal.ThrowExceptionForHR(Marshal.QueryInterface(d3d, in iid, out dxgi));
            Marshal.ThrowExceptionForHR(CreateDirect3D11DeviceFromDXGIDevice(dxgi, out obj));
            return MarshalInterface<IDirect3DDevice>.FromAbi(obj);
        }
        finally
        {
            if (obj != 0)
                Marshal.Release(obj);
            if (dxgi != 0)
                Marshal.Release(dxgi);
            Marshal.Release(ctx);
            Marshal.Release(d3d);
        }
    }
    readonly IDirect3DDevice device;
    readonly GraphicsCaptureItem item;
    Direct3D11CaptureFramePool pool;
    GraphicsCaptureSession session;
    readonly long hwnd;
    readonly int pid;
    volatile bool closed;
    const DirectXPixelFormat fmt = DirectXPixelFormat.B8G8R8A8UIntNormalized;
    public WindowFeed(long hwnd, int pid)
    {
        this.hwnd = hwnd;
        this.pid = pid;
        CheckWindow();
        Require(GraphicsCaptureSession.IsSupported(), "系统不支持独立窗口捕获");
        var factory = GraphicsCaptureItem.As<IGraphicsCaptureItemInterop>();
        var iid = new Guid("79C3F95B-31F7-4EC2-A464-632EF5D30760");
        var ptr = factory.CreateForWindow((nint)hwnd, ref iid);
        try
        {
            item = GraphicsCaptureItem.FromAbi(ptr);
        }
        finally { Marshal.Release(ptr); }
        device = Device();
        try
        {
            (pool, session) = Open();
            item.Closed += OnClose;
        }
        catch { device.Dispose(); throw; }
    }
    (Direct3D11CaptureFramePool, GraphicsCaptureSession) Open()
    {
        var next = Direct3D11CaptureFramePool.CreateFreeThreaded(device, fmt, 2, item.Size);
        GraphicsCaptureSession? capture = null;
        try
        {
            capture = next.CreateCaptureSession(item);
            capture.StartCapture();
            return (next, capture);
        }
        catch { capture?.Dispose(); next.Dispose(); throw; }
    }
    void Renew()
    {
        // A quiescent WGC window may emit no frames until the next paint.
        // Ask for a new snapshot without invalidating, moving or focusing the app.
        CheckWindow();
        var previous = session;
        var oldPool = pool;
        (pool, session) = Open();
        previous.Dispose();
        oldPool.Dispose();
    }
    void OnClose(GraphicsCaptureItem sender, object e) => closed = true;
    void CheckWindow()
    {
        Require(Screen.Available(), "锁屏或桌面不可用");
        Screen.GetWindowThreadProcessId((nint)hwnd, out var current);
        Require(!closed && current > 0 && current == pid && Screen.Present((nint)hwnd), "窗口已关闭、隐藏或最小化");
    }
    bool quiescent;
    Direct3D11CaptureFrame? Newest()
    {
        var frame = pool.TryGetNextFrame();
        if (frame == null)
            return null;
        try
        {
            // The pool holds two surfaces. Prefer the most recent sample,
            // especially just after a resize or after changing viewers.
            var newer = pool.TryGetNextFrame();
            if (newer == null)
                return frame;
            frame.Dispose();
            return newer;
        }
        catch { frame.Dispose(); throw; }
    }
    const int MaxBufferedMs = 88;
    public async Task<Frame> Grab(int width)
    {
        CheckWindow();
        var start = Stopwatch.GetTimestamp();
        bool refreshed = false, checkedSize = false;
        while (Stopwatch.GetElapsedTime(start).TotalMilliseconds < 1500)
        {
            var f = Newest();
            if (f == null)
            {
                if (!refreshed && Stopwatch.GetElapsedTime(start).TotalMilliseconds >= (quiescent ? 18 : 90))
                {
                    Renew();
                    refreshed = true;
                }
                await Task.Delay(12);
                continue;
            }
            Windows.Graphics.SizeInt32 next;
            using (f)
            {
                var size = f.ContentSize;
                if (size.Width <= 0 || size.Height <= 0)
                    continue;
                // A full pool can still contain pre-resize frames. Look up
                // the capture size even when surface and content agree.
                var actual = checkedSize ? size : item.Size;
                checkedSize = true;
                if (actual.Width > 0 && actual.Height > 0 && (size.Width != actual.Width || size.Height != actual.Height))
                    next = actual;
                else if (f.Surface.Description.Width != size.Width || f.Surface.Description.Height != size.Height)
                    next = size;
                else
                {
                    // Only the time buffered before this call is missing
                    // from the viewer's local round-trip measurement.
                    var buffered = TimeSpan.FromSeconds(start / (double)Stopwatch.Frequency) - f.SystemRelativeTime;
                    double age = (buffered + Stopwatch.GetElapsedTime(start)).TotalMilliseconds;
                    if (age is > MaxBufferedMs or < -100)
                        continue;
                    var result = await Encode(f, width, Now - (long)Math.Max(0, age), (int)Math.Max(0, Math.Ceiling(buffered.TotalMilliseconds)));
                    quiescent = refreshed;
                    return result;
                }
            }
            pool.Recreate(device, fmt, 2, next);
        }
        throw new IOException("窗口暂时没有新画面");
    }
    async Task<Frame> Encode(Direct3D11CaptureFrame f, int width, long captured, int bufferedMs)
    {
        using var sw = await SoftwareBitmap.CreateCopyFromSurfaceAsync(f.Surface, BitmapAlphaMode.Ignore);
        int w = sw.PixelWidth, h = sw.PixelHeight;
        Require(w > 0 && h > 0 && (long)w * h <= 100_000_000, "窗口尺寸超出范围");
        int length = checked(w * h * 4);
        var bytes = System.Buffers.ArrayPool<byte>.Shared.Rent(length);
        try
        {
            sw.CopyToBuffer(bytes.AsBuffer(0, length));
            var pin = GCHandle.Alloc(bytes, GCHandleType.Pinned);
            try
            {
                using var bmp = new Bitmap(w, h, w * 4, PixelFormat.Format32bppRgb, pin.AddrOfPinnedObject());
                var image = Screen.Encode(bmp, width, hwnd, pid);
                string title = Screen.Caption((nint)hwnd);
                CheckWindow();
                Require(!string.IsNullOrWhiteSpace(title), "暂时无法确认窗口标题");
                return image with
                {
                    Captured = captured,
                    BufferedMs = bufferedMs,
                    Caption = title
                };
            }
            finally { pin.Free(); }
        }
        finally { System.Buffers.ArrayPool<byte>.Shared.Return(bytes, clearArray: true); }
    }
    public void Dispose()
    {
        closed = true;
        item.Closed -= OnClose;
        session.Dispose();
        pool.Dispose();
        device.Dispose();
    }
}

// A pin and a dashboard may be following different windows of the same
// device. Keep at most two live capture sources on this authenticated
// connection. A hidden or paused source never supplies a desktop frame.
internal sealed class Pictures : IDisposable
{
    readonly SemaphoreSlim gate = new(1, 1);
    readonly SemaphoreSlim desktop = new(1, 1);
    readonly Dictionary<(long Window, int Pid), (WindowFeed Feed, long At)> active = [];
    volatile bool disposed;
    internal int ActiveWindows => active.Count;
    void Remove((long Window, int Pid) key)
    {
        if (active.Remove(key, out var old))
            old.Feed.Dispose();
    }
    public async Task<Frame> Grab(long hwnd, int pid, int width)
    {
        if (hwnd == 0)
        {
            // An idle window can wait for a WGC frame. Do not make the
            // desktop or an active controller wait behind that request.
            Require(await desktop.WaitAsync(1800), "桌面采集忙，请稍后重试");
            try
            {
                Require(!disposed, "画面已暂停");
                var image = await Task.Run(() => Screen.Desktop(width));
                Require(!disposed, "画面已暂停");
                return image;
            }
            finally { desktop.Release(); }
        }
        Require(await gate.WaitAsync(1800), "采集忙，请稍后重试");
        var key = (hwnd, pid);
        try
        {
            Require(!disposed, "画面已暂停");
            if (!active.TryGetValue(key, out var source))
            {
                if (active.Count >= 2)
                    Remove(active.MinBy(item => item.Value.At).Key);
                source = (new WindowFeed(hwnd, pid), Environment.TickCount64);
            }
            active[key] = (source.Feed, Environment.TickCount64);
            var result = await source.Feed.Grab(width);
            Require(!disposed, "画面已暂停");
            return result;
        }
        catch { Remove(key); throw; }
        finally { gate.Release(); if (disposed) Cleanup(true); }
    }
    public void Cleanup(bool force = false)
    {
        if (!gate.Wait(0))
            return;
        try
        {
            if (active.Count == 0)
                return;
            long now = Environment.TickCount64;
            foreach (var key in active.Where(it => force || disposed || now - it.Value.At > 4000).Select(it => it.Key).ToArray())
                Remove(key);
        }
        finally { gate.Release(); }
    }
    public void Dispose()
    {
        disposed = true;
        Cleanup(true);
    }
}
