using System.IO.Compression;

namespace BotHead;

// A private copy is a bearer credential for installing this owner's computers.
// The executable, update ZIP, discovery packets and profile JSON never contain it.
internal sealed class PersonalInstall
{
    internal const string FileName = "BotHead.personal";
    const int KeySize = 32;
    readonly byte[] secret;
    internal readonly string Host;
    PersonalInstall(byte[] data)
    {
        Require(data.Length is KeySize or 2 * KeySize && data.AsSpan(0,KeySize).IndexOfAnyExcept((byte)0)>=0,
            "个人安装包不完整。请用原来的安装包重新解压。");
        secret=data[..KeySize];
        Host=data.Length==KeySize ? "" : Convert.ToHexString(data.AsSpan(KeySize));
    }
    internal static void Import(string root,string installer)
    {
        var file=new FileInfo(installer);
        Require(file.Exists && file.Length is KeySize or 2 * KeySize && !file.Attributes.HasFlag(FileAttributes.ReparsePoint),
            "请把个人安装包完整解压后再安装。");
        var data=File.ReadAllBytes(installer);
        try
        {
            var item=new PersonalInstall(data);
            var old=Load(root,null,false);
            if(old!=null)
            {
                Require(old.Host==item.Host && CryptographicOperations.FixedTimeEquals(old.secret,item.secret),
                    "本机已使用其他个人安装包。已保留原有主机和权限。");
                return;
            }
            Atomic(Path.Combine(root,"personal.dpapi"),ProtectedData.Protect(data,null,DataProtectionScope.CurrentUser),false);
        }
        finally { CryptographicOperations.ZeroMemory(data); }
    }
    internal static PersonalInstall? Load(string root,string? installer,bool create)
    {
        var path=Path.Combine(root,"personal.dpapi");
        if(!File.Exists(path))
        {
            if(installer!=null)Import(root,installer);
            else if(create)
            {
                var key=RandomNumberGenerator.GetBytes(KeySize);
                try { Atomic(path,ProtectedData.Protect(key,null,DataProtectionScope.CurrentUser),false); }
                finally { CryptographicOperations.ZeroMemory(key); }
            }
            else return null;
        }
        var data=ProtectedData.Unprotect(File.ReadAllBytes(path),null,DataProtectionScope.CurrentUser);
        try { return new PersonalInstall(data); }
        finally { CryptographicOperations.ZeroMemory(data); }
    }
    // Only the group tag travels over UDP. TLS then requires possession of the
    // private key matching that specific advertised certificate fingerprint.
    byte[] Mac(string member,string role) =>
        HMACSHA256.HashData(secret,Utf("BotHead LAN v2\n"+member+"\n"+role));
    internal string Tag(string member,string role) => Convert.ToHexString(Mac(member,role));
    internal bool Matches(string member,string role,string tag)
    {
        if(role is not ("host" or "resource") || member.Length!=64 || tag.Length!=64 ||
            Host.Length!=0 && role=="host" && Host!=member)return false;
        Span<byte> actual=stackalloc byte[32];
        return Convert.FromHexString(tag,actual,out _,out int count)==System.Buffers.OperationStatus.Done &&
            count==32 && CryptographicOperations.FixedTimeEquals(Mac(member,role),actual);
    }
    // Generated archives always start with this entry. A renamed copy cannot
    // be selected as a normal job input. Do not expand arbitrary ZIP files.
    internal static bool IsInstaller(string path,PersonalInstall? current=null)
    {
        Span<byte> header=stackalloc byte[30+FileName.Length];
        using var s=File.OpenRead(path);
        int read=s.ReadAtLeast(header,header.Length,false);
        try { return IsInstaller(header[..read],s.Length,current); }
        finally { CryptographicOperations.ZeroMemory(header); }
    }
    internal static bool IsInstaller(ReadOnlySpan<byte> data,long length,PersonalInstall? current)
    {
        if(current!=null && length is KeySize or 2 * KeySize && data.Length>=KeySize &&
            CryptographicOperations.FixedTimeEquals(data[..KeySize],current.secret))return true;
        return data.Length>=30+FileName.Length && data[..4].SequenceEqual("PK\x03\x04"u8) &&
            data[26]==FileName.Length && data[27]==0 && data[30..].StartsWith("BotHead.personal"u8);
    }
    internal static void NewOwner(string destination,string exe)
    {
        var key=RandomNumberGenerator.GetBytes(KeySize);
        try { new PersonalInstall(key).Pack(destination,exe,""); }
        finally { CryptographicOperations.ZeroMemory(key); }
    }
    // On an existing host, exported copies are resources only. The host's own
    // TLS private key, MCP configuration and previously bound services stay put.
    internal void Export(string destination,string exe,string owner)
    {
        Require(Host=="" && StationFiles.ValidHash(owner),"请从主机保存个人安装包。");
        Pack(destination,exe,owner);
    }
    void Pack(string destination,string exe,string owner)
    {
        Require(!File.Exists(destination),"请选择一个新的文件名。");
        var temp=destination+"."+Id()+".tmp";
        try
        {
            using(var f=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None))
            using(var z=new ZipArchive(f,ZipArchiveMode.Create,false,Encoding.UTF8))
            {
                using(var s=z.CreateEntry(FileName,CompressionLevel.NoCompression).Open())
                {
                    s.Write(secret);
                    s.Write(Convert.FromHexString(owner));
                }
                z.CreateEntryFromFile(exe,DesktopInstall.Installer,CompressionLevel.NoCompression);
                var app=typeof(PersonalInstall).Assembly;
                foreach(var name in app.GetManifestResourceNames().Where(x=>x.StartsWith("Terms/",StringComparison.Ordinal)))
                {
                    using var from=app.GetManifestResourceStream(name)!;
                    using var to=z.CreateEntry(name).Open();
                    from.CopyTo(to);
                }
                using var instructions=z.CreateEntry("开始使用.txt").Open();
                instructions.Write(Utf("只给自己的电脑使用，请勿上传或转发这个安装包。\r\n"+
                    "把这份安装包完整解压到自己的各台电脑，打开「安装 BotHead.exe」。\r\n"+
                    (owner==""?"只在平时使用 AI 的电脑点「设为主机」。":"这份安装包只用于连接原来的主机。")+
                    "其他电脑会自动共享渲染、媒体处理、文件校验能力和硬件占用。可以随时暂停。\r\n"));
            }
            File.Move(temp,destination);
        }
        finally { if(File.Exists(temp))File.Delete(temp); }
    }
}
