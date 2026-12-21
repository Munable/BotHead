using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Threading;
using System.Text.Json;
using BotHead;
using static BotHead.Util;

internal static partial class Tests
{
    // Window.Show and ContentRendered matter here. A disconnected HwndSource
    // can allocate a backbuffer without ever presenting one. Compare the two
    // paths in the same WPF app. No desktop, network, clipboard or input.
    static async Task DisplayCost(int count)
    {
        Require(count is >= 10 and <= 32, "实窗测试限 10 到 32 次");
        using var self = Process.GetCurrentProcess();
        var d = Application.Current.Dispatcher;
        var area = SystemParameters.WorkArea;
        int width = (int)Math.Min(968, area.Width * .73), height = (int)Math.Min(545, area.Height * .73);
        int activation = 0;
        Window Panel()
        {
            var note = Ui.Stack(Ui.Text("BotHead    ·    窗口显示测试", 20, "Ink", true),
                Ui.Text("仅使用本机合成内容。测试结束后自动关闭。", 14, "Sub").Space(0, 8));
            note.HorizontalAlignment = HorizontalAlignment.Center;
            note.VerticalAlignment = VerticalAlignment.Center;
            var surface = new Window
            {
                Title = "BotHead · 窗口显示测试",
                WindowStyle = WindowStyle.None,
                ResizeMode = ResizeMode.NoResize,
                ShowInTaskbar = false,
                ShowActivated = false,
                Focusable = false,
                WindowStartupLocation = WindowStartupLocation.Manual,
                Left = area.Left + (area.Width - width) / 2,
                Top = area.Top + (area.Height - height) / 2,
                Width = width,
                Height = height,
                Background = Ui.Brush("Pane"),
                Content = Ui.Box(note)
            };
            surface.Activated += (_, _) => activation++;
            return surface;
        }
        async Task<(long Private, long Resident, long Managed, int Handles, int Gdi)> Cost()
        {
            await d.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            GC.Collect();
            GC.WaitForPendingFinalizers();
            await Task.Delay(260);
            GC.Collect();
            self.Refresh();
            return (self.PrivateMemorySize64 / 1024, self.WorkingSet64 / 1024, GC.GetGCMemoryInfo().TotalCommittedBytes / 1024,
                self.HandleCount, (int)GetGuiResources(self.Handle, 0));
        }
        var anchor = Panel();
        anchor.Show();
        await Task.Delay(290);
        anchor.Hide();
        var id = new WindowInteropHelper(anchor).Handle;
        try
        {
            foreach (var mode in new[] { "present", "present-switch", "present-software", "present", "hidden", "hidden-switch", "hidden-software" })
            {
                bool hidden = mode.StartsWith("hidden");
                bool swap = mode.EndsWith("switch"), software = mode.EndsWith("software");
                int rendered = 0;
                Window? last = null;
                async Task Cycle()
                {
                    HwndSource Target(Window w) => (HwndSource)PresentationSource.FromVisual(w)!;
                    var w = Panel();
                    if (hidden)
                    {
                        using var surface = new HwndSource(new HwndSourceParameters("BotHead testing", width, height)
                        {
                            WindowStyle = unchecked((int)0x80000000),
                            UsesPerPixelOpacity = false
                        });
                        if (software)
                            surface.CompositionTarget.RenderMode = RenderMode.SoftwareOnly;
                        var visual = (FrameworkElement)w.Content;
                        w.Content = null;
                        visual.Width = width;
                        visual.Height = height;
                        surface.SizeToContent = SizeToContent.WidthAndHeight;
                        surface.RootVisual = visual;
                        visual.UpdateLayout();
                        await Task.Delay(150);
                        if (swap)
                            surface.CompositionTarget.RenderMode = RenderMode.SoftwareOnly;
                        surface.RootVisual = null;
                        w.Close();
                        return;
                    }
                    bool done = false;
                    if (software)
                        w.SourceInitialized += (_, _) => Target(w).CompositionTarget.RenderMode = RenderMode.SoftwareOnly;
                    if (swap)
                        w.Closing += (_, _) => Target(w).CompositionTarget.RenderMode = RenderMode.SoftwareOnly;
                    w.ContentRendered += (_, _) => { if (!done) rendered++; done = true; };
                    w.Show();
                    await Until(() => done, 3000);
                    // Keep the same area covered so the user sees one static panel.
                    last?.Close();
                    last = w;
                    await Task.Delay(230);
                }
                for (int i = 0; i < 3; i++)
                    await Cycle();
                var start = await Cost();
                for (int i = 0; i < count; i++)
                {
                    self.Refresh();
                    Require(self.PrivateMemorySize64 < 1080L * 1024 * 1024 && activation == 0, "已停止窗口测量");
                    await Cycle();
                }
                var end = await Cost();
                last?.Close();
                Require(id != IntPtr.Zero && (new WindowInteropHelper(anchor)).Handle == id, "对照窗口被释放");
                Console.WriteLine(JsonSerializer.Serialize(new
                {
                    mode,
                    count,
                    rendered,
                    activation,
                    width,
                    height,
                    privateKiB = end.Private,
                    changeKiB = end.Private - start.Private,
                    residentKiB = end.Resident,
                    managedKiB = end.Managed,
                    delta = end.Handles - start.Handles,
                    gdi = end.Gdi - start.Gdi
                }));
            }
        }
        finally { anchor.Close(); }
    }
}
