using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using static BotHead.Ui;

namespace BotHead;

// Selections are fractions of the existing read-only picture. They never
// change the requested source, go on the wire, or become control coordinates.
internal readonly record struct ZoomSelection(Rect Image, Rect Content)
{
    internal static ZoomSelection At(Size view, ZoomBox box)
    {
        var image = new Rect(new Point((view.Width - box.Image.Width) / 2 + box.Offset.X,
            (view.Height - box.Image.Height) / 2 + box.Offset.Y), box.Image);
        return new(image, Rect.Intersect(image, new Rect(view)));
    }
    internal bool Inside(Point p) => !Content.IsEmpty && Content.Width > 0 && Content.Height > 0 &&
        double.IsFinite(p.X + p.Y) && Content.Contains(p);
    internal Rect Box(Point start, Point end)
    {
        if (!Inside(start) || !double.IsFinite(end.X + end.Y))
            return Rect.Empty;
        var to = new Point(Math.Clamp(end.X, Content.Left, Content.Right), Math.Clamp(end.Y, Content.Top, Content.Bottom));
        return new(start, to);
    }
    internal Rect Fraction(Rect r)
    {
        if (r.IsEmpty || !Content.Contains(r) || r.Width < 9 || r.Height < 9)
            return Rect.Empty;
        return new((r.X - Image.X) / Image.Width, (r.Y - Image.Y) / Image.Height, r.Width / Image.Width, r.Height / Image.Height);
    }
    internal static (double Zoom, Vector Offset) Fit(Size view, Size source, Rect region)
    {
        var fit = ZoomBox.Fit(view, source, 1, new());
        if (region.IsEmpty || !(region.Width > 0 && region.Height > 0) || !double.IsFinite(region.X + region.Y + region.Width + region.Height)
            || region.X < -1e-7 || region.Y < -1e-7 || region.Right > 1.0000001 || region.Bottom > 1.0000001 ||
            fit.Image.Width == 0 || fit.Image.Height == 0)
            return (1, new());
        var zoom = Math.Clamp(Math.Min(view.Width / (fit.Image.Width * region.Width),
            view.Height / (fit.Image.Height * region.Height)), 1, 4);
        var anchor = new Point(region.X + region.Width / 2, region.Y + region.Height / 2);
        var move = ZoomBox.Fit(view, source, zoom, new()).CenterAt(anchor);
        return (zoom, ZoomBox.Fit(view, source, zoom, move).Offset);
    }
}

internal sealed partial class MonitorFeed
{
    sealed class SelectionOverlay
    {
        readonly System.Windows.Shapes.Path dim = new() { Fill = Brush("#9804090E") };
        readonly Border edge = new() { BorderBrush = Brush("Green"), BorderThickness = new(1.6), CornerRadius = new(2) };
        readonly TextBlock label = Text("", 12, "Ink", true);
        readonly Border hint;
        internal readonly Canvas Root = new() { IsHitTestVisible = false, ClipToBounds = true };
        public SelectionOverlay(Grid view)
        {
            hint = Box(label, 6, "Glass");
            Root.Children.Add(dim);
            Root.Children.Add(edge);
            Root.Children.Add(hint);
            view.Children.Add(Root);
        }
        public void Draw(Size view, Rect rect, string message)
        {
            Root.Visibility = Visibility.Visible;
            bool valid = !rect.IsEmpty && rect.Width > 0 && rect.Height > 0;
            dim.Data = valid ? new CombinedGeometry(GeometryCombineMode.Exclude,
                new RectangleGeometry(new Rect(view)), new RectangleGeometry(rect)) : null;
            edge.Visibility = valid ? Visibility.Visible : Visibility.Collapsed;
            if (valid)
            {
                Canvas.SetLeft(edge, rect.Left);
                Canvas.SetTop(edge, rect.Top);
                edge.Width = rect.Width;
                edge.Height = rect.Height;
            }
            label.Text = message;
            hint.Measure(new(double.PositiveInfinity, double.PositiveInfinity));
            double x = Math.Max(4, (view.Width - hint.DesiredSize.Width) * .5);
            double y = valid && rect.Top > hint.DesiredSize.Height + 15 ? 7 :
                Math.Max(4, view.Height - hint.DesiredSize.Height - 7);
            Canvas.SetLeft(hint, x);
            Canvas.SetTop(hint, y);
        }
        public void Hide()
        {
            dim.Data = null;
            Root.Visibility = Visibility.Collapsed;
        }
    }

