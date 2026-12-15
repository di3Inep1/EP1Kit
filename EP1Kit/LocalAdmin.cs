using System.Net.Http;
using System.Net.Http.Headers;
using System.Data;
using MySqlConnector;
namespace EP1Kit;

public sealed record GridResult(string[] Headers, List<string[]> Rows, bool Truncated = false);

public sealed class LocalAdmin
{
    public Instance Instance { get; }
    public InstallRecord Record { get; }
    public Storage Store { get; }
    public LocalAdmin(Storage store, Instance instance)
    {
        Store = store; Instance = instance;
        if (!instance.HasTools || instance.Origin != Origin.Docker) throw new InvalidOperationException("只能管理 EP1Kit 在本机安装的实例。");
        Record = store.Settings.Installs.SingleOrDefault(i => i.Active && i.Name == instance.Id && i.Product == instance.Package.Key && i.Port == instance.Port && i.ConsolePort == instance.ConsolePort)
            ?? throw new InvalidOperationException("本机没有对应的安装记录，请刷新服务列表。");
    }
    public async Task Verify(bool running = true)
    {
        if (!Record.Active || !Store.Settings.Installs.Contains(Record)) throw new InvalidOperationException("实例已归档或移除。");
        var current = (await Docker.Scan(new Options { Installs = [Record] })).SingleOrDefault();
        if (current == null || current.ContainerId == null || current.ContainerId != Instance.ContainerId || (running && !current.Running))
            throw new InvalidOperationException("本机实例已停止或身份发生变化，已取消操作。请刷新并确认服务。");
        if (Record.Home != null) Record.PrepareDirectory(true);
    }
    public string Secret() => Storage.Unseal(Record.Secret);
}

