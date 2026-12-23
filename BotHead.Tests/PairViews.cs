using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Documents;
using System.Windows.Automation;
using System.IO;
using BotHead;

internal static partial class Tests
{
    // These are detached controls with sample names and callbacks only.
    // No network, pairing service, local permission entry or real UI events.
    static void PairViews(string? folder)
    {
        Grid Mount(FrameworkElement child, int width)
        {
            var grid = new Grid { Width = width, Background = Ui.Brush("Back") };
            TextElement.SetFontFamily(grid, new FontFamily("Microsoft YaHei UI"));
            grid.Children.Add(child);
            return grid;
        }
        void Paint(Grid grid, string file, double cap = 705)
        {
            grid.Height = double.NaN;
            grid.InvalidateVisual();
            grid.Measure(new Size(grid.Width, cap));
            var height = grid.Height = Math.Min(cap, Math.Ceiling(grid.DesiredSize.Height));
            grid.Measure(new Size(grid.Width, height));
            grid.Arrange(new Rect(0, 0, grid.Width, height));
            grid.UpdateLayout();
            if (folder != null)
            {
                var output = Path.Combine(folder, file + ".png");
                Ui.Snapshot(grid, output);
                using var handle = File.OpenRead(output);
                var image = new System.Windows.Media.Imaging.PngBitmapDecoder(handle,
                    System.Windows.Media.Imaging.BitmapCreateOptions.PreservePixelFormat,
                    System.Windows.Media.Imaging.BitmapCacheOption.OnLoad).Frames[0];
                var pixel = new byte[4];
                image.CopyPixels(new Int32Rect(image.PixelWidth / 2, image.PixelHeight - 2, 1, 1), pixel, 4, 0);
                if (pixel[3] == 0)
                    throw new Exception("底部未绘制 " + file);
            }
        }
        bool Has(Grid grid, string part) => Elements(grid).OfType<TextBlock>().Any(t => t.Text.Contains(part));
        bool Inside(Grid grid, FrameworkElement b) => b.ActualHeight > 0 &&
            b.TranslatePoint(new Point(b.ActualWidth, b.ActualHeight), grid) is var pt && pt.X <= grid.ActualWidth + 1 && pt.Y <= grid.ActualHeight + 1;
        long ms = 90521;
        var pair = new Pairing("东侧美术机", "STUDIO-ART", "192.168.50.20", "A2B7 3890 F01D", new string('E', 64)) { Remaining = () => ms };
        var view = new PairReview(pair, null, _ => throw new Exception("不会配对"), () => { });
        var identity=new PairReview(pair,null,_=>{},()=>{},identityOnly:true);
        var firstPair=Mount(identity.Content,500);
        Check(identity.Selection==new Access() && !Elements(firstPair).OfType<CheckBox>().Any() &&
            Has(firstPair,pair.Code) && Has(firstPair,"仅确认身份"),"固定主机配对不授予原生工作、维护和键鼠权限");
        var card = Mount(view.Content, 500);
        Paint(card, "pair-review");
        var checks = Elements(card).OfType<CheckBox>().ToArray();
        Check(checks.Length == 5 && view.Selection == new Access(true) && Has(card, "01:31") && Has(card, pair.Code) &&
            !view.Approve.IsDefault && Inside(card, view.Approve), "首次配对显示验证码与倒计时，默认只有接单，回车不会默认批准");
        var advanced = Elements(card).OfType<Button>().Single(b => AutomationProperties.GetName(b).StartsWith("更多权限"));
        Check(!Inside(card, checks[3]) && !Inside(card, checks[4]), "初次配对只显示接单、观看和接管，维护默认关闭");
        advanced.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        checks[2].IsChecked = true;
        checks[4].IsChecked = true;
        ms = 17777;
        view.Refresh();
        Paint(card, "pair-more");
        Check(Inside(card, checks[3]) && Inside(card, checks[4]) && !advanced.IsEnabled, "已选择的维护权限不能在确认前藏起来");
        Check(view.Selection == new Access(true, true, true, true, true) && Has(card, "含整机键鼠") && Has(card, "含更新") &&
            Has(card, "00:18"), "接管和更新分别包含观看与维护，底部汇总和剩余时间跟随变化");
        checks[1].IsChecked = false;
        checks[3].IsChecked = false;
        Paint(card, "pair-basic");
        Check(view.Selection == new Access(true) && Has(card, "不共享画面") && Has(card, "不允许维护"),
            "撤去观看和维护同时移除接管和更新");
        var small = new PairReview(pair, null, _ => throw new Exception("不会配对"), () => { }, true);
        var shortReview = Mount(small.Content, 500);
        Paint(shortReview, "pair-short", 413);
        Check(Inside(shortReview, small.Approve) && Inside(shortReview, small.Cancel) && Elements(shortReview).OfType<CheckBox>().All(t => Inside(shortReview, t)) &&
            Elements(shortReview).OfType<ScrollViewer>().All(v => v.ScrollableHeight < 1),
            "高度 413 时五项权限、确认和取消可直接看见");
        Paint(shortReview, "pair-smaller", 355);
        Check(Inside(shortReview, small.Approve) && Inside(shortReview, small.Cancel) &&
            Elements(shortReview).OfType<ScrollViewer>().Any(v => v.ScrollableHeight > 0),
            "更矮的核对窗口只滚动中间内容，验证码和底部操作保留");
        ms = 0;
        Check(!view.Refresh() && !view.Approve.IsEnabled, "倒计时结束后配对不可提交");
        var grant = new Access(true, true, false, false, false);
        var edit = new PairReview(pair, grant, _ => { }, () => { });
        var permissions = Mount(edit.Content, 500);
        Paint(permissions, "pair-rights");
        Check(edit.Selection == grant && Has(permissions, "设备指纹") && !Has(permissions, pair.Code) && edit.Refresh() &&
            edit.Approve.Content is "保存权限", "管理已配对电脑时沿用现有权限和设备指纹，不复用初次配对码");
        int runs = 0;
        bool open = true;
        var form = new PairSetup("北侧剪辑台", (ip, key) => { runs++; return Task.CompletedTask; }, () => open, () => { });
        var page = Mount(form.Content, 530);
        Offer[] samples = [new(pair.Key, pair.Name, pair.Ip, 33), new(new string('F', 64), pair.Name, "192.168.50.21", 11)];
        form.Refresh(175600, false, false, false, "192.168.50.10", []);
        Paint(page, "pair-search");
        Check(Has(page, "02:56") && Has(page, "正在查找") && Has(page, "192.168.50.10") && Inside(page, form.Manual) &&
            !Inside(page, form.Ip), "自动发现时保留本机地址和邀请时间，手动输入按需展开");
        form.Manual.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Paint(page, "pair-manual");
        Check(Inside(page, form.Ip) && Inside(page, form.Connect) && runs == 0, "查看手动地址并不发起连接");
        form.Manual.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Button[] Devices() => Elements(page).OfType<Button>().Where(b => AutomationProperties.GetName(b).StartsWith("配对 ")).ToArray();
        form.Refresh(90300, false, false, false, "192.168.50.10", samples);
        Paint(page, "pair-lan");
        var before = Devices();
        form.Manual.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        form.Refresh(81200, false, false, false, "192.168.50.10", samples.Reverse().Select(p => p with { Seen = 97 }).ToArray());
        Paint(page, "pair-lan-short", 430);
        Check(before.Length == 2 && Devices().SequenceEqual(before) && Has(page, "192.168.50.20") && Has(page, "192.168.50.21") &&
            Inside(page, form.Connect) && runs == 0, "两个同名设备分别标明地址，发现顺序或心跳变化不替换配对按钮");
        form.Refresh(10000, true, false, false, "192.168.50.10", samples);
        Paint(page, "pair-dial");
        Check(Devices().Length == 0 && Has(page, "本机只主动连接") && Inside(page, form.Ip) &&
            Inside(page, form.Connect), "只主动连接时不显示虚假的发现列表，提示从本机输入对方地址发起");
        form.Ip.Text = "192.168.50";
        form.Connect.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Paint(page, "pair-invalid");
        Check(runs == 0 && Has(page, "请输入对方") && form.Ip.IsEnabled && form.Connect.IsEnabled,
            "不完整的手动地址显示行内错误并保留输入，不发起连接");
        open = false;
        form.Ip.Text = "192.168.50.20";
        form.Connect.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(runs == 0, "关闭邀请后不能用旧输入框发起连接");
    }
}
