using System.Net;
using System.Net.Sockets;
using System.Windows;
namespace BotHead;

// The optional walk-through owns two isolated profiles on loopback. It never
// starts the normal desktop, native clients, LAN discovery or the MCP pipe.
internal sealed class StationExperience : IDisposable
{
    internal readonly Studio Host, Worker;
    readonly int port;
    internal StationExperience(string root)
    {
        using(var listener=new TcpListener(IPAddress.Loopback,0))
        {
            listener.Start();
            port=((IPEndPoint)listener.LocalEndpoint).Port;
        }
        Host=new Studio(Path.Combine(root,"main"),0,fixedHost:true);
        Worker=new Studio(Path.Combine(root,"worker"),port,fixedHost:true);
        Host.Store.Change(s=>s.Alias="体验主机");
        Worker.Store.Change(s=>s.Alias="体验执行端");
    }
    internal async Task Connect()
    {
        Host.Network.Confirm=p=>Task.FromResult<Access?>(p.Key==Worker.Identity.Key?new():null);
        Worker.Network.Confirm=p=>Task.FromResult<Access?>(p.Key==Host.Identity.Key?new():null);
        Worker.Network.PairMode(true);
        Worker.Network.Start();
        for(int i=0;;i++)
        {
            try
            {
                await Host.Network.Join(IPAddress.Loopback,Worker.Identity.Key,true,port);
                break;
            }
            catch(SocketException) when(i<12) {await Task.Delay(120);}
        }
        Worker.Network.PairMode(false);
        Host.Network.PairMode(false);
        var w=Worker.Hub!;
        w.Configure(w.Plan with {Controller=Host.Identity.Key,Fingerprint=true});
        Host.Hub!.SetTarget(Worker.Identity.Key,true,1);
        long end=Environment.TickCount64+10000;
        while(!Host.Hub.Peers().Any(p=>p.Offer?.Tools.Length==1))
        {
            Require(Environment.TickCount64<end,"本机体验连接超时。");
            await Task.Delay(80);
        }
    }
    public void Dispose()
    {
        Host.Dispose();
        Worker.Dispose();
    }
    internal static int Launch()
    {
        try
        {
            string root=Path.Combine(Path.GetTempPath(),"BotHead-Try-"+Id());
            using var demo=new StationExperience(root);
            Task.Run(demo.Connect).GetAwaiter().GetResult();
            var app=new Application
            {
                ShutdownMode=ShutdownMode.OnMainWindowClose,
                Resources=new ResourceDictionary{Source=new Uri("Theme.xaml",UriKind.Relative)}
            };
            Appearance.Shared.Apply("light");
            var hub=demo.Host.Hub!;
            var window=new ResourceWindow(hub.Vault,station:demo.Host,training:true);
            demo.Host.StartQueues();
            return app.Run(window);
        }
        catch(Exception e)
        {
            MessageBox.Show("体验未启动，原有设置不受影响。\n"+Short(e.GetBaseException().Message,160),"BotHead");
            return 1;
        }
    }
}
