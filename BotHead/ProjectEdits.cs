namespace BotHead;

// A cooperative editing lease stops competing BotHead publications. Local
// editors remain under their owner's control and can always save privately.
internal sealed record EditClaim(string File, string Member, string By, long Until, string RequestHash);
internal static class ProjectEdits
{
    static string PathFor(StudioFolder f)
    {
        var p=Path.Combine(f.Hub,"edits.json");
        StudioFolder.Plain(p);
        return p;
    }
    internal static List<EditClaim> Active(StudioFolder f) => Active(f, out _);
    static List<EditClaim> Active(StudioFolder f, out bool existing)
    {
        var items=StudioFolder.Records<EditClaim>(PathFor(f),512*1024,out existing);
        Require(items.Count<=96 && items.All(x=>StudioFolder.Allowed(x.File) && StudioFolder.ValidId(x.Member)
            && x.By.Length<=36 && x.Until<Now+9*3600000L),"请核对工作区占用记录。");
        return items.Where(x=>x.Until>Now).ToList();
    }
    internal static object Change(StudioFolder f,string file,string request,bool release,int minutes=45,bool desktop=false)
    {
        Require(StudioFolder.Allowed(file) && Regex.IsMatch(request,@"\A[a-zA-Z0-9_-]{8,64}\z")
            && minutes is >=1 and <=480,"请检查文件、编号和时长。");
        f.Verify();
        using var guard=f.Lock("sync");
        var records=Active(f,out bool existing);
        var claim=records.FirstOrDefault(x=>StudioFolder.Ci.Equals(x.File,file));
        string hash=Hash(Utf(f.Member+"|"+request));
        if (release && claim==null) return new {status="free"};
        if(claim!=null)
        {
            Require(claim.Member==f.Member && (hash==claim.RequestHash || desktop && release),
                "另一个线程正在编辑，请等它释放或在原电脑解除。");
            if(!release)return new {status="held",file,until=claim.Until};
            records.Remove(claim);
        }
        else
        {
            Require(records.Count<96,"文件占用数量已达上限。");
            claim=new(file,f.Member,f.Alias,Now+minutes*60000L,hash);
            records.Add(claim);
        }
        StudioFolder.Put(PathFor(f),records,replace:existing);
        return new {status=release?"released":"held",file,until=release?(long?)null:claim.Until};
    }
    internal static object[] Describe(IEnumerable<EditClaim> locks,StudioFolder f) =>
        locks.Select(l=>(object)new {file=l.File,by=l.By,until=l.Until,onThisPC=l.Member==f.Member}).ToArray();
}
