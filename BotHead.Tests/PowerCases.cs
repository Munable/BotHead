using BotHead;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using static BotHead.Util;

internal static partial class Tests
{
    sealed class FakeWake(Action done) : IDisposable
    {
        public void Dispose() => done();
    }

    static void PowerCases(string temp)
    {
        var dir = Path.Combine(temp, "power");
        var store = new Store(dir);
        long clock = Now, ticks = 71000;
        var code = new CodexInfo("", "已登录", true, [], [], [], clock);
        var ag = new AgyInfo("已就绪", "", true, false, [], clock);
        var ticket = new Ticket("key", "lab", "保持唤醒测试", "核对计时");
        var job = new Job("j", "a", ticket, "running", "", clock, clock);
        var local = new NativeThread("t", "", "", "", "工作中", "lab", clock);
        bool During(string state) => WorkPower.Working([job with { State = state }], code, ag, clock);
        Check(new[] { "running", "preparing", "pausing", "sending", "waiting" }.All(During),
            "正在处理、提交和明确等待的本机任务属于运行周期");
        Check(new[] { "unknown", "hold", "queued", "cancelled", "done", "resolved", "failed", "paused", "rejected" }.All(s => !During(s)),
            "排队、终态和未确认的占用不产生电源请求");
        bool External(string state, long age = 0) => WorkPower.Working([], code with { External = [local with { State = state }] }, ag, clock + age);
        Check(External("工作中") && External(NativeAttention.Permission) && !External("结束时间待核对") &&
            !External("工作中", 76000), "本机原生工作需要新鲜的正面证据，缺失结束时间仍保留原有占用判断");
        var other = ag with { OtherWork = true, LocalThread = "active" };
        Check(WorkPower.Working([], code, other, clock) && !WorkPower.Working([], code, other with { Status = "待核对" }, clock) &&
            !WorkPower.Working([], code, other with { LocalThread = "" }, clock), "Antigravity 待核对与活动线程分开");

        int held = 0, acquired = 0, released = 0;
        bool working = false, deny = false;
        var supply = Supply.Online;
        IDisposable Hold()
        {
            acquired++;
            if (deny) throw new InvalidOperationException("模拟拒绝");
            held++;
            return new FakeWake(() => { held--; released++; });
        }
        WorkPower Create() => new(store, () => working, () => supply, Hold, () => clock, () => ticks);
        using var p = Create();
        p.Refresh();
        Check(!p.View.Automatic && !p.View.Applied && acquired == 0 && !p.View.Timed, "新安装默认关闭唤醒");
        bool refused = false;
        try { p.SetTimer(24); } catch (InvalidOperationException) { refused = true; }
        Check(refused && acquired == 0, "临时保持唤醒只能用受支持的时长");
        p.SetTimer(6);
        p.SetTimer(3);
        p.Refresh();
        Check(held == 1 && acquired == 1 && p.View.Until == clock + 10800000 && p.View.Applied,
            "重新计时不会叠加系统请求");
        p.SetAutomatic(true);
        store.Change(s => s.Sound = false);
        Check(new Store(dir).Read(s => s.AwakeOnWork && !s.Sound) && !CreateAndCheck(),
            "保存自动开关，临时计时不会随客户端重开");
        bool CreateAndCheck()
        {
            using var fresh = Create();
            fresh.Refresh();
            return fresh.View.Applied || fresh.View.Timed;
        }
        working = true;
        p.SetTimer(0);
        Check(p.View.Applied && !p.View.Timed && held == 1 && released == 0, "临时计时结束不打断工作中的自动请求");
        working = false;
        p.Refresh();
        Check(held == 0 && released == 1 && !p.View.Applied, "本机最后一个工作结束时释放");
        supply = Supply.Battery;
        p.SetTimer(1);
        Check(p.View.Timed && !p.View.Applied && p.View.Detail.Contains("电池"), "电池供电时保留时限并允许睡眠");
        supply = Supply.Unknown;
        p.Refresh();
        Check(!p.View.Applied && held == 0, "未知电源状态不申请");
        supply = Supply.Online;
        p.Refresh();
        Check(p.View.Applied && held == 1, "计时有效且接通电源时才申请");
        p.Suspend(true);
        Check(held == 0 && !p.View.Applied, "Windows 报告挂起时清理旧请求");
        p.Suspend(false);
        Check(p.View.Applied && held == 1 && acquired == 3, "恢复后用新请求核对");
        supply = Supply.Battery;
        p.Refresh();
        Check(!p.View.Applied && held == 0 && released == 3, "拔掉电源后立即释放");
        supply = Supply.Online;
        ticks += 3600000;
        clock -= 3600000;
        p.Refresh();
        Check(!p.View.Timed && held == 0, "更改系统时间不会延长原来的一小时计时");
        p.SetTimer(1);
        clock += 3600000;
        p.Refresh();
        Check(!p.View.Timed && held == 0, "跨过截止时间后释放，即使经过时间没有推进");

        deny = true;
        p.SetTimer(12);
        int first = acquired;
        p.Refresh();
        Check(p.View.Failed && !p.View.Applied && p.View.Label.Contains("未接受") && acquired == first,
            "系统拒绝后显示失败，不在每次刷新重复申请");
        deny = false;
        ticks += 31000;
        p.Refresh();
        Check(!p.View.Failed && p.View.Applied && held == 1, "系统仍在线时可继续申请");
        p.SetAutomatic(false);
        Check(!new Store(dir).Read(s => s.AwakeOnWork) && held == 1, "仅关闭自动选项保留计时");
        ticks += 3600000;
        p.Refresh();
        Check(acquired == first + 2 && held == 1, "错过恢复信号时通过长间隔重建单一请求");
        p.Dispose();
        p.Dispose();
        p.Refresh();
        Check(!p.View.Applied && !p.View.Timed && acquired == released + 1 && held == 0, "结束时只释放一次，迟到的轮询不能重开");
        if (PowerRequest.SupplyNow() == Supply.Online)
        {
            using var real = new PowerRequest();
            real.Dispose();
            Check(true, "Windows 接受并结束本进程的短时系统保持唤醒请求");
        }
    }

