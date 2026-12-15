global using System.IO;
global using System.Diagnostics;
global using System.Text;
global using System.Text.RegularExpressions;
global using System.Text.Json;
global using System.Security.Cryptography;
global using System.Net;
global using System.Net.Sockets;
global using System.Globalization;
using System.Text.Json.Serialization;

namespace EP1Kit;

public record Package(string Key, string Name, string Category, string Summary, int Port, string Image,
    string? Mount, string Account, string? SecretEnv, string Color, string Tint, string[] Versions)
{
    public string Tag => Image.Split(':').Last();
    public int ConsolePort => Key == "rabbitmq" ? 15672 : 0;
    public string ImageFor(string tag) => Image.Split(':')[0] + ":" + tag;
    public string Requirement => Key switch
    {
        "rabbitmq" => "镜像包含 Erlang 运行时和管理控制台。",
        "redis" => "自动启用 AOF 持久化，生成独立访问密码。",
        "mysql" or "mariadb" => "初始化 app 数据库，生成 root 密码。",
        "postgres" => "初始化 app 数据库，生成 postgres 密码。",
        "mongo" => "在 admin 数据库中创建管理员账号。",
        "nginx" => "自动创建本地网站目录和可编辑的站点配置。",
        _ => "仅映射本机端口，数据保存在内存中。"
    };
}

public static class Catalog
{
    public static readonly Package[] All =
    [
        new("mysql","MySQL","数据库","关系型数据库",3306,"mysql:8.4","/var/lib/mysql","root","MYSQL_ROOT_PASSWORD","#137EAE","#E8F5FE",["8.4","8.0","5.7"]),
        new("redis","Redis","缓存","内存数据库与缓存",6379,"redis:7.4-alpine","/data","default","STACKPORT_PASSWORD","#DB423C","#FFF0EE",["7.4-alpine","8-alpine"]),
        new("rabbitmq","RabbitMQ","消息队列","消息队列与管理控制台",5672,"rabbitmq:4-management-alpine","/var/lib/rabbitmq","admin","RABBITMQ_DEFAULT_PASS","#EF7319","#FFF2E6",["4-management-alpine","4.3-management-alpine"]),
        new("postgres","PostgreSQL","数据库","对象关系型数据库",5432,"postgres:17-alpine","/var/lib/postgresql/data","postgres","POSTGRES_PASSWORD","#3A659B","#EDF3FA",["17-alpine","16-alpine"]),
        new("mongo","MongoDB","数据库","文档数据库",27017,"mongo:8.0","/data/db","admin","MONGO_INITDB_ROOT_PASSWORD","#269362","#E6F8EE",["8.0","7.0"]),
        new("nginx","Nginx","Web 服务","Web 服务器与反向代理",80,"nginx:stable-alpine",null,"",null,"#199D62","#E6F8EF",["stable-alpine","alpine"]),
        new("mariadb","MariaDB","数据库","兼容 MySQL 的数据库",3306,"mariadb:11.4","/var/lib/mysql","root","MARIADB_ROOT_PASSWORD","#365877","#EAF1F6",["11.4","10.11"]),
        new("memcached","Memcached","缓存","轻量级键值缓存",11211,"memcached:1.6-alpine",null,"",null,"#107C85","#E3F6F7",["1.6-alpine"])
    ];
    public static readonly Package Generic = new("service", "Windows 服务", "系统服务", "Windows 服务", 0, "", null, "", null, "#5271A0", "#EAF0FA", []);
    public static Package ByKey(string id) => All.FirstOrDefault(x => x.Key == id) ?? Generic;
    public static Package? MatchWindows(string name)
    {
        string s = name.ToLowerInvariant();
        return All.FirstOrDefault(p => p.Key switch
        {
            "mysql" => Regex.IsMatch(s, @"^mysql(?:d)?(?:[-_.\d].*)?$"),
            "redis" => Regex.IsMatch(s, @"^(redis|memurai)(?:server|[-_.\d].*)?$"),
            "mongo" => Regex.IsMatch(s, @"^mongo(?:db|d)(?:[-_.\d].*)?$"),
            "postgres" => s.StartsWith("postgresql") || s == "postgres",
            _ => Regex.IsMatch(s, "^" + p.Key + @"(?:[-_.\d].*)?$")
        });
    }
}

