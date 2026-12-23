using Google.Apis.Auth.OAuth2;
using Google.Apis.Auth.OAuth2.Flows;
using Google.Apis.Auth.OAuth2.Responses;
using Google.Apis.Util.Store;
using System.Net.Http;
using System.Net.Http.Headers;
namespace BotHead;

// Refresh endpoints are read-only. A balance is never a grant of permission.
// Only display fields are retained, never a provider response or identity.
internal sealed record WindowLimit(string Group, string Limit, decimal? Percent, long? Reset);
internal sealed record Reading(string Status, string Text, string Source, long At,
    decimal? Left = null, decimal? Rate = null, int? Running = null, WindowLimit[]? Windows = null)
{
    internal bool Fresh => Status == "read" && Now - At is >= 0 and < 900_000;
    internal bool UsageFresh => Status=="read" && Now-At is >=0 and <60_000;
    internal bool Depleted => Fresh && (Left == 0 || Windows is { Length: > 0 } &&
        Windows.GroupBy(w => w.Group).All(g => g.Any(w => w.Percent == 0)));
    internal static Reading No(string reason, string source = "") => new("unknown", reason, source, Now);
}

internal static class Quotas
{
    internal static string? Program(string name)
    {
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        string[] dirs = [Path.Combine(local, "BotHead", "tools", "colab", "Scripts"),
            Path.Combine(local, "BotHead", "tools", "media"),
            Path.Combine(Clients.Profile, ".local", "bin"),
            .. (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';')];
        return dirs.Select(x => x.Trim().Trim('"')).Where(x => x.Length > 2 && x[1] == ':' &&
            Path.IsPathFullyQualified(x) && !StudioFolder.Inside(x, Environment.GetFolderPath(Environment.SpecialFolder.InternetCache)))
            .Select(x => Path.Combine(x, name)).FirstOrDefault(File.Exists);
    }
    internal static async Task<string?> Query(string file, string[] args, int seconds = 12)
    {
        if (!File.Exists(file)) return null;
        Directory.CreateDirectory(Home);
        using var child = Clients.Child(file, Home, args);
        child.StandardInput.Close();
        var error = child.StandardError.ReadToEndAsync();
        var result = child.StandardOutput.ReadToEndAsync();
        try
        {
            await child.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(seconds));
            await error;
            var text = await result;
            return child.ExitCode == 0 && text.Length < 65536 ? text.Trim() : null;
        }
        catch
        {
            try { if (!child.HasExited) child.Kill(true); } catch { }
            return null;
        }
    }
    internal static bool SupportsUsage(string? version)
    {
        var m = Regex.Match(version ?? "", @"(?<!\d)(\d+\.\d+\.\d+)(?!\d)");
        return m.Success && System.Version.TryParse(m.Value, out var v) && v >= new System.Version(1, 5, 22);
    }
    internal static Reading Colab(string? output)
    {
        var match = Regex.Match(output?.Trim() ?? "",
            @"\ACurrent balance:\s*(?<left>[0-9]{1,10}(?:\.\d{1,6})?) compute units\r?\nUsage rate:\s*(?<rate>[0-9]{1,10}(?:\.\d{1,6})?)/hr\r?\nActive assignments:\s*(?<active>\d{1,6})\z",
            RegexOptions.CultureInvariant);
        if (!match.Success) return Reading.No("未能确认余额，请检查 Colab CLI 登录和版本。", "Colab CLI");
        decimal left = decimal.Parse(match.Groups["left"].Value, CultureInfo.InvariantCulture);
        decimal rate = decimal.Parse(match.Groups["rate"].Value, CultureInfo.InvariantCulture);
        int count = int.Parse(match.Groups["active"].Value, CultureInfo.InvariantCulture);
        return new("read", $"余 {QuotaReading.Show(left)} CU · {QuotaReading.Show(rate)} CU/h · {count} 个实例",
            "Colab CLI", Now, left, rate, count);
    }
    internal static Reading Agy(string? output)
    {
        const string source = "Antigravity CLI";
        try
        {
            var value = JsonNode.Parse(output ?? "");
            var groups = value?["command"]?["data"]?["groups"] as JsonArray ?? value?["groups"] as JsonArray;
            if (groups == null || value.Str("status","SUCCESS") != "SUCCESS" || value.Num("num_turns") != 0)
                return Reading.No("额度不可读，请检查原生登录。", source);
            List<WindowLimit> rows = [];
            foreach (var g in groups.Take(10))
            {
                if (g?["buckets"] is not JsonArray buckets) continue;
                var label = Short(g.Str("name","模型组"), 38);
                foreach (var w in buckets.Take(10))
                {
                    var id = Short(w.Str("id", w.Str("name", "额度")), 35);
                    var fraction = w?["remaining_fraction"] ?? w?["remainingFraction"];
                    decimal? percent = fraction is JsonValue f && f.TryGetValue<decimal>(out var d) && d is >= 0 and <= 1
                        ? Math.Floor(d * 1000) / 10m : null;
                    if (w.Flag("disabled")) percent = null;
                    long? reset = DateTimeOffset.TryParse(w.Str("reset_time", w.Str("resetTime")), out var date)
                        ? date.ToUnixTimeMilliseconds() : null;
                    rows.Add(new(label, id, percent, reset));
                }
            }
            if (!rows.Any(x => x.Percent != null)) return Reading.No("账号未返回订阅额度，未假定可用。", source);
            string line = string.Join(" · ", rows.Where(x => x.Percent != null).GroupBy(w => w.Group)
                .Take(3).Select(g => Short(g.Key, 22) + " 最低余 " + g.Min(w => w.Percent) + "%"));
            return new("read", line, source, Now, Windows:rows.ToArray());
        }
        catch { return Reading.No("无法核对额度格式。", source); }
    }
    internal static Reading Drive(string raw)
    {
        var q = JsonNode.Parse(raw)?["storageQuota"];
        if (!long.TryParse(q.Str("limit"), out var total) || total <= 0 ||
            !long.TryParse(q.Str("usage"), out var used) || used < 0) return Reading.No("账号未返回容量上限。", "Drive API");
        var free = Math.Max(0, total - used);
        decimal tb = free / 1_000_000_000_000m;
        return new("read", $"共享容量剩余 {MachineMeters.Space(free/1048576)} · 共 {MachineMeters.Space(total/1048576)}",
            "Drive API", Now, tb);
    }
    internal static Reading Tier(string raw)
    {
        string? plan = JsonNode.Parse(raw).Str("tier") switch
        {
            "SUBSCRIPTION_TIER_FREE" => "免费", "SUBSCRIPTION_TIER_PRO" => "Pro",
            "SUBSCRIPTION_TIER_PRO_PLUS" => "Pro+", _ => null
        };
        return plan == null ? Reading.No("官方接口未返回可识别的等级。", "Colab API") :
            new("read", $"Colab {plan} · 此接口未提供 CU 余额", "Colab API", Now);
    }
    internal static async Task<Reading> Probe(ResourceVault vault, string key)
    {
        if (vault.Practice) return Reading.No("练习模式不会登录。");
        try
        {
            if (key == "agy")
            {
                var exe = Clients.Agy;
                if (exe == null) return Reading.No("本机未发现 Antigravity CLI。");
                var v = await Query(exe, ["--version"], 5);
                if (!SupportsUsage(v)) return Reading.No("独立查额需要 CLI 1.5.22 或更新版，原生派活不受影响。");
                return Agy(await Query(exe, ["usage", "--json"]));
            }
            if (key == "colab" && Program("colab.exe") is string cli)
            {
                var result = Colab(await Query(cli, ["usage"], 20));
                if (result.Fresh || !GoogleLink.Linked(vault, key)) return result;
            }
            if (key is "drive" or "colab") return await GoogleLink.Fetch(vault, key);
            return Reading.No("只有官方网页可核对，未使用计费 API。");
        }
        catch { return Reading.No("本次读取失败，未将旧数据当作当前余额。"); }
    }
    internal static async Task<Reading> Refresh(ResourceVault vault, string key, bool scheduled = false)
    {
        var book = vault.Read();
        var item = book.Find(key) ?? throw new InvalidOperationException("请核对资源。");
        var rule = book.Rule(item);
        Require(!scheduled || book.Enabled(item) && book.AutoRead.Contains(key), "自动查询已关闭。");
        var observation = await Probe(vault, key);
        vault.Change(b =>
        {
            if (b.Rule(item).Revision == rule.Revision && (!scheduled || b.Enabled(item) && b.AutoRead.Contains(key)))
                b.Observed[key] = observation;
        });
        return observation;
    }
}

