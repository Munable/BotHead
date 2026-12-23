using System.Drawing;

namespace BotHead;

[Flags]
internal enum ViewScope
{
    None = 0, Window = 1, Desktop = 2
}

// Only keep the two last activity timestamps for a live, authorized
// connection. No window names, handles, pixels or input are retained here.
internal readonly record struct RecentFrames(long? Entire = null, long? Single = null)
{
    internal RecentFrames Seen(bool desktop, long tick) =>
        desktop ? this with
        {
            Entire = tick
        } : this with
        {
            Single = tick
        };
    internal ViewScope At(long tick)
    {
        bool Fresh(long? stamp) => stamp != null && tick - stamp.Value is >= 0 and < 4000;
        return (Fresh(Entire) ? ViewScope.Desktop : ViewScope.None) |
            (Fresh(Single) ? ViewScope.Window : ViewScope.None);
    }
}

internal readonly record struct ShareAudience(int Viewers, ViewScope Scope, string Labels)
{
    internal bool Visible => Viewers > 0;
    internal static string Source(ViewScope s) => s switch
    {
        ViewScope.Window => "单窗",
        ViewScope.Desktop => "整机",
        ViewScope.Window | ViewScope.Desktop => "整机与单窗",
        _ => ""
    };
    internal string Caption => Visible ? $"{Viewers} 台查看{Source(Scope)}" : "";
    internal string Detail => Visible ? "近 4 秒本机提供的画面\n" + Labels.Replace("、", "\n") : "";
    internal static ShareAudience Build(IEnumerable<(string Name, ViewScope Scope)> viewers)
    {
        var all = viewers.Where(v => v.Scope != ViewScope.None).ToArray();
        if (all.Length == 0)
            return new(0, ViewScope.None, "");
        return new(all.Length, all.Aggregate(ViewScope.None, (k, v) => k | v.Scope),
            string.Join("、", all.Select(v => v.Name + " · " + Source(v.Scope))));
    }
}

internal sealed record HomeShare(string Name, string Machine, string Id, bool Online, Access Grant, ViewScope Recent, bool Control);
internal sealed record ShareDetails(bool Paused, bool Reserved, string Owner, HomeShare[] Devices);

internal sealed partial class Studio
{
    readonly ConcurrentDictionary<string, RecentFrames> watchers = new();
    internal ShareDetails DescribeSharing()
    {
        var online = Network.Online;
        var saved = Store.Read(s => (s.SharingPaused, s.Reserved, s.Alias, Friends: s.Friends.Values.ToArray()));
        var devices = new List<HomeShare>();
        foreach (var p in saved.Friends)
        {
            var link = online.FirstOrDefault(l => l.Peer.Id == p.Id && l.Live);
            var rights=Hub?.Effective(p.Id,p.Grant)??p.Grant;
            var recent = !saved.SharingPaused && rights.View && link != null && watchers.TryGetValue(link.Session, out var last) ?
                last.At(Environment.TickCount64) : ViewScope.None;
            var holding = link != null && Control.HeldBy(link.Session);
            devices.Add(new(PeerNames.Label(p, saved.Friends, saved.Alias), p.MachineName, p.Id,
                link != null && IsFresh(p.Id), rights, recent, holding));
        }
        return new(saved.SharingPaused, saved.Reserved, Control.Owner,
            devices.OrderByDescending(v => v.Control).ThenByDescending(v => v.Recent != ViewScope.None)
                .ThenByDescending(v => v.Online).ThenBy(v => v.Name).ToArray());
    }
    internal void MarkShared(Link link, bool desktop)
    {
        watchers[link.Session] = watchers.GetValueOrDefault(link.Session).Seen(desktop, Environment.TickCount64);
        if (!link.Live)
            watchers.TryRemove(link.Session, out _);
    }
    internal ShareAudience Audience()
    {
        if (watchers.IsEmpty)
            return new(0, ViewScope.None, "");
        var connections = Network.Online;
        return Store.Read(s =>
        {
            if (s.SharingPaused)
                return new ShareAudience(0, ViewScope.None, "");
            var result = new List<(string, ViewScope)>();
            foreach (var link in connections)
            {
                if (!link.Live || !watchers.TryGetValue(link.Session, out var recent) ||
                    s.Friends.GetValueOrDefault(link.Peer.Id) is not { Grant.View: true } peer)
                    continue;
                var scope = recent.At(Environment.TickCount64);
                if (scope != ViewScope.None)
                    result.Add((PeerNames.Label(peer, s.Friends.Values, s.Alias), scope));
            }
            return ShareAudience.Build(result);
        });
    }
}

internal enum TrayState
{
    Default, Viewing, Controlling, Paused
}
internal sealed class TrayIcons : IDisposable
{
    readonly Icon normal, watch, control, paused;
    static Icon Load(string name, int size)
    {
        using var source = typeof(TrayIcons).Assembly.GetManifestResourceStream("BotHead." + name + ".ico")
            ?? throw new InvalidOperationException("未找到托盘图标");
        using var icon = new Icon(source, size, size);
        return (Icon)icon.Clone();
    }
    internal TrayIcons(int size = 32)
    {
        normal = Load("BotHead", size);
        watch = Load("TrayWatching", size);
        control = Load("TrayControl", size);
        paused = Load("TrayPaused", size);
    }
    internal static TrayState State(string owner, bool suspended, bool shared) =>
        owner != "" ? TrayState.Controlling : suspended ? TrayState.Paused : shared ? TrayState.Viewing : TrayState.Default;
    internal Icon Image(TrayState state) => state switch
    {
        TrayState.Viewing => watch,
        TrayState.Controlling => control,
        TrayState.Paused => paused,
        _ => normal
    };
    public void Dispose()
    {
        normal.Dispose();
        watch.Dispose();
        control.Dispose();
        paused.Dispose();
    }
}
