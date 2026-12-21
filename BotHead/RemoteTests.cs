using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using static BotHead.Ui;
namespace BotHead;

// The lab target only accepts a click on its proof button and F8 while it is foreground.
internal sealed class TestSurface : Window
{
    readonly Button proof;
    readonly TextBlock counter;
    readonly TextBlock result;
    int clicks, keys;
    public long StillUntil;
    nint handle;
    int x, y;
    int targetX, targetY;
    [DllImport("user32.dll")] static extern nint WindowFromPoint(System.Drawing.Point point);
    public TestSurface()
    {
        Title = "BotHead • LAN TEST / " + Machine;
        Topmost = true;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Width = 680;
        Height = 440;
        ResizeMode = ResizeMode.NoResize;
        Dark(this);
        var time = Text("", 46, "Green", true);
        counter = Text("等待控制验证", 15, "Sub", true);
        result = Text("按验证按钮查看本机交班卡", 14, "Sub", false, true);
        proof = Btn("验证点击   /   F8", () => { clicks++; Refresh(); }, "Positive");
        proof.Height = 62;
        proof.FontSize = 19;
        PreviewKeyDown += (_, e) => { if (e.Key == Key.F8) { keys++; Refresh(); e.Handled = true; } };
        var state = Text("两机联调期间，请保留此窗口。鼠标移开可收回控制。", 13, "Sub");
        var inside = Stack(Text("BOTHEAD     /     LAN TEST", 15, "Sub", true), Text(Machine, 26, "Ink", true).Space(0, 10), time.Space(0, 2, 0, 18),
            proof, counter.Space(0, 14), result.Space(0, 10), state.Space(0, 12));
        Content = Box(inside, 32);
        var timer = Timer(100, () => time.Text = Environment.TickCount64 < StillUntil ? "STATIC  /  TEST" : DateTime.Now.ToString("HH:mm:ss.f"));
        Closed += (_, _) => { timer.Stop(); handle = 0; };
        Loaded += (_, _) => { handle = new WindowInteropHelper(this).Handle; };
        Closing += (_, _) => { if (Lab.Surface == this) Lab.Surface = null; };
        ContentRendered += (_, _) => { Activate(); proof.Focus(); };
    }
    void Refresh()
    {
        counter.Text = $"鼠标点击   {clicks}      ·      F8 按键   {keys}";
        string path = Path.Combine(Home, "Projects", "BotHead-Lab", "shift-note.txt");
        if (File.Exists(path) && new FileInfo(path).Length < 512)
        {
            var lines = File.ReadAllLines(path);
            if (lines.Length >= 3 && lines[1] == "BH-MCP-AG-AB-01")
                result.Text = "交班卡  /  " + string.Join("    ", lines.Take(3));
        }
    }
    public object Report(string host)
    {
        var p = proof.PointToScreen(new Point(proof.ActualWidth / 2, proof.ActualHeight / 2));
        var r = Screen.Area;
        Screen.GetCursorPos(out var cursor);
        targetX = (int)Math.Round(p.X);
        targetY = (int)Math.Round(p.Y);
        x = (int)Math.Round((p.X - r.Left) * 65535 / r.Width);
        y = (int)Math.Round((p.Y - r.Top) * 65535 / r.Height);
        return new
        {
            product = result.Text.Contains("BH-AF-02"),
            hwnd = (long)handle,
            pid = Environment.ProcessId,
            x,
            y,
            clicks,
            keys,
            host,
            foreground = (long)Screen.GetForegroundWindow(),
            cursorX = cursor.X,
            cursorY = cursor.Y,
            visible = Exposed(),
            active = handle != 0 && Screen.GetForegroundWindow() == handle
        };
    }
    bool Exposed() => handle != 0 && Screen.IsWindowVisible(handle) && !Screen.IsIconic(handle)
        && WindowFromPoint(new(targetX, targetY)) == handle;
    public void Guard(Stroke? e = null)
    {
        // The mouse can click the exposed middle of our own test button, even
        // before Windows has activated this window. No keys until focus is proven.
        bool foreground = handle != 0 && Screen.GetForegroundWindow() == handle;
        if (e == null)
        {
            Require(Exposed() || foreground, "测试窗口被遮挡");
            return;
        }
        Require(e switch
        {
            { Kind: "move" } => e.X == x && e.Y == y && Exposed(),
            { Kind: "press" or "release" } => e.Code == 1 && Exposed() && Screen.GetCursorPos(out var p)
                && Math.Abs(p.X - targetX) <= 2 && Math.Abs(p.Y - targetY) <= 2 && WindowFromPoint(p) == handle,
            { Kind: "down" or "up" } => foreground && e.Code == 119,
            _ => false
        }, "测试仅允许在可见的联调按钮上点击，F8 需要前台焦点");
    }
}
internal static partial class Lab
{
    public static async Task<object> Bandwidth(Link link, int count)
    {
        Require(count is >= 2 and <= 50, "取样数无效");
        var before = await link.Call("fixture");
        long hwnd = before["hwnd"]!.GetValue<long>();
        int pid = before.Num("pid");
        Require(hwnd != 0 && pid > 0, "缺少联调窗口");
        var samples = new List<long>();
        int unchanged = 0, total = 0, comparison = 0, prior = 0;
        long at = 0;
        string known = "";
        for (int i = 0; i < count; i++)
        {
            long start = Environment.TickCount64;
            var frame = (await link.Call("frame", new
            {
                hwnd,
                pid,
                width = 800,
                known
            }, 6)).As<Frame>();
            Require(frame.Window == hwnd && frame.Pid == pid && frame.Captured > at, "未确认新帧");
            if (frame.Jpeg.Length > 0)
            {
                prior = frame.Jpeg.Length;
                known = Hash(frame.Jpeg);
            }
            else
            {
                Require(known != "" && known == frame.Unchanged, "复用图像不匹配");
                unchanged++;
            }
            at = frame.Captured;
            total += frame.Jpeg.Length;
            comparison += prior;
            samples.Add(Environment.TickCount64 - start);
            await Task.Delay(170);
        }
        var after = await link.Call("fixture");
        bool untouched = new[] { "foreground", "cursorX", "cursorY", "clicks", "keys" }.All(k => JsonNode.DeepEquals(before[k], after[k]));
        samples.Sort();
        return new
        {
            count,
            unchanged,
            total,
            comparison,
            medianMs = samples[count / 2],
            worstMs = samples[^1],
            untouched
        };
    }
    public static async Task<object> Profile(Link link, int width, int count)
    {
        Require(count is > 0 and <= 60 && width is >= 320 and <= 2560, "参数无效");
        var before = await link.Call("fixture");
        var values = new List<long>();
        long bytes = 0;
        for (int i = 0; i < count; i++)
        {
            long start = Environment.TickCount64;
            var d = (await link.Call("frame", new
            {
                hwnd = 0,
                pid = 0,
                width
            })).As<Frame>();
            Require(d.Jpeg.Length > 0 && d.W > 0, "画面缺失");
            values.Add(Environment.TickCount64 - start);
            bytes += d.Jpeg.Length;
            await Task.Delay(40);
        }
        var after = await link.Call("fixture");
        values.Sort();
        bool untouched = new[] { "foreground", "cursorX", "cursorY", "clicks", "keys" }.All(k => JsonNode.DeepEquals(before[k], after[k]));
        return new
        {
            count,
            width,
            jpeg = bytes / count,
            p50 = values[count / 2],
            p95 = values[(int)Math.Floor((count - 1) * .95)],
            worst = values[^1],
            untouched
        };
    }
    public static async Task<object> TestRemote(Link link, string mode)
    {
        var before = await link.Call("fixture");
        long hwnd = before["hwnd"]!.GetValue<long>();
        int pid = before.Num("pid");
        var windows = (await link.Call("windows"))["items"].As<ViewTarget[]>();
        Require(windows.Any(w => w.Hwnd == hwnd && w.Process == pid && w.Title.StartsWith("BotHead • LAN TEST")), "未找到联调窗口");
        async Task<Frame> Frame(bool single = false)
        {
            var f = (await link.Call("frame", new
            {
                hwnd = single ? hwnd : 0,
                pid = single ? pid : 0,
                width = 900
            }, 6)).As<Frame>();
            Require(f.Jpeg.Length > 1000, "画面为空");
            return f;
        }
        var screen = await Frame();
        if (mode == "frames")
        {
            var watch = Stopwatch.StartNew();
            var single = await Frame(true);
            await Task.Delay(500);
            var second = await Frame(true);
            var after = await link.Call("fixture");
            bool untouched = new[] { "foreground", "cursorX", "cursorY", "clicks", "keys" }.All(k => JsonNode.DeepEquals(before[k], after[k]));
            return new
            {
                screen.W,
                screen.H,
                bytes = screen.Jpeg.Length,
                singleW = single.W,
                singleH = single.H,
                singleBytes = single.Jpeg.Length,
                windowChanged = Hash(single.Jpeg) != Hash(second.Jpeg),
                untouched,
                ms = watch.ElapsedMilliseconds,
                active = before.Flag("active")
            };
        }
        if (mode == "peek")
            return new
            {
                active = before.Flag("active"),
                visible = before.Flag("visible"),
                owner = before.Str("host"),
                clicks = before.Num("clicks"),
                keys = before.Num("keys")
            };
        Require(mode == "control" || mode == "drop" || mode == "privacy", "未识别的联调动作");
        Require(before.Flag("visible"), "联调按钮被遮挡，取消测试");
        var lease = await link.Call("acquire", new
        {
            proof = screen.Proof
        });
        var token = lease.Str("token");
        try
        {
            var confirm = await link.Call("fixture");
            Require(confirm.Flag("visible") && confirm.Str("host") != "", "联调按钮被遮挡或尚未获得控制");
            if (mode == "privacy")
            {
                var start = Environment.TickCount64;
                var prior = (await link.Call("status")).As<Device>();
                Device last;
                do
                {
                    await Task.Delay(100);
                    last = (await link.Call("status")).As<Device>();
                } while (!last.SharingPaused && Environment.TickCount64 - start < 2700);
                async Task<bool> Denies(string op, object args)
                {
                    try
                    {
                        await link.Call(op, args, 3);
                        return false;
                    }
                    catch (InvalidOperationException) { return true; }
                }
                var stopped = link.AwaitingViewStatus(prior.ViewRevision);
                var frames = await Denies("frame", new
                {
                    hwnd = 0,
                    pid = 0,
                    width = 800
                });
                var windowList = await Denies("windows", new
                {
                });
                var heartbeat = await Denies("input", new
                {
                    token,
                    sequence = 1,
                    events = Array.Empty<Stroke>()
                });
                return new
                {
                    prior = prior.Allowed.View,
                    last.SharingPaused,
                    stopped,
                    frames,
                    windowList,
                    heartbeat,
                    released = last.Controller == "",
                    jobs = last.Allowed.Jobs,
                    ms = Environment.TickCount64 - start
                };
            }
            bool secondDenied = false;
            try
            {
                var second = await Frame();
                await link.Call("acquire", new
                {
                    proof = second.Proof
                });
            }
            catch (InvalidOperationException) { secondDenied = true; }
            if (mode == "drop")
            {
                link.Dispose();
                return new
                {
                    wasControlling = true,
                    disconnected = true,
                    secondDenied
                };
            }
            Stroke[] move = [new("move", confirm.Num("x"), confirm.Num("y"))];
            await link.Call("input", new
            {
                token,
                sequence = 1,
                events = move
            });
            await Task.Delay(70);
            Stroke[] click = [new("press", Code: 1), new("release", Code: 1)];
            await link.Call("input", new
            {
                token,
                sequence = 2,
                events = click
            });
            await Task.Delay(280);
            var focus = await link.Call("fixture");
            Require(focus.Flag("active") && focus.Num("clicks") == before.Num("clicks") + 1, "专用窗口未确认点击和焦点，不测试键盘");
            Stroke[] events = [new("down", Code: 119), new("up", Code: 119)];
            await link.Call("input", new
            {
                token,
                sequence = 3,
                events
            });
            await Task.Delay(280);
            var check = await link.Call("fixture");
            await link.Call("release", new
            {
                token
            });
            bool denied = false;
            try
            {
                await link.Call("input", new
                {
                    token,
                    sequence = 4,
                    events
                });
            }
            catch (InvalidOperationException) { denied = true; }
            var after = await link.Call("fixture");
            return new
            {
                operatorName = check.Str("host"),
                focus = focus.Flag("active"),
                mouse = check.Num("clicks") == before.Num("clicks") + 1,
                keyboard = check.Num("keys") == before.Num("keys") + 1,
                actualNote = check.Flag("product"),
                denied,
                secondDenied,
                readOnly = after.Str("host") == "" &&
                after.Num("clicks") == check.Num("clicks") && after.Num("keys") == check.Num("keys")
            };
        }
        finally { if (link.Live) await link.Call("release", new { token }); }
    }
}
