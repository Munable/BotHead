using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using static BotHead.Ui;

namespace BotHead;

// Process names are returned by the desktop which owns the windows. A
// shortcut narrows this list locally. It is never a claim that a particular
// client, project, or chat is selected inside that window.
internal sealed partial class ScopePicker
{
    string program = "";
    readonly Grid filters = new();
    readonly int reserved;
    static bool SameApp(string? a, string? b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
    internal static string[] Programs(IReadOnlyList<ViewTarget> all, string active)
    {
        IEnumerable<string> Priority()
        {
            if (active != "")
                yield return active;
            foreach (var w in all.Where(w => w.Foreground))
                yield return w.App;
            foreach (var standard in new[] { "Codex", "ChatGPT", "Antigravity", "UnrealEditor", "Blender" })
                if (all.FirstOrDefault(w => SameApp(w.App, standard)) is { } match)
                    yield return match.App;
            foreach (var w in all)
                yield return w.App;
        }
        var names = Priority().Where(n => !string.IsNullOrWhiteSpace(n))
            .Distinct(StringComparer.OrdinalIgnoreCase).Take(3).ToArray();
        return active == "" && (all.Count < 3 || names.Length < 2) ? [] : names;
    }
    ViewTarget[] Matches() => Filter(choices.Where(w => program == "" || SameApp(w.App, program)), Search.Text);
    void ClearFilter()
    {
        program = "";
        if (Search.Text == "")
            Render();
        else
            Search.Clear();
        if (Search.IsVisible)
            Search.Focus();
    }
    int generation;
    void Buttons()
    {
        var names = Programs(choices, program);
        bool show = names.Length > 0 && !reloading && !failed;
        filters.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        scroll.MaxHeight = Math.Clamp(SystemParameters.WorkArea.Height - 340 - reserved - (show ? 36 : 0), reserved > 0 ? 85 : 130, 320);
        if (!show)
        {
            filters.Children.Clear();
            filters.ColumnDefinitions.Clear();
            return;
        }
        // Preserve the row under the pointer when toggling a filter.
        if (filters.Children.Count == 0 || filters.Children.OfType<Button>().Skip(1).Any(b => b.Tag is not string n ||
            !choices.Any(w => SameApp(w.App, n)) && !SameApp(program, n)) ||
            program != "" && !filters.Children.OfType<Button>().Any(b => SameApp(b.Tag as string, program)))
        {
            filters.Children.Clear();
            filters.ColumnDefinitions.Clear();
            foreach (var name in names.Prepend(""))
            {
                int col = filters.ColumnDefinitions.Count;
                filters.ColumnDefinitions.Add(new());
                string label = name == "" ? "全部应用" : SameApp(name, "UnrealEditor") ? "UE" : name;
                var word = Text(label, 12, "Sub", true);
                word.TextTrimming = TextTrimming.CharacterEllipsis;
                var b = Btn("", () =>
                {
                    if (reloading || failed || name != "" && !choices.Any(w => SameApp(w.App, name)) && !SameApp(name, program))
                        return;
                    program = SameApp(name, program) ? "" : name;
                    Render();
                    if (Search.IsVisible)
                        Search.Focus();
                });
                b.Content = word;
                b.Tag = name;
                b.ToolTip = name == "" ? "保留关键词，显示所有应用" : "只筛选进程 " + name + "，不会切换画面";
                b.Padding = new(6, 5, 6, 5);
                b.HorizontalContentAlignment = HorizontalAlignment.Center;
                Grid.SetColumn(b, col);
                filters.Children.Add(b.Space(col == 0 ? 0 : 5));
            }
        }
        foreach (var b in filters.Children.OfType<Button>())
        {
            var name = (string)b.Tag;
            bool chosen = SameApp(name, program);
            b.Background = Brush(chosen ? "AccentSoft" : "Tile");
            ((TextBlock)b.Content).Foreground = Brush(chosen ? "Accent" : "Sub");
            AutomationProperties.SetName(b, (name == "" ? "全部应用" : "按进程筛选 " + name) + (chosen ? " · 当前筛选" : ""));
        }
    }
}
