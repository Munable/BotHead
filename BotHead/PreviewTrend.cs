namespace BotHead;

// Only the samples accepted by this visible surface. Sharing a LAN
// request doesn't affect the refresh interval observed by another viewer.
// No wall clock or image reference is needed to measure these intervals.
internal sealed class PreviewTrend
{
    internal const int Limit = 25;
    internal readonly record struct Tick(long At, int Request, int Age, bool Unchanged);
    readonly Queue<Tick> points = new(Limit);
    long last;
    internal int Count => points.Count;
    internal void Clear() => points.Clear();

    internal void Add(long at, long request, long age, bool unchanged)
    {
        if (at < 0 || request < 0 || age < request || age >= PreviewTiming.FreshMs)
            return;
        if (points.Count > 0 && last > at)
            Clear();
        last = at;
        if (points.Count == Limit)
            points.Dequeue();
        points.Enqueue(new(at, (int)request, (int)age, unchanged));
    }

    internal readonly record struct Interval(int Ms, bool Expired);
    internal sealed record Summary(int Count, int Unchanged, int RequestP95, int? IntervalMedian,
        int? IntervalMax, Interval[] Intervals);
    internal Summary? Read()
    {
        if (Count == 0)
            return null;
        var list = points.ToArray();
        var spans = new Interval[list.Length - 1];
        for (int i = 0; i < spans.Length; i++)
        {
            int ms = (int)Math.Min(int.MaxValue, list[i + 1].At - list[i].At);
            spans[i] = new(ms, ms >= PreviewTiming.FreshMs - list[i].Age);
        }
        var ordered = spans.Select(s => s.Ms).Order().ToArray();
        int p95 = list.Select(p => p.Request).Order().ElementAt((list.Length * 95 - 1) / 100);
        return new(Count, list.Count(p => p.Unchanged), p95,
            ordered.Length == 0 ? null : ordered[(ordered.Length - 1) / 2],
            ordered.Length == 0 ? null : ordered[^1], spans);
    }
}
