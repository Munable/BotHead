using BotHead;
using System.IO;
using System.Windows.Controls;

internal static partial class Tests
{
    static async Task WindowReviewChecks(string root, string folder)
    {
        var win = new ViewTarget(43, 33, "灯塔海岸 · 镜头清单", "Codex");
        var born = win with
        {
            ProcessBorn = 1
        };
        Check(ViewerRoute.Recheck(born, [born with { ProcessBorn = 2 }]) == null &&
            ViewerRoute.Recheck(born, [win]) == null &&
            ViewerRoute.Recheck(born, [born with { Foreground = true }]) != null,
            "复核单窗时进程重建或启动时间丢失都要重选，前台变化无影响");
        using var studio = new Studio(Path.Combine(root, "lookup"), Free());
        studio.Network.Confirm = _ => Task.FromResult<Access?>(new(true, true, true));
        using var a = new PatternPeer(Path.Combine(root, "lookup-peer"), true);
        await Task.Delay(150);
        await a.Join(studio);
        await Until(() => studio.IsFresh(a.Key));
        var little = new Mini(studio, studio.Store.Find(a.Key)!, win, PreviewPace.Smooth);
        using var mini = new TestSurface(little, 330, 234);
        var feed = little.Preview;
        bool Blank() => !feed.Fresh && feed.Proof == "" && mini.Frames.All(f => f.Source == null);
        await Until(() => a.Count >= 3 && feed.Fresh);
        Check(a.Lookups == 1 && feed.Target == win, "单窗首帧先核对窗口，连续取帧只读一次窗口表");
        int changes = 0;
        feed.CaptionChanged += _ => changes++;
        a.WindowTitle = "第二幕 · 镜头清单";
        win = win with
        {
            Title = a.WindowTitle
        };
        await Until(() => feed.Fresh && feed.Target == win);
        Check(a.Lookups == 1 && changes == 1 && feed.ScopeLabel == a.WindowTitle && feed.Proof == "",
            "连续观看同一个窗口时文件名随帧变化，未额外扫描且无接管凭据");
        var first = feed.Last;
        a.Disconnect();
        await Until(() => !studio.IsFresh(a.Key) && Blank());
        await a.Reconnect(studio);
        await Until(() => feed.Fresh && feed.Last > first);
        Check(a.Lookups == 2 && !feed.NeedsWindow && feed.Target == win, "单窗断线重连复核通过后恢复只读原窗口");

        a.Disconnect();
        await Until(() => !studio.IsFresh(a.Key) && Blank());
        int before = a.Count;
        long stamp = feed.Last;
        a.WindowTitle = "新项目 · 任务清单";
        await a.Reconnect(studio);
        await Until(() => feed.NeedsWindow);
        await Task.Delay(1300);
        Check(Blank() && feed.Last == stamp && a.Count == before && a.Lookups == 3 && feed.Target == win &&
            Elements(mini.Content).OfType<Button>().Any(b => b.IsVisible && b.Content is "重新选窗  ▾"),
            "断线后同进程同窗口换标题停取帧，保留时间且要求重选，未回退整机");
        mini.Save(folder, "mini-reselect");
        feed.SetTarget(win with
        {
            Title = a.WindowTitle
        });
        await Until(() => feed.Fresh);
        Check(!feed.NeedsWindow && feed.Target.Hwnd == win.Hwnd && a.Lookups == 4, "重选新标题后恢复原有单窗范围");
        feed.SetPace(PreviewPace.Paused);
        a.WindowHidden = true;
        await Task.Delay(220);
        before = a.Count;
        feed.SetPace(PreviewPace.Smooth);
        await Until(() => feed.Detail.Contains("原窗口未显示"));
        Check(Blank() && a.Count == before && !feed.NeedsWindow, "暂时隐藏的单窗清除画面并等候原窗口");
        mini.Save(folder, "mini-absent");
        a.WindowHidden = false;
        await Until(() => feed.Fresh, 6600);
        Check(feed.Target.Hwnd == win.Hwnd && a.Lookups == 6, "原窗口重新出现后复核成功再取帧");

        feed.SetPace(PreviewPace.Paused);
        await Task.Delay(220);
        before = a.Count;
        a.HoldList = new(TaskCreationOptions.RunContinuationsAsynchronously);
        feed.SetPace(PreviewPace.Smooth);
        await Until(() => a.Lookups == 7);
        feed.SetPace(PreviewPace.Paused);
        a.HoldList.SetResult();
        await Task.Delay(420);
        Check(Blank() && a.Count == before && a.Unexpected == 0, "迟到的窗口核对不越过暂停，也不请求键鼠或控制");
        a.HoldList = new(TaskCreationOptions.RunContinuationsAsynchronously);
        feed.SetPace(PreviewPace.Smooth);
        await Until(() => a.Lookups == 8);
        a.WindowTitle = "又一个项目 · 未选择";
        a.HoldList.SetResult();
        await Until(() => feed.NeedsWindow);
        Check(Blank() && a.Count == before + 1 && feed.Target.Title != a.WindowTitle && changes == 1,
            "列表与首帧之间切换文档时丢弃新图，不套用旧窗口标题");
    }
}
