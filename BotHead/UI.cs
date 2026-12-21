using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Interop;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
namespace BotHead;

internal static class Ui
{
    static readonly ConcurrentDictionary<string, Brush> colors = new();
    public static Brush Brush(string key) => key.StartsWith('#') ? colors.GetOrAdd(key, x =>
    {
        var b = (Brush)new BrushConverter().ConvertFromString(x)!;
        b.Freeze();
        return b;
    }) : (Brush)Application.Current.FindResource(key);
    public static TextBlock Icon(string glyph, int size = 16, string color = "Sub")
    {
        var icon = Text(glyph, size, color);
        icon.FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets");
        icon.TextAlignment = TextAlignment.Center;
        icon.Width = size + 3;
        icon.LineHeight = Math.Ceiling(size * 1.25);
        return icon;
    }
    public static Button WithIcon(this Button button, string glyph, string color = "Ink", int size = 15)
    {
        string label = button.Content?.ToString() ?? "";
        SetIconText(button, glyph, label, color, size);
        return button;
    }
    public static void SetIconText(Button button, string glyph, string label, string color = "Ink", int size = 15)
    {
        var words = Text(label, 13, color, true);
        button.Content = Row(Icon(glyph, size, color), words.Space(7));
        System.Windows.Automation.AutomationProperties.SetName(button, label);
    }
    public static Border Tag(string label, string color = "Sub", string bg = "Tile")
    {
        var content = Text(label, 12, color, true);
        return new Border
        {
            Child = content,
            CornerRadius = new(6),
            Padding = new(9, 3, 9, 3),
            Background = Brush(bg),
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Left
        };
    }
    public static Border Rule() => new() { Height = 1, Background = Brush("BorderLine") };
    public static string Tone(Job j) => JobEvidence.CheckOutcome(j) || !j.Terminal && (j.InitialModel != "" || j.Interaction != "") ? "Amber" : j.State switch
    {
        "done" or "resolved" => "Green",
        "rejected" or "failed" => "Red",
        "running" or "preparing" or "sending" => "Blue",
        "cancelled" => "Sub",
        _ => "Amber"
    };
    public static string ModeName(string key) => key switch { "persistent" => "持续", "swarm" => "Swarm", _ => "默认" };
    public static string AppName(string key) => key == "antigravity" ? "Antigravity" : "Codex";
    public static string When(long at, bool includeDate = false)
    {
        if (at <= 0 || at > 253402300799999)
            return "尚未确认";
        var local = DateTimeOffset.FromUnixTimeMilliseconds(at).LocalDateTime;
        return local.ToString(!includeDate && local.Date == DateTime.Today ? "HH:mm:ss" : "MM/dd HH:mm");
    }
    public static string Confirmed(long at)
    {
        if (at == 0)
            return "从未确认";
        long seconds = Math.Max(0, (Now - at) / 1000);
        return seconds < 5 ? "刚刚确认" : seconds < 60 ? seconds + " 秒前确认" : seconds < 3600 ? seconds / 60 + " 分钟前确认" : "上次确认 " + When(at);
    }
    internal static int MenuJump(Key key, ModifierKeys modifiers, int count) =>
        count < 1 || modifiers != ModifierKeys.None ? -1 : key == Key.Home ? 0 : key == Key.End ? count - 1 : -1;
    public static void Popup(Button anchor, IEnumerable<(string Label, bool Active, Action Pick)> items)
    {
        var menu = new ContextMenu
        {
            PlacementTarget = anchor,
            Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom,
            MaxWidth = Math.Min(560, SystemParameters.WorkArea.Width - 40),
            VerticalOffset = 5
        };
        foreach (var choice in items)
        {
            // The custom MenuItem template displays literal text, so escaping
            // access keys would double the underscores in project names.
            var option = new MenuItem { Header = Short(choice.Label, 64), IsChecked = choice.Active, ToolTip = choice.Label };
            System.Windows.Automation.AutomationProperties.SetName(option, choice.Label);
            option.Click += (_, _) => { try { choice.Pick(); } catch (Exception e) { Report(e); } };
            menu.Items.Add(option);
        }
        menu.PreviewKeyDown += (_, e) =>
        {
            int index = MenuJump(e.Key, Keyboard.Modifiers, menu.Items.Count);
            if (index >= 0 && menu.Items[index] is MenuItem item && item.IsEnabled)
            {
                e.Handled = true;
                item.Focus();
                item.BringIntoView();
            }
        };
        menu.IsOpen = true;
    }
    public static TextBlock Text(string text, double size = 14, string color = "Ink", bool strong = false, bool wrap = false) => new()
    {
        Text = text,
        FontSize = size,
        Foreground = Brush(color),
        FontWeight = strong ? FontWeights.SemiBold : FontWeights.Normal,
        TextWrapping = wrap ? TextWrapping.Wrap : TextWrapping.NoWrap,
        VerticalAlignment = VerticalAlignment.Center,
        LineStackingStrategy = LineStackingStrategy.BlockLineHeight,
        LineHeight = Math.Ceiling(size * 1.52)
    };
    public static T Space<T>(this T element, double l = 0, double t = 0, double r = 0, double b = 0) where T : FrameworkElement
    {
        element.Margin = new(l, t, r, b);
        return element;
    }
    public static T DockAt<T>(this T element, Dock side) where T : FrameworkElement
    {
        DockPanel.SetDock(element, side);
        return element;
    }
    public static StackPanel Stack(params UIElement[] children)
    {
        var s = new StackPanel();
        foreach (var c in children)
            s.Children.Add(c);
        return s;
    }
    public static StackPanel Row(params UIElement[] children)
    {
        var s = Stack(children);
        s.Orientation = Orientation.Horizontal;
        return s;
    }
    public static DockPanel Docked(params UIElement[] children)
    {
        var d = new DockPanel();
        foreach (var c in children)
            d.Children.Add(c);
        return d;
    }
    public static Border Box(UIElement child, int pad = 18, string color = "Pane") => new()
    {
        Child = child,
        Padding = new(pad),
        CornerRadius = new(12),
        Background = Brush(color),
        BorderBrush = Brush("BorderLine"),
        BorderThickness = new(1)
    };
    public static Button Btn(string name, Action onClick, string? style = null)
    {
        var b = new Button { Content = name, VerticalAlignment = VerticalAlignment.Center };
        if (style != null)
            b.Style = (Style)Application.Current.FindResource(style);
        b.Click += (_, _) => { try { onClick(); } catch (Exception ex) { Report(ex); } };
        return b;
    }
    public static Button AsyncBtn(string name, Func<Task> run, string? style = null)
    {
        Button b = null!;
        b = Btn(name, async () => { b.IsEnabled = false; try { await run(); } catch (Exception ex) { Report(ex); } finally { b.IsEnabled = true; } }, style);
        return b;
    }
    public static void Report(Exception ex) => MessageBox.Show(ex.GetBaseException().Message, "BotHead  ·  提示", MessageBoxButton.OK, MessageBoxImage.Information);
    public static ScrollViewer Scroll(UIElement c) => new() { Content = c, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
    public static Window Dialog(string title, Window? owner, int width = 490)
    {
        var w = new Window
        {
            Title = "BotHead  ·  " + title,
            Width = width,
            SizeToContent = SizeToContent.Height,
            ResizeMode = ResizeMode.NoResize,
            WindowStartupLocation = owner?.IsVisible == true ? WindowStartupLocation.CenterOwner : WindowStartupLocation.CenterScreen,
            MaxHeight = SystemParameters.WorkArea.Height - 36,
            ShowInTaskbar = owner?.IsVisible != true
        };
        if (owner?.IsVisible == true)
            w.Owner = owner;
        Dark(w);
        return w;
    }
    [DllImport("dwmapi")] static extern int DwmSetWindowAttribute(nint h, int attr, ref int value, int size);
    public static void Dark(Window w)
    {
        w.Style = (Style)Application.Current.FindResource(typeof(Window));
        w.Language = System.Windows.Markup.XmlLanguage.GetLanguage("zh-CN");
        w.UseLayoutRounding = true;
        w.SnapsToDevicePixels = true;
        TextOptions.SetTextFormattingMode(w, TextFormattingMode.Display);
        TextOptions.SetTextRenderingMode(w, TextRenderingMode.ClearType);
        w.SourceInitialized += (_, _) => CaptionTheme(w);
    }
    internal static void CaptionTheme(Window window)
    {
        var handle = new WindowInteropHelper(window).Handle;
        if (handle == 0)
            return;
        int value = Appearance.Shared.IsLight ? 0 : 1;
        DwmSetWindowAttribute(handle, 20, ref value, 4);
    }
    public static DispatcherTimer Timer(int ms, Action tick)
    {
        var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(ms) };
        t.Tick += (_, _) => tick();
        t.Start();
        return t;
    }
    public static BitmapImage Decode(byte[] data)
    {
        var b = new BitmapImage();
        using var s = new MemoryStream(data);
        b.BeginInit();
        b.StreamSource = s;
        b.CacheOption = BitmapCacheOption.OnLoad;
        b.EndInit();
        b.Freeze();
        return b;
    }
    public static string Duration(long from, long to = 0)
    {
        long end = to == 0 ? Now : to;
        if (from <= 0 || end < from || end > 253402300799999)
            return "时长待核对";
        return SpanLabel(end - from);
    }
    internal static string VerifiedSpan(long ms)
    {
        string value = SpanLabel(ms);
        return ms >= 3600000 && ms <= 253402300799999 && ms / 1000 % 60 != 0 ? value + " " + ms / 1000 % 60 + " 秒" : value;
    }
    public static string SpanLabel(long ms)
    {
        if (ms is < 0 or > 253402300799999)
            return "未知";
        if (ms < 1000)
            return "不足 1 秒";
        var elapsed = TimeSpan.FromMilliseconds(ms);
        return elapsed.TotalHours >= 1 ? $"{(int)elapsed.TotalHours} 时 {elapsed.Minutes} 分" : elapsed.TotalMinutes >= 1 ? $"{(int)elapsed.TotalMinutes} 分 {elapsed.Seconds} 秒" : $"{elapsed.Seconds} 秒";
    }
    public static void Snapshot(FrameworkElement element, string path)
    {
        element.UpdateLayout();
        var capture = new RenderTargetBitmap((int)Math.Ceiling(element.ActualWidth), (int)Math.Ceiling(element.ActualHeight), 96, 96, PixelFormats.Pbgra32);
        capture.Render(element);
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(capture));
        using var fs = File.Create(path);
        png.Save(fs);
    }
}
