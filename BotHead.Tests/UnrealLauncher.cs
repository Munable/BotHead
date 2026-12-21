using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using static BotHead.Util;

internal static partial class Tests
{
    // Only in the test executable. A visible, local button launches our lab game
    // as its ordinary child. Never forces foreground, clicks UE, or hooks input.
    static void StartUnrealWindow(string executable, int appId, string label, int frames, int seconds, int cap)
    {
        string engine = Path.GetFullPath(executable);
        Require(engine.EndsWith(@"\Engine\Binaries\Win64\UnrealEditor.exe", StringComparison.OrdinalIgnoreCase) && File.Exists(engine), "Expected UnrealEditor");
        string project = Path.Combine(Home, "Projects", "BotHead-Lab", "UE-BotHead");
        string file = Path.Combine(project, "BotHeadView.uproject");
        Require(File.Exists(file) && Regex.IsMatch(label, @"^[A-Za-z0-9_]{2,36}\z") && frames is >= 300 and <= 50000 && seconds is >= 25 and <= 900 && cap is >= 30 and <= 160, "Invalid lab run");
        Require(!File.Exists(Path.Combine(project, "Saved", "BotHead", label + ".jsonl")), "Run already exists");
        Exception? error = null;
        var thread = new Thread(() =>
        {
            var app = new Application();
            var button = new Button
            {
                Content = "启动 BotHead 测试场景",
                FontSize = 17,
                Height = 52,
                FontWeight = FontWeights.SemiBold,
                Background = new SolidColorBrush(Color.FromRgb(37, 100, 211)),
                Foreground = Brushes.White,
                BorderThickness = new Thickness(0),
                Margin = new Thickness(0, 20, 0, 0)
            };
            var info = new TextBlock
            {
                Text = $"独立项目 BotHeadView  ·  {frames:N0} 帧，限 {cap} FPS\n仅记录性能与前台切换次数，不采集键盘内容。",
                Foreground = new SolidColorBrush(Color.FromRgb(61, 76, 98)),
                FontSize = 14,
                LineHeight = 23
            };
            var panel = new StackPanel { Margin = new Thickness(28) };
            panel.Children.Add(new TextBlock
            {
                Text = "机器脑壳    /    UE 只读观看测试",
                FontSize = 21,
                FontWeight = FontWeights.SemiBold,
                Margin = new Thickness(0, 0, 0, 14)
            });
            panel.Children.Add(info);
            panel.Children.Add(button);
            var window = new Window
            {
                Title = "BotHead · UE 观看测试 · " + label,
                Width = 430,
                SizeToContent = SizeToContent.Height,
                WindowStartupLocation = WindowStartupLocation.CenterScreen,
                ResizeMode = ResizeMode.NoResize,
                Content = panel
            };
            bool started = false;
            var timeout = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMinutes(3) };
            timeout.Tick += (_, _) => { timeout.Stop(); if (!started) window.Close(); };
            timeout.Start();
            button.Click += async (_, _) =>
            {
                if (started)
                    return;
                if (!window.IsActive)
                {
                    info.Text = "请在此窗口处于前台时启动。";
                    return;
                }
                started = true;
                timeout.Stop();
                button.IsEnabled = false;
                try
                {
                    Require(Process.GetProcessesByName("UnrealEditor").Length == 0, "Another editor is running");
                    var start = new ProcessStartInfo(engine) { UseShellExecute = false, WorkingDirectory = project };
                    foreach (string arg in new[]{file,"/Engine/Maps/Templates/Template_Default","-game","-windowed",
                        "-ResX=1280","-ResY=720","-ForceRes","-unattended","-nosplash","-nosound","-NoP4",
                        "-csvCompression=0",$"-csvCaptureFrames={frames}",$"-seconds={seconds}",
                        $"-ExecCmds=t.MaxFPS {cap},stat fps,stat unit",$"-LOG=BHView-{label}.log"})
                        start.ArgumentList.Add(arg);
                    using var process = Process.Start(start) ?? throw new InvalidOperationException("Launch failed");
                    Console.WriteLine("Launched BotHeadView " + label + "  " + process.Id);
                    button.Content = "测试中，结束后自动关闭";
                    await ObserveUnreal(process.Id, appId, label);
                    await process.WaitForExitAsync();
                    Console.WriteLine("BotHeadView exit " + process.ExitCode);
                }
                catch (Exception ex) { error = ex; }
                finally { window.Close(); }
            };
            app.Run(window);
            if (!started)
                error = new InvalidOperationException("No test launched");
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (error != null)
            throw error;
    }
}
