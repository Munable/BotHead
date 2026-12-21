using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using static BotHead.Ui;
using Forms = System.Windows.Forms;

namespace BotHead;

internal sealed class DesktopApp : Application
{
    readonly Studio studio;
    readonly CancellationTokenSource stop = new();
    readonly Dashboard window;
    readonly SafetyBar safety;
    readonly Forms.NotifyIcon tray;
    public bool ShuttingDown;
    internal static string TrayStatus(string owner, string watching, bool paused, bool reserved, int online)
    {
        if (owner != "")
            return "正在接管本机  ·  " + Short(owner, 38);
        if (paused)
            return "本机画面已暂停共享";
        if (watching != "")
            return "近 4 秒查看本机  ·  " + Short(watching, 68);
        return (reserved ? "已留给自己  ·  " : "") + online + " 台电脑在线";
    }
    public static int Launch(bool outbound, bool lab = false, bool trayOnly = false)
    {
        using var mutex = new Mutex(true, @"Local\BotHead-Desktop", out bool only);
        if (!only)
        {
            Bridge.Send("show", new()).GetAwaiter().GetResult();
            return 0;
        }
        using var host = new Studio(Home);
        RenderingChoice.Apply(host.Store.Read(s => s.SoftwareRendering));
        var app = new DesktopApp(host, lab, outbound);
        host.Start(outbound);
#if BOTHEAD_LAB
        if (lab && outbound && Lab.Surface != null)
            return app.Run(Lab.Surface);
#endif
        return trayOnly ? app.Run() : app.Run(app.window);
    }
    DesktopApp(Studio host, bool lab, bool outbound)
    {
        Resources = new ResourceDictionary { Source = new Uri("Theme.xaml", UriKind.Relative) };
        ShutdownMode = ShutdownMode.OnExplicitShutdown;
        studio = host;
        void CheckDesktop() => studio.Previews.SetDesktop(!studio.Network.Sleeping && Screen.Available());
        CheckDesktop();
        var desktopCheck = Timer(240, CheckDesktop);
        Appearance.Shared.FollowWindows(this, studio.Store.Read(s => s.AppTheme));
        window = new Dashboard(studio, this);
        safety = new SafetyBar(studio.Control);
        var menu = new Forms.ContextMenuStrip();
        var summary = menu.Items.Add("机器脑壳");
        summary.Enabled = false;
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add("打开机器脑壳", null, (_, _) => Restore());
        void Recent()
        {
            if (ShuttingDown || !window.IsEnabled)
                return;
            window.ShowNotices();
            Restore();
        }
        menu.Items.Add("工作通知", null, (_, _) => Recent());
        var localViews = menu.Items.Add(studio.Previews.ActionLabel, null, (_, _) =>
        {
            try { studio.Previews.Pause(!studio.Previews.Paused); }
            catch (Exception ex) { Report(ex); }
        });
        localViews.ToolTipText = "本机看其他电脑的画面。暂停会交还键鼠，工作仍继续。";
        menu.Items.Add("本机共享", null, (_, _) => SharingPanel.Show(studio));
        var power = menu.Items.Add("保持唤醒", null, (_, _) => PowerPanel.Show(studio.Power));
        studio.Power.Start();
        void PowerChanged(object sender, Microsoft.Win32.PowerModeChangedEventArgs args)
        {
            if (args.Mode == Microsoft.Win32.PowerModes.StatusChange)
                studio.Power.Refresh();
            else
            {
                bool sleeping = args.Mode == Microsoft.Win32.PowerModes.Suspend;
                studio.SleepChanged(sleeping);
                Dispatcher.BeginInvoke(DispatcherPriority.Send, () =>
                {
                    // Clear old frames even if both events were queued while
                    // the local UI thread was stopped.
                    studio.Previews.SetDesktop(false);
                    if (!sleeping)
                        CheckDesktop();
                });
            }
        }
        Microsoft.Win32.SystemEvents.PowerModeChanged += PowerChanged;
        Exit += (_, _) =>
        {
            Microsoft.Win32.SystemEvents.PowerModeChanged -= PowerChanged;
            studio.Power.Dispose();
        };
        var pins = new Forms.ToolStripMenuItem("置顶小屏");
        menu.Items.Add(pins);
        var hidePins = pins.DropDownItems.Add("暂时隐藏小屏", null, (_, _) => window.TogglePins());
        pins.DropDownItems.Add("精简显示到主屏右侧", null, (_, _) => window.GatherPins(false, true));
        pins.DropDownItems.Add("精简显示到主屏左侧", null, (_, _) => window.GatherPins(true, true));
        pins.DropDownItems.Add("关闭全部置顶小屏", null, (_, _) => window.ClosePins());
        var reclaim = menu.Items.Add("立即收回控制", null, (_, _) => studio.Control.Release());
        var sharing = menu.Items.Add("暂停本机共享", null, (_, _) =>
        {
            try
            {
                studio.PauseSharing(!studio.Store.Read(s => s.SharingPaused));
            }
            catch (Exception ex) { Report(ex); }
        });
        var reserve = menu.Items.Add("留给自己", null, (_, _) =>
        {
            try
            {
                studio.SetReserved(!studio.Store.Read(s => s.Reserved));
            }
            catch (Exception ex) { Report(ex); }
        });
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add("退出 BotHead", null, (_, _) => Quit());
        var icons = new TrayIcons(Math.Clamp(Forms.SystemInformation.SmallIconSize.Width, 16, 64));
        tray = new Forms.NotifyIcon { Text = "BotHead · 机器脑壳", Icon = icons.Image(TrayState.Default), Visible = true, ContextMenuStrip = menu };
        void UpdateTray()
        {
            var (paused, reserved) = studio.Store.Read(s => (s.SharingPaused, s.Reserved));
            string owner = studio.Control.Owner;
            var audience = studio.Audience();
            var icon = icons.Image(TrayIcons.State(owner, paused, audience.Visible));
            if (!ReferenceEquals(icon, tray.Icon))
                tray.Icon = icon;
            string label = TrayStatus(owner, audience.Labels, paused, reserved, studio.Network.Online.Count(link => studio.IsFresh(link.Peer.Id)));
            string text = "BotHead  ·  " + label;
            if (tray.Text != text)
                tray.Text = text;
            if (summary.Text != label)
                summary.Text = label;
            sharing.Text = paused ? "恢复本机共享" : "暂停本机共享";
            localViews.Text = studio.Previews.ActionLabel;
            var wake = studio.Power.View;
            power.Text = "保持唤醒    " + wake.Label;
            power.ToolTipText = wake.Detail;
            reserve.Text = reserved ? "恢复接单" : "留给自己";
            reclaim.Enabled = owner != "";
            pins.Available = window.PinCount > 0;
            if (pins.Available)
            {
                pins.Text = "置顶小屏    " + window.PinCount;
                hidePins.Text = window.PinAction;
            }
        }
        var indicator = Timer(1100, UpdateTray);
        UpdateTray();
        menu.Opening += (_, _) => UpdateTray();
        tray.DoubleClick += (_, _) => Restore();
        // Windows may deliver a click from an older notification. Show the
        // receipt list without opening a native application or starting a feed.
        tray.BalloonTipClicked += (_, _) => Recent();
        studio.ShowRequested = () => Dispatcher.BeginInvoke(Restore);
        studio.StopRequested = () => Dispatcher.InvokeAsync(() => Quit(true)).Task;
        studio.ShowController = name => Dispatcher.InvokeAsync(() =>
        {
            Require(studio.Control.Owner == name, "控制已交还");
            safety.Update(name);
        }, DispatcherPriority.Send).Task;
        studio.Control.Changed += owner =>
        {
            if (owner == "")
                Dispatcher.BeginInvoke(DispatcherPriority.Send, () =>
                {
                    if (!studio.Control.Busy)
                        safety.Update("");
                });
        };
        studio.Notice += job => Dispatcher.BeginInvoke(() =>
        {
            if (ShuttingDown)
                return;
            var alert = studio.Store.Read(s => WorkNotice.Describe(s, studio.Identity.Key, job));
            if (alert == null)
                return;
            if (alert.Chime)
                System.Media.SystemSounds.Asterisk.Play();
            tray.ShowBalloonTip(4000, alert.Title, alert.Body, alert.Attention ? Forms.ToolTipIcon.Warning : Forms.ToolTipIcon.Info);
        });
        studio.Codex.Journal.Finished += record => Dispatcher.BeginInvoke(() =>
        {
            if (ShuttingDown)
                return;
            if (record.Run.Result != "interrupted" && studio.Store.Read(s => s.Sound))
                System.Media.SystemSounds.Asterisk.Play();
            tray.ShowBalloonTip(4000, "BotHead  ·  本机 Codex " + record.Run.Label,
                "可从工作通知返回原生对话", Forms.ToolTipIcon.Info);
        });
        studio.Network.Confirm = pair => Dispatcher.InvokeAsync(() => Dialogs.Confirm(window, pair)).Task;
        var bridge = new Bridge(studio) { LabMode = lab };
        _ = Task.Run(() => Fire(() => bridge.Listen(stop.Token), ex => { if (!stop.IsCancellationRequested) studio.Store.Note("原生对话入口失败 " + ex.Message); }));
        DispatcherUnhandledException += (_, e) =>
        {
            e.Handled = true;
            studio.Store.Note("窗口异常 · " + e.Exception.Message);
            studio.Control.Release();
            Report(e.Exception);
        };
        Exit += (_, _) => { desktopCheck.Stop(); indicator.Stop(); stop.Cancel(); tray.Visible = false; tray.Dispose(); menu.Dispose(); icons.Dispose(); };
        SessionEnding += (_, _) => { ShuttingDown = true; studio.Control.Release(); };
#if BOTHEAD_LAB
        if (lab)
            Lab.Attach(studio, window, outbound);
#endif
    }
    void Restore()
    {
        window.Show();
        if (window.WindowState == WindowState.Minimized)
            window.WindowState = WindowState.Normal;
        window.Activate();
    }
    public void Quit(bool lab = false)
    {
        if (studio.Queue.Active && !lab)
        {
            MessageBox.Show(window, "还有本机工作在执行或待确认。关闭看板将继续在托盘运行，工作结束后可退出。", "BotHead");
            return;
        }
        ShuttingDown = true;
        studio.Control.Release();
        Shutdown();
    }
}
