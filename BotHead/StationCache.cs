namespace BotHead;

internal sealed partial class Station
{
    // Operator-initiated cleanup only. Enumerate approved manifest names,
    // never recurse through a project or follow a link into another tree.
    internal int ClearCache()
    {
        if(Journal.Warning!=null)throw new InvalidOperationException(Journal.Warning);
        Require(uploads.Wait(0),"正在传输，稍后再清理。");
        try
        {
            int count=0;
            var records=Journal.All().Where(x=>x.Receiving).ToArray();
            var keep=records.Where(x=>!x.Terminal).SelectMany(x=>x.Packet.Files.Select(f=>(x.Peer,f.Sha))).ToHashSet();
            void Remove(string path)
            {
                var full=Path.GetFullPath(path);
                Require(full.StartsWith(Journal.Base+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase),
                    "缓存路径不在执行目录内。");
                StationFiles.Plain(full);
                if(File.Exists(full)){File.Delete(full);count++;}
            }
            foreach(var work in records.Where(x=>x.Terminal && !running.ContainsKey(x.Id)))
            {
                var root=RunRoot(work.Id);
                foreach(var f in work.Packet.Files)
                {
                    if(!keep.Contains((work.Peer,f.Sha)))
                    {
                        string path=Blob(work.Peer,f.Sha);
                        Remove(path);
                        Remove(path+".part");
                    }
                    Remove(StationFiles.Within(Path.Combine(root,"inputs"),f.Name));
                }
                if(work.Packet.Operation=="blender.render") Remove(Path.Combine(root,"render.py"));
                if(work.Retrieved && work.Outputs!=null)
                    foreach(var output in work.Outputs)
                        Remove(StationFiles.Within(Path.Combine(root,"outputs"),output.Name));
            }
            return count;
        }
        finally { uploads.Release(); }
    }
}
