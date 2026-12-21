using System.Windows;
using System.Windows.Controls;
using static BotHead.Ui;

namespace BotHead;

internal static class ReferencePanel
{
    internal static FrameworkElement Draw(Job job, FileCheck? proof, Func<Task>? verify, bool loading)
    {
        var files = job.Request.Files!;
        if (proof?.IsFor(job) != true)
            proof = null;
        var heading = Docked();
        if (verify != null)
        {
            var button = AsyncBtn(loading ? "正在核对…" : proof == null ? "核对文件" : "再次核对", verify, "Secondary");
            button.ToolTip = "在执行机只读检查已送达文件的内容摘要，不重新传输。";
            button.FontSize = 12;
            button.Padding = new(9, 4, 9, 4);
            button.IsEnabled = !loading;
            heading.Children.Add(button.Space(8).DockAt(Dock.Right));
        }
        heading.Children.Add(Text($"参考文件   ·   {files.Length} 份", 14, "Ink", true));
        var content = Stack(heading);
        for (int i = 0; i < files.Length; i++)
        {
            var file = files[i];
            var row = Docked();
            if (proof?.Items is { Length: > 0 } items)
            {
                var reading = items[i];
                var state = Text(reading.Label, 12, reading.State == "verified" ? "Green" : "Amber", true);
                state.ToolTip = reading.Bytes.HasValue ? "可读取，内容摘要一致   ·   " + reading.Bytes + " 字节" :
                    "已改变或无法核实的文件不会被覆盖。";
                row.Children.Add(state.Space(12).DockAt(Dock.Right));
            }
            var name = Text(file.Name, 13, "Sub", false, true);
            name.ToolTip = file.Name;
            row.Children.Add(name);
            content.Children.Add(row.Space(0, 6));
        }
        if (proof != null)
        {
            content.Children.Add(Rule().Space(0, 10, 0, 7));
            content.Children.Add(Text(When(proof.Checked) + "   " + proof.Note, 12, proof.Result == "verified" ? "Green" : "Amber", false, true));
        }
        return Box(content, 13, "Tile");
    }
}
