using System.Windows;
using System.Windows.Controls;
using static BotHead.Ui;

namespace BotHead;

// All counts are for the selected computer, source and exact thread.
// A different thread must never be suggested as a match for this one.
internal static class HistoryEmpty
{
    internal static FrameworkElement View(HistoryScope scope, bool inThread, bool here, bool typed,
        string state, int inScope, int matching, Action resetState, Action resetText, Action resetDevice, Action resetSource)
    {
        bool notices = state == "通知";
        bool byComputer = scope.Computer != "";
        string title, help;
        var actions = new WrapPanel();
        void Offer(string label, Action action)
        {
            var button = Btn(label, action, actions.Children.Count == 0 ? "Secondary" : "Quiet");
            button.Padding = new(12, 7, 12, 7);
            button.FontSize = 13;
            actions.Children.Add(button.Space(0, 14, 8));
        }
        if (inThread && inScope == 0)
        {
            title = "暂时没有这条线程的记录";
            help = here ? "请回到本机 Codex，核对当前账号和原线程。" :
                "在对方电脑直接开始的工作结束后，记录可能只保留在对方电脑。请前往它的工作记录或 Codex 查找。";
        }
        else if (matching > 0)
        {
            bool all = !inThread && !typed && !byComputer && scope.Source == RecordSource.All;
            title = notices ? (all ? "还没有工作通知" : "通知里没有匹配的工作") : "「" + state + "」下没有匹配的工作";
            help = (inThread ? "原线程" : typed ? "这个关键词" : "当前范围") +
                $"在「全部」中有 {matching} 条记录。切换后会保留其余筛选条件。";
            Offer("切回所有状态", resetState);
        }
        else if (typed && inScope > 0)
        {
            title = inThread ? "这一线程没有匹配的记录" : "没有找到匹配的工作";
            help = (inThread ? "原线程" : "当前范围") + $"有 {inScope} 条记录。试试其他关键词或任务编号。";
            Offer("清空关键词", resetText);
        }
        else if (scope.Source != RecordSource.All || byComputer)
        {
            title = "没有符合条件的工作";
            help = !byComputer ? scope.Meaning : scope.Source switch
            {
                RecordSource.Received => "本机没有收到过这台电脑派来的工作，或相关记录已不在本机。",
                RecordSource.Sent => "本机没有保存派给这台电脑的工作回执。",
                RecordSource.Native when here => "本机没有可见的 Codex 原生工作。请核对当前账号。",
                RecordSource.Native => "暂时没有这台电脑的原生工作。已结束的原生记录请到对方电脑查看。",
                _ => "在选中的电脑上没有工作记录。可切换到其他电脑查看。"
            };
            if (byComputer)
                Offer("不限电脑", resetDevice);
            if (scope.Source != RecordSource.All)
                Offer(byComputer ? "清除来源和电脑" : "不限来源", resetSource);
        }
        else
        {
            title = notices ? "还没有工作通知" : "这里暂时没有记录";
            help = notices ? "本机执行或派出的工作有了结果，或正在等待你处理时，会列在这里。" :
                "在 Codex 或 Antigravity 的原生对话中提出派活要求。";
        }
        return Box(Stack(Text(title, 17, "Ink", true, true), Text(help, 14, "Sub", false, true).Space(0, 8), actions), 24);
    }
}
