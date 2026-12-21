using System.Diagnostics;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using BotHead;
using static BotHead.Util;
using G = System.Drawing;

internal static partial class Tests
{
    // A visible, non-activating window fed only by generated JPEG images.
    // CompositionTarget.Rendering indicates a WPF render tick, not scan-out.
    static void DrawCost(int seconds)
    {
        Require(seconds is >= 4 and <= 120, "请指定 4 至 120 秒");
        Exception? error = null;
        var thread = new Thread(() =>
        {
            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            app.Resources = new ResourceDictionary { Source = new Uri("/BotHead;component/Theme.xaml", UriKind.Relative) };
            app.Dispatcher.BeginInvoke(async () =>
            {
                try
                {
                    await TestDraw(seconds);
                }
                catch (Exception ex) { error = ex; }
                finally { app.Shutdown(); }
            });
            app.Run();
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (error != null)
            throw new InvalidOperationException("合成画面性能测量失败", error);
    }
    static async Task TestDraw(int seconds)
    {
        using var current = Process.GetCurrentProcess();
        var image = new Image { Stretch = Stretch.Uniform, SnapsToDevicePixels = true };
        RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.LowQuality);
        var area = SystemParameters.WorkArea;
        var window = new Window
        {
            Title = "BotHead · 合成预览性能测试",
            ShowActivated = false,
            ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.CenterScreen,
            Width = Math.Min(1700, area.Width * 0.86),
            Height = Math.Min(1000, area.Height * 0.86),
            Content = image
        };
        Ui.Dark(window);
        var patterns = await Task.Run(() =>
        {
            using var bitmap = new G.Bitmap(1600, 900);
            using var g = G.Graphics.FromImage(bitmap);
            using var font = new G.Font("Microsoft YaHei UI", 54, G.FontStyle.Bold, G.GraphicsUnit.Pixel);
            using var brush = new G.Drawing2D.LinearGradientBrush(new G.Rectangle(0, 0, 1600, 900),
                G.Color.FromArgb(24, 71, 74), G.Color.FromArgb(18, 28, 43), 25f);
            var list = new List<BotHead.Frame>();
            for (int i = 0; i < 32; i++)
            {
                g.FillRectangle(brush, 0, 0, 1600, 900);
                g.DrawString("BotHead   /   窗口性能测试", font, G.Brushes.White, 116, 210);
                g.DrawString("合成画面     ·     自动关闭", font, G.Brushes.Aquamarine, 116, 329);
                for (int j = 0; j < 32; j++)
                    g.FillRectangle(j == i ? G.Brushes.White : G.Brushes.Turquoise, 124 + j * 41, 550, 32, j == i ? 78 : 52);
                list.Add(Screen.Encode(bitmap, 1600, 0, 0));
            }
            return list.ToArray();
        });
        int published = 0, observed = 0, distinct = 0;
        void Tick(object? sender, EventArgs args)
        {
            if (published != observed)
            {
                observed = published;
                distinct++;
            }
        }
        var source = new ViewTarget(0, 0, "合成");
        async Task ShowFrame()
        {
            var frame = patterns[published % patterns.Length];
            var data = await Task.Run(() => LiveFrames.DecodeSample(frame, source, null, Stopwatch.GetTimestamp()));
            image.Source = data.Image;
            published++;
        }
        CompositionTarget.Rendering += Tick;
        window.Show();
        try
        {
            for (int i = 0; i < 15; i++)
            {
                await ShowFrame();
                await Task.Delay(44);
            }
            foreach (int fps in new[] { 4, 16 })
            {
                var laps = new List<double>();
                var baseline = published;
                int count = distinct;
                var prev = current.TotalProcessorTime;
                var clock = Stopwatch.StartNew();
                for (int i = 0; i < seconds * fps && window.IsVisible; i++)
                {
                    double target = i * 1000d / fps;
                    int delay = (int)Math.Round(target - clock.Elapsed.TotalMilliseconds);
                    if (delay > 0)
                        await Task.Delay(delay);
                    await ShowFrame();
                    laps.Add(clock.Elapsed.TotalMilliseconds - target);
                }
                int left = (int)(seconds * 1000 - clock.Elapsed.TotalMilliseconds);
                if (left > 0)
                    await Task.Delay(left);
                current.Refresh();
                double runtime = clock.Elapsed.TotalSeconds;
                var dpi = VisualTreeHelper.GetDpi(image);
                Require(laps.Count == seconds * fps, "预览测试窗口已提前关闭");
                Console.WriteLine(JsonSerializer.Serialize(new
                {
                    mode = RenderOptions.ProcessRenderMode.ToString(),
                    requested = fps,
                    seconds = runtime,
                    sent = published - baseline,
                    observed = distinct - count,
                    w = (int)(image.ActualWidth * dpi.DpiScaleX),
                    h = (int)(image.ActualHeight * dpi.DpiScaleY),
                    p95ReadyMs = Math.Round(laps.Order().ElementAt((int)Math.Ceiling(laps.Count * .95) - 1), 1),
                    cpuOfCore = Math.Round((current.TotalProcessorTime - prev).TotalSeconds * 100 / runtime, 2),
                    privateMiB = current.PrivateMemorySize64 / 1048576
                }));
            }
        }
        finally { CompositionTarget.Rendering -= Tick; window.Close(); }
    }
}
