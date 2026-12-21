global using System.IO;
using BotHead;
using System.Windows;
using System.Windows.Controls;
using static BotHead.Util;

internal static partial class Tests
{
    // Build the real WPF visual tree offscreen. No input or test windows are sent to Windows.
    static void WpfRegression(string temp)
    {
        Exception? error = null;
        var thread = new Thread(() =>
        {
            try
            {
                var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                app.Resources = new ResourceDictionary { Source = new Uri("/BotHead;component/Theme.xaml", UriKind.Relative) };
                using var studio = new Studio(Path.Combine(temp, "wpf"));
                var first = new Job("a", "owner", new("case1", "lab", "首轮", "检查当前目录"), "done", "已完成", 1, 2, "exact-thread", "one");
                var last = first with
                {
                    Id = "b",
                    State = "running",
                    Turn = "two",
                    Created = 3,
                    Updated = 4,
                    Request = first.Request with
                    {
                        Parent = first.Id,
                        Title = "次轮",
                        Goal = "回到同一会话"
                    }
                };
                studio.Store.Change(s => { s.Jobs.Add(first.Id, first); s.Jobs.Add(last.Id, last); });
                var view = Dialogs.JobView(null, studio, last, null);
                IEnumerable<string> TextOf(DependencyObject d)
                {
                    if (d is TextBlock t)
                        yield return t.Text;
                    foreach (var c in LogicalTreeHelper.GetChildren(d).OfType<DependencyObject>())
                        foreach (var text in TextOf(c))
                            yield return text;
                }
                var root = (FrameworkElement)view.Window.Content;
                void Layout(double height)
                {
                    root.Measure(new Size(640, height));
                    root.Arrange(new Rect(0, 0, 640, height));
                    root.UpdateLayout();
                }
                Layout(738);
                Check(TextOf(root).Contains("回到同一会话"), "真实 WPF 详情树显示第二轮目标");
                view.Navigate(first);
                Layout(480);
                Check(TextOf(root).Contains("检查当前目录") && !TextOf(root).Contains("回到同一会话"), "窄屏切回首轮，旧状态控件已解除绑定");
                view.Navigate(last);
                studio.Store.Change(s => s.Jobs[last.Id] = last with { State = "done", Reason = "新回执", Updated = 6 });
                view.Refresh();
                view.Refresh();
                Layout(580);
                Check(TextOf(root).Contains("新回执") && TextOf(root).Count(t => t == "回到同一会话") == 1, "详情实时状态刷新不重挂控件、不残留旧轮次");
                view.Window.Close();
                using var layout = new Studio(Path.Combine(temp, "layout"));
                WorkspaceView(layout);
                app.Shutdown();
            }
            catch (Exception e) { error = e; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (error != null)
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(error).Throw();
    }
}
