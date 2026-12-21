using BotHead;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using static BotHead.Util;

internal static partial class Tests
{
    // Explicit interactive smoke test, scoped exclusively to a window owned by this process.
    static void LiveWindow()
    {
        Exception? error = null;
        var thread = new Thread(() =>
        {
            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            var label = new TextBlock
            {
                Text = "BotHead   /   A",
                FontSize = 36,
                Foreground = Brushes.Aquamarine,
                Margin = new Thickness(28)
            };
            var window = new Window
            {
                Title = "BotHead • Capture test",
                Width = 420,
                Height = 240,
                Background = Brushes.Black,
                ShowActivated = false,
                ResizeMode = ResizeMode.NoResize,
                Content = label
            };
            window.ContentRendered += async (_, _) =>
            {
                try
                {
                    await Task.Delay(800);
                    long handle = new WindowInteropHelper(window).Handle;
                    using var feed = new WindowFeed(handle, Environment.ProcessId);
                    var samples = new List<BotHead.Frame>();
                    for (int i = 0; i < 12; ++i)
                    {
                        if (i == 6)
                        {
                            label.Text = "BotHead   /   B";
                            label.Foreground = Brushes.Orange;
                        }
                        await Task.Delay(i % 3 == 0 ? 480 : 185);
                        long start = Environment.TickCount64;
                        var frame = await feed.Grab(800);
                        Check(frame.Window == handle && frame.Pid == Environment.ProcessId && frame.Jpeg.Length > 500 &&
                            (samples.Count == 0 || samples[^1].Captured < frame.Captured),
                            $"窗口独立采集 · {Environment.TickCount64 - start} ms · {Hash(frame.Jpeg)[..10]}");
                        samples.Add(frame);
                    }
                    Check(Hash(samples[1].Jpeg) == Hash(samples[5].Jpeg) && Hash(samples[5].Jpeg) != Hash(samples[8].Jpeg) &&
                        Hash(samples[8].Jpeg) == Hash(samples[11].Jpeg), "静止窗口连续采集，恢复变化后可见");
                    window.Hide();
                    try
                    {
                        await feed.Grab(800);
                        throw new Exception("Hidden capture");
                    }
                    catch (InvalidOperationException) { Check(true, "已隐藏窗口停止采集"); }
                }
                catch (Exception ex) { error = ex; }
                finally { window.Close(); app.Shutdown(); }
            };
            app.Run(window);
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (error != null)
            throw error;
    }
}
