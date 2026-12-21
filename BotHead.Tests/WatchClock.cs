using System.Diagnostics;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using BotHead;
using static BotHead.Ui;
using static BotHead.Util;

internal static partial class Tests
{
    // One intentionally visible, non-activating application for consented
    // window-only tests. No peer connections or access to user documents,
    // clipboard, other windows, input events or captured desktop images.
    static void WatchClock(string name, int seconds, string directory)
    {
        Require(Regex.IsMatch(name, @"\A[A-Za-z][A-Za-z0-9]{2,15}\z") && seconds is >= 45 and <= 45000,
            "指定独立联调时钟编号和运行秒数");
        Require(!Directory.Exists(directory) && !File.Exists(directory), "请使用新的测量目录");
        Directory.CreateDirectory(directory);
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                var app = new Application();
                app.Resources = new ResourceDictionary { Source = new Uri("/BotHead;component/Theme.xaml", UriKind.Relative) };
                using var self = Process.GetCurrentProcess();
                var elapsed = Stopwatch.StartNew();
                long first = Now;
                long previous = -1, lastSave = -1, skipped = 0, most = 0;
                int changes = 0, minimized = 0;
                double length = seconds * 1000d;
                var window = new Window
                {
                    Title = "BotHead · 小屏时钟 · " + name,
                    Width = 534,
                    Height = 326,
                    ResizeMode = ResizeMode.CanMinimize,
                    WindowStartupLocation = WindowStartupLocation.CenterScreen,
                    ShowActivated = false
                };
                Dark(window);
                var clock = Text("", 56, "Ink", true);
                clock.FontFamily = new FontFamily("Consolas");
                var till = Text("", 13, "Sub");
                var pulses = new UniformGrid { Columns = 12, Rows = 1 };
                Border[] bars = Enumerable.Range(0, 12).Select(_ => new Border
                {
                    Height = 16, Margin = new(2, 0, 2, 0), CornerRadius = new CornerRadius(4)
                }).ToArray();
                foreach (var bar in bars) pulses.Children.Add(bar);
                var heading = Docked(Tag("每秒更新", "Green", "#1C3934").DockAt(Dock.Right),
                    Text("小屏时钟    /    " + name, 17, "Ink", true));
                var count = Text("", 15, "Blue", true);
                var row = Docked(count.DockAt(Dock.Right), clock);
                var body = Stack(heading, row.Space(0, 9), pulses.Space(-2, 10, -2), Rule().Space(0, 21),
                    Docked(Btn("结束测试", window.Close, "Quiet").DockAt(Dock.Right),
                        Stack(till, Text("独立的单窗口测试，关掉本窗口即可结束。", 12, "Sub").Space(0, 3))).Space(0, 17));
                body.Margin = new Thickness(24);
                window.Content = body;
                string journal = Path.Combine(directory, "clock.jsonl");
                void Write(bool end)
                {
                    self.Refresh();
                    var record = new
                    {
                        at = Now, first, seconds, elapsedMs = elapsed.ElapsedMilliseconds,
                        changes, skipped, most, minimized,
                        handles = self.HandleCount, privateMiB = self.PrivateMemorySize64 / 1048576,
                        cpuMs = (long)self.TotalProcessorTime.TotalMilliseconds,
                        final = end, reached = elapsed.ElapsedMilliseconds >= length
                    };
                    string json = JsonSerializer.Serialize(record);
                    File.AppendAllText(journal, json + "\n");
                    if (end) File.WriteAllText(Path.Combine(directory, "complete.json"), json);
                    lastSave = record.elapsedMs;
                }
                void Refresh()
                {
                    long ms = elapsed.ElapsedMilliseconds;
                    if (ms >= length)
                    {
                        window.Close();
                        return;
                    }
                    long tick = ms / 1000;
                    if (tick == previous) return;
                    var delta = tick - previous - 1;
                    skipped += delta;
                    most = Math.Max(most, delta);
                    previous = tick;
                    changes++;
                    if (window.WindowState == WindowState.Minimized) minimized++;
                    var now = DateTimeOffset.Now;
                    clock.Text = now.ToString("HH:mm:ss");
                    count.Text = "第 " + changes.ToString("N0") + " 次";
                    till.Text = "预计 " + now.AddMilliseconds(length - ms).ToString("MM/dd HH:mm:ss") + " 自动结束";
                    for (int i = 0; i < bars.Length; i++)
                    {
                        long step = (tick + bars.Length - i) % bars.Length;
                        bars[i].Background = Brush(step == 0 ? "Green" : step == 1 ? "#3A9A7C" :
                            step < 4 ? "#276351" : step < 7 ? "#203E36" : "Tile");
                    }
                    if (lastSave < 0 || ms - lastSave >= 30000)
                        Write(false);
                }
                var timer = Ui.Timer(250, Refresh);
                window.Closed += (_, _) => { timer.Stop(); Write(true); };
                Refresh();
                app.Run(window);
                Console.WriteLine("Window clock closed · " + changes + " changes · " + skipped + " skipped");
            }
            catch (Exception ex) { failure = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (failure != null) throw failure;
    }
}
