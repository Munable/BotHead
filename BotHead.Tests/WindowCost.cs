using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Controls;
using System.Windows.Threading;
using BotHead;
using static BotHead.Util;

internal static partial class Tests
{
    // No screen, network, or input. Compare creating a hidden native host with
    // the cost of binding a root visual, building the dashboard and closing it.
    static void CheckWindows(int count, bool targets = false, bool standby = false, bool visible = false, bool lifetime = false)
    {
        Require(count is >= 10 and <= 300, "次数应为 10 到 300");
        Exception? error = null;
        var thread = new Thread(() =>
        {
            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            app.Resources = new ResourceDictionary { Source = new Uri("/BotHead;component/Theme.xaml", UriKind.Relative) };
            app.Dispatcher.BeginInvoke(async () =>
            {
                try
                {
                    if (lifetime)
                        await SurfaceLifetime(count);
                    else if (visible)
                        await DisplayCost(count);
                    else
                        await MeasureWindowKinds(count, targets, standby);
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
            throw new InvalidOperationException("独立窗口测试失败", error);
    }
    static async Task MeasureWindowKinds(int count, bool targets, bool standby)
    {
        using var current = Process.GetCurrentProcess();
        var path = Path.Combine(Path.GetTempPath(), "BotHead-Tests", Id());
        using var host = new Studio(path, Free());
        var desktop = Application.Current.Dispatcher;
        HwndSource BuildSurface(bool soft, bool wide)
        {
            int w = wide ? 1440 : 400, h = wide ? 900 : 290;
            var src = new HwndSource(new HwndSourceParameters("BotHead surface fixture", w, h)
            {
                WindowStyle = unchecked((int)0x80000000),
                UsesPerPixelOpacity = false
            });
            if (soft)
                src.CompositionTarget.RenderMode = RenderMode.SoftwareOnly;
            return src;
        }
        using var retained = targets || standby ? BuildSurface(false, false) : null;
        if (standby)
        {
            retained!.RootVisual = Ui.Box(Ui.Text("留在托盘的合成窗口"));
            ((FrameworkElement)retained.RootVisual).UpdateLayout();
        }
        void Cycle(string mode)
        {
            if (targets)
            {
                bool reuse = mode == "reuse";
                bool wide = mode.EndsWith("-wide");
                using var transient = reuse ? null : BuildSurface(mode.StartsWith("software"), wide);
                var target = transient ?? retained!;
                var view = Ui.Box(Ui.Stack(Ui.Text("BotHead  /  本机测试", 16, "Ink", true), Ui.Text("接收画面中")));
                target.SizeToContent = SizeToContent.WidthAndHeight;
                view.Width = wide ? 1440 : 400;
                view.Height = wide ? 900 : 290;
                target.RootVisual = view;
                view.UpdateLayout();
                target.RootVisual = null;
                return;
            }
            if (mode == "idle")
                return;
            if (mode == "raw")
            {
                using var source = new HwndSource(new HwndSourceParameters("BotHead empty", 315, 210)
                {
                    WindowStyle = unchecked((int)0x80000000),
                    UsesPerPixelOpacity = false
                });
                return;
            }
            if (mode == "native")
            {
                var window = new Window { Width = 390, Height = 276, ShowInTaskbar = false, ShowActivated = false };
                _ = new WindowInteropHelper(window).EnsureHandle();
                window.Close();
                return;
            }
            if (mode is "panel" or "edit" or "wide" or "wide-edit" or "button")
            {
                var layout = new Grid();
                if (mode is "edit" or "wide-edit")
                    layout.Children.Add(new TextBox { Text = "测试输入框" });
                if (mode == "button")
                    layout.Children.Add(new Button { Content = "空白" });
                using var surface = new TestSurface(new Window { Content = layout }, mode is "panel" or "edit" ? 390 : 826, mode is "panel" or "edit" ? 276 : 529);
                surface.Content.UpdateLayout();
                return;
            }
            var dashboard = new Dashboard(host, () => true, () => { }) { Addresses = () => "192.0.2.14" };
            if (mode == "tree")
            {
                dashboard.ShowPage(1);
                dashboard.Close();
                return;
            }
            using var desk = new TestSurface(dashboard, mode == "small" ? 390 : 826, mode == "small" ? 276 : 529);
            dashboard.ShowPage(mode == "history" ? 1 : 0);
            desk.Content.UpdateLayout();
        }
        async Task<(int Handles, uint Gdi, uint User, int Threads, long Private, long Resident, long Managed)> Stats()
        {
            await desktop.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            await Task.Delay(180);
            GC.Collect();
            GC.WaitForPendingFinalizers();
            await Task.Delay(180);
            GC.Collect();
            current.Refresh();
            return (current.HandleCount, GetGuiResources(current.Handle, 0), GetGuiResources(current.Handle, 1), current.Threads.Count, current.PrivateMemorySize64 / 1024, current.WorkingSet64 / 1024, GC.GetGCMemoryInfo().TotalCommittedBytes / 1024);
        }
        var groups = targets ? new[] { "system", "software", "reuse", "software-wide", "system-wide", "reuse", "system" } :
            new[] { "idle", "raw", "native", "panel", "wide", "edit", "wide-edit", "button", "tree", "overview", "small", "history", "panel", "idle" };
        foreach (string mode in groups)
        {
            for (int i = 0; i < 6; i++)
            {
                Cycle(mode);
                await Task.Delay(20);
            }
            var prior = WindowResources.Counts();
            var start = await Stats();
            for (int i = 0; i < count; i++)
            {
                Cycle(mode);
                await Task.Delay(26);
                if (i % 10 == 9)
                {
                    await desktop.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
                    current.Refresh();
                    Require(current.PrivateMemorySize64 < 1100L * 1024 * 1024, "窗口测试已达到内存上限");
                }
            }
            var end = await Stats();
            var histogram = WindowResources.Counts().Zip(prior, (a, b) => a - b).ToArray();
            Console.WriteLine(JsonSerializer.Serialize(new
            {
                mode,
                count,
                before = start.Handles,
                after = end.Handles,
                delta = end.Handles - start.Handles,
                gdi = end.Gdi,
                user = end.User,
                threads = end.Threads,
                extra = end.Threads - start.Threads,
                histogram,
                privateKiB = end.Private,
                changeKiB = end.Private - start.Private,
                residentKiB = end.Resident,
                managedKiB = end.Managed
            }));
        }
    }
}