    SelectionOverlay? selection;
    ZoomSelection range;
    Point? start;
    internal bool Selecting { get; private set; }
    internal bool MultiDisplay => Target.Hwnd == 0 && displays != null;
    internal bool CanInspect => !Controlling && Fresh && AllowsZoom && surface.Source != null;
    internal event Action? SelectionChanged;
    internal void ArmSelection()
    {
        if (!CanInspect || Selecting || dragging != null)
            return;
        Selecting = true;
        position?.Clear();
        View.Cursor = Cursors.Cross;
        selection ??= new(View);
        selection.Draw(View.RenderSize, Rect.Empty, "拖框放大    ·    Esc 取消");
        SelectionChanged?.Invoke();
    }

    internal bool StartSelection(Point point)
    {
        if (!CanInspect || start.HasValue || dragging != null || surface.Source is not { } image)
            return false;
        var current = ZoomSelection.At(View.RenderSize, GeometryAt(image));
        if (!current.Inside(point))
            return false;
        ArmSelection();
        start = point;
        range = current;
        return true;
    }

    internal void DragSelection(Point point)
    {
        if (!CanInspect)
        {
            CancelSelection();
            return;
        }
        if (start is not Point from || surface.Source is not { } image)
            return;
        var rect = range.Box(from, point);
        var r = range.Fraction(rect);
        var factor = ZoomSelection.Fit(View.RenderSize, new(image.Width, image.Height), r).Zoom;
        selection!.Draw(View.RenderSize, rect, r.IsEmpty ? "请拉大选框" :
            "松开放大到 " + factor.ToString("P0") + "    ·    Esc 取消");
    }
    internal void FinishSelection(Point point)
    {
        var r = start is Point from ? range.Fraction(range.Box(from, point)) : Rect.Empty;
        CancelSelection();
        if (!r.IsEmpty)
            FocusRegion(r);
    }
    internal void CancelSelection()
    {
        if (!Selecting)
            return;
        bool release = start.HasValue && View.IsMouseCaptured;
        start = null;
        Selecting = false;
        selection?.Hide();
        if (release)
            View.ReleaseMouseCapture();
        View.Cursor = Zoom > 1 ? Cursors.Hand : Cursors.Arrow;
        SelectionChanged?.Invoke();
    }
    void FocusRegion(Rect region)
    {
        if (!CanInspect || surface.Source is not { } image)
            return;
        CancelSelection();
        (Zoom, offset) = ZoomSelection.Fit(View.RenderSize, new(image.Width, image.Height), region);
        UpdateTransform();
        ZoomChanged?.Invoke();
    }
    internal DisplayPart[] OrderedDisplays() => displays?.OrderByDescending(p => p.Primary).ThenBy(p => p.X).ThenBy(p => p.Y).ToArray() ?? [];
    internal bool FocusDisplay(int index)
    {
        if (!CanInspect || !MultiDisplay || index < 0 || index >= displays!.Length)
            return false;
        var p = OrderedDisplays()[index];
        FocusRegion(new((double)p.X / nativeWidth, (double)p.Y / nativeHeight,
            (double)p.W / nativeWidth, (double)p.H / nativeHeight));
        return true;
    }
    internal void Inspect(Button owner)
    {
        if (Selecting)
        {
            CancelSelection();
            return;
        }
        if (!CanInspect)
            return;
        if (!MultiDisplay)
        {
            ArmSelection();
            return;
        }
        var list = OrderedDisplays();
        var link = LastLink;
        var generation = epoch;
        bool Valid() => CanInspect && generation == epoch && link == LastLink && list.SequenceEqual(OrderedDisplays());
        List<(string, bool, Action)> items = [("框选放大    Shift + 拖动", false, () => { if (Valid()) ArmSelection(); })];
        for (int i = 0; i < list.Length; i++)
        {
            int index = i;
            var p = list[i];
            string label = (p.Primary ? "主屏" : "屏幕 " + (i + 1)) + "    " + p.W + " × " + p.H;
            items.Add((label + (i < 9 ? "    Ctrl+" + (i + 1) : ""), false, () => { if (Valid()) FocusDisplay(index); }));
        }
        items.Add(("适应整幅画面    Ctrl+0", Zoom == 1, () => { if (Valid()) Magnify(0); }));
        Popup(owner, items);
    }
}