public enum Origin { Windows, Docker }
public record Instance(Package Package, Origin Origin, string Id, string Name, string Version, int Port, int ConsolePort,
    bool Running, string State = "", int Pid = 0, string? Folder = null, string? Config = null, string? Log = null, string? Binary = null,
    bool Owned = false, string? ContainerId = null, bool AutoStart = false, string? BindAddress = null, string? BuildVersion = null)
{
    public string DisplayVersion => BuildVersion ?? (string.IsNullOrWhiteSpace(Version) ? "—" : Version.Replace("-management-alpine", "").Replace("-alpine", ""));
    public bool CanSwitch => Owned && Origin == Origin.Docker && ContainerId != null && Package.Versions.Length > 1
        && Package.Versions.Contains(Version) && Status is "运行中" or "已停止" or "待启动";
    public string Key => $"{Origin}:{Id}";
    public string Source => Origin switch { Origin.Windows => "Windows 服务", _ => Owned ? "EP1Kit" : "Docker" };
    public string Title => Package == Catalog.Generic ? Name : Package.Name;
    public string Endpoint => Port > 0 ? $"{(string.IsNullOrEmpty(BindAddress) ? "127.0.0.1" : BindAddress)}:{Port}" : "未映射";
    public string Status => !string.IsNullOrEmpty(State) ? State : Running ? "运行中" : "已停止";
    public bool HasConsole => Running && (ConsolePort > 0 || (Package.Key == "nginx" && Port > 0));
    public string ControlId => Owned && ContainerId != null ? ContainerId : throw new InvalidOperationException("实例尚未通过本机归属检查，请刷新。");
    public bool HasTools => Owned && Origin == Origin.Docker && Package.Key is "nginx" or "mysql" or "mariadb" or "rabbitmq";
}

