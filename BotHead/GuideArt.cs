using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using static BotHead.Ui;

namespace BotHead;

// Small, theme-aware diagrams. No desktop pixels or saved task contents.
internal static class GuideArt
{
    static T At<T>(Canvas layer, T item, double x, double y) where T : FrameworkElement
    {
        Canvas.SetLeft(item, x);
        Canvas.SetTop(item, y);
        layer.Children.Add(item);
        return item;
    }

    static Border Rect(Canvas layer, double x, double y, double w, double h, double r, string color, string? edge = null)
    {
        return At(layer, new Border { Width = w, Height = h, CornerRadius = new(r), Background = Brush(color),
            BorderBrush = edge == null ? null : Brush(edge), BorderThickness = new(edge == null ? 0 : 1) }, x, y);
    }

    static void Disc(Canvas layer, double x, double y, double size, string color)
        => At(layer, new Ellipse { Width = size, Height = size, Fill = Brush(color) }, x, y);

    static void Plot(Canvas layer, int x, int y, int step, int width, int max)
    {
        int[] points = [28, 48, 37, 64, 57, 80, 96];
        for (int i = 0; i < points.Length; i++)
        {
            int h = points[i] * max / 100;
            var bar = Rect(layer, x + step * i, y - h, width, h, 3, "Accent");
            bar.Opacity = i == points.Length - 1 ? 1 : .32 + i * .066;
        }
    }

    internal static Viewbox Devices(bool waiting)
    {
        var layer = new Canvas { Width = 364, Height = 208 };
        var path = new System.Windows.Shapes.Path
        {
            Data = Geometry.Parse("M 78,116 V 69 Q 78,25 126,25 H 236 Q 260,25 260,55"),
            Stroke = Brush(waiting ? "Outline" : "Accent"), StrokeThickness = 2.2,
            StrokeDashArray = new DoubleCollection { 1, 3.5 }, StrokeDashCap = PenLineCap.Round
        };
        At(layer, path, 0, 0);
        Rect(layer, 138, 9, 48, 32, 16, waiting ? "MutedSoft" : "Accent", waiting ? "BorderLine" : null);
        At(layer, Icon(waiting ? "\uE72C" : "\uE72A", 17, waiting ? "Sub" : "OnAccent"), 152, 14);
        Rect(layer, 237, 151, 36, 29, 1, "Outline");
        Rect(layer, 210, 177, 89, 5, 2, "Sub");
        Rect(layer, 167, 50, 178, 114, 10, "Brand");
        Rect(layer, 172, 55, 168, 104, 6, "Pane");
        Rect(layer, 182, 65, 15, 83, 4, "AccentSoft");
        for (int i = 0; i < 3; i++)
            Disc(layer, 186.5, 72 + 14 * i, 6, i == 0 ? "Accent" : "Outline");
        Rect(layer, 208, 71, 63, 6, 3, "Ink");
        Rect(layer, 208, 83, 36, 4, 2, "Outline");
        Plot(layer, 208, 140, 17, 11, 48);
        Rect(layer, 208, 142, 116, 1, 0, "BorderLine");
        Rect(layer, 24, 93, 149, 92, 9, "Brand");
        Rect(layer, 29, 98, 139, 82, 5, "AccentSoft");
        Rect(layer, 44, 111, 109, 55, 7, "Pane", "BorderLine");
        Rect(layer, 56, 122, 52, 5, 2, "Accent");
        Rect(layer, 56, 133, 82, 4, 2, "Outline");
        Rect(layer, 56, 143, 62, 4, 2, "Outline");
        Rect(layer, 10, 182, 177, 8, 4, "Sub");
        Rect(layer, 78, 182, 40, 3, 1, "Outline");
        if (!waiting)
        {
            Disc(layer, 310, 33, 43, "SuccessSoft");
            At(layer, Icon("\uE73E", 22, "Green"), 319, 41);
        }
        return new Viewbox { Child = layer, Stretch = Stretch.Uniform, MaxWidth = 356, MaxHeight = 207,
            VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
    }

    internal static Viewbox Report(bool complete, bool compact)
    {
        var layer = new Canvas { Width = 388, Height = 184 };
        At(layer, Text("本周销售简报", 18, "Ink", true), 24, 15);
        At(layer, Text(complete ? "已整理" : "草稿", 12, complete ? "Green" : "Sub", true), 317, 20);
        Rect(layer, 24, 51, 340, 1, 0, "BorderLine");
        Plot(layer, 26, 151, 25, 16, 86);
        Rect(layer, 26, 154, 166, 1, 0, "Outline");
        At(layer, Text("订单总量", 13, "Sub"), 221, 68);
        At(layer, Text("7,004", 29, "Ink", true), 220, 85);
        At(layer, Text("较上周增加 278 单", 13, "Green"), 221, 133);
        return new Viewbox { Child = layer, Stretch = Stretch.Uniform, Height = compact ? 115 : 158,
            VerticalAlignment = VerticalAlignment.Center };
    }
}
