namespace BotHead;

// A headline describes work on a *machine*. It does not identify the
// window in a preview, a receipt to open or a thread to resume.
internal readonly record struct WorkSignal(string Title, string State, string Color, string Context,
    bool HasWork = false, bool Attention = false)
{
    // In-memory only. Never navigate by a displayed title.
    internal Job? Assignment { get; init; }
    internal NativeThread? Writer { get; init; }

    internal static WorkSignal Read(Device? device, bool fresh, bool linked)
    {
        if (!fresh || device == null)
            return linked ? new("正在确认工作状态", "连接中", "Sub", "等待对方回复") :
                new("工作状态待确认", "离线", "Amber", "重连后自动核对");

        var activity = Activity.Read(device);
        var native = device.Codex.External;
        // Do not let a matching dispatch receipt hide an explicit native
        // permission request. Stable ties avoid movement on heartbeats.
        var writer = native.OrderBy(t => NativeAttention.Waiting(t) ? 0 : t.State == "工作中" ? 2 : 1)
            .ThenBy(t => t.Since).ThenBy(t => t.Id, StringComparer.Ordinal).FirstOrDefault();
        var job = device.Jobs.Where(j => !j.Terminal && !Activity.Listed(j, native))
            .OrderBy(Priority).ThenBy(j => j.Created).ThenBy(j => j.Id, StringComparer.Ordinal).FirstOrDefault();
        int nativePriority = writer == null ? 99 : NativeAttention.Waiting(writer) ? 0 : writer.State == "工作中" ? 3 : 2;
        bool other = device.AntigravityInfo?.OtherWork == true;
        string extra = activity.Occupied > 1 ? "另 " + (activity.Occupied - 1) + " 项" : "";
        string queue = activity.Queued > 0 ? "排队 " + activity.Queued : "";
        string Related(string client, long started)
        {
            string elapsed = device.At >= started && started > 0 ? Brief(device.At - started) : "";
            return Join(client, elapsed, extra, queue);
        }
        if (writer != null && (job == null || nativePriority <= Priority(job)))
            return new(Caption(writer.Title), NativeAttention.Waiting(writer) ? writer.State :
                writer.State == "工作中" ? "工作中" : "待核对", nativePriority == 3 ? "Green" : "Amber",
                Related("Codex", writer.State == "工作中" ? writer.Since : 0), true, nativePriority <= 1) { Writer = writer };
        if (other && (job == null || job.State == "queued"))
            return new("Antigravity 本机工作", "待核对", "Amber", Join(extra, queue), true);
        if (job != null)
        {
            bool active = job.State == "running";
            string state = job.State switch
            {
                "running" when job.Interaction != "" => "交互待核对",
                "running" when job.InitialModel != "" => "模型变化",
                "queued" => "排队中",
                "paused" => "工作暂停",
                _ => job.Label
            };
            var context = job.State == "queued" ? Join(Ui.AppName(job.Request.Client), job.Reason) :
                Related(Ui.AppName(job.Request.Client), active ? job.Started : 0);
            return new(Caption(job.Request.Title), state, Priority(job) < 3 ? "Amber" : active ? "Green" : "Blue",
                context, true, Priority(job) < 2) { Assignment = job };
        }
        if (device.Controller != "")
            return new(device.Controller + " 正在操作", "接管中", "Amber", "键鼠由对方使用");
        if (device.Reserved)
            return new("留给本机使用", "自用", "Sub", "已暂停接单");
        if (device.State != "空闲")
            return new("尚无工作详情", device.State, "Sub", "查看这台电脑的记录");
        return new("暂无进行中的工作", "空闲", "Sub", device.Allowed.Jobs ? "可在原生对话中派活" : "未开放接单");
    }

    static int Priority(Job j) => j.State switch
    {
        "waiting" => 0,
        "paused" or "hold" or "unknown" => 1,
        "running" when j.Interaction != "" || j.InitialModel != "" => 1,
        "running" => 3,
        "queued" => 4,
        _ => 2
    };
    static string Caption(string title) => string.IsNullOrWhiteSpace(title) ? "未命名工作" :
        title.ReplaceLineEndings(" ").Replace('\t', ' ').Trim();
    internal static string Join(params string[] parts) => string.Join("  ·  ", parts.Where(p => !string.IsNullOrWhiteSpace(p)));
    static string Brief(long ms)
    {
        if (ms < 60000)
            return "刚开始";
        return ms < 3600000 ? $"{ms / 60000} 分" : $"{ms / 3600000} 时 {ms / 60000 % 60} 分";
    }
}
