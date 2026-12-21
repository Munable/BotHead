namespace BotHead;

// Session-local counters. One completed fetch is counted once, even when
// a dashboard and pin share it. No pixels, application IDs or titles.
internal readonly record struct FrameMeasure(long Index, long At, int Request, int Age, int Bytes);
internal sealed record PreviewCount(long Frames, long StaticFrames, long Failed, long JpegBytes, long LastAt,
    int Recent, int MedianMs, int P95Ms, int WorstMs, int P95InitialAgeMs = 0, FrameMeasure[]? Samples = null, long SharedRequests = 0, long WiderRequests = 0)
{
    public bool Present => Frames + Failed > 0;
    internal string Describe(string name)
    {
        if (!Present)
            return "";
        string latency = Recent == 0 ? "" : $"   ·   P95 {P95Ms} ms";
        string problem = Failed == 0 ? "" : $"   ·   未取得 {Failed}";
        string shared = SharedRequests > 0 ? $"   ·   共用请求 {SharedRequests} 次" : "";
        return $"{name}   {Frames} 帧   ·   重复画面 {StaticFrames} 帧" + latency + problem + shared;
    }
    internal string Hint => Frames == 0 ? "未获得画面数据" :
        $"最近 {Recent} 次成功取帧与解码    中位 {MedianMs} ms    P95 {P95Ms} ms    最长 {WorstMs} ms\n" +
        $"加上发送前已缓存的时间，接收时画面年龄估计上限的 P95 为 {P95InitialAgeMs} ms。\n" +
        $"本次连接合计收到 {JpegBytes / 1048576d:0.00} MiB JPEG 数据，未计协议开销。\n" +
        $"重复画面只更新取帧时间。额外共用同一请求 {SharedRequests} 次，其中小图沿用大图 {WiderRequests} 次。";
}
internal sealed class PreviewStats
{
    internal const int Limit = 128;
    readonly Queue<FrameMeasure> duration = new(Limit);
    long frames, still, failed, bytes, lastAt, shared, wider;
    internal void Shared(bool larger)
    {
        lock (duration)
        {
            shared++;
            if (larger)
                wider++;
        }
    }
    internal void Complete(int transferred, long latency, long now, int bufferedMs = 0)
    {
        lock (duration)
        {
            frames++;
            if (transferred == 0)
                still++;
            bytes += transferred;
            lastAt = now;
            if (duration.Count == Limit)
                duration.Dequeue();
            int ms = (int)Math.Clamp(latency, 0, int.MaxValue);
            duration.Enqueue(new(frames, now, ms, ms + Math.Clamp(bufferedMs, 0, int.MaxValue - ms), transferred));
        }
    }
    internal void Miss()
    {
        lock (duration)
            failed++;
    }
    internal PreviewCount Read(bool includeSamples = false)
    {
        lock (duration)
        {
            var sorted = duration.Select(v => v.Request).Order().ToArray();
            var ages = duration.Select(v => v.Age).Order().ToArray();
            int P(double fraction) => sorted.Length == 0 ? 0 : sorted[(int)Math.Ceiling(fraction * sorted.Length) - 1];
            return new(frames, still, failed, bytes, lastAt, sorted.Length, P(.50), P(.95), P(1),
                ages.Length == 0 ? 0 : ages[(int)Math.Ceiling(ages.Length * .95) - 1], includeSamples ? duration.ToArray() : null, shared, wider);
        }
    }
}
