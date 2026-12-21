using BotHead;
internal static partial class Tests
{
    // Only a simulated desktop. A delayed OS call keeps the machine lock
    // occupied so that the release has to pre-empt the rest of this batch.
    static async Task InterruptedInput()
    {
        var held = new PointerHold();
        Check(!held.Press(0) && !held.Lift(1) && held.Press(1) && !held.Press(1) && held.Press(2) &&
            held.Lift(1) && held.Any && held.Lift(2) && !held.Any, "多键拖动在最后一个鼠标键松开时才结束捕获");
        held.Press(3);
        held.Reset();
        Check(!held.Any && !held.Lift(3), "失焦后不补发旧的鼠标抬起事件");
        var desk = new FakeDesktop();
        long now = 0;
        var lease = new Control(desk, new(), () => now);
        var messages = new List<string>();
        lease.Released += (_, _, reason) => messages.Add(reason);
        var token = lease.Acquire("session", "甲机", true, () => false);
        using var begun = new ManualResetEventSlim();
        using var go = new ManualResetEventSlim();
        desk.AfterSend = e =>
        {
            if (e.Kind != "down")
                return;
            begun.Set();
            if (!go.Wait(5000))
                throw new TimeoutException("No release");
        };
        var pending = Task.Run(() => Denied(() => lease.Input("session", token, 1,
            [new("down", Code: 17), new("press", Code: 1), new("down", Code: 119)])));
        if (!begun.Wait(4500))
            throw new TimeoutException("No simulated input");
        var revoke = Task.Run(() => lease.Release(reason: "本机收回"));
        bool signalled = SpinWait.SpinUntil(() => !lease.AcceptingInput, 2900);
        go.Set();
        Check(signalled && await pending, "本机收回可以打断正在转发的一批输入");
        await revoke;
        Check(desk.Events.SequenceEqual([new Stroke("down", Code: 17), new Stroke("up", Code: 17)]) &&
            !lease.Busy && messages.SequenceEqual(["本机收回"]), "收回只清理已按下的键，不再转发后续动作，原因仅送达一次");
        var next = lease.Acquire("session", "甲机", true, () => false);
        lease.Release("session", token, "旧连接的交还");
        Check(lease.AcceptingInput, "来自旧租约的延迟交还不会结束新控制");
        var count = desk.Events.Count;
        bool live = true;
        desk.AfterSend = _ => live = false;
        Check(Denied(() => lease.Input("session", next, 1, [new("press", Code: 1), new("move", 244, 288)], () => live)) &&
            !lease.Busy && desk.Events.Skip(count).Select(s => s.Kind).SequenceEqual(["press", "release"]),
            "拖动中途画面失效，按键立刻释放且不再移动");
        desk.AfterSend = _ => now += 5000;
        next = lease.Acquire("session", "甲机", true, () => false);
        count = desk.Events.Count;
        Check(Denied(() => lease.Input("session", next, 1, [new("move"), new("press", Code: 1)])) &&
            !lease.Busy && desk.Events.Count == count + 1, "已过期的控制不能靠未完成的输入包续期");
        desk.AfterSend = null;
        next = lease.Acquire("session", "甲机", true, () => false);
        count = desk.Events.Count;
        int checks = 0;
        Check(Denied(() => lease.Input("session", next, 1, [new("down", Code: 17)], () =>
        {
            if (++checks == 2)
                lease.StopAccepting("已收回");
            return true;
        })) && desk.Events.Count == count && !lease.Busy, "远程权限复核期间收回时，当前按键也不能发送");
    }
}