    static void PowerLayout(Studio studio, string? folder)
    {
        int leases = 0, closed = 0;
        bool active = false;
        var supply = Supply.Online;
        using var power = new WorkPower(new Store(Path.Combine(studio.Store.Root, "power-ui")), () => active, () => supply,
            () => { leases++; return new FakeWake(() => leases--); });
        var panel = new PowerPanel(power, () => closed++);
        var root = panel.Body;
        root.Background = Ui.Brush("Back");
        root.Margin = new(0);
        void Draw(string name, int w = 411, int h = 460)
        {
            power.Refresh();
            panel.Update();
            root.Measure(new Size(w, h));
            root.Arrange(new Rect(0, 0, w, h));
            root.UpdateLayout();
            if (folder != null)
                Ui.Snapshot(root, Path.Combine(folder, name + ".png"));
        }
        bool Has(string value) => Elements(root).OfType<TextBlock>().Any(b => b.Text.Contains(value));
        Button Button(string name) => Elements(root).OfType<Button>().Single(b => b.Content as string == name);
        void Tap(string name) => Button(name).RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
        Draw("power-idle");
        var choices = Elements(root).OfType<RadioButton>().ToArray();
        Check(choices.Length == 4 && (string)choices.Single(b => b.IsChecked == true).Content == "3 小时" &&
            Elements(root).OfType<ScrollViewer>().Single().ScrollableHeight == 0, "标准尺寸下所有时长、自动选项、适用条件与操作都在首屏");
        choices.Single(b => b.Content is "12 小时").IsChecked = true;
        Check(choices.Count(b => b.IsChecked == true) == 1, "一次只选中一个时长");
        Check(leases == 0 && Has("已关闭") && Button("停止计时").Visibility == Visibility.Collapsed, "打开界面和选择时长不产生唤醒请求");
        Tap("开始计时");
        Draw("power-timer");
        Check(leases == 1 && Has("还剩 12 小时") && Has("计时至") && Button("重新计时").Visibility == Visibility.Visible && Button("停止计时").Visibility == Visibility.Visible &&
            Button("停止计时").ActualWidth > 70, "临时唤醒可看结束时间、剩余时间，能随时停止或重新计时");
        supply = Supply.Battery;
        Draw("power-battery", 344, 310);
        var fixedHint = Elements(root).OfType<TextBlock>().Single(t => t.Text.StartsWith("仅接通电源时生效"));
        Check(fixedHint.TranslatePoint(new(), root).Y > 0 && fixedHint.TranslatePoint(new(), root).Y + fixedHint.ActualHeight <= 310, "窄屏固定显示唤醒的用电条件");
        Check(leases == 0 && Has("正在使用电池") && Has("暂未生效") && Button("停止计时").TranslatePoint(new(), root).Y >= 0 &&
            Button("停止计时").TranslatePoint(new(), root).Y + Button("停止计时").ActualHeight <= 310,
            "电池状态窄窗口中停止按钮仍然可见，明确计时没有暂停");
        var automatic = Elements(root).OfType<CheckBox>().Single();
        automatic.IsChecked = true;
        automatic.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
        active = true;
        supply = Supply.Online;
        Draw("power-both");
        Check(Has("按自动设置继续") && leases == 1 && power.View.Automatic, "计时和自动工作同时生效有明确说明");
        Tap("停止计时");
        Draw("power-auto");
        Check(Has("本机工作中") && !Has("还剩") && leases == 1 && !power.View.Timed, "手动结束计时仍有本机工作");
        active = false;
        Draw("power-ready");
        Tap("关闭");
        Check(Has("等待本机工作") && leases == 0 && closed == 1, "返回自动待命，关闭面板不改变系统设置");
    }
}
