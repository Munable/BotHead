using BotHead;
using static BotHead.Util;

internal static partial class Tests
{
    static void PreviewSwitchCases(string root)
    {
        string folder = Path.Combine(root, "preview-switch");
        var store = new Store(folder);
        string key = Id();
        var friend = new Friend(key, "联调", "192.168.1.5", new(true, true, true), "LAB");
        var saved = new OverviewPreference(PreviewPace.Smooth, true, true, true);
        store.Change(s =>
        {
            s.Friends.Add(key, friend);
            s.WatchSettings.Add(key, saved);
        });
        var views = new LocalPreviews(store);
        var states = new List<bool>();
        views.Changed += () => states.Add(views.Allowed);
        Check(views.Allowed && views.ActionLabel == "暂停全部预览", "初次启用由各自小屏决定播放，默认不改变对方权限");
        Action closed = () => throw new ObjectDisposedException("模拟小屏");
        int guarded = 0;
        views.Changed += closed;
        views.Changed += () => guarded++;
        views.SetDesktop(false);
        views.Changed -= closed;
        Check(guarded == 1 && !views.Allowed, "某扇窗口已销毁不妨碍其余小屏和接管窗口响应停止");
        views.SetDesktop(false);
        views.Pause(true);
        views.Pause(true);
        views.SetDesktop(true);
        Check(!views.Allowed && views.Paused && states.SequenceEqual([false, false, false]) &&
            views.Message == "已暂停全部预览" && views.ActionLabel == "恢复全部预览",
            "回到本机桌面不能取消手动暂停，同一状态不重复通知");
        store.Change(s => s.Sound = false);
        store = new Store(folder);
        views = new LocalPreviews(store);
        Check(!views.Allowed && store.Read(s => !s.SharingPaused && !s.Sound && s.Friends[key] == friend &&
            s.WatchSettings[key] == saved), "重启记住本机预览暂停，保留向外共享、配对和各屏的原有设置");
        views.SetDesktop(false);
        views.Pause(false);
        Check(!views.Allowed && !views.Paused && !new Store(folder).Read(s => s.PreviewsPaused),
            "本机桌面不可用时解除手动暂停也不请求新画面");
        views.SetDesktop(true);
        Check(views.Allowed, "只有本机桌面恢复并解除手动暂停才可看画面");
        string path = Path.Combine(folder, "studio.json");
        bool stopped = false;
        using (File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            try { views.Pause(true); }
            catch (IOException e) { stopped = e.Message.Contains("设置未保存"); }
        }
        Check(stopped && !views.Allowed && !new Store(folder).Read(s => s.PreviewsPaused),
            "存储被占用时先清屏并告知未保存，不能声称已记住偏好");
        views.Pause(true);
        Check(new Store(folder).Read(s => s.PreviewsPaused), "手动重试可保存尚未写入的暂停决定");
        bool blocked = false;
        using (File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            try { views.Pause(false); }
            catch (Exception e) when (MayClear(e) || e is IOException) { blocked = true; }
        }
        Check(blocked && !views.Allowed && new Store(folder).Read(s => s.PreviewsPaused),
            "恢复失败仍不播放，磁盘与本机保持暂停");
        views.Pause(false);
        Check(new LocalPreviews(new Store(folder)).Allowed && store.Read(s => s.Friends[key] == friend &&
            s.WatchSettings[key] == saved && !s.SharingPaused), "显式恢复只解除本机总开关，逐屏偏好和对方权限未变");
    }
}
