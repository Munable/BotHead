namespace BotHead;

// A window preview or an earlier session can never authorize desktop input.
internal sealed class DesktopProof(Func<long>? clock = null)
{
    readonly Func<long> time = clock ?? (() => Environment.TickCount64);
    readonly Queue<(long At, string Token, DisplayStamp Area)> issued = new();
    readonly object gate = new();
    DisplayStamp acquired, latest;
    long last;
    bool Continuous(DisplayStamp area, long now) => area.Valid && latest == area && now - last is >= 0 and < 3500;
    public string Mint(DisplayStamp area, long? captured = null)
    {
        lock (gate)
        {
            long now = time(), at = captured ?? now;
            if (!Continuous(area, now))
                Reset();
            if (!area.Valid || now - at is < 0 or >= 3500 || latest.Valid && at < last)
                return "";
            var value = Id();
            while (issued.Count >= 20)
                issued.Dequeue();
            last = at;
            latest = area;
            issued.Enqueue((last, value, area));
            return value;
        }
    }
    public bool Current(DisplayStamp area)
    {
        lock (gate)
        {
            if (!Continuous(area, time()))
                Reset();
            return acquired.Valid && acquired == area;
        }
    }
    public void Reset()
    {
        lock (gate)
        {
            issued.Clear();
            acquired = default;
            latest = default;
            last = 0;
        }
    }
    public void Consume(string token, DisplayStamp area)
    {
        lock (gate)
        {
            long now = time();
            if (!Continuous(area, now))
                Reset();
            Require(token != "" && issued.Any(e => e.Token == token && now - e.At is >= 0 and < 3500 && e.Area == area),
                "请先在这条连接上查看最新的整机桌面");
            acquired = area;
            issued.Clear();
        }
    }
}
