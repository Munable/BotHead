namespace BotHead;

// One history for this large viewer only. No frames or control credentials.
// A scope chosen in a small preview provides the initial hint, never a grant.
internal sealed class ViewerRoute
{
    internal sealed record Choice(ViewTarget Scope, string Quality, bool ChooseFirst = false);
    internal static readonly ViewTarget Desk = new(0, 0, "整个桌面");
    readonly Dictionary<string, Choice> last = [];
    internal ViewerReceipt? Receipt { get; set; }
    public ViewerRoute(IEnumerable<KeyValuePair<string, ViewTarget>>? targets = null)
    {
        if (targets != null)
            foreach (var item in targets)
                Remember(item.Key, item.Value, "自动");
    }
    public Choice For(string key) => last.GetValueOrDefault(key) ?? new(Desk, "自动");
    public void Remember(string id, ViewTarget scope, string quality)
    {
        last[id] = new(scope.Hwnd == 0 ? Desk : scope, quality is "自动" or "高清" or "节流" ? quality : "自动");
    }
    public static ViewTarget? Recheck(ViewTarget previous, ViewTarget[] list)
    {
        if (previous.Hwnd == 0)
            return Desk;
        var candidates = ScopePicker.Filter(list, "");
        return candidates.FirstOrDefault(w => ScopePicker.Same(w, previous) && w.ProcessBorn == previous.ProcessBorn &&
            w.Title == previous.Title && string.Equals(w.App, previous.App, StringComparison.OrdinalIgnoreCase));
    }
    internal Destination[] Others(Studio studio, string key)
    {
        var peers = studio.ReadPeers();
        var at = Now;
        var friends = peers.Select(p => p.Peer).ToArray();
        var me = studio.Store.Read(s => s.Alias);
        return peers.Where(p => p.Peer.Id != key).Select(p =>
        {
            var peer = p.Peer;
            var d = p.Status.Last;
            var label = PeerNames.Label(peer, friends, me);
            var link = p.Status.Link;
            string reason = !studio.Previews.Allowed ? studio.Previews.Message : link?.Live != true ? "离线" : d == null || !p.Status.Fresh(at) ? "状态待核对" :
                d.SharingPaused ? "对方已暂停共享" : !d.Allowed.View ? "未授权观看" : !p.Status.Watchable(at) ? "等待共享状态" : "";
            string summary = reason == "" ? Activity.Status(d!) : reason;
            var choice = For(peer.Id);
            if (reason == "")
            {
                var saved = OverviewPreference.Read(studio.Store, peer.Id);
                if (saved.Paused || saved.WindowOnly && choice.Scope.Hwnd == 0)
                    choice = choice with
                    {
                        ChooseFirst = true
                    };
            }
            return new Destination(peer.Id, label, reason, summary, link?.Session ?? "", d?.ViewRevision ?? 0,
                reason == "" ? choice : null);
        }).ToArray();
    }
}

// Every click, including one after an asynchronous window-list request,
// rechecks the device, local authenticated connection and view revision.
internal sealed record Destination(string Id, string Name, string Blocked, string State, string Session, long Revision, ViewerRoute.Choice? Last)
{
    public bool Ready => Last != null && Blocked == "" && Session != "";
    public bool Current(Destination? latest) => Ready && latest?.Ready == true && latest.Id == Id &&
        latest.Name == Name && latest.Session == Session && latest.Revision == Revision && latest.Last == Last;
    public string Label => Last?.ChooseFirst == true ? "先选择观看范围" : Last?.Scope is { Hwnd: not 0 } window ?
        "单窗    " + window.Title : Ready ? "整个桌面" : "";
}
