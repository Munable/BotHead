using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using static BotHead.Ui;

namespace BotHead;

// All geometry here is local. No extra frame request or remote pointer event.
internal readonly record struct ZoomBox(Size Image, Vector Offset, Rect Visible)
{
    public static ZoomBox Fit(Size view, Size source, double zoom, Vector wanted)
    {
        if (Math.Min(Math.Min(view.Width, view.Height), Math.Min(source.Width, source.Height)) <= 0 ||
            !double.IsFinite(source.Width + source.Height + view.Width + view.Height + zoom + wanted.X + wanted.Y))
            return new(new(), new(), new(0, 0, 1, 1));
        double factor = Math.Min(view.Width / source.Width, view.Height / source.Height) * Math.Clamp(zoom, 1, 4);
        var scaled = new Size(source.Width * factor, source.Height * factor);
        static (double position, double start, double shown) Axis(double full, double room, double move)
        {
            if (full <= room)
                return (0, 0, 1);
            double max = (full - room) / 2;
            var value = Math.Clamp(move, -max, max);
            return (value, (max - value) / full, room / full);
        }
        var x = Axis(scaled.Width, view.Width, wanted.X);
        var y = Axis(scaled.Height, view.Height, wanted.Y);
        return new(scaled, new(x.position, y.position), new(x.start, y.start, x.shown, y.shown));
    }
    public Vector CenterAt(Point fraction) => new((.5 - fraction.X) * Image.Width, (.5 - fraction.Y) * Image.Height);
}

internal sealed class ZoomMap
{
    readonly Image picture = new() { Stretch = Stretch.Fill, IsHitTestVisible = false };
    readonly System.Windows.Shapes.Path shade = new() { Fill = Brush("#92101A24"), IsHitTestVisible = false };
    readonly Border outline = new() { BorderBrush = Brush("Green"), BorderThickness = new(1.6), IsHitTestVisible = false };
    readonly Canvas content = new() { Background = Brush("#071014"), ClipToBounds = true, Cursor = Cursors.Cross };
    readonly bool large;
    readonly Border frame;
    long until;
    Rect shown;
    internal ZoomMap(Grid parent, bool large, Action<Point> pan, Action reset)
    {
        this.large = large;
        RenderOptions.SetBitmapScalingMode(picture, BitmapScalingMode.LowQuality);
        content.Children.Add(picture);
        content.Children.Add(shade);
        content.Children.Add(outline);
        frame = new Border
        {
            CornerRadius = new(6),
            Background = Brush("Glass"),
            Padding = new(3),
            BorderBrush = Brush("#8197A7"),
            BorderThickness = new(1),
            Child = content,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new(large ? 13 : 6),
            Visibility = Visibility.Collapsed
        };
        AutomationProperties.SetName(frame, "放大位置，点选或拖动定位，双击还原");
        parent.Children.Add(frame);
        Point Where(MouseEventArgs args)
        {
            var p = args.GetPosition(content);
            return new(Math.Clamp(p.X / Math.Max(content.ActualWidth, 1), 0, 1), Math.Clamp(p.Y / Math.Max(content.ActualHeight, 1), 0, 1));
        }
        content.MouseLeftButtonDown += (_, e) =>
        {
            e.Handled = true;
            if (e.ClickCount >= 2)
            {
                reset();
                return;
            }
            if (content.CaptureMouse())
                pan(Where(e));
        };
        content.MouseMove += (_, e) =>
        {
            if (!content.IsMouseCaptured)
                return;
            if (e.LeftButton == MouseButtonState.Pressed)
                pan(Where(e));
            else
                content.ReleaseMouseCapture();
            e.Handled = true;
        };
        content.MouseLeftButtonUp += (_, e) =>
        {
            if (content.IsMouseCaptured)
                content.ReleaseMouseCapture();
            e.Handled = true;
        };
        content.MouseWheel += (_, e) => e.Handled = true;
        content.MouseLeave += (_, _) => until = Environment.TickCount64 + 1300;
    }
    public void Update(ZoomBox box, Size view, ImageSource source)
    {
        if (box.Image.Width < 1 || box.Image.Height < 1 || view.Width < 150 || view.Height < 95)
        {
            Clear();
            return;
        }
        until = Environment.TickCount64 + 2800;
        double maxW = large ? Math.Clamp(view.Width * .174, 110, 188) : Math.Clamp(view.Width * .235, 60, 98);
        double maxH = large ? Math.Clamp(view.Height * .27, 64, 130) : Math.Clamp(view.Height * .32, 32, 66);
        double scale = Math.Min(maxW / box.Image.Width, maxH / box.Image.Height);
        double w = Math.Max(1, Math.Round(box.Image.Width * scale)), h = Math.Max(1, Math.Round(box.Image.Height * scale));
        content.Width = picture.Width = w;
        content.Height = picture.Height = h;
        var region = new Rect(w * box.Visible.X, h * box.Visible.Y, w * box.Visible.Width, h * box.Visible.Height);
        if (shown != region)
        {
            shown = region;
            var fill = new CombinedGeometry(GeometryCombineMode.Exclude,
                new RectangleGeometry(new Rect(0, 0, w, h)), new RectangleGeometry(region));
            fill.Freeze();
            shade.Data = fill;
            outline.Width = region.Width;
            outline.Height = region.Height;
            Canvas.SetLeft(outline, region.Left);
            Canvas.SetTop(outline, region.Top);
        }
        frame.Visibility = Visibility.Visible;
        picture.Source = source;
    }
    public void Refresh(ImageSource source)
    {
        if (frame.Visibility == Visibility.Visible && !ReferenceEquals(picture.Source, source))
            picture.Source = source;
    }
    public void Expire()
    {
        if (Environment.TickCount64 > until && !frame.IsMouseOver && !content.IsMouseCaptured)
            Clear();
    }
    public void Clear()
    {
        if (content.IsMouseCaptured)
            content.ReleaseMouseCapture();
        picture.Source = null;
        frame.Visibility = Visibility.Collapsed;
    }
}

