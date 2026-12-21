using BotHead;
using System.IO;
using System.Text.Json;
using static BotHead.Util;

internal static partial class Tests
{
    // Read an explicitly selected, completed lab answer only. No window
    // navigation, clipboard, command execution, tool approval or message.
    static void VerifyAntigravityAnswer(string id, string expectedHash)
    {
        Require(Guid.TryParseExact(id, "N", out _) && expectedHash.Length == 64 && expectedHash.All(Uri.IsHexDigit),
            "请指定联调工作编号和预期原答复的 UTF-8 SHA-256");
        var ledger = JsonSerializer.Deserialize<Ledger>(File.ReadAllBytes(Path.Combine(Home, "studio.json")), Json)!;
        var job = ledger.Jobs[id];
        var lab = Path.Combine(Home, "Projects", "BotHead-Lab");
        var project = ledger.Projects["lab"];
        Require(job.Id == id && job.Request is { Project: "lab", Client: "antigravity" } &&
            job.State == "done" && job.Thread.Length > 0 && job.NativeProject.Length > 0 &&
            project.AgyProject == job.NativeProject && NativeProjects.Same(job.Root, lab) && NativeProjects.Same(project.Root, lab) &&
            job.Turn == Antigravity.Marker(job) && Screen.Available(), "需要已完成的 Antigravity 独立联调收件和可见桌面");
        var window = Antigravity.Window();
        Require(window != 0, "请在原应用中打开对应的联调会话");
        var app = new AntigravityDesktop(window, lab);
        void Confirm()
        {
            var current = app.Inspect(job.Turn);
            Require(current.Thread == job.Thread && current.ProjectId == project.AgyProject && current.Linked &&
                current.HasPrompt && !current.Busy && !current.Draft && current.State == "answered", "当前显示的不是指定的联调末轮");
        }
        Confirm();
        var value = app.ReadReply(job.Thread, job.NativeProject, job.Turn);
        Confirm();
        Check(Hash(Utf(value)).Equals(expectedHash, StringComparison.OrdinalIgnoreCase),
            "指定 Antigravity 会话的本轮答复与预期原文一致");
        Console.WriteLine($"Verified answer units {value.Length}");
    }
}
