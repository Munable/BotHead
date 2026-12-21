namespace BotHead;

// A receiver may accept the ticket, then reject it before reaching the
// native app. A thread id can also be inherited from a previous round.
internal readonly record struct JobEvidence(string Delivery, bool TurnConfirmed, string Mode, bool Review)
{
    public static JobEvidence Read(Job j)
    {
        string received = j.State == "unknown" ? "unknown" :
            j.State == "rejected" && j.Reason.StartsWith("对方未接收", StringComparison.Ordinal) ? "declined" : "received";
        bool turn = j.Started > 0 && j.Thread != "" && j.Turn != "" &&
            j.State is not ("unknown" or "queued" or "cancelled" or "preparing" or "rejected");
        bool pending = j.NativeMode is "" or "未核实";
        string mode = j.Request.Mode switch
        {
            "persistent" when j.NativeMode.StartsWith("persistent · ", StringComparison.Ordinal) =>
                turn && j.NativeElapsedMs >= 0 ? "persistent_span" : "persistent_parameter",
            "swarm" when turn && j.SwarmActivity => "swarm_members",
            "swarm" when !pending => "swarm_unverified",
            "default" when !pending && turn => "client_default",
            _ => "unconfirmed"
        };
        bool review = j.Interaction != "" || j.InitialModel != "" || ToolIssue.NeedsReview(j) || j.State == "done" && (!turn ||
            j.Request.Mode == "swarm" && mode != "swarm_members" ||
            j.Request.Mode == "persistent" && mode == "unconfirmed");
        return new(received, turn, mode, review);
    }
    public static bool CheckOutcome(Job j) => j.State == "done" && Read(j).Review;
    [JsonIgnore]
    public string DeliveryLabel => Delivery switch
    {
        "unknown" => "回执不明",
        "declined" => "未接收",
        _ => "已送达"
    };
    public string TurnLabel(Job j) => TurnConfirmed ? "已确认启动" : j.State switch
    {
        "queued" => "等待调度",
        "preparing" => "正在核对",
        "rejected" or "cancelled" => "未启动",
        _ => "待确认"
    };
    [JsonIgnore]
    public string ModeLabel => Mode switch
    {
        "persistent_parameter" => "参数已确认",
        "persistent_span" => "已记录时长",
        "swarm_members" => "已见成员活动",
        "swarm_unverified" => "成员待核实",
        "client_default" => "客户端默认",
        _ => "待确认"
    };
    public string ModeHint(Job j) => Mode switch
    {
        "persistent_parameter" => "客户端接受了持续参数，尚无原生回合的起止时间。",
        "persistent_span" => "持续参数已核对，起止跨度包含等候时间，不代表一直在推理。",
        "swarm_members" => "原生桌面显示了协作面板和成员活动。",
        "swarm_unverified" => "尚未核实本轮有成员参与。",
        "client_default" => j.NativeMode,
        _ => "尚未取得指定模式的证据。"
    };
}
