using BotHead;
using static BotHead.Ui;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

internal static partial class Tests
{
    // A real WPF table rendered off screen for the example window. No
    // application automation, clipboard, accounts or private desktop data.
    static byte[] DocumentSample()
    {
        var items = new[] {
            new { Area = "华东", Last = "1,824", Current = "1,965", Diff = "+141", Channel = "直营", Review = "已核对" },
            new { Area = "华南", Last = "1,389", Current = "1,525", Diff = "+136", Channel = "经销", Review = "已核对" },
            new { Area = "华北", Last = "1,146", Current = "1,025", Diff = "−121", Channel = "直营", Review = "核对退货" },
            new { Area = "华中", Last = "963", Current = "1,014", Diff = "+51", Channel = "线上", Review = "已核对" },
            new { Area = "西南", Last = "810", Current = "867", Diff = "+57", Channel = "直营", Review = "已核对" },
            new { Area = "西北", Last = "594", Current = "608", Diff = "+14", Channel = "经销", Review = "待复核" }
        };
        var table = new StackPanel();
        void Row(int index, params string[] cells)
        {
            var columns = new System.Windows.Controls.Primitives.UniformGrid { Rows = 1, Columns = cells.Length };
            for (int i = 0; i < cells.Length; ++i)
            {
                var shade = index == 0 ? "#344561" : i == 5 && cells[i] != "已核对" ? "#944C15" : "#263247";
                var cell = Ui.Text(cells[i], 21, shade, index == 0 || i == 2);
                cell.VerticalAlignment = VerticalAlignment.Center;
                cell.TextAlignment = i >= 1 && i <= 3 ? TextAlignment.Right : TextAlignment.Left;
                columns.Children.Add(cell.Space(20, 0, 20, 0));
            }
            table.Children.Add(new Border {
                Height = index == 0 ? 54 : 63, Child = columns,
                Background = index == 0 ? Ui.Brush("#ECF0F6") : index % 2 == 0 ? Ui.Brush("#F6F8FA") : Brushes.White,
                BorderBrush = Ui.Brush("#DAE0E6"), BorderThickness = new Thickness(0, 0, 0, 1)
            });
        }
        Row(0, "地区", "上周数量", "本周数量", "变动", "渠道", "备注");
        int count = 0;
        foreach (var item in items)
            Row(++count, item.Area, item.Last, item.Current, item.Diff, item.Channel, item.Review);
        var panel = Ui.Stack(Ui.Text("销售周报", 38, "#1E2B42", true),
            Ui.Text("本周订单量    /    按地区汇总", 21, "#5C6A83").Space(0, 6, 0, 31), table,
            Ui.Text("示例数据     ·     本周共 7,004 单", 18, "#647389").Space(0, 22));
        var page = new Border { Background = Brushes.White, Padding = new Thickness(54, 38, 54, 10), Child = panel };
        page.Measure(new Size(1184, 704));
        page.Arrange(new Rect(0, 0, 1184, 704));
        page.UpdateLayout();
        var image = new RenderTargetBitmap(1184, 704, 96, 96, PixelFormats.Pbgra32);
        image.Render(page);
        var encoder = new JpegBitmapEncoder { QualityLevel = 91 };
        encoder.Frames.Add(BitmapFrame.Create(image));
        using var buffer = new MemoryStream();
        encoder.Save(buffer);
        return buffer.ToArray();
    }
}
