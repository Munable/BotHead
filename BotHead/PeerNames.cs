using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace BotHead;

internal static class PeerNames
{
    internal static bool Matches(Friend p, string name) =>
        p.Id.Equals(name, StringComparison.OrdinalIgnoreCase) ||
        p.Name.Equals(name, StringComparison.OrdinalIgnoreCase) ||
        p.MachineName.Equals(name, StringComparison.OrdinalIgnoreCase);

    internal static Friend Resolve(IEnumerable<Friend> records, string name)
    {
        var matches = records.Where(p => Matches(p, name)).Take(2).ToArray();
        Require(matches.Length == 1, matches.Length == 0 ? "没有这个已配对的设备" : "有多台同名设备，请核对后指定完整设备 ID，离线的配对电脑也计入");
        return matches[0];
    }

    // Names are editable and not identifiers. Add a short fingerprint in the
    // UI only when needed. Dispatch always uses an exact full id or unique name.
    internal static string Label(Store store, Friend fallback) => store.Read(s =>
    {
        var peer = s.Friends.GetValueOrDefault(fallback.Id) ?? fallback;
        return Label(peer, s.Friends.Values, s.Alias);
    });
    internal static string Label(Friend peer, IEnumerable<Friend> peers, string local)
    {
        int keep = Math.Min(4, peer.Id.Length);
        bool duplicate = peer.Name.Equals(local, StringComparison.OrdinalIgnoreCase);
        foreach (var other in peers)
        {
            if (other.Id == peer.Id || !Matches(other, peer.Name))
                continue;
            duplicate = true;
            while (keep < peer.Id.Length && other.Id.StartsWith(peer.Id[..keep], StringComparison.OrdinalIgnoreCase))
                keep++;
        }
        return duplicate ? peer.Id[..keep] + " · " + peer.Name : peer.Name;
    }
    internal static string Description(Friend peer, string alias) => alias + "    ·    " + peer.MachineName + "    ·    " + peer.Id[..Math.Min(12, peer.Id.Length)];

    internal static string ShortName(string text, int maxLength)
    {
        var units = StringInfo.ParseCombiningCharacters(text);
        if (units.Length <= maxLength)
            return text;
        if (maxLength < 3)
            return Short(text, maxLength);
        int before = maxLength / 2, after = maxLength - 1 - before;
        return text[..units[before]].TrimEnd() + "…" + text[units[^after]..].TrimStart();
    }
}

// Preserve the distinctive end of names like DESKTOP-XXXXXXXX, not just
// the common prefix. Re-measure only when a label or its bounds change.
internal sealed class FittedName
{
    readonly TextBlock target;
    string full;
    public FittedName(TextBlock target)
    {
        this.target = target;
        full = target.Text;
        target.SizeChanged += (_, _) => Fit();
        AutomationProperties.SetName(target, full);
    }
    public string Full => full;
    public void Set(string name)
    {
        if (full == name)
            return;
        full = name;
        AutomationProperties.SetName(target, name);
        Fit();
    }
    internal static double Width(TextBlock target, string value) =>
        new FormattedText(value, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
            new Typeface(target.FontFamily, target.FontStyle, target.FontWeight, target.FontStretch),
            target.FontSize, target.Foreground, VisualTreeHelper.GetDpi(target).PixelsPerDip).WidthIncludingTrailingWhitespace;
    public void Fit()
    {
        // A docked name measures to its current string. Use the allocated cap
        // so rounding the ellipsis never shrinks it again on every layout pass.
        double room = double.IsFinite(target.MaxWidth) ? target.MaxWidth : target.ActualWidth;
        string value = full;
        if (room > 0 && Width(target, value) > room)
        {
            int low = 3, high = StringInfo.ParseCombiningCharacters(full).Length - 1;
            while (low <= high)
            {
                int n = (low + high) / 2;
                var trial = PeerNames.ShortName(full, n);
                if (Width(target, trial) <= room - 1)
                {
                    value = trial;
                    low = n + 1;
                }
                else
                    high = n - 1;
            }
        }
        if (target.Text != value)
            target.Text = value;
    }
}
