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
    readonly bool production;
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
        using var mutex = new Mutex(true, DesktopInstall.DesktopMutex, out bool only);
        if (!only)
        {
            if(trayOnly)return 0;
            try
            {
                var reply=Bridge.Send("showStation", new()).GetAwaiter().GetResult();
                if(reply.Flag("ok"))return 0;
            }
            catch { /* Previous desktops do not recognize the new workbench. */ }
            if(!trayOnly)MessageBox.Show("已有 BotHead 在运行，但没有响应工作台请求。请先确认旧版任务已完成，从托盘退出旧版后再打开。","BotHead");
            return 1;
        }
        using var host = new Studio(Home);
        if(!lab)host.Hub!.EnableResources();
        using var background = new StudioWorker(host.Hub!.Vault,quotaOnly:true,canRefresh:()=>host.Hub.HostSelected);
        RenderingChoice.Apply(host.Store.Read(s => s.SoftwareRendering));
        var app = new DesktopApp(host, lab, outbound);
        host.Start(outbound);
#if BOTHEAD_LAB
        if (lab && outbound && Lab.Surface != null)
            return app.Run(Lab.Surface);
#endif
        if (trayOnly)return app.Run();
#if BOTHEAD_LAB
        if(lab)
        {
            var window=new Dashboard(host,app);
            Lab.Attach(host,window,outbound);
            return app.Run(window);
        }
#endif
        app.Workbench();
        return app.Run();
    }
    DesktopApp(Studio host, bool lab, bool outbound)
    {
        Resources = new ResourceDictionary { Source = new Uri("Theme.xaml", UriKind.Relative) };
        ShutdownMode = ShutdownMode.OnExplicitShutdown;
        studio = host;
        production=!lab;
        Appearance.Shared.FollowWindows(this,studio.Store.Read(s=>s.AppTheme));
        var menu=new Forms.ContextMenuStrip();
        var summary=menu.Items.Add("BotHead");
        summary.Enabled=false;
        menu.Items.Add("打开 BotHead",null,(_,_)=>Workbench());
        var pause=menu.Items.Add("暂停共享",null,(_,_)=>studio.SetReserved(!studio.Store.Read(s=>s.Reserved)));
        menu.Items.Add(new Forms.ToolStripSeparator());
        if(!lab && DesktopInstall.IsInstalled)
        {
            var login=new Forms.ToolStripMenuItem("登录 Windows 后运行");
            menu.Items.Add(login);
            menu.Opening+=(_,_)=>login.Checked=File.Exists(DesktopInstall.Login);
            login.Click+=(_,_)=>{try{DesktopInstall.Link(DesktopInstall.Login,Exe,true,!login.Checked);}catch(Exception error){Report(error);}};
        }
        menu.Items.Add("退出 BotHead",null,(_,_)=>Quit());
        var icons=new TrayIcons(Math.Clamp(Forms.SystemInformation.SmallIconSize.Width,16,64));
        tray=new Forms.NotifyIcon {Text="BotHead", Icon=icons.Image(TrayState.Default), Visible=true, ContextMenuStrip=menu};
        void RefreshTray()
        {
            var hub=studio.Hub!;
            bool host=hub.HostSelected;
            bool reserved=studio.Store.Read(s=>s.Reserved);
            int online=studio.Network.Online.Count(l=>studio.IsFresh(l.Peer.Id) && hub.CanSend(l.Peer.Id));
            string label=host?"主机  ·  "+online+" 台可见设备":
                reserved?"已暂停共享":hub.FirstStart?"正在查找主机":
                studio.IsFresh(hub.Plan.Controller)?"已连接主机":"等待主机上线";
            pause.Available=!host;pause.Text=reserved?"恢复共享":"暂停共享";
            if(summary.Text!=label){summary.Text=label;tray.Text="BotHead  ·  "+label;}
        }
        var indicator=Timer(2200,RefreshTray);
        RefreshTray();
        menu.Opening+=(_,_)=>RefreshTray();
        tray.DoubleClick+=(_,_)=>Workbench();
        tray.BalloonTipClicked+=(_,_)=>Workbench(showTasks:true);
        studio.ShowRequested=studio.OpenStation=()=>Dispatcher.BeginInvoke(Workbench);
        studio.Hub!.Finished+=work=>Dispatcher.BeginInvoke(()=>
        {
            if(ShuttingDown || work.Receiving)return;
            string note=studio.Store.Read(s=>s.PrivateNotices)?"在使用记录中查看结果":work.Title+" · "+work.Note;
            tray.ShowBalloonTip(3500,"BotHead  ·  "+work.Label,Short(note,160),
                work.State=="failed"?Forms.ToolTipIcon.Warning:Forms.ToolTipIcon.Info);
        });
        studio.Power.Start();
        void Changed(object sender,Microsoft.Win32.PowerModeChangedEventArgs args)
        {
            if(args.Mode==Microsoft.Win32.PowerModes.StatusChange)studio.Power.Refresh();
            else studio.SleepChanged(args.Mode==Microsoft.Win32.PowerModes.Suspend);
        }
        Microsoft.Win32.SystemEvents.PowerModeChanged+=Changed;
        Exit+=(_,_)=>Microsoft.Win32.SystemEvents.PowerModeChanged-=Changed;
        var bridge = new Bridge(studio) { LabMode = lab };
        _ = Task.Run(() => Fire(() => bridge.Listen(stop.Token), ex => { if (!stop.IsCancellationRequested) studio.Store.Note("原生对话入口失败 " + ex.Message); }));
        DispatcherUnhandledException += (_, e) =>
        {
            e.Handled = true;
            studio.Store.Note("窗口异常 · " + e.Exception.Message);
            studio.Control.Release();
            Report(e.Exception);
        };
        Exit += (_, _) => { indicator.Stop(); stop.Cancel(); tray.Visible = false; tray.Dispose(); menu.Dispose(); icons.Dispose(); };
        SessionEnding += (_, _) => { ShuttingDown = true; studio.Control.Release(); };
    }
    internal void Workbench() => Workbench(false);
    void Workbench(bool showTasks)
    {
        var primary = Windows.OfType<ResourceWindow>().FirstOrDefault(w=>w.IsStation);
        if(primary==null) primary=new ResourceWindow(studio.Hub!.Vault,station:studio)
            {ConnectDefault=production?Integration.ConnectMissing:null};
        primary.Show();
        if(showTasks)primary.ShowTasks();
        if(primary.WindowState==WindowState.Minimized)primary.WindowState=WindowState.Normal;
        primary.Activate();
    }
    public void Quit(bool lab = false)
    {
        if ((studio.Queue.Active || studio.Hub?.Occupied==true) && !lab)
        {
            MessageBox.Show("还有本机工作在执行或待确认。关闭窗口即可让程序继续在托盘运行。", "BotHead");
            return;
        }
        ShuttingDown = true;
        studio.Control.Release();
        Shutdown();
    }
}
