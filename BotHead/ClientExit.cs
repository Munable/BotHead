using System.Diagnostics.Eventing.Reader;
using System.Xml.Linq;

namespace BotHead;

// Only the exact application instance that BotHead launched is eligible.
// A nonzero exit by itself is ambiguous, e.g. the user stopped the app.
internal readonly record struct ClientRun(string Client, string Path, int Process, long Created)
{
    internal static ClientRun Capture(string client, Process process)
    {
        var path = process.MainModule?.FileName ?? throw new InvalidOperationException("无法核对应用位置");
        return new(client, path, process.Id, process.StartTime.ToFileTimeUtc());
    }

    internal bool Matches(string xml)
    {
        try
        {
            var row = XElement.Parse(xml);
            XNamespace ns = "http://schemas.microsoft.com/win/2004/08/events/event";
            var system = row.Element(ns + "System");
            if (row.Name != ns + "Event" || system?.Element(ns + "EventID")?.Value != "1000" ||
               system.Element(ns + "Provider")?.Attribute("Name")?.Value != "Application Error")
                return false;
            var data = row.Element(ns + "EventData")!.Elements(ns + "Data")
                .ToDictionary(item => item.Attribute("Name")!.Value, item => item.Value);
            static long Value(string value) => value.StartsWith("0x", StringComparison.OrdinalIgnoreCase) ?
                long.Parse(value[2..], NumberStyles.HexNumber, CultureInfo.InvariantCulture) :
                long.Parse(value, NumberStyles.None, CultureInfo.InvariantCulture);
            string error = data["ExceptionCode"];
            if (error.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
                error = error[2..];
            return Process > 0 && Created > 0 && !string.IsNullOrEmpty(Path) && Value(data["ProcessId"]) == Process &&
                Value(data["ProcessCreationTime"]) == Created &&
                data["AppPath"].Equals(Path, StringComparison.OrdinalIgnoreCase) &&
                uint.TryParse(error, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var exception) && exception != 0;
        }
        catch { return false; }
    }

    internal bool HasFailure()
    {
        if (Process <= 0 || Created <= 0)
            return false;
        var xpath = FormattableString.Invariant($"*[System[Provider[@Name='Application Error'] and EventID=1000 and TimeCreated[timediff(@SystemTime) <= 120000]] and EventData[Data[@Name='ProcessId']={Process}]]");
        using var events = new EventLogReader(new EventLogQuery("Application", PathType.LogName, xpath) { ReverseDirection = true });
        for (int i = 0; i < 8; i++)
        {
            using var evidence = events.ReadEvent();
            if (evidence == null)
                break;
            if (Matches(evidence.ToXml()))
                return true;
        }
        return false;
    }
}

internal enum RecoveryDecision
{
    Ignore, Unconfirmed, Limit, Reopen
}

// Access from the same lock as maintenance admission and control handoff.
internal sealed class RecoveryWatch
{
    readonly Dictionary<string, long> revisions = [];
    readonly Dictionary<string, ClientRun> watched = [];
    readonly Dictionary<string, List<long>> attempts = [];
    public long Revision(string client) => revisions.GetValueOrDefault(client);
    public void Stop(string client)
    {
        watched.Remove(client);
        revisions[client] = Revision(client) + 1;
    }
    public bool Attach(ClientRun run, long expected)
    {
        if (expected != Revision(run.Client) || watched.GetValueOrDefault(run.Client) == run)
            return false;
        Stop(run.Client);
        watched[run.Client] = run;
        return true;
    }
    public bool Watching(ClientRun run) => watched.TryGetValue(run.Client, out var current) && current == run;
    public RecoveryDecision Finished(ClientRun run, int code, bool confirmed, bool available, long now)
    {
        string client = run.Client;
        if (!Watching(run))
            return RecoveryDecision.Ignore;
        Stop(client);
        if (code == 0 || !available)
            return RecoveryDecision.Ignore;
        if (!confirmed)
            return RecoveryDecision.Unconfirmed;
        if (!attempts.TryGetValue(client, out var recent))
            attempts[client] = recent = [];
        recent.RemoveAll(t => now - t >= 300000);
        if (recent.Count >= 2)
            return RecoveryDecision.Limit;
        recent.Add(now);
        return RecoveryDecision.Reopen;
    }
}
