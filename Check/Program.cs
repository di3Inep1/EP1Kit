using EP1Kit;
using System.Net.Http.Headers;
using System.Net.Http;
Console.OutputEncoding = Encoding.UTF8;
var root = Path.GetFullPath(args.Length > 0 ? args[0] : Path.Combine(Directory.GetCurrentDirectory(), "testdata"));
Directory.CreateDirectory(root);
var s = new Storage(root);
Console.WriteLine("Engine " + await Docker.Status());
var all = Native.Services();
Console.WriteLine("Windows services: " + all.Count);
var local = Native.Scan(s.Settings, all);
foreach (var x in local) Console.WriteLine($"{x.Source} {x.Title} {x.Version} {x.Status} {x.Port} {x.ConsolePort} pid {x.Pid}");
var before = await Docker.Scan(s.Settings);
Console.WriteLine("Containers " + before.Count);
if (args.Contains("scan")) return;
var pending = new List<InstallRecord>();
string prefix = "sp-check-" + Guid.NewGuid().ToString("N")[..8] + "-";
Console.WriteLine(prefix);
void Check(bool ok, string info) { if (!ok) throw new Exception(info); Console.WriteLine("PASS " + info); }
async Task<Instance> Find(InstallRecord spec) => (await Docker.Scan(s.Settings)).Single(n => n.Id == spec.Name);
async Task TestLogin(InstallRecord spec, bool write)
{
    var pwd = Storage.Unseal(spec.Secret);
    if (spec.Product == "nginx")
    {
        using var client = new HttpClient(new HttpClientHandler { UseProxy = false });
        var x = await Find(spec);
        for (int i = 0; i < 12; i++)
        {
            try { if ((await client.GetStringAsync($"http://127.0.0.1:{spec.Port}/")).Contains("EP1Kit")) break; } catch { }
            await Task.Delay(350);
        }
        Check((await client.GetStringAsync($"http://127.0.0.1:{spec.Port}/")).Contains("EP1Kit"), "Nginx website");
        await Nginx.Test(x, true); Console.WriteLine("PASS Nginx test and reload");
    }
    if (spec.Product == "redis")
    {
        using var tcp = new TcpClient();
        await tcp.ConnectAsync("127.0.0.1", spec.Port);
        var io = tcp.GetStream(); io.ReadTimeout = 5000;
        var reader = new StreamReader(io);
        await io.WriteAsync(Encoding.ASCII.GetBytes($"AUTH {pwd}\r\n"));
        Check(reader.ReadLine() == "+OK", "Redis authentication");
        await io.WriteAsync(Encoding.ASCII.GetBytes(write ? "SET sp_test preserved\r\n" : "GET sp_test\r\n"));
        if (write) Check(reader.ReadLine() == "+OK", "Redis write");
        else Check(reader.ReadLine() == "$9" && reader.ReadLine() == "preserved", "Redis persistence");
    }
    if (spec.Product == "mysql")
    {
        var sql = write ? "CREATE TABLE app.sp_test (id int); INSERT INTO app.sp_test VALUES (42); SELECT id FROM app.sp_test;" : "SELECT id FROM app.sp_test;";
        var r = (await Docker.Run(["exec", spec.Name, "sh", "-ec", "MYSQL_PWD=\"$MYSQL_ROOT_PASSWORD\" mysql -h127.0.0.1 -u root -sNe '" + sql + "'"])).Require();
        Check(r.Trim() == "42", write ? "MySQL authentication and write" : "MySQL persistence");
    }
    if (spec.Product == "rabbitmq")
    {
        using var client = new HttpClient(new HttpClientHandler { UseProxy = false }) { Timeout = TimeSpan.FromSeconds(10) };
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes("admin:" + pwd)));
        using var res = await client.GetAsync($"http://127.0.0.1:{spec.ConsolePort}/api/overview");
        Check(res.IsSuccessStatusCode, "RabbitMQ management login");
    }
}
try
{
    foreach (var pkg in Catalog.All.Where(x => (args.Length > 1 ? args.Skip(1) : new[] { "mysql", "redis", "rabbitmq", "nginx" }).Contains(x.Key)))
    {
        var rec = new InstallRecord { Name = prefix + pkg.Key, Product = pkg.Key, Tag = pkg.Tag, Port = NetCheck.Suggest(pkg.Port + 24000, []), ConsolePort = pkg.ConsolePort > 0 ? NetCheck.Suggest(pkg.ConsolePort + 24000, []) : 0 };
        pending.Add(rec);
        await Docker.Install(s, rec, Console.WriteLine);
        var x = await Find(rec); Check(x.Owned && x.Running && x.Port == rec.Port && x.BindAddress == "127.0.0.1", pkg.Name + " ownership and published port");
        Check(new Storage(root).Settings.Installs.Single(t => t.Name == rec.Name).Secret == rec.Secret, "Saved options");
        if (rec.Secret != null) Check(!File.ReadAllText(s.ConfigFile).Contains(Storage.Unseal(rec.Secret)), "Secret encrypted");
        Check(rec.InstanceDirectory != null && Directory.Exists(rec.InstanceDirectory) && File.ReadAllText(rec.Marker!) == rec.Token, "independent folder and marker");
        await TestLogin(rec, true);
        var client = x.HasTools ? new LocalAdmin(s, x) : null;
        Check((await Docker.Scan(new Options())).Count == 0, "no implicit Docker discovery");
        var impostor = new Options { Installs = [new() { Name = rec.Name, Token = Guid.NewGuid().ToString("N"), Product = rec.Product, Tag = rec.Tag, Port = rec.Port }] };
        Check((await Docker.Scan(impostor)).Count == 0, "same name without ownership excluded");
        impostor.Installs[0].Token = rec.Token; impostor.Installs[0].Port = rec.Port + 1;
        Check((await Docker.Scan(impostor)).Count == 0, "changed port excluded");
        if (rec.Product == "mysql")
        {
            var db = new DatabaseAdmin(client!);
            await db.CreateDatabase("stackport_测试");
            Check((await db.Databases()).Contains("stackport_测试"), "create database and list databases");
            Check((await db.Tables("app")).Rows.Any(t => t[0] == "sp_test"), "list tables");
            Check((await db.Schema("app", "sp_test")).Rows[0][0] == "id", "read table schema");
            Check((await db.Preview("app", "sp_test")).Rows[0][0] == "42", "read table data");
            Check((await db.Query("app", "SELECT '中文' AS title;")).Rows[0][0] == "中文", "UTF8 SQL");
            bool blocked = false; try { await db.Query("app", "DELETE FROM sp_test"); } catch (ArgumentException) { blocked = true; }
            Check(blocked, "reject writes in query panel");
            string backup = await db.Backup("app");
            Check(File.ReadAllText(backup).Contains("sp_test"), "MySQL database dump");
        }
        if (rec.Product == "rabbitmq")
        {
            var broker = new BrokerAdmin(client!);
            await broker.Create("queues", "/", "sp.test.queue");
            await broker.Create("exchanges", "/", "sp.test.exchange", "topic");
            await broker.Create("bindings", "/", "sp.test.exchange", "direct", "sp.test.queue", "event.*");
            foreach (string section in new[] { "queues", "exchanges", "bindings", "connections", "vhosts" })
            {
                var view = await broker.Fetch(section);
                Check(section == "connections" || view.Details.Rows.Count > 0, "RabbitMQ panel " + section);
            }
        }
        if (rec.Product == "nginx")
        {
            var site = new SiteAdmin(client!);
            string file = "default.conf"; string beforeText = SiteAdmin.Read(site.FilePath(file));
            bool blocked = false;
            try { await site.Apply(file, beforeText, "syntactically_invalid;", Console.WriteLine); } catch (InvalidOperationException) { blocked = true; }
            Check(blocked && SiteAdmin.Read(site.FilePath(file)) == beforeText, "bad config rejected without modifying original");
            await site.Apply(file, beforeText, beforeText + "\n# EP1Kit checked", Console.WriteLine);
            Check(site.Backups(file).Length == 1, "automatic Nginx backup");
            await site.Apply(file, SiteAdmin.Read(site.FilePath(file)), SiteAdmin.Read(site.Backups(file)[0]), Console.WriteLine);
            Check(SiteAdmin.Read(site.FilePath(file)) == beforeText, "Nginx rollback");
        }
        if (rec.DataDirectory != null) Check(Directory.EnumerateFileSystemEntries(rec.DataDirectory).Any(), "actual data on host");
        if (rec.Product == "nginx") Check(File.Exists(Path.Combine(rec.InstanceDirectory!, "www", "index.html")), "site on host");
        await Docker.Control(x, "restart");
        await TestLogin(rec, false);
        await Docker.Control(x, "stop");
        x = await Find(rec);
        Check(!x.Running && x.Port == rec.Port, pkg.Name + " stop");
        await Docker.Control(x, "start");
        await TestLogin(rec, false);
        await Docker.Control(x, "stop");
        await Docker.Archive(s, await Find(rec));
        Check(rec.Archived && !(await Docker.Scan(s.Settings)).Any(n => n.Id == rec.Name), "Archive");
        if (rec.Product == "redis")
        {
            string next = root + "-moved";
            s.ChangeRoot(next);
            Check(s.CanRelocate(rec), "archived service can move");
            s.RelocateArchive(rec, Console.WriteLine);
            Check(Storage.Equal(rec.Home!, next) && Directory.Exists(rec.DataDirectory), "archived data moved");
            s.ChangeRoot(root);
        }
        await Docker.Install(s, rec, Console.WriteLine, true);
        await TestLogin(rec, false);
        Check((await Find(rec)).Owned, "Restored identity");
        if (rec.Product == "rabbitmq") Check((await new BrokerAdmin(new LocalAdmin(s, await Find(rec))).Fetch("queues")).Details.Rows.Any(row => row[0] == "sp.test.queue"), "RabbitMQ durable queue survived restore");
        await Docker.Control(await Find(rec), "stop");
        Console.WriteLine("PASS complete " + pkg.Name);
    }
}
finally
{
    foreach (var rec in pending.Where(t => t.Name.StartsWith(prefix) && t.Token.Length == 32))
    {
        var fmt = "{{index .Config.Labels \"io.stackport.token\"}}";
        if ((await Docker.Run(["container", "inspect", "--format", fmt, rec.Name])).Output == rec.Token)
            Console.WriteLine((await Docker.Run(["rm", "-f", rec.Name])).Require());
        if ((await Docker.Run(["volume", "inspect", "--format", "{{index .Labels \"io.stackport.token\"}}", rec.Volume])).Output == rec.Token)
            Console.WriteLine((await Docker.Run(["volume", "rm", rec.Volume])).Require());
    }
}

