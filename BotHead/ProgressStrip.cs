using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using static BotHead.Ui;
namespace BotHead;

internal static class ProgressStrip
{
    public static FrameworkElement For(Job j)
    {
        var evidence = JobEvidence.Read(j);
        var row = new UniformGrid { Columns = 3 };
        void Step(string title, string value, string color, string hint)
        {
            var dot = new Border
            {
                Width = 7,
                Height = 7,
                CornerRadius = new(4),
                Background = Brush(color),
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Center
            };
            var label = Text(title, 12, "Sub");
            var result = Text(value, 14, color, true);
            var panel = Stack(Docked(dot.Space(0, 0, 7).DockAt(Dock.Left), label), result.Space(14, 2));
            panel.ToolTip = hint;
            row.Children.Add(panel);
        }
        Step("执行机收件", evidence.DeliveryLabel,
            evidence.Delivery == "received" ? "Green" : evidence.Delivery == "declined" ? "Red" : "Amber",
            evidence.Delivery == "received" ? "目标已在执行机登记，是否启动请看原生回合。" : j.Reason);
        Step("原生回合", evidence.TurnLabel(j), evidence.TurnConfirmed ? "Green" : j.State is "hold" or "unknown" ? "Amber" : "Sub",
            evidence.TurnConfirmed ? "本轮已收到原生启动回执。" : "原线程可能来自上一轮，需另行确认本轮是否开始。");
        Step(j.Request.Mode == "default" ? "执行模式" : ModeName(j.Request.Mode) + "模式", evidence.ModeLabel,
            evidence.Mode is "swarm_members" or "client_default" ? "Green" :
            evidence.Mode is "persistent_parameter" or "persistent_span" ? "Blue" :
            evidence.Mode == "swarm_unverified" || evidence.TurnConfirmed ? "Amber" : "Sub", evidence.ModeHint(j));
        return row;
    }
}
