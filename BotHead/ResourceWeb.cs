namespace BotHead;

// The desktop owner chooses sites. The native client can only refer to a
// current, enabled route. No URL, prompt or browser profile crosses that call.
internal static class ResourceWeb
{
    internal static bool Direct(ResourceItem item) =>
        item.Key is "flow" or "music" or "cloud" || item.Custom && !item.Local && item.Site != null;

    internal static string Normalize(string address)
    {
        address = address.Trim();
        const string error = "请填公开的 HTTPS 网页地址，不含账号、参数或登录链接。";
        Require(address.Length is > 8 and <= 384 && address.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
            && address.IndexOfAny(['\\','?','#','@','"','<','>']) < 0
            && !address.Any(c => char.IsWhiteSpace(c) || char.IsControl(c) ||
                char.GetUnicodeCategory(c)==UnicodeCategory.Format), error);
        if (!Uri.TryCreate(address, UriKind.Absolute, out var u) || !u.IsWellFormedOriginalString()
            || u.Scheme != Uri.UriSchemeHttps || u.HostNameType != UriHostNameType.Dns || u.IsLoopback
            || !u.IsDefaultPort || u.UserInfo.Length > 0 || u.Query.Length != 0 || u.Fragment.Length != 0)
            throw new InvalidOperationException(error);
        var canonical = new UriBuilder(u) { Host = u.IdnHost }.Uri.AbsoluteUri;
        Require(canonical.Length <= 384, error);
        return canonical;
    }

    internal static string Address(ResourceItem item)
    {
        var site = item.Custom && !item.Local ? item.Site : ResourceBook.Stock.SingleOrDefault(x=>x.Key==item.Key)?.Site;
        return Normalize(site ?? throw new InvalidOperationException("此资源没有网页入口。"));
    }

    internal static void Launch(string url)
    {
        using var process = Process.Start(new ProcessStartInfo(Normalize(url)) { UseShellExecute = true });
    }

    internal static object Open(ResourceVault vault, string route, Action<string>? launcher)
    {
        var book = vault.Read();
        var item = ResourceSlots.Resolve(book, route);
        Require(!vault.Practice && Direct(item) && !book.Occupied(item), "此网页入口不可用或已占用，请重新查询。");
        var url = Address(item);
        (launcher ?? Launch)(url);
        return new { status = "requested", browser = "default", name = item.Name, site = url,
            note = "已请求默认浏览器打开网页。请用当前客户端的浏览器工具核对页面。未验证登录，未提交内容。" };
    }
}