internal sealed partial class MonitorFeed
{
    public bool ZoomKey(Key key, ModifierKeys modifiers)
    {
        if (key == Key.Escape && Selecting)
        {
            CancelSelection();
            return true;
        }
        if (modifiers != ModifierKeys.Control || Controlling || !AllowsZoom || !Fresh)
            return false;
        switch (key)
        {
            case Key.Add or Key.OemPlus:
                Magnify(1.25);
                return true;
            case Key.Subtract or Key.OemMinus:
                Magnify(.8);
                return true;
            case >= Key.D1 and <= Key.D9:
                return FocusDisplay(key - Key.D1);
            case >= Key.NumPad1 and <= Key.NumPad9:
                return FocusDisplay(key - Key.NumPad1);
            case Key.D0 or Key.NumPad0:
                Magnify(0);
                return true;
            default:
                return false;
        }
    }
    ZoomMap? position;
    ZoomBox GeometryAt(ImageSource image) => ZoomBox.Fit(View.RenderSize, new Size(image.Width, image.Height), Zoom, offset);
    internal void CenterAt(Point fraction)
    {
        if (!AllowsZoom || Controlling || !Fresh || Zoom <= 1 || surface.Source is not { } image ||
            !double.IsFinite(fraction.X + fraction.Y))
            return;
        offset = GeometryAt(image).CenterAt(fraction);
        UpdateTransform();
    }
    void ShowPosition(ZoomBox box, ImageSource source)
    {
        if (!AllowsZoom || Controlling || !Fresh)
        {
            position?.Clear();
            return;
        }
        position ??= new(View, IsViewer, CenterAt, () => Magnify(0));
        position.Update(box, View.RenderSize, source);
    }
}
