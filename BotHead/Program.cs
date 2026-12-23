namespace BotHead;

internal static class Program
{
    [STAThread]
    static int Main(string[] args)
    {
        try
        {
            if(args.Length==0 && StationFiles.Ci.Equals(Path.GetFileName(Exe),DesktopInstall.Installer))
                return DesktopInstall.Launch();
            if (args is ["--try"]) return StationExperience.Launch();
            if (args is ["--resource-demo"]) return ResourceWindow.Launch(true);
            if (args is ["--resource-mcp"])
                return Bridge.Mcp(resourceAlias:true).GetAwaiter().GetResult();
            if (args is ["--mcp"])
                return Bridge.Mcp().GetAwaiter().GetResult();
            if (args is ["--mcp-full"])
                return Bridge.Mcp(full:true).GetAwaiter().GetResult();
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
            return DesktopApp.Launch(args.Contains("--outbound"),trayOnly:args.Contains("--tray"));
#endif
        }
        catch (Exception ex)
        {
            Directory.CreateDirectory(Home);
            File.AppendAllText(Path.Combine(Home, "startup.log"), DateTime.Now + " " + ex + "\n");
            if(args.Length==0 || args is ["--lan"] or ["--resources"])
                System.Windows.MessageBox.Show("BotHead 启动失败。请检查当前用户的 BotHead 配置和磁盘空间。\n"+
                    Short(ex.GetBaseException().Message,160)+"\n日志位置为 "+Path.Combine(Home,"startup.log"),"BotHead");
            return 1;
        }
    }
}
