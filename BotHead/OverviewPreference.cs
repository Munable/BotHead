using static BotHead.Ui;

namespace BotHead;

// Only the overview remembers local choices across launches. A pinned
// preview and a detached viewer can have different live scopes. Never save
// titles, process/handle hints, images, input leases or proof strings.
internal sealed record OverviewPreference(PreviewPace Pace = PreviewPace.Follow, bool Paused = false,
    bool WindowOnly = false, bool ShowTime = false)
{
    public static readonly OverviewPreference Default = new();
    internal static OverviewPreference Read(Store store, string peer)
    {
        var saved = store.Read(s => s.WatchSettings.GetValueOrDefault(peer));
        if (saved == null)
            return Default;
        return saved.Pace is PreviewPace.Follow or PreviewPace.Normal or PreviewPace.Low or PreviewPace.Smooth ?
            saved : saved with
            {
                Pace = PreviewPace.Follow,
                Paused = true
            };
    }
    public void Save(Store store, string peer)
    {
        store.Change(s =>
        {
            Require(s.Friends.ContainsKey(peer), "这台电脑已经解除配对");
            if (this == Default)
                s.WatchSettings.Remove(peer);
            else
                s.WatchSettings[peer] = this;
        });
    }
}

internal sealed partial class MonitorFeed
{
    internal event Action? PreferenceChanged;
    internal OverviewPreference Preference => new(Paused ? previousPace : pace, Paused,
        NeedsWindow || Target.Hwnd != 0, badgePinned);
    internal bool MissingSelection
    {
        get; private set;
    }
    internal void RestoreOverview(OverviewPreference saved, ViewTarget? prior)
    {
        Require(!IsViewer && privacy == null, "只能在启动前恢复总览设置");
        if (prior != null)
            Target = prior;
        NeedsWindow = MissingSelection = prior == null && saved.WindowOnly;
        previousPace = saved.Pace;
        pace = saved.Paused ? PreviewPace.Paused : previousPace;
        badgePinned = saved.ShowTime;
        if (NeedsWindow || Paused)
            Pause(Paused ? "仅显示状态" : "上次只看单窗，请重新选择", true);
    }
}

internal sealed partial class Dashboard
{
    readonly Dictionary<string, OverviewPreference> previewChoices = new();
    void ConnectPreview(MonitorFeed feed, Friend peer)
    {
        string key = peer.Id;
        var prior = scopes.GetValueOrDefault(key);
        var saved = previewChoices.GetValueOrDefault(key) ?? OverviewPreference.Read(host.Store, key);
        feed.RestoreOverview(saved, prior);
        feed.CaptionChanged += selected => scopes[key] = selected;
        feed.PickWindow = button => Scopes.Menu(button, host, peer, feed, feed.SetTarget);
        feed.PreferenceChanged += () =>
        {
            if (!feeds.Contains(feed))
                return;
            if (!feed.MissingSelection)
                scopes[key] = feed.Target;
            var next = feed.Preference;
            if (saved != next)
            {
                previewChoices[key] = next;
                try
                {
                    next.Save(host.Store, key);
                    saved = next;
                }
                catch (Exception e)
                {
                    host.Store.Note("观看偏好未保存");
                    Report(new IOException("本次设置已生效，但未能保存。重启前请核对这台电脑的观看范围。 " +
                        Short(e.GetBaseException().Message, 100)));
                }
            }
            Refresh();
        };
    }
}
