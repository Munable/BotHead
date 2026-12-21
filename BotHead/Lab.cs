using System.IO.Compression;
namespace BotHead;

// Development bootstrap. Only the compiled application files are offered, once, to a literal LAN address.
// The recipient checks SHA-256 through the independent DeskMCP channel before unpacking.
internal static partial class Lab
{
    public static async Task<int> Session(string mode, string ip, string pin)
    {
        using var life = new CancellationTokenSource();
        using var mutex = new Mutex(true, @"Local\BotHead-Desktop", out bool only);
        Require(only, "本机已打开");
        using var studio = new Studio(Home);
        var bridge = new Bridge(studio) { LabMode = true };
        studio.StopRequested = () => { life.Cancel(); return Task.CompletedTask; };
        studio.Network.Confirm = p =>
        {
            Require(p.Key == pin && p.Ip == ip, "测试设备证书不匹配");
            studio.Store.Note("已核验对端 · " + p.MachineName + " · " + p.Code);
            return Task.FromResult<Access?>(new(true, true, true));
        };
        bool first = studio.Store.Find(pin) == null;
        if (first)
            studio.Network.PairMode(true);
        studio.Start(mode == "dial");
        _ = Fire(() => bridge.Listen(life.Token), ex => studio.Store.Note("本地管道 " + ex.Message));
        if (first && mode == "dial")
            await studio.Network.Join(IPAddress.Parse(ip), pin, true);
        try
        {
            await Task.Delay(-1, life.Token);
        }
        catch (OperationCanceledException) { }
        return 0;
    }
    internal static async Task<int> OfferBuild(string target, string report, bool release = false)
    {
        IPAddress peer = IPAddress.Parse(target);
        Require(Lan.IsLocal(peer), "仅限同网段");
        using var zip = new MemoryStream();
        using (var archive = new ZipArchive(zip, ZipArchiveMode.Create, true))
        {
            if (release)
            {
                string path = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "dist", "BotHead.exe"));
                var file = new FileInfo(path);
                Require(file is { Exists: true, Length: > 30_000_000 and < 200_000_000 } &&
                    file.LinkTarget == null && file.Directory?.LinkTarget == null && file.Directory?.Parent?.LinkTarget == null, "缺少单文件发行包");
                var info = FileVersionInfo.GetVersionInfo(path);
                Require(info.ProductName == "BotHead 机器脑壳" && info.FileVersion?.StartsWith(Util.Version + ".") == true, "发行版本与本机联调版本不同");
                archive.CreateEntryFromFile(path, "BotHead.exe", CompressionLevel.NoCompression);
            }
            else
                foreach (var f in new[] { "BotHead.exe", "BotHead.dll", "BotHead.deps.json", "BotHead.runtimeconfig.json", "Microsoft.Windows.SDK.NET.dll", "WinRT.Runtime.dll" })
                {
                    var file = Path.Combine(AppContext.BaseDirectory, f);
                    if (File.Exists(file))
                        archive.CreateEntryFromFile(file, f, CompressionLevel.Fastest);
                }
        }
        var bytes = zip.ToArray();
        using var timeout = new CancellationTokenSource(180000);
        using var listener = new TcpListener(IPAddress.Any, Port);
        listener.Start();
        Atomic(report, Utf(Hash(bytes)));
        while (true)
        {
            using var c = await listener.AcceptTcpClientAsync(timeout.Token);
            if (!((IPEndPoint)c.Client.RemoteEndPoint!).Address.Equals(peer))
                continue;
            using var stream = c.GetStream();
            byte[] magic = Utf("BOTHEAD-PACKAGE-1\n"), request = new byte[magic.Length];
            try
            {
                await stream.ReadExactlyAsync(request, timeout.Token);
            }
            catch (EndOfStreamException) { continue; }
            if (!magic.SequenceEqual(request))
                continue;
            await stream.WriteAsync(bytes, timeout.Token);
            return 0;
        }
    }
}
