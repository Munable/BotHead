using System.Diagnostics;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Threading;
using static BotHead.Util;

internal static partial class Tests
{
    // Distinguish repeated hidden sources from retained managed content.
    // Empty panels only. No BotHead windows, work, input, network or frames.
    static async Task SurfaceLifetime(int count)
    {
        Require(count is >= 10 and <= 32, "样本数应为 10 到 32");
        using var process = Process.GetCurrentProcess();
        static HwndSource Make(int width, int height) => new(new HwndSourceParameters("BotHead blank fixture", width, height)
        {
            WindowStyle = unchecked((int)0x80000000),
            UsesPerPixelOpacity = false
        });
        static void Attach(HwndSource surface, int width, int height)
        {
            var blank = new Grid { Width = width, Height = height };
            surface.SizeToContent = SizeToContent.WidthAndHeight;
            surface.RootVisual = blank;
            blank.UpdateLayout();
        }
        long baseline = 0;
        async Task Measure(string stage)
        {
            await Application.Current.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            GC.Collect();
            GC.WaitForPendingFinalizers();
            await Task.Delay(220);
            GC.Collect();
            process.Refresh();
            long current = process.PrivateMemorySize64 / 1024;
            Console.WriteLine(JsonSerializer.Serialize(new
            {
                stage,
                count,
                privateKiB = current,
                changeKiB = baseline == 0 ? 0 : current - baseline,
                residentKiB = process.WorkingSet64 / 1024,
                managedKiB = GC.GetGCMemoryInfo().TotalCommittedBytes / 1024,
                handles = process.HandleCount,
                gdi = GetGuiResources(process.Handle, 0),
                user = GetGuiResources(process.Handle, 1),
                software = System.Windows.Media.RenderOptions.ProcessRenderMode == RenderMode.SoftwareOnly
            }));
            baseline = current;
        }
        async Task Batch(string stage, HwndSource? reuse = null, bool attach = true, int w = 968, int h = 544)
        {
            for (int i = 0; i < count; i++)
            {
                process.Refresh();
                Require(process.PrivateMemorySize64 < 850L * 1024 * 1024, "停止空白窗口测试，已达到内存上限");
                using var temp = reuse == null ? Make(w, h) : null;
                var src = reuse ?? temp!;
                if (attach)
                    Attach(src, w, h);
                await Task.Delay(85);
                src.RootVisual = null;
            }
            await Measure(stage);
        }
        // Compare keeping a presentation source alive and releasing the
        // last one. Repeat the sample in a fresh WPF app for software mode.
        await Measure("start");
        await Batch("warm");
        await Batch("unanchored");
        using (var anchor = Make(330, 234))
        {
            Attach(anchor, 330, 234);
            await Measure("anchor");
            await Batch("raw", attach: false);
            await Batch("half-width", w: 484);
            await Batch("blank");
            using (var panel = Make(968, 544))
            {
                Attach(panel, 968, 544);
                await Measure("panel");
                await Batch("rebind", panel);
            }
            await Batch("blank-again");
            await Task.Delay(2800);
            await Measure("idle");
            anchor.RootVisual = null;
        }
        await Measure("closed");
        await Task.Delay(2800);
        await Measure("settled");
        await Batch("unanchored-again");
    }
}
