using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Automation;
using System.Diagnostics;
using System.Text.RegularExpressions;
using System.Runtime.InteropServices;
namespace BotHead;

// Desktop-only integration. Only interact with a verified official Antigravity window,
// never type into an arbitrary foreground window or fall back to an unrelated conversation.
internal sealed class AntigravityDesktop
{
    readonly nint window;
    readonly int pid;
    readonly string project;
    readonly string rootPath;
    public AntigravityDesktop(nint h, string path)
    {
        rootPath = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        if (!Directory.Exists(rootPath) || rootPath.StartsWith(@"\\"))
            throw new InvalidOperationException("需要本机的项目目录");
        project = Path.GetFileName(rootPath);

        GetWindowThreadProcessId(h, out var actual);
        using var process = Process.GetProcessById(actual);
        pid = process.Id;
        window = Windows().Single(w => w.Current.ClassName == "Chrome_WidgetWin_1" && !w.Current.BoundingRectangle.IsEmpty).Current.NativeWindowHandle;
        var installed = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "antigravity", "Antigravity.exe");
        var alternate = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Antigravity", "Antigravity.exe");
        if (h == 0 || !new[] { installed, alternate }.Contains(process.MainModule?.FileName, StringComparer.OrdinalIgnoreCase))
            throw new InvalidOperationException("无法确认 Antigravity 桌面应用");
    }
    IEnumerable<AutomationElement> Windows() => AutomationElement.RootElement.FindAll(TreeScope.Children,
        new PropertyCondition(AutomationElement.ProcessIdProperty, pid)).Cast<AutomationElement>();
    AutomationElement Root()
    {
        var app = AutomationElement.FromHandle(window);
        if (app.Current.ProcessId != pid)
            throw new InvalidOperationException("Antigravity 窗口已改变");
        return app;
    }
    public AutomationElement[] Visible()
    {
        return Root().FindAll(TreeScope.Descendants, Condition.TrueCondition).Cast<AutomationElement>()
            .Where(e => !e.Current.IsOffscreen && !e.Current.BoundingRectangle.IsEmpty).ToArray();
    }
    static AutomationElement? Find(AutomationElement[] nodes, ControlType type, params string[] labels)
    {
        return nodes.Where(e => e.Current.ControlType == type && labels.Contains(e.Current.Name, StringComparer.OrdinalIgnoreCase)).SingleOrDefault();
    }
    static void Click(AutomationElement e)
    {
        if (!e.Current.IsEnabled)
            throw new InvalidOperationException("控件不可用");
        if (e.TryGetCurrentPattern(InvokePattern.Pattern, out var click))
            ((InvokePattern)click).Invoke();
        else if (e.TryGetCurrentPattern(ExpandCollapsePattern.Pattern, out var open))
            ((ExpandCollapsePattern)open).Expand();
        else if (e.TryGetCurrentPattern(SelectionItemPattern.Pattern, out var select))
            ((SelectionItemPattern)select).Select();
        else
            throw new InvalidOperationException("客户端未提供该控件的操作权限");
    }
    public bool UpdateOffered(bool apply)
    {
        var nodes = Visible();
        var button = Find(nodes, ControlType.Button, "Restart to Update →", "Restart to Update", "重启以更新");
        if (button == null)
            return false;
        if (apply)
        {
            var view = Inspect();
            if (view.Draft || view.Busy || view.State == "waiting")
                throw new InvalidOperationException("有原生工作或草稿，暂停更新");
            Click(button);
        }
        return true;
    }
    public string PickFolder()
    {
        if (Find(Visible(), ControlType.Window, "Create Project") == null)
            throw new InvalidOperationException("没有可确认的新建项目对话框");
        var dialog = Windows().Single(e => e.Current.ClassName == "#32770" && e.Current.Name is "Open workspace" or "打开工作区");
        int w = dialog.Current.NativeWindowHandle;
        var current = dialog.Current;
        if (current.ProcessId != pid || current.ClassName != "#32770" || current.Name is not ("Open workspace" or "打开工作区"))
            throw new InvalidOperationException("需要处理 Antigravity 的窗口");
        var nodes = dialog.FindAll(TreeScope.Descendants, Condition.TrueCondition).Cast<AutomationElement>().Where(e => !e.Current.IsOffscreen).ToArray();
        var edit = Find(nodes, ControlType.Edit, "文件夹:", "Folder:");
        var confirm = Find(nodes, ControlType.Button, "选择文件夹", "Select Folder");
        if (edit?.Current.AutomationId != "1152" || confirm?.Current.AutomationId != "1")
            throw new InvalidOperationException("无法确认目录选择器");
        var value = (ValuePattern)edit.GetCurrentPattern(ValuePattern.Pattern);
        value.SetValue(rootPath);
        Thread.Sleep(200);
        if (!string.Equals(value.Current.Value, rootPath, StringComparison.OrdinalIgnoreCase) || dialog.Current.NativeWindowHandle != w || dialog.Current.ProcessId != pid)
            throw new InvalidOperationException("目录核对失败");
        Click(confirm);
        Thread.Sleep(900);
        return "folder picked";
    }
    [DllImport("user32.dll")] static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(nint h);
    [DllImport("user32.dll")] static extern bool IsIconic(nint h);
    [DllImport("user32.dll")] static extern bool ShowWindowAsync(nint h, int show);
    void Activate()
    {
        if (IsIconic(window))
        {
            ShowWindowAsync(window, 9);
            Thread.Sleep(250);
        }
        if (GetForegroundWindow() != window)
        {
            SetForegroundWindow(window);
            Thread.Sleep(200);
        }
        if (GetForegroundWindow() != window)
            throw new InvalidOperationException("需要先把 Antigravity 切到前台");
    }
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(nint h, out int owner);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern nint SendMessageTimeout(nint h, uint msg, nuint wParam, nint lParam, int flags, int ms, out nint result);
    void Fill(AutomationElement input, string text)
    {
        // Chromium's accessible input may ignore ValuePattern updates. Send only
        // printable text to this exact window. Never use Enter, hotkeys or the clipboard.
        if (text.Any(char.IsControl))
            throw new InvalidOperationException("消息含不支持的控制字符");
        for (var i = 0; i < text.Length; i++)
        {
            if (i % 16 == 0)
            {
                GetWindowThreadProcessId(window, out var owner);
                if (window != GetForegroundWindow() || owner != pid || !input.Current.HasKeyboardFocus)
                    throw new InvalidOperationException("消息框失去焦点，已停止填写 " + i);
            }
            if (SendMessageTimeout(window, 0x0102, text[i], 1, 2, 700, out _) == 0)
                throw new InvalidOperationException("Antigravity 未响应输入");
        }
    }
    static string Value(AutomationElement el) => ((ValuePattern)el.GetCurrentPattern(ValuePattern.Pattern)).Current.Value;

    const string Placeholder = "Ask anything, @ to mention, / for actions";
    static bool Empty(AutomationElement input, bool canSend, bool placeholder)
    {
        string value = Value(input);
        if (value == "")
            return !canSend;
        // Chromium may expose one visual paragraph break after removing a chip.
        if (value != "\n" || canSend)
            return false;
        return placeholder && input.FindFirst(TreeScope.Descendants,
            new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button)) == null;
    }
    static bool BlankEditor(AutomationElement input, AutomationElement[] nodes) =>
        Empty(input, nodes.Any(e => e.Current.ControlType == ControlType.Button && e.Current.Name == "Send message" && e.Current.IsEnabled),
            nodes.Any(e => e.Current.ControlType == ControlType.Text && e.Current.Name == Placeholder));
    static bool HasSwarmChip(AutomationElement input) => input.FindAll(TreeScope.Descendants, new AndCondition(
        new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button),
        new PropertyCondition(AutomationElement.NameProperty, "swarm"))).Count == 1;
    internal static bool SameDraft(string actual, string goal, bool chip, bool command) =>
        command == chip && actual == (command ? "swarm " : "") + goal;
    // The native accessibility provider exposes the app's own breadcrumb and
    // conversation URLs. We only compare their IDs. Never connect to its HTTP server.
    static Uri? Route(AutomationElement node)
    {
        if (!node.TryGetCurrentPattern(ValuePattern.Pattern, out var p))
            return null;
        if (!Uri.TryCreate(((ValuePattern)p).Current.Value, UriKind.Absolute, out var u) ||
            !u.IsLoopback || u.Scheme is not ("http" or "https"))
            return null;
        return u;
    }
    static string GuidPart(string? value) => Guid.TryParseExact(value, "D", out var g) ? g.ToString() : "";
    static string ProjectKey(Uri? u)
    {
        if (u == null)
            return "";
        var part = u.Query.TrimStart('?').Split('&').SingleOrDefault(s => s.StartsWith("project=", StringComparison.Ordinal));
        return part == null ? "" : GuidPart(Uri.UnescapeDataString(part[8..]));
    }
    static string ThreadKey(Uri? u) => u != null && u.AbsolutePath.StartsWith("/c/") ? GuidPart(u.AbsolutePath.Substring(3)) : "";

    public sealed record View(string Thread, string ProjectId, string Model, string State, bool HasPrompt, bool IsNew, bool Linked, bool Draft, bool Busy, string Detail, bool Board = false, bool Members = false);
    sealed record Node(AutomationElement Element, string Name, ControlType Type);
    static Node[] ReadNodes(AutomationElement root)
    {
        var cache = new CacheRequest();
        cache.Add(AutomationElement.NameProperty);
        cache.Add(AutomationElement.ControlTypeProperty);
        cache.Add(AutomationElement.IsOffscreenProperty);
        cache.Add(AutomationElement.BoundingRectangleProperty);
        using (cache.Activate())
            return root.FindAll(TreeScope.Descendants, Condition.TrueCondition).Cast<AutomationElement>()
                .Where(e => !e.Cached.IsOffscreen || e.Cached.ControlType == ControlType.Text || e.Cached.ControlType == ControlType.Button || e.Cached.ControlType == ControlType.Group)
                .Select(e => new Node(e, e.Cached.Name, e.Cached.ControlType)).ToArray();
    }
    View Summary(Node[] nodes, string marker)
    {
        var loc = nodes.Where(n => n.Type == ControlType.Document).Select(n => Route(n.Element))
            .Where(u => u != null && (u.AbsolutePath == "/" || u.AbsolutePath.StartsWith("/c/", StringComparison.Ordinal))).Distinct().SingleOrDefault();
        if (loc == null)
            throw new InvalidOperationException("未能读取官方桌面的会话标识");
        string thread = ThreadKey(loc);
        string projectId = ProjectKey(loc);
        bool local = nodes.Any(n => n.Type == ControlType.Button && n.Name == "Where the agent runs, current: This computer");
        bool isNew = loc.AbsolutePath == "/" && local;
        var crumb = nodes.SingleOrDefault(n => n.Type == ControlType.Hyperlink && n.Name == "Project: " + project);
        string crumbId = crumb == null ? "" : ProjectKey(Route(crumb.Element));
        if (projectId == "" && thread != "")
            projectId = crumbId;
        bool linked = isNew ? nodes.Any(n => n.Type == ControlType.Button && n.Name == "Select project, current: " + project) :
            thread != "" && crumbId != "" && crumbId == projectId;
        const string prefix = "Select model, current: ";
        var model = nodes.FirstOrDefault(n => n.Type == ControlType.Button && n.Name.StartsWith(prefix, StringComparison.Ordinal))?.Name[prefix.Length..] ?? "";
        var input = nodes.SingleOrDefault(n => n.Type == ControlType.ComboBox && n.Name == "Message input");
        bool draft = input != null && !Empty(input.Element, nodes.Any(n => n.Type == ControlType.Button && n.Name == "Send message" && n.Element.Current.IsEnabled), nodes.Any(n => n.Type == ControlType.Text && n.Name == Placeholder));
        bool busy = nodes.Any(n => n.Type == ControlType.Button && n.Name is "Running" or "In progress" or "Cancel (Ctrl+D)");
        int log = Array.FindIndex(nodes, n => n.Type == ControlType.Text && n.Name == "Conversation Log");
        int user = Array.FindLastIndex(nodes, n => n.Type == ControlType.Button && n.Name == "Undo to this point");
        int prev = user <= 0 ? -1 : Array.FindLastIndex(nodes, user - 1, n => n.Type == ControlType.Button && n.Name == "Undo to this point");
        int start = Math.Max(log, prev) + 1;
        bool has = thread != "" && marker != "" && user >= start && nodes[start..user].Any(n => n.Type == ControlType.Text && HasMarker(n.Name, marker));
        var body = user < 0 && log < 0 ? Array.Empty<Node>() : nodes[(Math.Max(user, log) + 1)..];
        bool working = body.Any(n => n.Name is "Agent working" or "Cancel (Ctrl+D)" or "Stop generating");
        bool response = body.Any(n => n.Name == "Agent said") && body.Any(n => n.Type == ControlType.Group && n.Name == "Response actions");
        // Review is also shown next to a finished reply to open the file diff.
        // Never click it or assume that it is a request for permission.
        bool needsUser = body.Any(n => n.Type == ControlType.Button && (n.Name is "Allow" or "Accept" or "Deny" or "Reject" or "Run" or "Approve" ||
            n.Name == "Review" && (!response || working)));
        bool failed = body.Any(n => n.Type == ControlType.Button && n.Name is "Retry" or "Try again");
        bool stopped = body.Any(n => n.Type == ControlType.Text && (n.Name is "Agent stopped" or "Stopped by user" or "User stopped the agent" or "Cancelled by user" or "Agent canceled" ||
            n.Name.StartsWith("You stopped", StringComparison.OrdinalIgnoreCase)));
        var state = needsUser ? "waiting" : working ? "running" : stopped ? "stopped" : failed ? "error" : response && input != null ? "answered" : isNew ? "new" : "unknown";
        // Plain chat text and the composer chip do not prove that a team ran.
        bool board = has && body.Any(n => (n.Type == ControlType.Button || n.Type == ControlType.TabItem || n.Type == ControlType.Group) &&
            n.Name is "Swarm board" or "Swarm Board" or "Open swarm board" or "Show Swarm" or "Open Swarm" or "View swarm");
        bool members = board && body.Any(n => (n.Type == ControlType.Button || n.Type == ControlType.Hyperlink || n.Type == ControlType.ListItem) &&
            Regex.IsMatch(n.Name, @"^@\w[\w-]*\s+.*(working|running|completed|sleeping|idle|done)\b", RegexOptions.IgnoreCase));
        return new(thread, projectId, model, state, has, isNew, linked, draft, busy, needsUser ? "需要在原生应用中处理" : input == null ? "未找到消息框" : "", board, members);
    }
    internal static bool HasMarker(string text, string marker)
    {
        if (marker == "")
            return false;
        text = text.TrimStart();
        return text.StartsWith(marker, StringComparison.Ordinal) || text.StartsWith("swarm " + marker, StringComparison.Ordinal) ||
            text.StartsWith("/swarm " + marker, StringComparison.Ordinal);
    }
    public View Inspect(string marker = "") => Summary(ReadNodes(Root()), marker);
    View Check(AutomationElement[] nodes, string thread, string projectId, string model)
    {
        var view = Inspect();
        if (!view.Linked || view.Thread != thread || view.IsNew != (thread == "") || projectId != "" && view.ProjectId != projectId)
            throw new InvalidOperationException("本机项目或原生会话编号不一致，未发送");
        if (!view.IsNew && view.State is not ("answered" or "stopped"))
            throw new InvalidOperationException("原线程尚未确认结束，请先核对");
        if (view.Busy)
            throw new InvalidOperationException("原生应用中另有任务在执行");
        if (view.Model == "" || model != "" && !model.Equals(view.Model, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("当前模型不匹配，未提交");
        if (nodes.Any(n => n.Current.ControlType == ControlType.Window))
            throw new InvalidOperationException("请先在 Antigravity 处理对话框");
        return view;
    }
    static bool SwarmChoice(AutomationElement option)
    {
        var ui = option.Current;
        return ui.ControlType == ControlType.ListItem && ui.IsEnabled && ui.HasKeyboardFocus &&
            ui.Name.StartsWith("swarm (Preview & Quota Heavy) Run a swarm:", StringComparison.OrdinalIgnoreCase);
    }
    // Tab accepts a command suggestion; it must never submit a message. Only
    // address the verified foreground window, never the global input queue.
    void AcceptCommand(AutomationElement focused)
    {
        const int vk = 9, scan = 15;
        GetWindowThreadProcessId(window, out var owner);
        if (owner != pid || GetForegroundWindow() != window || !focused.Current.HasKeyboardFocus)
            throw new InvalidOperationException("命令控件已失焦，未发送");
        var repeat = 1 | (scan << 16);
        if (SendMessageTimeout(window, 0x0100, (nuint)vk, repeat, 2, 700, out _) == 0 ||
            SendMessageTimeout(window, 0x0101, (nuint)vk, unchecked((int)(repeat | 0xC0000000)), 2, 700, out _) == 0)
            throw new InvalidOperationException("原生应用未确认命令按键");
    }
    void CompleteSwarm(string projectId, string model, string thread = "")
    {
        var nodes = Visible();
        Check(nodes, thread, projectId, model);
        var editor = Find(nodes, ControlType.ComboBox, "Message input");
        var option = nodes.SingleOrDefault(SwarmChoice);
        if (editor == null || Value(editor) != "/swarm" || option == null)
            throw new InvalidOperationException("未确认原生 Swarm 命令候选，未提交");
        AcceptCommand(option);
        Thread.Sleep(550);
    }
    public string Compose(string text, string model, string thread = "", string projectId = "", bool swarm = false)
    {
        var nodes = Visible();
        var view = Check(nodes, thread, projectId, model);
        var input = Find(nodes, ControlType.ComboBox, "Message input") ?? throw new InvalidOperationException("未找到消息框");
        if (view.Draft || !BlankEditor(input, nodes))
            throw new InvalidOperationException("输入框有未发送内容");
        Activate();
        input.SetFocus();
        Thread.Sleep(250);
        if (!input.Current.HasKeyboardFocus || !BlankEditor(input, Visible()))
            throw new InvalidOperationException("焦点变更，已放弃填写");
        if (swarm)
        {
            if (thread != "")
                throw new InvalidOperationException("禁止在已有会话重建 Swarm");
            Fill(input, "/swarm");
            Thread.Sleep(520);
            CompleteSwarm(projectId, view.Model, thread);
            var selected = Visible();
            Check(selected, thread, projectId, view.Model);
            input = Find(selected, ControlType.ComboBox, "Message input") ?? throw new InvalidOperationException("消息框已变化，未提交");
            if (!input.Current.HasKeyboardFocus || !SameDraft(Value(input), "", HasSwarmChip(input), true))
                throw new InvalidOperationException("未确认 Swarm 原生命令标签，已保留草稿");
        }
        Fill(input, text);
        Thread.Sleep(400);
        var after = Find(Visible(), ControlType.ComboBox, "Message input") ?? throw new InvalidOperationException("输入框已变更");
        if (!SameDraft(Value(after), text, HasSwarmChip(after), swarm))
            throw new InvalidOperationException("模式或目标文本不一致，已保留草稿");
        return view.Model;
    }
    public void Submit(string expected, string model, string thread = "", string projectId = "", bool swarm = false)
    {
        var nodes = Visible();
        Check(nodes, thread, projectId, model);
        var input = Find(nodes, ControlType.ComboBox, "Message input") ?? throw new InvalidOperationException("消息框不可用");
        var send = Find(nodes, ControlType.Button, "Send message") ?? throw new InvalidOperationException("发送按钮不可用");
        if (!SameDraft(Value(input), expected, HasSwarmChip(input), swarm) || GetForegroundWindow() != window || !input.Current.HasKeyboardFocus)
            throw new InvalidOperationException("消息内容或焦点已改变，未提交");
        Click(send);
    }
    public View SelectThread(string thread, string projectId, bool allowDraft = false, Action? ensure = null)
    {
        if (GuidPart(thread) == "" || GuidPart(projectId) == "")
            throw new InvalidOperationException("缺少会话与项目编号");
        var v = Inspect();
        if (v.Thread == thread && v.ProjectId == projectId && v.Linked)
            return v;
        if (v.Draft && !allowDraft)
            throw new InvalidOperationException("原生客户端有未发送内容，保留现场");
        var list = ReadNodes(Root());
        var item = list.SingleOrDefault(n => n.Type == ControlType.Hyperlink && ThreadKey(Route(n.Element)) == thread);
        if (item == null)
            throw new InvalidOperationException("侧栏未列出原线程，请在 Antigravity 找到后继续");
        ensure?.Invoke();
        Click(item.Element);
        for (int i = 0; i < 15; i++)
        {
            Thread.Sleep(300);
            v = Inspect();
            if (v.Thread == thread && v.ProjectId == projectId && v.Linked)
                return v;
        }
        throw new InvalidOperationException("未能核对原生会话与项目");
    }
    public View SelectNew()
    {
        var view = Inspect();
        if (view.Draft || view.Busy)
            throw new InvalidOperationException("已有草稿或正在执行，已保留现场");
        if (!view.IsNew)
        {
            Click(Find(Visible(), ControlType.Hyperlink, "New Conversation") ?? throw new InvalidOperationException("未找到新会话入口"));
            Thread.Sleep(600);
        }
        return Inspect();
    }
    public void StopTurn(string thread, string projectId, string marker)
    {
        var nodes = ReadNodes(Root());
        var view = Summary(nodes, marker);
        if (!view.HasPrompt || view.Thread != thread || !view.Linked || view.ProjectId != projectId || view.State != "running")
            throw new InvalidOperationException("无法确认正在执行的是指定的原生线程");
        var cancel = Find(Visible(), ControlType.Button, "Cancel (Ctrl+D)") ?? throw new InvalidOperationException("原生应用未提供中断入口");
        Click(cancel);
    }
    static bool KnownActions(string[] names) =>
        names is ["Copy", "Good response", "Bad response"] or
            ["Copy", "Fork Conversation", "Good response", "Bad response"];

    // Chromium can expose a toolbar before the start of its containing
    // group. Buttons may have empty ranges, but their start positions
    // distinguish these labels from identical lines written by the agent.
    static string? BeforeActions(TextPattern pattern, System.Windows.Automation.Text.TextPatternRange reply,
        AutomationElement[] controls, string[] names)
    {
        if (!KnownActions(names))
            return null;
        const System.Windows.Automation.Text.TextPatternRangeEndpoint start = System.Windows.Automation.Text.TextPatternRangeEndpoint.Start;
        const System.Windows.Automation.Text.TextPatternRangeEndpoint end = System.Windows.Automation.Text.TextPatternRangeEndpoint.End;
        try
        {
            var first = pattern.RangeFromChild(controls[0]);
            if (first.CompareEndpoints(start, reply, start) <= 0 || first.CompareEndpoints(start, reply, end) >= 0)
                return null;
            var last = first;
            foreach (var button in controls.Skip(1))
            {
                var current = pattern.RangeFromChild(button);
                if (current.CompareEndpoints(start, last, start) <= 0 || current.CompareEndpoints(start, reply, end) >= 0)
                    return null;
                last = current;
            }
            var before = reply.Clone();
            before.MoveEndpointByRange(end, first, start);
            return before.GetText(AnswerPages.DesktopLimit + 1).Trim();
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or ElementNotAvailableException or COMException)
        {
            return null;
        }
    }
    internal static string WithoutActions(string text, string[] actions, string? before)
    {
        if (string.IsNullOrEmpty(before) || !KnownActions(actions))
            return text;
        int cut = text.Length;
        foreach (string label in actions.Reverse())
        {
            if (!text.AsSpan(0, cut).EndsWith(label, StringComparison.Ordinal))
                return text;
            cut -= label.Length;
            if (cut < 1 || text[cut - 1] != '\n')
                return text;
            cut--;
            if (cut > 0 && text[cut - 1] == '\r')
                cut--;
        }
        return text.AsSpan(0, cut).TrimEnd().SequenceEqual(before) ? before : text;
    }
    public string ReadReply(string thread, string projectId, string marker)
    {
        var nodes = ReadNodes(Root());
        var view = Summary(nodes, marker);
        if (view.Thread != thread || !view.Linked || view.ProjectId != projectId)
            throw new InvalidOperationException("请在官方客户端打开该任务的原会话，核对最后一轮");
        int log = Array.FindIndex(nodes, n => n.Type == ControlType.Text && n.Name == "Conversation Log");
        int prompt = Array.FindIndex(nodes, log + 1, n => n.Type == ControlType.Text && HasMarker(n.Name, marker));
        if (prompt < 0)
            throw new InvalidOperationException("此轮消息尚未载入，请在原生客户端滚动到该回合");
        int last = Array.FindIndex(nodes, prompt + 1, n => n.Type == ControlType.Button && n.Name == "Undo to this point");
        int next = Array.FindIndex(nodes, last + 1, n => n.Type == ControlType.Button && n.Name == "Undo to this point");
        int end = Array.FindIndex(nodes, last + 1, n => n.Type == ControlType.Group && n.Name == "Response actions");
        int start = end < 0 ? -1 : Array.FindLastIndex(nodes, end, n => n.Type == ControlType.Text && n.Name == "Agent said");
        if (last < 0 || start <= last || end <= start || next >= 0 && end >= next)
            throw new InvalidOperationException("无法确认原答复边界");
        var doc = nodes.First(n => n.Type == ControlType.Document && ThreadKey(Route(n.Element)) == thread);
        var pattern = (TextPattern)doc.Element.GetCurrentPattern(TextPattern.Pattern);
        var from = pattern.RangeFromChild(nodes[start].Element);
        var to = pattern.RangeFromChild(nodes[end].Element);
        var range = pattern.DocumentRange;
        range.MoveEndpointByRange(System.Windows.Automation.Text.TextPatternRangeEndpoint.Start, from, System.Windows.Automation.Text.TextPatternRangeEndpoint.End);
        range.MoveEndpointByRange(System.Windows.Automation.Text.TextPatternRangeEndpoint.End, to, System.Windows.Automation.Text.TextPatternRangeEndpoint.Start);
        var controls = nodes[end].Element.FindAll(TreeScope.Descendants, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button))
            .Cast<AutomationElement>().ToArray();
        var actions = controls.Select(e => e.Current.Name).ToArray();
        string raw = range.GetText(AnswerPages.DesktopLimit + 1);
        var before = raw.Length <= AnswerPages.DesktopLimit ? BeforeActions(pattern, range, controls, actions) : null;
        if (raw.Length > AnswerPages.DesktopLimit || ThreadKey(Route(doc.Element)) != thread)
            throw new InvalidOperationException("会话已切换或原答复过长，请到原生应用查看");
        var text = WithoutActions(raw.Trim(), actions, before);
        if (text.Length == 0 || text.Contains(marker, StringComparison.Ordinal))
            throw new InvalidOperationException("请回到官方应用查看答复");
        return text;
    }
    // Only a local mapping action may create a project. Do not send a goal
    // until the URL ID and the project breadcrumb have both been checked.
    public View PrepareProject(bool allowCreate)
    {
        var initial = SelectNew();
        if (!initial.IsNew)
            throw new InvalidOperationException("请在 Antigravity 打开本机新会话");
        if (initial.Linked && initial.ProjectId != "")
            return initial;
        var stage = ChooseProject(allowCreate);
        if (stage == "new project" && allowCreate)
        {
            if (ChooseProject(true) != "local folder dialog")
                throw new InvalidOperationException("请先完成项目配置");
            PickFolder();
            if (ChooseProject(true) != "folder checked")
                throw new InvalidOperationException("目录选择未完成");
        }
        var view = Inspect();
        if (!view.Linked || !view.IsNew || view.ProjectId == "")
            throw new InvalidOperationException("未能核对项目，请先在 Antigravity 中关联本机目录");
        return view;
    }
    public string ChooseProject(bool allowCreate = false)
    {
        var nodes = Visible();
        var createDialog = Find(nodes, ControlType.Window, "Create Project");
        if (createDialog != null)
        {
            var local = Find(nodes, ControlType.Button, "This Computer");
            if (local == null || ((TogglePattern)local.GetCurrentPattern(TogglePattern.Pattern)).Current.ToggleState != ToggleState.On)
                throw new InvalidOperationException("需要本机项目");
            if (Find(nodes, ControlType.Text, project + "/") != null && nodes.Count(n => n.Current.Name == "Remove resource") == 1)
            {
                var next = Find(nodes, ControlType.Button, "Next") ?? throw new InvalidOperationException("项目目录未确认");
                Click(next);
                Thread.Sleep(700);
                return "folder checked";
            }
            var add = Find(nodes, ControlType.Button, "Add Folder");
            if (add == null)
                return "choose folder";
            Click(add);
            Thread.Sleep(850);
            return "local folder dialog";
        }
        if (Find(nodes, ControlType.Button, "Where the agent runs, current: This computer", "智能体运行位置，当前：此计算机") == null)
            throw new InvalidOperationException("需要在本机的新会话中选择项目");
        var dropdown = nodes.Single(n => n.Current.ControlType == ControlType.Button && n.Current.Name.StartsWith("Select project, current:", StringComparison.OrdinalIgnoreCase));
        if (dropdown.Current.Name.Equals("Select project, current: " + project, StringComparison.OrdinalIgnoreCase))
            return "selected";
        if (!nodes.Any(n => n.Current.ControlType == ControlType.Edit || n.Current.ControlType == ControlType.MenuItem))
        {
            Click(dropdown);
            Thread.Sleep(400);
            nodes = Visible();
        }
        var choice = Find(nodes, ControlType.MenuItem, project + " Project Settings", project);
        if (choice != null)
        {
            Click(choice);
            Thread.Sleep(400);
            return "existing";
        }
        var create = Find(nodes, ControlType.MenuItem, "New Project");
        if (!allowCreate || create == null)
            return "not found";
        Click(create);
        Thread.Sleep(650);
        return "new project";
    }
}