public class InstallRecord
{
    public string Name { get; set; } = "";
    public string Product { get; set; } = "";
    public string Tag { get; set; } = "";
    public int Port { get; set; }
    public int ConsolePort { get; set; }
    public bool AutoStart { get; set; }
    public string? Secret { get; set; }
    public string Token { get; set; } = "";
    public bool Archived { get; set; }
    public string? VersionOf { get; set; }
    public bool Standby { get; set; }
    [JsonIgnore] public string VersionGroup => VersionOf ?? Token;
    [JsonIgnore] public bool Active => !Archived && !Standby;
    public string? Home { get; set; }
    public bool LegacySite { get; set; }
    public static bool SupportsDirectory(string key) => key is "mysql" or "mariadb" or "redis" or "rabbitmq";
    [JsonIgnore] public string Volume => Name + "-data";
    [JsonIgnore] public string? InstanceDirectory => Home == null ? null : Path.Combine(Home, Product == "nginx" ? "sites" : "data", Name);
    [JsonIgnore] public string? DataDirectory => Home != null && SupportsDirectory(Product) ? Path.Combine(InstanceDirectory!, "files") : null;
    [JsonIgnore] public bool NeedsVolume => Catalog.ByKey(Product).Mount != null && (DataDirectory == null || Product == "rabbitmq");
    [JsonIgnore] public string? Marker => InstanceDirectory == null ? null : Path.Combine(InstanceDirectory, ".stackport-id");
    public void PrepareDirectory(bool restore)
    {
        if (InstanceDirectory is not string dir) return;
        if (!Regex.IsMatch(Name, @"^sp-[a-z0-9][a-z0-9-]{0,44}$") || !Path.IsPathFullyQualified(Home!)) throw new InvalidDataException("实例路径无效。");
        if (restore)
        {
            if (!Directory.Exists(dir) || (!LegacySite && (!File.Exists(Marker) || File.ReadAllText(Marker!).Trim() != Token)))
                throw new IOException("实例目录缺失或归属不符，已取消恢复。");
            if (DataDirectory != null && !Directory.Exists(DataDirectory)) throw new IOException("找不到原始数据目录，已停止恢复。");
            return;
        }
        if (Directory.Exists(dir) || File.Exists(dir)) throw new IOException("已有同名实例目录，请换一个实例名，原文件不会被覆盖。");
        Directory.CreateDirectory(dir);
        using (var f = new FileStream(Marker!, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            f.Write(Encoding.ASCII.GetBytes(Token));
        if (DataDirectory != null) Directory.CreateDirectory(DataDirectory);
    }
}
public class Preferences
{
    public Dictionary<string, int> WindowsServices { get; set; } = new();
    public Dictionary<string, string> DevChoices { get; set; } = new();
    public List<string> DevFolders { get; set; } = [];
    public bool ScanWindows { get; set; } = true;
    public int Refresh { get; set; } = 10;
    public string StartPage { get; set; } = "home";
    public string CloseMode { get; set; } = "ask";
    public string ShellKind { get; set; } = "cmd";
    public string ShellFolder { get; set; } = "";
    public const int SmallestTerminalFont=11, DefaultTerminalFont=13, LargestTerminalFont=20;
    public int TerminalFontSize { get; set; } = DefaultTerminalFont;
    public bool CompactNavigation { get; set; }
    public bool FoldServices { get; set; } = true;
}
public class Options : Preferences
{
    public List<InstallRecord> Installs { get; set; } = [];
    public List<string> ToolRoots { get; set; } = [];
    public string WorkspaceId { get; set; } = Guid.NewGuid().ToString("N");
}
public sealed partial class Storage
{
    public void Write(string message, string level = "信息")
    {
        lock (gate)
        {
            try
            {
                if (File.Exists(LogFile) && new FileInfo(LogFile).Length > 2_000_000)
                    File.Move(LogFile, LogFile + ".1", true);
                string line = Regex.Replace(message, @"[\r\n\t]+", " ").Trim();
                if (line.Length > 1800) line = line[..1800] + "…";
                File.AppendAllText(LogFile, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss}\t{level}\t{line}{Environment.NewLine}");
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
        Logged?.Invoke();
    }
    public string[] ReadLog()
    {
        lock (gate) return File.Exists(LogFile) ? File.ReadLines(LogFile).TakeLast(300).Reverse().ToArray() : [];
    }
    public static string Seal(string raw) => Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(raw), null, DataProtectionScope.CurrentUser));
    public static string Unseal(string? saved) => string.IsNullOrWhiteSpace(saved) ? "" : Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(saved), null, DataProtectionScope.CurrentUser));
    public static string GeneratePassword() => "Sp9-" + Convert.ToHexString(RandomNumberGenerator.GetBytes(15)).ToLowerInvariant();
    public static string Tail(string file, int count = 180)
    {
        using var f = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        if (f.Length > 192 * 1024) f.Seek(-192 * 1024, SeekOrigin.End);
        using var reader = new StreamReader(f);
        return string.Join(Environment.NewLine, reader.ReadToEnd().TrimEnd().Split('\n').TakeLast(count).Select(l => l.TrimEnd('\r')));
    }
}
public static class NetCheck
{
    public static bool Available(int port)
    {
        if (port is < 1 or > 65535) return false;
        try
        {
            using var s = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
            s.ExclusiveAddressUse = true;
            s.Bind(new IPEndPoint(IPAddress.Loopback, port));
            return true;
        }
        catch (SocketException) { return false; }
    }
    public static int Suggest(int port, IEnumerable<int> reserved)
    {
        var used = reserved.ToHashSet();
        for (int i = port; i <= 65535 && i < port + 2048; i++) if (!used.Contains(i) && Available(i)) return i;
        throw new InvalidOperationException("找不到空闲端口，请手动选择。");
    }
    public static async Task<bool> Ping(int port, int timeout = 1000)
    {
        if (port is < 1 or > 65535) return false;
        try
        {
            using var client = new TcpClient();
            using var cts = new CancellationTokenSource(timeout);
            await client.ConnectAsync(IPAddress.Loopback, port, cts.Token).ConfigureAwait(false);
            return true;
        }
        catch { return false; }
    }
}