// Google owns the system-browser sign-in, code exchange and refresh logic.
// Desktop OAuth configuration is supplied explicitly, never taken from Chrome.
// One DPAPI file per capability avoids bundling Drive and Colab consent.
internal sealed class GoogleLink(ResourceVault vault, string key) : IDataStore
{
    internal static bool Linked(ResourceVault v, string name) => File.Exists(Path.Combine(v.StateDir, "google-" + name + ".bin"));
    static string Scope(string name) => name switch
    {
        "drive" => "https://www.googleapis.com/auth/drive.file",
        "colab" => "https://www.googleapis.com/auth/colaboratory.readonly",
        _ => throw new InvalidOperationException("没有此项授权。")
    };
    sealed record Stored(string Id, string Secret, string Response);
    readonly string path = Path.Combine(vault.StateDir, "google-" + key + ".bin");
    Stored? current;
    static readonly SemaphoreSlim gate = new(1,1);
    void Save() => Atomic(path, ProtectedData.Protect(JsonSerializer.SerializeToUtf8Bytes(current, Json),
        null, DataProtectionScope.CurrentUser));
    void Load() => current = JsonSerializer.Deserialize<Stored>(
        ProtectedData.Unprotect(File.ReadAllBytes(path), null, DataProtectionScope.CurrentUser), Json);
    public Task StoreAsync<T>(string k,T value)
    {
        Require(value is TokenResponse && current != null, "无法保存 Google 授权。");
        current = current! with { Response = Newtonsoft.Json.JsonConvert.SerializeObject(value) };
        return Task.CompletedTask;
    }
    public Task<T> GetAsync<T>(string k) => Task.FromResult(
        !string.IsNullOrEmpty(current?.Response) ? Newtonsoft.Json.JsonConvert.DeserializeObject<T>(current.Response)! : default!);
    public Task DeleteAsync<T>(string k) => ClearAsync();
    public Task ClearAsync() { current = null; return Task.CompletedTask; }
    GoogleAuthorizationCodeFlow.Initializer Init() => new()
    {
        ClientSecrets = new ClientSecrets { ClientId = current!.Id, ClientSecret = current.Secret },
        Scopes = new[] { Scope(key) }, DataStore = this
    };
    internal static async Task Connect(ResourceVault v, string name, string file, CancellationToken ct)
    {
        Require(!v.Practice && new FileInfo(file).Length < 65536, "请使用 Google 桌面应用的 OAuth 配置文件。");
        _ = Scope(name);
        var config = JsonNode.Parse(await File.ReadAllTextAsync(file, ct))?["installed"];
        var id = config.Str("client_id");
        var secret = config.Str("client_secret");
        Require(id.EndsWith(".apps.googleusercontent.com", StringComparison.Ordinal) && secret.Length > 0,
            "请使用 Google 桌面应用配置，不能使用服务账号或 API Key。");
        var link = new GoogleLink(v, name) { current = new(id, secret, "") };
        await gate.WaitAsync(ct);
        try
        {
            var credential = await GoogleWebAuthorizationBroker.AuthorizeAsync(link.Init(), new[] {Scope(name)},
                name, true, ct, link, new LocalServerCodeReceiver());
            await link.StoreAsync(name, credential.Token);
            link.Save();
        }
        finally { gate.Release(); }
    }
    internal static void Forget(ResourceVault v, string name)
    {
        _ = Scope(name);
        var link = new GoogleLink(v, name);
        if (File.Exists(link.path)) File.Delete(link.path);
        v.Change(b => { b.AutoRead.Remove(name); b.Observed.Remove(name); });
    }
    internal static async Task<Reading> Fetch(ResourceVault v, string name)
    {
        if (!Linked(v,name)) return Reading.No(name == "drive" ? "尚未连接 Google Drive。" : "未连接 Colab API 或 CLI。");
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(14));
        await gate.WaitAsync(limit.Token);
        try
        {
            var link = new GoogleLink(v, name);
            link.Load();
            using var flow = new GoogleAuthorizationCodeFlow(link.Init());
            var auth = new UserCredential(flow, name, await link.GetAsync<TokenResponse>(name));
            var token = await auth.GetAccessTokenForRequestAsync(null, limit.Token);
            using var client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false });
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer",token);
            var url = name == "drive" ? "https://www.googleapis.com/drive/v3/about?fields=storageQuota(limit,usage)"
                : "https://colaboratory.googleapis.com/v1beta/subscription";
            using var response = await client.GetAsync(url,limit.Token);
            if (!response.IsSuccessStatusCode)
                return Reading.No((int)response.StatusCode == 403 ? "请检查项目是否启用了对应 API 和授权范围。" : "Google 未返回数据，请重新授权。");
            var raw = await response.Content.ReadAsStringAsync(limit.Token);
            // A disconnect from another window wins over a racing refresh.
            if (!File.Exists(link.path)) return Reading.No("Google 连接已移除。");
            await link.StoreAsync(name,auth.Token);
            link.Save();
            return name == "drive" ? Quotas.Drive(raw) : Quotas.Tier(raw);
        }
        finally { gate.Release(); }
    }
}