public sealed class DatabaseAdmin(LocalAdmin app)
{
    public string BackupRoot => Path.Combine(app.Store.Root, "backups", app.Record.Name);
    private async Task<MySqlConnection> Connect(string? db)
    {
        if (app.Record.Product is not ("mysql" or "mariadb")) throw new InvalidOperationException("请选择 MySQL 或 MariaDB 实例。");
        await app.Verify();
        var cs = new MySqlConnectionStringBuilder
        {
            Server = "127.0.0.1",
            Port = (uint)app.Record.Port,
            UserID = "root",
            Password = app.Secret(),
            Database = db ?? "",
            CharacterSet = "utf8mb4",
            Pooling = false,
            ConnectionTimeout = 6,
            DefaultCommandTimeout = 15,
            AllowLoadLocalInfile = false,
            SslMode = MySqlSslMode.Preferred,
            AllowZeroDateTime = true
        };
        var conn = new MySqlConnection(cs.ConnectionString);
        try { await conn.OpenAsync(); return conn; } catch { await conn.DisposeAsync(); throw; }
    }
    public static string Quote(string name) => "`" + name.Replace("`", "``") + "`";
    public static string ReadStatement(string input)
    {
        string stmt = input.Trim();
        if (stmt.EndsWith(';')) stmt = stmt[..^1].TrimEnd();
        if (!Regex.IsMatch(stmt, @"^(select|show|describe|desc|explain)\b", RegexOptions.IgnoreCase) ||
           stmt.Contains(';') || stmt.Contains("/*") || Regex.IsMatch(stmt, @"\b(into|outfile|dumpfile|load_file|sleep|benchmark|get_lock|release_lock|for\s+update|procedure)\b", RegexOptions.IgnoreCase))
            throw new ArgumentException("一次只执行一条 SELECT、SHOW、DESCRIBE 或 EXPLAIN 查询，不支持写入或文件操作。");
        return stmt;
    }
    public async Task<GridResult> Query(string? db, string input, int maxRows = 200, bool internalQuery = false)
    {
        var stmt = internalQuery ? input : ReadStatement(input);
        await using var conn = await Connect(db);
        await using var trans = await conn.BeginTransactionAsync(IsolationLevel.ReadCommitted, true, CancellationToken.None);
        await using var cmd = new MySqlCommand(stmt, conn, trans) { CommandTimeout = 15 };
        await using var reader = await cmd.ExecuteReaderAsync(CommandBehavior.SequentialAccess);
        var names = Enumerable.Range(0, reader.FieldCount).Select(reader.GetName).ToArray();
        List<string[]> rows = []; bool limited = false;
        while (await reader.ReadAsync())
        {
            if (rows.Count >= maxRows) { limited = true; break; }
            var values = new string[reader.FieldCount];
            for (int i = 0; i < values.Length; i++)
            {
                object value = reader.GetValue(i);
                var str = value switch
                {
                    DBNull => "NULL",
                    byte[] bytes => $"[二进制 · {bytes.Length:N0} B]",
                    DateTime date => date.ToString("yyyy-MM-dd HH:mm:ss"),
                    _ => Convert.ToString(value, CultureInfo.InvariantCulture) ?? ""
                };
                values[i] = str.Length > 2000 ? str[..2000] + "…" : str;
            }
            rows.Add(values);
        }
        return new(names, rows, limited);
    }
    public async Task<string[]> Databases()
    {
        var data = await Query(null, "SHOW DATABASES", 2000, true);
        string[] system = ["mysql", "information_schema", "sys", "performance_schema"];
        return data.Rows.Select(s => s[0]).OrderBy(s => system.Contains(s) ? 1 : 0).ThenBy(s => s).ToArray();
    }
    public async Task<GridResult> Tables(string db)
    {
        var result = await Query(db, "SELECT TABLE_NAME, TABLE_TYPE, COALESCE(ENGINE,'—'), COALESCE(TABLE_ROWS,0), ROUND((COALESCE(DATA_LENGTH,0)+COALESCE(INDEX_LENGTH,0))/1024,1) FROM information_schema.TABLES WHERE TABLE_SCHEMA=DATABASE() ORDER BY TABLE_NAME", 2000, true);
        return result with { Headers = ["表名", "类型", "引擎", "估算行数", "大小 (KB)"] };
    }
    public Task<GridResult> Preview(string db, string table) => Query(db, "SELECT * FROM " + Quote(table) + " LIMIT 201", 200, true);
    public async Task<GridResult> Schema(string db, string table)
    {
        var data = await Query(db, "SHOW FULL COLUMNS FROM " + Quote(table), 1024, true);
        var fields = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["Field"] = "字段名", ["Type"] = "字段类型", ["Collation"] = "排序规则", ["Null"] = "允许空值", ["Key"] = "索引", ["Default"] = "默认值", ["Extra"] = "额外属性", ["Privileges"] = "权限", ["Comment"] = "注释" };
        return data with { Headers = data.Headers.Select(field => fields.GetValueOrDefault(field, field)).ToArray() };
    }
    public async Task CreateDatabase(string db)
    {
        if (!Regex.IsMatch(db, @"^[\p{L}\p{Nd}_-]{1,64}$")) throw new ArgumentException("库名可用中英文、数字、下划线和连字符，最长 64 个字符。");
        await using var conn = await Connect(null);
        await using var cmd = new MySqlCommand("CREATE DATABASE " + Quote(db) + " CHARACTER SET utf8mb4", conn);
        await cmd.ExecuteNonQueryAsync();
    }
    public async Task CreateTable(string db, string table, string columns)
    {
        if (new[] { "mysql", "sys", "information_schema", "performance_schema" }.Contains(db)) throw new ArgumentException("请先选择业务数据库。");
        if (!Regex.IsMatch(table, @"^[\p{L}\p{Nd}_-]{1,64}$")) throw new ArgumentException("请填写有效的表名。");
        var defs = new List<string> { Quote("id") + " BIGINT UNSIGNED NOT NULL AUTO_INCREMENT PRIMARY KEY" };
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "id" };
        foreach (var line in columns.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            var match = Regex.Match(line, @"^([\p{L}\p{Nd}_]{1,64})\s+(INT|BIGINT|DOUBLE|FLOAT|BOOLEAN|VARCHAR\([1-9]\d{0,3}\)|DECIMAL\(\d{1,2},\d{1,2}\)|DATE|DATETIME|TIMESTAMP|TEXT|JSON)$", RegexOptions.IgnoreCase);
            if (!match.Success || !names.Add(match.Groups[1].Value)) throw new ArgumentException("字段名重复或格式不正确。每行输入字段名和类型，不需要逗号。");
            defs.Add(Quote(match.Groups[1].Value) + " " + match.Groups[2].Value.ToUpperInvariant() + " NULL");
        }
        await using var conn = await Connect(db);
        await using var cmd = new MySqlCommand("CREATE TABLE " + Quote(table) + " (" + string.Join(", ", defs) + ") ENGINE=InnoDB DEFAULT CHARSET=utf8mb4", conn);
        await cmd.ExecuteNonQueryAsync();
    }
    public async Task<string> Backup(string db)
    {
        if (db.Length == 0 || db.StartsWith('-') || db.Contains('\0') || new[] { "mysql", "information_schema", "sys", "performance_schema" }.Contains(db))
            throw new ArgumentException("请选择一个业务数据库进行导出。");
        await app.Verify();
        Directory.CreateDirectory(BackupRoot);
        string safe = Regex.Replace(db, @"[^\p{L}\p{Nd}_-]", "_");
        string dest = Path.Combine(BackupRoot, $"{safe}-{DateTime.Now:yyyyMMdd-HHmmss-fff}.sql");
        string tmp = dest + ".partial";
        var info = new ProcessStartInfo(Docker.Cli) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true, StandardErrorEncoding = Encoding.UTF8 };
        foreach (var key in new[] { "DOCKER_CONTEXT", "DOCKER_HOST", "DOCKER_TLS_VERIFY", "DOCKER_CERT_PATH" }) info.Environment.Remove(key);
        string dump = app.Record.Product == "mysql" ? "MYSQL_PWD=\"$MYSQL_ROOT_PASSWORD\" exec mysqldump -uroot --no-tablespaces --set-gtid-purged=OFF" : "MYSQL_PWD=\"$MARIADB_ROOT_PASSWORD\" exec mariadb-dump -uroot";
        foreach (var arg in new[] { "--host", "npipe:////./pipe/docker_engine", "exec", app.Instance.ControlId, "sh", "-ec", dump + " --single-transaction --quick --routines --events --triggers --hex-blob --databases \"$1\"", "stackport", db }) info.ArgumentList.Add(arg);
        using var p = Process.Start(info) ?? throw new IOException("无法执行导出。");
        using var cts = new CancellationTokenSource(TimeSpan.FromMinutes(20));
        try
        {
            var error = p.StandardError.ReadToEndAsync(cts.Token);
            await using (var file = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None, 65536, true))
                await p.StandardOutput.BaseStream.CopyToAsync(file, cts.Token);
            await p.WaitForExitAsync(cts.Token);
            var msg = await error;
            if (p.ExitCode != 0 || new FileInfo(tmp).Length == 0) throw new IOException("数据库导出失败。" + msg);
            File.Move(tmp, dest);
            return dest;
        }
        catch { try { if (!p.HasExited) p.Kill(true); } catch { } if (File.Exists(tmp)) File.Delete(tmp); throw; }
    }
}

