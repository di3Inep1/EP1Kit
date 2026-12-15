using System.Net.Http;
using System.Xml.Linq;
namespace EP1Kit;

public sealed record ToolRelease(string Key, string Version, string Flavor, string File, string Url, string Digest, string Requirement = "")
{
    public DevKind Kind => DevTools.Kinds.Single(k => k.Key == Key);
    public string Identity => Version + (Key == "php" ? Flavor.Contains("NTS") ? "-nts" : "-ts" : "");
    public string Description => Version + "  ·  " + Flavor;
    public string ChecksumName => Digest.Length == 128 ? "SHA-512" : "SHA-256";
    public string Title => Kind.Title + " " + Version;
}

public static class ToolCatalog
{
    private static readonly HttpClient Client = new(new SocketsHttpHandler
    {
        ConnectTimeout = TimeSpan.FromSeconds(15), PooledConnectionLifetime = TimeSpan.FromMinutes(5),
        AllowAutoRedirect = false, AutomaticDecompression = DecompressionMethods.All, UseCookies = false
    }) { Timeout = Timeout.InfiniteTimeSpan };
    private static readonly HashSet<string> Hosts = new(StringComparer.OrdinalIgnoreCase)
    {
        "nodejs.org","go.dev","dl.google.com","api.adoptium.net","github.com","api.github.com",
        "release-assets.githubusercontent.com","objects.githubusercontent.com","github-releases.githubusercontent.com",
        "downloads.php.net","windows.php.net","getcomposer.org","registry.npmjs.org","services.gradle.org","downloads.gradle.org",
        "repo.maven.apache.org","builds.dotnet.microsoft.com","dotnetcli.blob.core.windows.net","download.visualstudio.microsoft.com",
        "api.nuget.org","www.nuget.org","globalcdn.nuget.org"
    };
    internal static void CheckUrl(Uri url)
    {
        if (!url.IsAbsoluteUri || url.Scheme != "https" || url.Port != 443 || url.UserInfo != "" || !Hosts.Contains(url.IdnHost))
            throw new InvalidDataException("发布地址不在支持的 HTTPS 来源中，已停止下载。");
    }
    internal static async Task<HttpResponseMessage> Open(string url, CancellationToken token)
    {
        try { return await Request(url,token); }
        catch (HttpRequestException ex) when (!token.IsCancellationRequested &&
            (ex.StatusCode==null || (int)ex.StatusCode is 408 or 502 or 503 or 504))
        {
            await Task.Delay(650,token);
            return await Request(url,token);
        }
    }
    private static async Task<HttpResponseMessage> Request(string url, CancellationToken token)
    {
        Uri uri = new(url);
        for (int i = 0; i < 8; i++)
        {
            CheckUrl(uri);
            using var request = new HttpRequestMessage(HttpMethod.Get, uri);
            request.Headers.UserAgent.ParseAdd("EP1Kit/"+typeof(ToolCatalog).Assembly.GetName().Version!.ToString(3));
            var response = await Client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
            if (response.IsSuccessStatusCode) return response;
            using (response)
            {
                if ((int)response.StatusCode is 301 or 302 or 303 or 307 or 308 && response.Headers.Location is Uri next)
                {
                    uri = new Uri(uri,next);
                    continue;
                }
                throw new HttpRequestException($"{uri.Host} 返回 HTTP {(int)response.StatusCode}。请稍后重试。",null,response.StatusCode);
            }
        }
        throw new IOException("下载地址重定向次数过多。");
    }
    private static async Task<string> Text(string url, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(36));
        try
        {
            using var response = await Open(url,timeout.Token);
            await using var stream = await response.Content.ReadAsStreamAsync(timeout.Token);
            using var data = new MemoryStream();
            var buffer = new byte[32768];
            int count;
            while ((count = await stream.ReadAsync(buffer,timeout.Token)) != 0)
            {
                if (data.Length + count > 10 * 1024 * 1024) throw new InvalidDataException("版本列表过大，已停止读取。");
                data.Write(buffer,0,count);
            }
            return Encoding.UTF8.GetString(data.GetBuffer(),0,(int)data.Length).TrimStart('\uFEFF');
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw new TimeoutException(new Uri(url).Host + " 响应超时，请重试。"); }
    }
    private static async Task<JsonElement> Json(string url, CancellationToken ct)
    {
        using var doc = JsonDocument.Parse(await Text(url,ct));
        return doc.RootElement.Clone();
    }
    private static string S(this JsonElement element,string key) => element.GetProperty(key).GetString() ?? "";
    private static bool Stable(string version) => Regex.IsMatch(version, @"^\d{1,5}(?:\.\d{1,9}){1,3}\z");
    public static Version Numeric(string v)
    {
        var n = Regex.Match(v.Replace('_','.'), @"\d+(?:\.\d+){0,3}").Value;
        if (n.StartsWith("1.8.0.",StringComparison.Ordinal)) n = "8.0." + n[6..];
        if (!n.Contains('.')) n+=".0";
        return Version.TryParse(n,out var version)
            ? new Version(version.Major,version.Minor,Math.Max(0,version.Build),Math.Max(0,version.Revision)) : new Version(0,0,0,0);
    }
    private static string Hash(string raw) => Regex.Match(raw.Trim(), @"^(?:[a-fA-F0-9]{128}|[a-fA-F0-9]{64})(?=\s|$)").Value;
    private static string Base64Hash(string encoded) => Convert.ToHexString(Convert.FromBase64String(encoded));
    public static void Validate(ToolRelease release)
    {
        if (!DevTools.Kinds.Any(k => k.Key == release.Key) || !Stable(release.Version) ||
            !Regex.IsMatch(release.File, @"^[a-zA-Z0-9][a-zA-Z0-9._+-]{0,180}\.(?:zip|nupkg|tgz|phar)\z") ||
            release.Digest.Length is not (64 or 128) || Hash(release.Digest) != release.Digest)
            throw new InvalidDataException("未获得可信的版本、文件名或校验值，已跳过该发布包。");
        CheckUrl(new Uri(release.Url));
    }
    private static async Task<List<ToolRelease>> ParallelSeries<T>(IEnumerable<T> keys, Func<T,Task<ToolRelease>> get, CancellationToken ct)
    {
        var failed = new System.Collections.Concurrent.ConcurrentQueue<Exception>();
        var all = await Task.WhenAll(keys.Select(async key =>
        {
            try { var item = await get(key); Validate(item); return item; }
            catch (Exception ex) when (!ct.IsCancellationRequested) { failed.Enqueue(ex); return null; }
        }));
        ct.ThrowIfCancellationRequested();
        var ok = all.OfType<ToolRelease>().ToList();
        if (ok.Count == 0 && failed.TryPeek(out var first)) throw first;
        return ok;
    }
    public static async Task<List<ToolRelease>> Releases(string key, CancellationToken ct)
    {
        var items = new List<ToolRelease>();
        switch (key)
        {
            case "jdk":
            {
                var info = await Json("https://api.adoptium.net/v3/info/available_releases",ct);
                var lts = info.GetProperty("available_lts_releases").EnumerateArray().Select(e=>e.GetInt32()).Where(x=>x>=8).OrderDescending().Take(6);
                items = await ParallelSeries(lts, async major =>
                {
                    var builds = await Json($"https://api.adoptium.net/v3/assets/latest/{major}/hotspot?architecture=x64&image_type=jdk&os=windows&vendor=eclipse",ct);
                    var build = builds[0]; var asset = build.GetProperty("binary").GetProperty("package");
                    var version = build.GetProperty("version");
                    string v = major == 8 ? "8.0." + version.GetProperty("security").GetInt32() :
                        Regex.Match(version.S("openjdk_version"), @"^\d+(?:\.\d+){0,3}").Value;
                    if (!v.Contains('.')) v += ".0";
                    return new ToolRelease(key,v,"Temurin LTS · x64",asset.S("name"),asset.S("link"),asset.S("checksum"));
                },ct);
                break;
            }
            case "node":
            {
                var index = await Json("https://nodejs.org/dist/index.json",ct);
                var lines = index.EnumerateArray().Where(e=>Stable(e.S("version").TrimStart('v')) &&
                    e.GetProperty("files").EnumerateArray().Any(f=>f.GetString()=="win-x64-zip"))
                    .GroupBy(e=>e.S("version").Split('.')[0]).Select(g=>g.First()).Take(7).ToArray();
                var targets = lines.Where((e,i)=> i==0 || e.GetProperty("lts").ValueKind==JsonValueKind.String).Take(4);
                items = await ParallelSeries(targets, async item =>
                {
                    var tag = item.S("version"); var dir = $"https://nodejs.org/dist/{tag}/"; var file = $"node-{tag}-win-x64.zip";
                    string manifest = await Text(dir+"SHASUMS256.txt",ct);
                    var sum = Hash(manifest.Split('\n').First(s => s.TrimEnd().EndsWith(" "+file,StringComparison.Ordinal)));
                    return new ToolRelease(key,tag[1..],item.GetProperty("lts").ValueKind == JsonValueKind.String ? "LTS · 含 npm" : "Current · 含 npm",file,dir+file,sum);
                },ct);
                items = items.OrderByDescending(i=>i.Flavor.StartsWith("LTS")).ToList();
                break;
            }
            case "go":
            {
                var builds = await Json("https://go.dev/dl/?mode=json",ct);
                foreach (var build in builds.EnumerateArray().Where(b=>b.GetProperty("stable").GetBoolean()))
                {
                    var f = build.GetProperty("files").EnumerateArray().First(e=>e.S("filename").EndsWith(".windows-amd64.zip"));
                    items.Add(new(key,build.S("version")[2..],"稳定版 · x64",f.S("filename"),"https://go.dev/dl/"+f.S("filename"),f.S("sha256")));
                }
                break;
            }
            case "php":
            {
                const string dir = "https://downloads.php.net/~windows/releases/";
                var builds = await Json(dir+"releases.json",ct);
                foreach (var build in builds.EnumerateObject().Where(x=>Stable(x.Value.S("version"))).OrderByDescending(x=>Numeric(x.Value.S("version"))).Take(5))
                    foreach (var arch in build.Value.EnumerateObject().Where(x=>Regex.IsMatch(x.Name,@"^(?:nts|ts)-v[sc]\d+-x64$")).OrderBy(x=>x.Name))
                    {
                        var file = arch.Value.GetProperty("zip");
                        items.Add(new(key,build.Value.S("version"),arch.Name.StartsWith("nts-") ? "NTS · 命令行 / FastCGI" : "TS · 线程安全",
                            file.S("path"),dir+file.S("path"),file.S("sha256")));
                    }
                break;
            }
            case "composer":
            {
                var stable = (await Json("https://getcomposer.org/versions",ct)).GetProperty("stable");
                items = await ParallelSeries(stable.EnumerateArray().Where(i=>Stable(i.S("version"))).Take(2), async item =>
                {
                    string v=item.S("version"), url=$"https://getcomposer.org/download/{v}/composer.phar";
                    int min = item.GetProperty("min-php").GetInt32();
                    return new ToolRelease(key,v,item.GetProperty("lts").GetBoolean() ? "长期维护版" : "稳定版",$"composer-{v}.phar",url,
                        Hash(await Text(url+".sha256sum",ct)), $">={min / 10000}.{min / 100 % 100}.{min % 100}");
                },ct);
                break;
            }
            case "npm": case "pnpm": case "yarn":
            {
                var pkg = await Json($"https://registry.npmjs.org/{key}/latest",ct);
                string v = pkg.S("version");
                if (!Stable(v) || pkg.S("name")!=key) throw new InvalidDataException("软件包名称或版本异常。");
                var engine = pkg.GetProperty("engines").S("node");
                if (key=="pnpm" && pkg.TryGetProperty("optionalDependencies",out var deps) && deps.TryGetProperty("@pnpm/exe.win32-x64",out _))
                {
                    pkg = await Json($"https://registry.npmjs.org/@pnpm%2fexe.win32-x64/{v}",ct);
                    if (pkg.S("name")!="@pnpm/exe.win32-x64" || pkg.S("version")!=v) throw new InvalidDataException("pnpm 的 Windows 包版本不匹配。");
                    engine = "";
                }
                var dist = pkg.GetProperty("dist"); string integrity=dist.S("integrity");
                if (!integrity.StartsWith("sha512-")) throw new InvalidDataException("软件包缺少 SHA-512 校验值。");
                items.Add(new(key,v,key=="yarn" ? "Yarn Classic" : key == "pnpm" && engine == "" ? "Windows x64" : "稳定版",
                    $"{key}-{v}.tgz",dist.S("tarball"),Base64Hash(integrity[7..]),engine));
                break;
            }
            case "gradle":
            {
                var current = await Json("https://services.gradle.org/versions/current",ct); var v = current.S("version");
                items.Add(new(key,v,"二进制发行版",$"gradle-{v}-bin.zip",current.S("downloadUrl"),current.S("checksum"),">=17.0.0"));
                break;
            }
            case "maven":
            {
                const string dir = "https://repo.maven.apache.org/maven2/org/apache/maven/apache-maven/";
                var all = XDocument.Parse(await Text(dir+"maven-metadata.xml",ct)).Descendants("version").Select(e=>e.Value).Where(Stable)
                    .OrderByDescending(Numeric).First();
                string file=$"apache-maven-{all}-bin.zip", url=dir+all+"/"+file;
                items.Add(new(key,all,"Apache Maven",file,url,Hash(await Text(url+".sha512",ct)),Numeric(all).Major>=4 ? ">=17.0.0" : ">=8.0.0"));
                break;
            }
            case "python":
            {
                const string dir = "https://api.nuget.org/v3-flatcontainer/python/";
                var versions = (await Json(dir+"index.json",ct)).GetProperty("versions").EnumerateArray().Select(e=>e.GetString()!)
                    .Where(Stable).OrderByDescending(Numeric).GroupBy(v=>(Numeric(v).Major,Numeric(v).Minor)).Take(3).Select(g=>g.First());
                items = await ParallelSeries(versions,async v =>
                {
                    var xml=XDocument.Parse(await Text($"https://www.nuget.org/api/v2/Packages(Id='python',Version='{v}')",ct));
                    string Get(string name)=>xml.Descendants().First(e=>e.Name.LocalName==name).Value;
                    if (Get("PackageHashAlgorithm")!="SHA512") throw new InvalidDataException("Python 安装包缺少 SHA-512 校验值。");
                    string file=$"python.{v}.nupkg";
                    return new ToolRelease(key,v,"CPython · NuGet x64",file,dir+v+"/"+file,Base64Hash(Get("PackageHash")));
                },ct);
                break;
            }
            case "dotnet":
            {
                const string dir = "https://builds.dotnet.microsoft.com/dotnet/release-metadata/";
                var builds = (await Json(dir+"releases-index.json",ct)).GetProperty("releases-index").EnumerateArray()
                    .Where(e=>e.S("support-phase") is "active" or "maintenance" && Stable(e.S("latest-sdk")))
                    .OrderByDescending(e=>e.S("release-type")=="lts").Take(3);
                items = await ParallelSeries(builds,async current =>
                {
                    string v=current.S("latest-sdk");
                    var releases=(await Json(current.S("releases.json"),ct)).GetProperty("releases").EnumerateArray();
                    var sdk=releases.SelectMany(e=>e.GetProperty("sdks").EnumerateArray()).First(e=>e.S("version")==v);
                    var f=sdk.GetProperty("files").EnumerateArray().First(e=>e.S("rid")=="win-x64" && e.S("url").EndsWith(".zip"));
                    return new ToolRelease(key,v,current.S("release-type").ToUpperInvariant()+" · x64",$"dotnet-sdk-{v}-win-x64.zip",f.S("url"),f.S("hash"));
                },ct);
                break;
            }
            case "git":
            {
                var release=await Json("https://api.github.com/repos/git-for-windows/git/releases/latest",ct);
                var f=release.GetProperty("assets").EnumerateArray().First(a=>Regex.IsMatch(a.S("name"),@"^MinGit-[\d.]+-64-bit\.zip$"));
                string v = f.S("name").Split('-')[1];
                items.Add(new(key,v,"MinGit · 命令行 x64",f.S("name"),f.S("browser_download_url"),f.S("digest").Replace("sha256:","")));
                break;
            }
            default: throw new ArgumentException("暂不支持该工具。");
        }
        ct.ThrowIfCancellationRequested();
        if (items.Count==0) throw new InvalidDataException("发布源没有可用的 Windows x64 稳定版。");
        foreach (var item in items) Validate(item);
        return items;
    }
}

