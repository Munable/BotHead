namespace BotHead;

internal static class Program
{
    [STAThread]
    static int Main(string[] args)
    {
        try
        {
            if (args is ["--resource-demo"]) return ResourceWindow.Launch(true);
            if (args is ["--resources"] || args.Length == 0)
            {
                using var worker = new StudioWorker(ResourceVault.Local());
                return ResourceWindow.Launch();
            }
            if (args is ["--resource-mcp"])
            {
                using var worker = new StudioWorker(ResourceVault.Local());
                Console.InputEncoding = Console.OutputEncoding = new UTF8Encoding(false);
                return new ResourceMcp(ResourceVault.Local(), MeterReader.Poll)
                    .Run(Console.In, Console.Out).GetAwaiter().GetResult();
            }
            if (args is ["--mcp"])
                return Bridge.Mcp().GetAwaiter().GetResult();
            if (args is ["--call", var tool, var encoded])
            {
                Console.OutputEncoding = new UTF8Encoding(false);
                var data = JsonNode.Parse(Convert.FromBase64String(encoded))!.AsObject();
                try
                {
                    Console.WriteLine(Bridge.Send(tool, data).GetAwaiter().GetResult().ToJsonString(Json));
                    return 0;
                }
                catch (Exception error) { Console.WriteLine(JsonSerializer.Serialize(new { error = error.Message })); return 1; }
            }
#if BOTHEAD_LAB
            if (args is ["--inspect-agy"])
            {
                Console.WriteLine(JsonSerializer.Serialize(Antigravity.Inspect(), Json));
                return 0;
            }
            if (args is ["--lab", var mode, var address, var pin])
                return Lab.Session(mode, address, pin).GetAwaiter().GetResult();
            if (args is ["--offer-build" or "--offer-release", var ip, var path])
                return Lab.OfferBuild(ip, path, args[0] == "--offer-release").GetAwaiter().GetResult();
            if (args is ["--identity", var root])
            {
                var store = new Store(root);
                using var identity = new Identity(store.Root);
                Atomic(Path.Combine(root, "public-id.txt"), Utf(identity.Key));
                return 0;
            }
            return DesktopApp.Launch(args.Contains("--outbound"), args.Contains("--lab-ui"), args.Contains("--tray"));
#else
            using var background = new StudioWorker(ResourceVault.Local());
            return DesktopApp.Launch(args.Contains("--outbound"),trayOnly:args.Contains("--tray"));
#endif
        }
        catch (Exception ex)
        {
            Directory.CreateDirectory(Home);
            File.AppendAllText(Path.Combine(Home, "startup.log"), DateTime.Now + " " + ex + "\n");
            return 1;
        }
    }
}