public sealed record BrokerView(long Queues, long Connections, long Consumers, long Ready, long Pending, string Version, GridResult Details);
public sealed class BrokerAdmin(LocalAdmin app)
{
    private static readonly HttpClient Client = new(new HttpClientHandler { AllowAutoRedirect = false, UseProxy = false, UseCookies = false }) { Timeout = TimeSpan.FromSeconds(12) };
    private static string Escape(string name) => Uri.EscapeDataString(name);
    private async Task<JsonElement> Request(HttpMethod method, string endpoint, object? body = null)
    {
        if (app.Record.Product != "rabbitmq" || app.Record.ConsolePort < 1) throw new InvalidOperationException("此实例没有可用的管理端口。");
        using var req = new HttpRequestMessage(method, $"http://127.0.0.1:{app.Record.ConsolePort}/api/{endpoint}");
        req.Headers.Authorization = new AuthenticationHeaderValue("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes("admin:" + app.Secret())));
        if (body != null) req.Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");
        using var response = await Client.SendAsync(req);
        string raw = await response.Content.ReadAsStringAsync();
        if (!response.IsSuccessStatusCode)
        {
            string error = raw;
            try { using var d = JsonDocument.Parse(raw); error = d.RootElement.GetProperty("reason").ToString(); } catch { }
            throw new InvalidOperationException($"RabbitMQ 管理接口返回 {(int)response.StatusCode}。" + (error.Length > 420 ? error[..420] : error));
        }
        if (string.IsNullOrWhiteSpace(raw)) return default;
        using var doc = JsonDocument.Parse(raw); return doc.RootElement.Clone();
    }
    private static string Value(JsonElement e, string key, string fallback = "—") => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(key, out var v) && v.ValueKind != JsonValueKind.Null ? v.ToString() : fallback;
    private static long Count(JsonElement e, string group, string key)
    {
        if (e.TryGetProperty(group, out var g) && g.ValueKind == JsonValueKind.Object && g.TryGetProperty(key, out var n) && n.TryGetInt64(out long num)) return num;
        return 0;
    }
    public async Task<BrokerView> Fetch(string section)
    {
        await app.Verify();
        var info = Request(HttpMethod.Get, "overview");
        var route = section switch { "queues" => "queues?page=1&page_size=200", "exchanges" => "exchanges?page=1&page_size=200", "connections" => "connections?page=1&page_size=200", "bindings" => "bindings", "vhosts" => "vhosts", _ => throw new ArgumentException("没有这个管理页。") };
        var detail = Request(HttpMethod.Get, route);
        await Task.WhenAll(info, detail);
        var stats = await info; var raw = await detail;
        var items = raw.ValueKind == JsonValueKind.Array ? raw : raw.GetProperty("items");
        string[] headers = section switch
        {
            "queues" => ["队列名称", "虚拟主机", "类型", "就绪", "未确认", "消费者", "状态"],
            "exchanges" => ["交换机", "虚拟主机", "类型", "持久化", "自动删除"],
            "connections" => ["连接", "用户", "虚拟主机", "协议", "通道", "状态"],
            "bindings" => ["源交换机", "目标", "目标类型", "路由键", "虚拟主机"],
            _ => ["虚拟主机", "描述", "消息", "就绪", "未确认"]
        };
        var rows = new List<string[]>();
        foreach (var item in items.EnumerateArray().Take(200))
        {
            string Val(string key) => Value(item, key);
            string Flag(string key) => Val(key).Equals("true", StringComparison.OrdinalIgnoreCase) ? "是" : "否";
            string name = Val("name"), host = Val("vhost");
            rows.Add(section switch
            {
                "queues" => [name, host, Val("type"), Val("messages_ready"), Val("messages_unacknowledged"), Val("consumers"), Val("state")],
                "exchanges" => [name == "" ? "(默认交换机)" : name, host, Val("type"), Flag("durable"), Flag("auto_delete")],
                "connections" => [name, Val("user"), host, Val("protocol"), Val("channels"), Val("state")],
                "bindings" => [Val("source") == "" ? "(默认交换机)" : Val("source"), Val("destination"), Val("destination_type"), Val("routing_key"), host],
                _ => [name, Val("description"), Val("messages"), Val("messages_ready"), Val("messages_unacknowledged")]
            });
        }
        bool limited = items.GetArrayLength() > 200 || (raw.ValueKind == JsonValueKind.Object && raw.TryGetProperty("total_count", out var total) && total.GetInt32() > rows.Count);
        return new(Count(stats, "object_totals", "queues"), Count(stats, "object_totals", "connections"), Count(stats, "object_totals", "consumers"), Count(stats, "queue_totals", "messages_ready"), Count(stats, "queue_totals", "messages_unacknowledged"), Value(stats, "rabbitmq_version"), new(headers, rows, limited));
    }
    public async Task Create(string kind, string host, string name, string type = "direct", string target = "", string key = "")
    {
        if (string.IsNullOrWhiteSpace(host) || string.IsNullOrWhiteSpace(name) || name is "." or ".." || host is "." or ".." || target is "." or ".." || name.Any(char.IsControl) || Encoding.UTF8.GetByteCount(name) > 255)
            throw new ArgumentException("请填写有效的虚拟主机和资源名称。");
        await app.Verify();
        string v = Escape(host), n = Escape(name);
        var arguments = new Dictionary<string, object>();
        switch (kind)
        {
            case "queues": await Request(HttpMethod.Put, $"queues/{v}/{n}", new { durable = true, auto_delete = false, arguments }); break;
            case "exchanges": await Request(HttpMethod.Put, $"exchanges/{v}/{n}", new { type, durable = true, auto_delete = false, @internal = false, arguments }); break;
            case "bindings":
                if (string.IsNullOrWhiteSpace(target)) throw new ArgumentException("请填写目标队列。");
                await Request(HttpMethod.Post, $"bindings/{v}/e/{n}/q/{Escape(target)}", new { routing_key = key, arguments }); break;
            default: throw new ArgumentException("不支持的资源类型。");
        }
    }
}

