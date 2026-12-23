namespace BotHead;

// Only read local counters. No process names, command lines, paths or volumes on the LAN.
internal record MachineMeters(string Gpu, int? Load, long? VideoFree, long? VideoTotal, long? RamFree,
    long? RamTotal, long? DiskFree, long? DiskTotal, int? Cpu, long At, int? GpuClients = null)
{
    internal static readonly MachineMeters Empty = new("", null, null, null, null, null, null, null, null, 0);
    internal bool Fresh => Now - At is >= 0 and < 20_000;
    // Remote desktop clients can keep a compute context open indefinitely.
    // Require two distinct, light samples before sharing their GPU. Cache hits
    // and a single dip between frames must never count as two observations.
    internal const int SampleInterval = 1200;
    bool WasLight { get; init; }
    bool Light => GpuClients > 0 && Load is >= 0 and < 20 && VideoTotal > 0 &&
        VideoFree * 4 >= VideoTotal * 3 && VideoFree <= VideoTotal;
    internal MachineMeters After(MachineMeters previous) => this with {
        WasLight = At - previous.At is >= SampleInterval and < 20_000 &&
            Gpu == previous.Gpu && GpuClients == previous.GpuClients && previous.Light
    };
    internal bool ClientsBusy => GpuClients > 0 && !(WasLight && Light);
    internal bool GpuBusy => ClientsBusy || Load >= 80 ||
        VideoFree is long free && VideoTotal is long total && free * 10 < total;
    internal bool Heavy => Fresh && (GpuBusy || Cpu >= 95);
    internal static string Space(long? mib) => mib == null ? "—" : mib >= 1024 * 1024 ?
        (mib.Value / 1048576d).ToString("0.##") + " TiB" : (mib.Value / 1024d).ToString("0.#") + " GiB";
    internal string Card => Gpu == "" ? "本机算力" : Gpu.Replace("NVIDIA GeForce ", "").Replace(" Laptop GPU", "");
    internal string ComputeStatus => !Fresh || GpuClients == null ? "显卡计算进程数未知" :
        GpuClients == 0 ? "本次采样未发现显卡计算进程" :
        ClientsBusy ? "检测到显卡计算进程，等待负载和显存余量稳定" : "存在显卡计算进程，连续采样负载较低，显存充足";
    internal string Thermal => !Fresh ? "待采样" : GpuClients > 0 ? (Load == null ? "" : $"GPU {Load}% · ") + $"{GpuClients} 个计算进程" : Heavy ? "负载较高" :
        Load == null ? "未读取显卡" : $"GPU {Load}%";
    internal string Line => !Fresh ? "准备读取硬件状态" :
        (Load == null ? $"CPU {(Cpu == null ? "—" : $"{Cpu}%")}" : $"GPU {Load}%    显存可用 {Space(VideoFree)}") +
        $"    内存可用 {Space(RamFree)}";
    internal object Data(bool drive) => drive
        ? new { freeMiB = DiskFree, totalMiB = DiskTotal, sampledAt = At }
        : new { gpu = Card, gpuPercent = Load, cpuPercent = Cpu, vramFreeMiB = VideoFree,
            vramMiB = VideoTotal, ramFreeMiB = RamFree, computeProcesses = GpuClients, highLoad = Heavy, sampledAt = At };
}

