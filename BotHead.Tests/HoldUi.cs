using BotHead;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using static BotHead.Ui;

internal static partial class Tests
{
    // A finite manual/input-device check of WPF's actual press/release routing.
    // No viewer, no OS input path. The callback only counts local requests.
    static async Task HoldUi(Studio studio, PatternPeer pattern)
    {
        using var feed = new MonitorFeed(studio, pattern.Key, false);
        feed.Begin();
        int stage = 0, downs = 0, clicks = 0, accepted = 0, returns = 0, refreshed = 0;
        bool active = false;
        var done = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var peer = studio.Store.Find(pattern.Key)!;
        var entry = new ControlEntry(studio, peer, feed, false, intent =>
        {
            if (intent == null)
                returns++;
            else
                accepted++;
            return Task.CompletedTask;
        }, release: () => active);
        Button button = entry.Button;
        button.Width = 186;
        button.Height = 48;
        button.HorizontalAlignment = HorizontalAlignment.Center;
        var hint = Text("等待合成画面", 17, "Ink", true);
        hint.TextAlignment = TextAlignment.Center;
        var start = new Button { Content = "开始演练", IsEnabled = false, Width = 186, Height = 48 };
        button.Visibility = Visibility.Collapsed;
        var window = new Window
        {
            Title = "BotHead · 按住接管联调",
            Width = 680,
            Height = 510,
            ResizeMode = ResizeMode.NoResize,
            WindowStartupLocation = WindowStartupLocation.CenterScreen,
            Background = Brush("Back"),
            Content = Docked(Stack(Text("合成桌面    ·    只计数，不连接真实控制", 16, "Green", true),
                hint.Space(0, 9, 0, 12)).DockAt(Dock.Top), new Grid { Children = { start, button } }.Space(0, 12, 0, 6).DockAt(Dock.Bottom), feed.View).Space(24, 18, 24, 18)
        };
        void Fail(string reason)
        {
            Console.WriteLine(reason);
            done.TrySetResult(false);
        }
        start.Click += (_, _) =>
        {
            if (!feed.Fresh)
                return;
            window.Activate();
            entry.Refresh();
            start.Visibility = Visibility.Collapsed;
            button.Visibility = Visibility.Visible;
            hint.Text = "第一步    按住接管一秒后松开";
        };
        window.Closed += (_, _) => done.TrySetResult(false);
        button.PreviewMouseLeftButtonDown += async (_, _) =>
        {
            if (++downs != stage + 1)
            {
                Fail("重复按下");
                return;
            }
            if (stage != 0 && stage != 2)
                return;
            if (stage == 0)
            {
                studio.Previews.SetDesktop(false);
                studio.Previews.SetDesktop(true);
                try { await Until(() => feed.Fresh, 2400); }
                catch { Fail("没有恢复新画面"); return; }
            }
            else
            {
                // Simulated stop between pressing and releasing the same button.
                await Task.Delay(135);
                active = false;
            }
            if (!button.IsPressed)
            {
                Fail("状态变化前已经松手");
                return;
            }
            entry.Refresh();
            if (button.IsEnabled && button.IsPressed)
                refreshed++;
            hint.Text = "状态已变化，请松开";
        };
        button.Click += async (_, _) =>
        {
            int n = ++clicks;
            await Task.Delay(100);
            Console.WriteLine($"Click {n}, after {refreshed} changes while pressed, invoked {accepted}, released {returns}.");
            if (n != downs || n != stage + 1 || accepted != (n == 1 ? 0 : n < 4 ? 1 : 2) ||
                returns != (n == 5 ? 1 : 0) || refreshed != (n < 3 ? 1 : 2) || pattern.Unexpected != 0)
            {
                Fail("操作次数与预期不符");
                return;
            }
            stage++;
            if (stage == 5)
            {
                done.TrySetResult(true);
                return;
            }
            if (stage is 2 or 4)
            {
                active = true;
                SetIconText(button, "\uE8D7", "交还  Esc", "Red");
                button.Style = (Style)window.FindResource("Danger");
                entry.Refresh();
            }
            hint.Text = stage switch
            {
                1 => "第二步    单击接管",
                2 => "第三步    按住交还一秒后松开",
                3 => "第四步    单击接管",
                _ => "第五步    单击交还"
            };
        };
        try
        {
            window.Show();
            await Until(() => feed.Fresh, 5500);
            hint.Text = "画面就绪，选择开始演练";
            start.IsEnabled = true;
            var result = await Task.WhenAny(done.Task, Task.Delay(180000));
            Check(result == done.Task && done.Task.Result && pattern.Unexpected == 0 && !feed.Controlling,
                "五次指针按压，跨状态松手两次都未触发，正常点击两次接管一次交还，全部仅在内存中计数");
        }
        finally { if (window.IsVisible) window.Close(); }
    }
}
