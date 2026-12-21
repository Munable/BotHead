using BotHead;
using static BotHead.Util;

internal static partial class Tests
{
    static async Task OpeningCases(Studio receiver, Link peer)
    {
        var done = new Job(Id(), peer.Peer.Id, new("new", "lab", "第一轮", "检查"), "done", "原始回复", Now, Now, Guid.NewGuid().ToString(), Id());
        var app = done with
        {
            Request = done.Request with
            {
                Client = "antigravity"
            }
        };
        var older = Obj(new
        {
            requested = true,
            done.Thread
        }).As<ThreadOpening>().For(done);
        Check(older.Requested && !older.WindowSeen && !older.ThreadSeen && older.Display.Contains("尚未确认"),
            "旧版仅回报深链请求，不将请求推断为窗口或会话已打开");
        Check(Denied(() => older.For(done with { Thread = Id() })) && Denied(() => (older with { Requested = false }).For(done)),
            "打开回执需要同一个线程和有效请求");
        int calls = 0;
        void Guard() => receiver.RequireThreadAccess(done, peer);
        var waiting = await ThreadOpening.Observe(done.Thread, Guard, () => { calls++; return false; }, 3, 1);
        Check(!waiting.WindowSeen && calls == 3, "等待窗口有上限，超时仍可查看现场");
        calls = 0;
        var visible = await ThreadOpening.Observe(done.Thread, Guard, () => ++calls == 2, 4, 1);
        var claimed = visible with
        {
            ThreadSeen = true
        };
        Check(calls == 2 && visible.WindowSeen && !claimed.For(done).ThreadSeen && claimed.For(done).Display.Contains("确认当前线程"),
            "已存在的 Codex 窗口和错误的确认字段均不能证明选中原线程");
        Check(claimed.For(app).ThreadSeen && !(claimed with
        {
            WindowSeen = false
        }).For(app).ThreadSeen,
            "Antigravity 必须同时确认窗口和原线程");
        var confirmed = done with { Root = receiver.Store.Root, NativeProject = Guid.NewGuid().ToString() };
        var request = visible with { LocatedJob = confirmed.Id, LocatedProject = confirmed.NativeProject };
        Check(request.For(confirmed).Display.Contains("核对原项目") && !request.For(confirmed).ThreadSeen &&
            request.For(confirmed).Display.Contains("确认当前线程") &&
            (request with { WindowSeen = false }).For(confirmed).Display.Contains("尚未确认桌面窗口"),
            "Codex 账号和项目定位不等于窗口或标签页已打开");
        Check(Denied(() => request.For(confirmed with { Id = Id() })) &&
            Denied(() => request.For(confirmed with { NativeProject = Id() })) && Denied(() => request.For(app)) &&
            (request with { LocatedProject = "" }).For(done).Display.Contains("缺少项目号"),
            "原线程打开回执不能移到其他任务、项目或客户端，旧记录单独标明");
        var list = Obj(new
        {
            data = new[] { new { id = confirmed.Thread, cwd = confirmed.Root, projectId = confirmed.NativeProject } }
        });
        var empty = Obj(new { data = Array.Empty<string>() });
        int hits = 0;
        Check(await ThreadLocation.Visible(old =>
        {
            hits++;
            return Task.FromResult(old ? empty : list);
        }, confirmed.Thread, confirmed.Root, confirmed.NativeProject) && hits == 1,
            "当前账号已有对应原线程时不再读取归档清单");
        hits = 0;
        Check(await ThreadLocation.Visible(old =>
        {
            hits++;
            return Task.FromResult(old ? list : empty);
        }, confirmed.Thread, confirmed.Root, confirmed.NativeProject) && hits == 2 &&
            !await ThreadLocation.Visible(_ => Task.FromResult(empty), confirmed.Thread, confirmed.Root, confirmed.NativeProject),
            "只核对指定的已归档编号，两次均缺失时不切换会话");
        Check(Denied(() => ThreadLocation.Listed(list, confirmed.Thread, confirmed.Root, Id())) &&
            Denied(() => ThreadLocation.Listed(list, Guid.NewGuid().ToString(), confirmed.Root, confirmed.NativeProject)) &&
            Denied(() => ThreadLocation.Listed(list, confirmed.Thread, System.IO.Path.Combine(confirmed.Root, "other"), confirmed.NativeProject)) &&
            Denied(() => ThreadLocation.Listed(Obj(new { data = new[] { 1, 2 } }), confirmed.Thread, confirmed.Root, confirmed.NativeProject)) &&
            Denied(() => ThreadLocation.Listed(Obj(new { nextCursor = "next", data = Array.Empty<int>() }), confirmed.Thread, confirmed.Root, confirmed.NativeProject)),
            "当前账号的项目、目录、编号、分页或唯一性异常时停止定位");
        Check(Denied(() => receiver.RequireThreadAccess(done with { Owner = Id() }, peer)), "其他发起方不能请求打开这条原会话");
        receiver.BeginProjectBinding();
        Check(Denied(Guard) && Denied(receiver.BeginProjectBinding) && receiver.Queue.Controlled(),
            "关联项目时阻止另一项桌面切换和调度");
        receiver.EndProjectBinding();
        int looked = 0;
        bool denied = false;
        try
        {
            await ThreadOpening.Observe(done.Thread, Guard, () => { looked++; receiver.SetReserved(true); return false; }, 3, 1);
        }
        catch (InvalidOperationException) { denied = true; }
        finally { receiver.SetReserved(false); }
        Check(denied && looked == 1, "等待窗口时改为自用，下一步停止");
        receiver.PauseSharing(true);
        Check(Denied(Guard), "暂停共享时也不允许远端请求切换原生窗口");
        receiver.PauseSharing(false);
        Guard();
    }
}