internal static class MeterReader
{
    [StructLayout(LayoutKind.Sequential)]
    struct Memory
    {
        internal uint Length, Load;
        internal ulong Total, Free, Page, FreePage, Virtual, FreeVirtual, Extended;
    }
    [StructLayout(LayoutKind.Sequential)]
    struct GpuMemory { internal ulong Total, Free, Used; }
    [StructLayout(LayoutKind.Sequential)]
    struct GpuLoad { internal uint Compute, Memory; }
    [DllImport("kernel32.dll")] static extern bool GlobalMemoryStatusEx(ref Memory memory);
    [DllImport("kernel32.dll")] static extern bool GetSystemTimes(out ulong idle, out ulong kernel, out ulong user);
    // System32 only: never load a driver or run a command supplied by a project.
    [DllImport("nvml.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    static extern int nvmlInit_v2();
    [DllImport("nvml.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    static extern int nvmlShutdown();
    [DllImport("nvml.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    static extern int nvmlDeviceGetHandleByIndex_v2(uint index, out nint device);
    [DllImport("nvml.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    static extern int nvmlDeviceGetName(nint device, [Out] byte[] name, uint length);
    [DllImport("nvml.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    static extern int nvmlDeviceGetMemoryInfo(nint device, out GpuMemory memory);
    [DllImport("nvml.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    static extern int nvmlDeviceGetUtilizationRates(nint device, out GpuLoad use);
    [DllImport("nvml.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    static extern int nvmlDeviceGetComputeRunningProcesses_v3(nint device, ref uint count, nint infos);
    static readonly object sampleLock = new();
    static MachineMeters last = MachineMeters.Empty;
    static ulong oldIdle, oldTotal;
    internal static MachineMeters Poll()
    {
        lock (sampleLock)
        {
            if (Now - last.At is >= 0 and < MachineMeters.SampleInterval) return last;
            var a = MachineMeters.Empty;
            try
            {
                var m = new Memory { Length = (uint)Marshal.SizeOf<Memory>() };
                if (GlobalMemoryStatusEx(ref m))
                    a = a with { RamFree = (long)m.Free >> 20, RamTotal = (long)m.Total >> 20 };
                if (GetSystemTimes(out ulong idle, out var kernel, out var user))
                {
                    ulong total = kernel + user;
                    if (oldTotal > 0 && total > oldTotal && idle >= oldIdle)
                        a = a with { Cpu = Math.Clamp((int)Math.Round(100 - 100d * (idle - oldIdle) / (total - oldTotal)), 0, 100) };
                    (oldIdle, oldTotal) = (idle, total);
                }
                var d = new DriveInfo(Path.GetPathRoot(Environment.SystemDirectory)!);
                a = a with { DiskFree = d.AvailableFreeSpace >> 20, DiskTotal = d.TotalSize >> 20 };
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            try
            {
                if (nvmlInit_v2() == 0)
                {
                    try
                    {
                        if (nvmlDeviceGetHandleByIndex_v2(0, out var gpu) == 0)
                        {
                            byte[] name = new byte[128];
                            if (nvmlDeviceGetName(gpu, name, (uint)name.Length) == 0)
                                a = a with { Gpu = Encoding.UTF8.GetString(name).TrimEnd('\0') };
                            if (nvmlDeviceGetMemoryInfo(gpu, out var ram) == 0)
                                a = a with { VideoFree = (long)ram.Free >> 20, VideoTotal = (long)ram.Total >> 20 };
                            if (nvmlDeviceGetUtilizationRates(gpu, out var load) == 0 && load.Compute <= 100)
                                a = a with { Load = (int)load.Compute };
                            // Count only. No process identifiers or command lines, even temporarily.
                            uint count = 0;
                            int result = nvmlDeviceGetComputeRunningProcesses_v3(gpu, ref count, 0);
                            const int insufficientSize = 7;
                            if (result == 0 || result == insufficientSize && count > 0)
                                a = a with { GpuClients = checked((int)count) };
                        }
                    }
                    finally { nvmlShutdown(); }
                }
            }
            catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException) { }
            return last = (a with { At = Now }).After(last);
        }
    }
}

internal static class QuotaReading
{
    // A grant (e.g. "10,000 credits per month") must never become a live balance.
    // Only accept a bare amount, or a *single* clearly labelled balance.
    internal static decimal? Parse(string text, ResourceItem item)
    {
        if (text.Length > 256 || ResourceBook.Unit(item) == "") return null;
        string number = @"(?:[0-9]{1,3}(?:,[0-9]{3})+|[0-9]+)(?:\.[0-9]{1,4})?";
        string unit = item.Key switch
        {
            "cloud" => @"(?:USD|美元)?", "drive" => @"(?:TB)?",
            "flow" or "music" => @"(?:(?:Google )?(?:Flow (?:Music )?)?credits?|积分|点数)?",
            "colab" => @"(?:compute units?|计算单元|CC?U[s]?)?", _ => @"(?:单位)?"
        };
        string currency = item.Key == "cloud" ? @"(?:USD\s*)?\$?" : "";
        string amount = currency + @"\s*(?<balance>" + number + @")\s*" + unit;
        string label = @"(?:current balance|balance|remaining|available|当前余额|余额|可用|剩余|剩余额度|可用额度)";
        string pattern = @"^(?:(?:" + label + @"\s*[:：]?\s*)?" + amount + "|" + amount + @"\s*(?:remaining|left|available|可用))$";
        var m = Regex.Match(text.Trim(), pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100));
        if (!m.Success || !decimal.TryParse(m.Groups["balance"].Value, NumberStyles.AllowThousands |
            NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var value) || value > 1_000_000_000) return null;
        return value;
    }
    internal static string Show(decimal n) => n.ToString("#,0.####", CultureInfo.InvariantCulture);
}
