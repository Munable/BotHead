using BotHead;
using static BotHead.Util;

internal static partial class Tests
{
    static void NoticeCases(string root)
    {
        using var studio = new Studio(Path.Combine(root, "notice"), Free());
        var now = Now;
        var peer = new Friend("desk", "机器", "127.0.0.1", new(true), "desktop");
        var ticket = new Ticket("one", "lab", "通知测试", "核对通知");
        var job = new Job("late", "peer", ticket, "running", "", now - 21600000, now - 21600000, "thread", "turn");
        studio.Store.Change(s =>
        {
            s.Jobs.Add(job.Id, job);
            for (int i = 1; i <= 40; i++)
            {
                var id = "short" + i;
                s.Jobs.Add(id, job with
                {
                    Id = id,
                    Thread = "thread-" + i,
                    Turn = "turn-" + i,
                    State = "done",
                    Created = now - i * 30000,
                    Updated = now - i * 30000 + 100
                });
            }
        });
        var events = new List<Job>();
        int ended = 0;
        studio.Notice += events.Add;
        studio.Ended += _ => ended++;
        studio.Queue.Update(job.Id, j => j with { State = "waiting" });
        studio.Queue.Update(job.Id, j => j with { Reason = "仍在等待", LastConfirmed = Now });
        Check(ended == 0 && events.Count == 1 && WorkNotice.Waiting(events[0]) && !WorkNotice.Sound(events[0]),
            "等待原生应用只提醒一次，心跳更新不会发出完成提示");
        studio.Queue.Update(job.Id, j => j with { State = "running" });
        studio.Queue.Update(job.Id, j => j with { State = "waiting" });
        var done = studio.Queue.Update(job.Id, j => j with { State = "done" });
        studio.Queue.Update(job.Id, j => j with { Reason = "补足结束记录" });
        Check(ended == 1 && events.Count == 3 && WorkNotice.Sound(events[^1]), "再次等待可再次提示，真正结束和事后更新只发一次完成通知");
        Check(studio.Status().Jobs is { Length: 30 } latest && latest[0].Id == job.Id && !latest.Any(j => j.Id == "short30"),
            "先开始后结束的六小时任务在最新三十条结果中排首位");
        Check(!WorkNotice.Sound(done with
        {
            State = "rejected"
        }) && !WorkNotice.Sound(done with
        {
            State = "cancelled"
        }) &&
            !WorkNotice.Sound(done with
            {
                State = "failed",
                Turn = ""
            }) && !WorkNotice.Visible(done with
            {
                State = "resolved"
            }) &&
            !WorkNotice.Visible(done with
            {
                State = "paused"
            }) && WorkNotice.Visible(done with
            {
                State = "rejected"
            }),
            "未发出和撤回保留通知，不播放回合结束声，人工核对和已暂停不计入");
        var rows = new Dictionary<string, Outgoing>();
        Check(WorkNotice.At(null, done, rows) == done.Updated && WorkNotice.At(peer, done, rows) == 0, "本机工作有结束记录，其他发起人的远端工作不产生本机提醒");
        rows.Add(done.Id, new(peer.Id, done.Id, "", "done", "", now + 275000, done));
        Check(WorkNotice.At(peer, done, rows) == now + 275000 && WorkNotice.At(peer with
        {
            Id = "other"
        }, done, rows) == 0 &&
            WorkNotice.At(peer, done with
            {
                State = "waiting"
            }, rows) == 0, "远端结果按本机收到时间排列，严格核对设备与状态");
        var ledger = new Ledger { Alias = peer.Name, Friends = new() { [peer.Id] = peer }, Sent = rows };
        var remote = WorkNotice.Describe(ledger, done.Owner, done)!;
        Check(remote.Chime && remote.Title.Contains("desk · 机器") && remote.Body.Contains("Codex") &&
            remote.Body.Contains(ticket.Title) && !remote.Body.Contains(ticket.Goal), "通知分辨同名电脑，显示客户端和任务名，不带目标正文");
        ledger.PrivateNotices = true;
        var hidden = WorkNotice.Describe(ledger, done.Owner, done)!;
        Check(hidden.Chime && hidden.Title == remote.Title && hidden.Body == "Codex  ·  打开工作通知查看",
            "隐藏系统通知的工作详情不影响独立完成声和设备识别");
        ledger.Friends.Clear();
        Check(WorkNotice.Describe(ledger, done.Owner, done) == null && WorkNotice.Describe(ledger, "other", done) == null,
            "解除配对和无法确认来源时不在桌面显示迟到的远端提醒");
        var pending = job with
        {
            State = "waiting",
            Request = ticket with
            {
                Client = "antigravity",
                Title = new string('甲', 66) + "🌊\r\n" + new string('乙', 80)
            },
            Reason = "本机\r\n先核对\u0000工具"
        };
        ledger.PrivateNotices = false;
        ledger.Jobs[pending.Id] = pending;
        var prompt = WorkNotice.Describe(ledger, "local", pending)!;
        Check(prompt.Title.Contains("本机") && prompt.Title.Length <= 63 && prompt.Body.StartsWith("Antigravity") &&
            prompt.Body.Length <= 220 && !prompt.Body.Any(char.IsSurrogate) && prompt.Body.EndsWith("本机 先核对 工具") &&
            prompt.Attention && !prompt.Chime, "本机等待通知只提示处理，长标题与控制字安全截断");
        ledger.Jobs[pending.Id] = job;
        Check(WorkNotice.Describe(ledger, "local", pending) == null, "原线程已恢复时丢弃还在桌面队列里的等待提示");
        studio.Store.Change(s => s.PrivateNotices = true);
        studio.Store.Change(s => s.Sound = false);
        Check(new Store(studio.Store.Root).Read(s => s.PrivateNotices && !s.Sound), "通知隐藏设置与声音设置独立保留");
    }
}
