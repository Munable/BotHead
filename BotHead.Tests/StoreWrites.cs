using BotHead;
using System.Diagnostics;
using System.IO;
using static BotHead.Util;

internal static partial class Tests
{
    static void StoreWrites(string temp, int rounds = 1)
    {
        var root = Path.Combine(temp, "rename-" + Id());
        var store = new Store(root);
        var path = Path.Combine(root, "studio.json");
        store.Change(s => s.Alias = "初始记录");
        int ran = 0;
        var watch = Stopwatch.StartNew();
        int block = 0;
        using (var locked = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            try
            {
                store.Change(s => { ran++; s.Alias = "未保存"; s.Reserved = true; });
            }
            catch (Exception ex) when (MayClear(ex)) { block = ex.HResult; }
            Check(block != 0 && ran == 1 && store.Read(s => s.Alias == "初始记录" && !s.Reserved) &&
                new Store(root).Read(s => s.Alias == "初始记录" && !s.Reserved),
                "文件持续被占用时只执行一次改动，旧磁盘记录和内存状态保持一致");
        }
        Console.WriteLine($"Persistent reader HRESULT {block:X8}, rejected after {watch.ElapsedMilliseconds} ms");
        Check(!Directory.EnumerateFiles(root, "*.tmp").Any(), "未提交时清理本次创建的临时文件");
        long longest = 0;
        for (int i = 0; i < rounds; i++)
        {
            using var handle = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            using var signal = new ManualResetEventSlim();
            int delay = new[] { 45, 96, 60, 20, 130 }[i % 5];
            var release = new Thread(() =>
            {
                signal.Wait();
                Thread.Sleep(delay);
                handle.Dispose();
            })
            {
                IsBackground = true
            };
            release.Start();
            string goal = "已提交-" + i;
            watch.Restart();
            try
            {
                store.Change(s => { ran++; s.Alias = goal; signal.Set(); });
            }
            finally { signal.Set(); release.Join(); }
            longest = Math.Max(longest, watch.ElapsedMilliseconds);
            Require(ran == 2 + i && store.Read(s => s.Alias) == goal && new Store(root).Read(s => s.Alias) == goal,
                "临时占用期间重复执行了改动或提交与回读不一致");
        }
        Check(!Directory.EnumerateFiles(root, "*.tmp").Any() && ran == 1 + rounds,
            "临时占用解除后提交同一份数据，重新打开仍能读回，未重放改动");
        bool stopped = false;
        var before = Hash(File.ReadAllBytes(path));
        try
        {
            Atomic(path, Utf("不会覆盖"), overwrite: false);
        }
        catch (IOException) { stopped = true; }
        Check(stopped && Hash(File.ReadAllBytes(path)) == before && !Directory.EnumerateFiles(root, "*.tmp").Any(),
            "只允许新建的文件在目标已存在时不覆盖，不遗留临时文件");
        Check(!MayClear(new FileNotFoundException()) && !MayClear(new InvalidOperationException()) &&
            !MayClear(new IOException("disk", unchecked((int)0x80070070))), "文件缺失、逻辑错误和空间不足不按短期占用处理");
        Console.WriteLine($"Store writes {rounds}, mutation calls {ran}, longest successful write {longest} ms");
    }
}
