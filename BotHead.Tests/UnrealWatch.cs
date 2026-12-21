using BotHead;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;
using static BotHead.Util;

internal static partial class Tests
{
    // Explicit, bounded performance check on our own UE lab project. Only
    // aggregate counts leave this process. No keyboard hook, screenshots,
    // window names, application switches, cursor coordinates or input.
    static async Task ObserveUnreal(int id, int app, string label)
    {
        Require(Regex.IsMatch(label, @"^[A-Za-z0-9_]{2,36}\z"), "Invalid run label");
        string project = Path.Combine(Home, "Projects", "BotHead-Lab", "UE-BotHead");
        Require(File.Exists(Path.Combine(project, "BotHeadView.uproject")), "Missing isolated project");
        using var engine = Process.GetProcessById(id);
        using var client = Process.GetProcessById(app);
        Require(engine.ProcessName == "UnrealEditor" && client.ProcessName == "BotHead" &&
            engine.SessionId == client.SessionId && (DateTime.Now - engine.StartTime).TotalSeconds is >= 0 and < 180,
            "Expected recently launched UnrealEditor and this session's BotHead");
        string folder = Path.Combine(project, "Saved", "BotHead");
        Directory.CreateDirectory(folder);
        string path = Path.Combine(folder, label + ".jsonl");
        using var file = new StreamWriter(new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read));
        var watch = Stopwatch.StartNew();
        int samples = 0, visible = 0, focused = 0, observations = 0, moves = 0;
        int changes = 0, active = 0, sameProcess = 0;
        nint lastForeground = 0;
        System.Drawing.Point? previous = null;
        int blocks = 0, own = 0;
        bool qualified = false;
        void Save()
        {
            if (samples == 0)
                return;
            var entry = new
            {
                at = Now,
                samples,
                visible,
                focused,
                observations,
                moves,
                changes,
                active,
                sameProcess,
                clientCpu = (long)client.TotalProcessorTime.TotalMilliseconds,
                clientMiB = client.PrivateMemorySize64 / (1024 * 1024)
            };
            file.WriteLine(JsonSerializer.Serialize(entry, Json));
            file.Flush();
            ++blocks;
            if (visible > 0)
                ++own;
            samples = visible = focused = observations = moves = changes = active = sameProcess = 0;
        }
        while (!engine.HasExited && !client.HasExited && watch.Elapsed.TotalMinutes < 16)
        {
            if (samples == 0)
            {
                client.Refresh();
                engine.Refresh();
                qualified = engine.MainWindowTitle.Contains("BotHead", StringComparison.OrdinalIgnoreCase);
            }
            samples++;
            nint w = engine.MainWindowHandle;
            bool shown = qualified && w != 0 && Screen.IsWindowVisible(w) && !Screen.IsIconic(w);
            if (shown)
            {
                visible++;
                nint foreground = Screen.GetForegroundWindow();
                if (foreground != 0)
                {
                    active++;
                    if (foreground == w)
                        focused++;
                    if (Screen.GetWindowThreadProcessId(foreground, out var pid) != 0 && pid == id)
                        sameProcess++;
                }
                if (lastForeground != 0 && lastForeground != foreground)
                    changes++;
                lastForeground = foreground;
                if (Screen.GetCursorPos(out var pt))
                {
                    observations++;
                    if (previous.HasValue && previous.Value != pt)
                        moves++;
                    previous = pt;
                }
            }
            else
            {
                previous = null;
                lastForeground = 0;
            }
            if (samples >= 10)
                Save();
            await Task.Delay(90);
        }
        if (!client.HasExited)
            Save();
        Console.WriteLine($"BotHead UE / {label} · {blocks} samples, {own} with visible lab window");
        Require(own > 0, "No visible BotHead UE window");
    }
}
