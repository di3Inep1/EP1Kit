using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using System.IO;
using System.Reflection;
using System.Text;
using EP1Kit;

public class Program
{
    static IEnumerable<T> Children<T>(DependencyObject root) where T : DependencyObject
    {
        if (root is T first) yield return first;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            foreach (var x in Children<T>(VisualTreeHelper.GetChild(root, i))) yield return x;
    }
    [STAThread]
    public static void Main()
    {
        Console.OutputEncoding = Encoding.UTF8;
        var app = new App(); app.InitializeComponent(); app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
        string code = Guid.NewGuid().ToString("N")[..7];
        string prefix = "sp-lab-" + code + "-";
        var store = new Storage(Path.GetFullPath("lab-" + code));
        store.Settings.Refresh = 0;
        var w = new MainWindow(store) { ShowInTaskbar = false, ShowActivated = false, WindowStartupLocation = WindowStartupLocation.Manual, Left = -16000, Top = -16000 };
        app.DispatcherUnhandledException += (_, e) => { Console.WriteLine("ERROR " + e.Exception); e.Handled = true; Environment.ExitCode = 5; };
        w.Loaded += async (_, _) =>
        {
            var flags = BindingFlags.Instance | BindingFlags.NonPublic;
            object? Get(string name) => typeof(MainWindow).GetField(name, flags)!.GetValue(w);
            void Call(string name, params object[] args) => typeof(MainWindow).GetMethod(name, flags)!.Invoke(w, args);
            var dialog = (Border)Get("Dialog")!;
            var body = (ContentControl)Get("Body")!;
            async Task Pause(int ms = 130) { await Task.Delay(ms); await w.Dispatcher.InvokeAsync(() => w.UpdateLayout(), DispatcherPriority.ApplicationIdle); }
            async Task Save(string key)
            {
                await Pause(200);
                var visual = (FrameworkElement)w.Content;
                var bmp = new RenderTargetBitmap((int)visual.ActualWidth, (int)visual.ActualHeight, 96, 96, PixelFormats.Pbgra32);
                bmp.Render(visual); var png = new PngBitmapEncoder(); png.Frames.Add(BitmapFrame.Create(bmp)); using var f = File.Create("preview-" + key + ".png"); png.Save(f);
                Console.WriteLine("render " + key);
            }
            async Task Press(string caption, DependencyObject? root = null)
            {
                await Pause();
                var btn = Children<Button>(root ?? w).FirstOrDefault(b => b.IsVisible && b.IsEnabled && Children<TextBlock>(b).Any(t => t.Text == caption)) ?? throw new Exception("Missing " + caption);
                btn.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); await Pause();
            }
            async Task Wait(Func<bool> test, string label)
            {
                for (int i = 0; i < 1300 && !test(); i++) await Pause(100);
                if (!test()) throw new Exception("Timed out " + label);
                Console.WriteLine("PASS " + label);
            }
            async Task Done() => await Wait(() => !(bool)Get("working")!, "operation complete");
            var plan = new List<InstallRecord>();
            try
            {
                await Wait(() => !(bool)Get("scanning")!, "scan");
                if (Environment.GetCommandLineArgs().Contains("--docker"))
                {
                    string testContainer = prefix + "console";
                    int port = NetCheck.Suggest(38972, []);
                    string id = "";
                    var initial = await DockerManager.Containers(store.Settings);
                    if (initial.Any(x => x.Name == testContainer)) throw new Exception("Unexpected testContainer collision");
                    async Task<ContainerRow> Current()
                    {
                        var row = (await DockerManager.Containers(store.Settings)).Single(i => i.Name == testContainer);
                        if (row.Source != "面板创建" || row.Service || row.Image != "nginx:alpine" || row.Id != id || !row.Bindings.Contains($"127.0.0.1:{port} → 80/tcp"))
                            throw new Exception("Unexpected container identity, source or port");
                        return row;
                    }
                    try
                    {
                        await Press("Docker 管理");
                        await Wait(() => Get("inventory") != null, "load Docker");
                        await Press("拉取镜像");
                        Children<TextBox>(dialog).Single().Text = "nginx:alpine";
                        await Press("开始拉取", dialog); await Done();
                        if ((string)Get("dockerTab")! != "images") throw new Exception("Pull did not complete");
                        Console.WriteLine("PASS explicit image pull");
                        await Press("创建容器");
                        var form = Children<TextBox>(dialog).ToArray();
                        form[0].Text = "nginx:alpine";
                        form[1].Text = testContainer;
                        form[2].Text = $"{port}:80";
                        await Press("高级选项", dialog);
                        Children<TextBox>(dialog).Single(x => x.AcceptsReturn).Text = "EP1KIT_TEST=paneltest";
                        await Press("确认创建", dialog); await Done();
                        var created = (await DockerManager.Containers(store.Settings)).Single(i => i.Name == testContainer && i.Source == "面板创建");
                        id = created.Id;
                        var item = await Current();
                        if (!item.Running || !await NetCheck.Ping(port) || store.Settings.Installs.Count != 0)
                            throw new Exception("Created container is not isolated and reachable");
                        Console.WriteLine("PASS generic container with loopback mapping and isolation");
                        await Wait(() => ((DockerInventory?)Get("inventory"))?.Containers.Any(i => i.Id == id) == true, "refresh after create");
                        using (var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(30)))
                        {
                            var ct = deadline.Token;
                            using var first = await ContainerTerminal.ConnectAsync(await Current(),"/bin/sh",91,22,ct);
                            using var second = await ContainerTerminal.ConnectAsync(await Current(),"/bin/sh",96,24,ct);
                            async Task Probe(ContainerTerminal session, string keys, params string[] expected)
                            {
                                await session.WriteAsync(Encoding.UTF8.GetBytes(keys),ct);
                                var buffer = new byte[4096];
                                var result = new StringBuilder();
                                while (!expected.All(result.ToString().Contains))
                                {
                                    int n = await session.ReadAsync(buffer,ct);
                                    if (n==0 || result.Length>65536) throw new Exception("Unexpected TTY response");
                                    result.Append(Encoding.UTF8.GetString(buffer,0,n).Replace("\r",""));
                                }
                            }
                            await Probe(first,"test -t 0 && test -t 1 && stty size\r","\n22 91\n");
                            await first.ResizeAsync(115,37,ct);
                            await Probe(first,"cd /tmp\rpwd\rprintenv EP1KIT_TEST\rstty size\r","\n/tmp\n","\npaneltest\n","\n37 115\n");
                            await Probe(second,"pwd\rstty size\r","\n/\n","\n24 96\n");
                            await Probe(first,"echo 91\u001b[D2\r","\n921\n");
                            await first.WriteAsync(Encoding.UTF8.GetBytes("sleep 25\r"),ct);
                            await Task.Delay(250,ct);
                            await first.WriteAsync(new byte[] {3},ct);
                            await Task.Delay(150,ct);
                            await Probe(first,"echo $((3+5))\r","\n8\n");
                            await first.WriteAsync(Encoding.UTF8.GetBytes("exit\r"),ct);
                            while (await first.ReadAsync(new byte[1024],ct)>0) { }
                            await Probe(second,"echo $TERM\r","\nxterm-256color\n");
                            Console.WriteLine("PASS two interactive PTYs, independent cwd, resize, arrows, Ctrl+C, EOF and environment");
                        }
                        await Pause();
                        var card = Children<Grid>(body).First(g => g.ColumnDefinitions.Count == 5 && Children<TextBlock>(g).Any(t => t.Text == testContainer));
                        await Press("日志", card);
                        await Wait(() => Children<TextBox>(dialog).Any(t => t.IsReadOnly && t.Text.Length > 0 && !t.Text.StartsWith("正在读取")), "read container logs");
                        await Press("关闭", dialog);
                        foreach (var op in new[] { "restart", "stop", "start" })
                        {
                            var originalId = (await Current()).Id;
                            if (originalId != id || !testContainer.StartsWith(prefix)) throw new Exception("Test scope changed");
                            Call("DockerAction", await Current(), op);
                            if (op != "start") await Press(op == "stop" ? "确认停止" : "确认重启", dialog);
                            await Done();
                            if ((await Current()).Running != (op != "stop")) throw new Exception(op + " failed");
                            Console.WriteLine("PASS " + op);
                        }
                        if (File.ReadAllText(store.LogFile).Contains("paneltest")) throw new Exception("Environment leaked to activity log");
                        foreach (var text in new[] { "--help", "bad image", "https://example.test", "-H" })
                        {
                            try { DockerManager.ImageReference(text); throw new Exception("Unsafe image accepted"); }
                            catch (ArgumentException) { }
                        }
                        Console.WriteLine("PASS DOCKER SUITE");
                    }
                    finally
                    {
                        var target = (await DockerManager.Containers(store.Settings)).SingleOrDefault(i => i.Name == testContainer && i.Source == "面板创建" && i.Image == "nginx:alpine");
                        if (target != null && testContainer.StartsWith(prefix) && (id == "" || target.Id == id) && target.Bindings.Contains($"127.0.0.1:{port} → 80/tcp"))
                            Console.WriteLine((await Docker.Run(["rm", "-f", target.Id])).Require());
                    }
                    return;
                }
                if (Environment.GetCommandLineArgs().Contains("--other-versions"))
                {
                    foreach (var key in new[] { "nginx", "redis", "rabbitmq" })
                    {
                        var pkg = Catalog.ByKey(key);
                        plan.Add(new() { Name = prefix + key, Product = key, Tag = pkg.Tag,
                            Port = NetCheck.Suggest(pkg.Port + 27000, []),
                            ConsolePort = pkg.ConsolePort == 0 ? 0 : NetCheck.Suggest(pkg.ConsolePort + 27000, []) });
                    }
                    using var suite = new InstallBatch(store, plan);
                    var done = await suite.RunAsync((i, p) => Console.WriteLine(plan[i].Product + " " + p.Message));
                    if (done.Any(p => p.Stage != InstallStage.Ready)) throw new Exception("Failed to prepare test environment");
                    var installed = await Docker.Scan(store.Settings);
                    if (installed.Count != 3) throw new Exception("Missing local instance");
                    foreach (var item in installed)
                    {
                        string target = item.Package.Versions.Single(t => t != item.Version);
                        var to = new VersionSwitch(store, item);
                        await to.Apply(target, p => Console.WriteLine(item.Title + " " + p.Message));
                        async Task<Instance> FindActive() => (await Docker.Scan(new Storage(store.Root).Settings)).Single(i => i.Package == item.Package);
                        var switched = await FindActive();
                        if (!switched.Running || switched.Port != item.Port || switched.ConsolePort != item.ConsolePort || switched.Version != target)
                            throw new Exception("Target did not take over the original port");
                        await new VersionSwitch(store, switched).Apply(item.Version, p => Console.WriteLine(item.Title + " " + p.Message));
                        var back = await FindActive();
                        if (back.ContainerId != item.ContainerId || !back.Running) throw new Exception("Did not return to original container");
                        Console.WriteLine($"PASS {item.Title} {item.DisplayVersion} → {switched.DisplayVersion} → {back.DisplayVersion}");
                    }
                    Console.WriteLine("PASS OTHER VERSION SUITE");
                    return;
                }
                if (Environment.GetCommandLineArgs().Contains("--versions"))
                {
                    void Assert(bool pass, string text)
                    {
                        if (!pass) throw new Exception("FAIL " + text + "\n" + string.Join(" ", Children<TextBlock>(dialog).Select(t => t.Text)));
                        Console.WriteLine("PASS " + text);
                    }
                    var original = new InstallRecord { Name = prefix + "mysql", Product = "mysql", Tag = "8.4", Port = NetCheck.Suggest(33270, []), AutoStart = true };
                    plan.Add(original);
                    await Docker.Install(store, original, Console.WriteLine);
                    await w.RefreshAll();
                    async Task<Instance> Active(string tag, bool running)
                    {
                        var saved = new Storage(store.Root);
                        var list = await Docker.Scan(saved.Settings);
                        var one = list.Single();
                        Assert(one.Version == tag && one.Running == running && one.Port == original.Port && one.AutoStart && one.DisplayVersion.StartsWith(tag + "."),
                            tag + " persisted with same port, restart policy and state, detected " + one.DisplayVersion);
                        var variants = await Docker.Scan(saved.Settings, true);
                        Assert(variants.All(i => i.Id == one.Id || (!i.Running && !i.AutoStart)), "standby versions isolated");
                        return one;
                    }
                    async Task<string> Sql(Instance item, string sql)
                    {
                        return (await Docker.Run(["exec", item.ControlId, "sh", "-ec", "MYSQL_PWD=\"$MYSQL_ROOT_PASSWORD\" mysql --protocol=tcp -h127.0.0.1 -uroot -sNe \"$1\"", "test", sql])).Require().Trim();
                    }
                    var a = await Active("8.4", true);
                    await Sql(a,"CREATE TABLE app.only84 (v INT); INSERT INTO app.only84 VALUES (84)");
                    await Press(a.DisplayVersion, body);
                    await Save("version-choose");
                    await Press("确认切换", dialog); await Done();
                    var b = await Active("8.0", true);
                    Assert(await Sql(b,"SELECT COUNT(*) FROM information_schema.tables WHERE table_schema='app' AND table_name='only84'") == "0", "8.0 does not see 8.4 tables");
                    await Sql(b,"CREATE TABLE app.only80 (v INT); INSERT INTO app.only80 VALUES (80)");
                    var bRecord = store.Settings.Installs.Single(i => i.Active);
                    Assert(bRecord.Secret == original.Secret && bRecord.DataDirectory != original.DataDirectory, "retained credentials and separate directories");
                    await Press("MySQL 数据库"); await Pause(400); await Press("切换版本");
                    await Save("version-return");
                    await Press("确认切换", dialog); await Done();
                    var a2 = await Active("8.4", true);
                    Assert(a2.ControlId == a.ControlId && await Sql(a2,"SELECT v FROM app.only84") == "84", "original 8.4 container and data retained");
                    Assert((string)Get("page")! == "mysql", "database page follows switch");
                    async Task Change(Instance item, string tag) => await new VersionSwitch(store, item).Apply(tag, p => Console.WriteLine(tag + " " + p.Message));
                    await Change(a2, "5.7");
                    var c = await Active("5.7", true);
                    Assert((await Sql(c,"SELECT VERSION()")).StartsWith("5.7."), "5.7 login");
                    await Change(c, "8.0");
                    var b2 = await Active("8.0", true);
                    Assert(b2.ControlId == b.ControlId && await Sql(b2,"SELECT v FROM app.only80") == "80", "8.0 data retained across switches");
                    await Docker.Control(b2, "stop");
                    var stopped = await Active("8.0", false);
                    await Change(stopped, "8.4");
                    var other = await Active("8.4", false);
                    await Docker.Control(other, "start");
                    var again = await Active("8.4", true);
                    string? secret = bRecord.Secret;
                    bRecord.Secret = Storage.Seal(Storage.GeneratePassword());
                    bool rolled = false;
                    try { await Change(again, "8.0"); }
                    catch (InvalidOperationException ex) { rolled = ex.Message.Contains("已恢复原版本"); }
                    finally { bRecord.Secret = secret; store.Save(); }
                    Assert(rolled, "failed health check caused rollback");
                    var recovered = await Active("8.4", true);
                    Assert(recovered.ControlId == a.ControlId && await Sql(recovered,"SELECT v FROM app.only84") == "84", "rollback restored original data");
                    var win = new Instance(Catalog.ByKey("mysql"), Origin.Windows, "Test", "Test", "8.4", 3306, 0, true);
                    Assert(!win.CanSwitch, "Windows services have no version control");
                    Console.WriteLine("PASS VERSION SUITE");
                    return;
                }
                if (Environment.GetCommandLineArgs().Contains("--mixed"))
                {
                    var reserved = new List<int>();
                    InstallRecord NewItem(string key, string suffix)
                    {
                        int port = NetCheck.Suggest(38500, reserved);
                        reserved.Add(port);
                        var rec = new InstallRecord { Name = prefix + suffix, Product = key, Tag = Catalog.ByKey(key).Tag, Port = port };
                        plan.Add(rec);
                        return rec;
                    }
                    var blocked = NewItem("redis", "busy");
                    var live = NewItem("nginx", "healthy");
                    var canceled = NewItem("redis", "cancel");
                    var survivor = NewItem("redis", "other");
                    canceled.Tag = "8-alpine";
                    var second = NewItem("nginx", "another");
                    void MustReject(InstallRecord bad)
                    {
                        try { using var check = new InstallBatch(store, [live, bad]); }
                        catch (ArgumentException) { return; }
                        throw new Exception("Conflicting plan accepted");
                    }
                    MustReject(new() { Name = live.Name, Port = blocked.Port });
                    MustReject(new() { Name = blocked.Name, Port = blocked.Port, ConsolePort = live.Port });
                    Console.WriteLine("PASS duplicate name and port rejected");
                    using var listener = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, blocked.Port);
                    listener.Start();
                    Call("InstallMany", new InstallRecord[] { blocked, live }, false);
                    await Done();
                    bool TextIs(string caption) => Children<TextBlock>(dialog).Any(t => t.Text == caption);
                    if (!TextIs("安装结果") || !TextIs("已就绪") || !TextIs("失败") || !TextIs("复制错误"))
                        throw new Exception("Missing results for mixed batch");
                    await Save("lab-partial");
                    await Press("查看服务", dialog);
                    if (new Storage(store.Root).Settings.Installs.Single().Token != live.Token)
                        throw new Exception("Port conflict lost the healthy peer");
                    Console.WriteLine("PASS mixed UI result and saved healthy peer");
                    using var batch = new InstallBatch(store, [canceled, survivor, second]);
                    var results = await Task.Run(() => batch.RunAsync((index, step) =>
                    {
                        if (index == 0 && step.Stage is InstallStage.Downloading or InstallStage.Preparing)
                        {
                            Console.WriteLine("PASS cancel at " + step.Stage);
                            batch.Cancel(index);
                        }
                    }));
                    if (results[0].Stage != InstallStage.Canceled || results.Skip(1).Any(p => p.Stage != InstallStage.Ready))
                        throw new Exception("Unexpected cancel result " + string.Join(" ", results.Select(p => p.Stage + " " + p.Message)));
                    var saved = new Storage(store.Root);
                    var active = await Docker.Scan(saved.Settings);
                    if (saved.Settings.Installs.Count != 3 || active.Count != 3 || active.Any(i => !i.Owned || !i.Running) || canceled.Token != "")
                        throw new Exception("Inconsistent concurrent result");
                    Console.WriteLine("PASS cancel one and persist two peers on thread pool");
                    return;
                }
                foreach (var key in new[] { "mysql", "redis", "rabbitmq", "nginx" })
                {
                    var pkg = Catalog.ByKey(key);
                    plan.Add(new() { Name = prefix + key, Product = key, Tag = pkg.Tag, Port = NetCheck.Suggest(pkg.Port + 29000, []), ConsolePort = pkg.ConsolePort == 0 ? 0 : NetCheck.Suggest(pkg.ConsolePort + 29000, []) });
                }
                var clock = System.Diagnostics.Stopwatch.StartNew();
                Call("InstallMany", plan.ToArray(), false);
                bool Has(string caption) => Children<TextBlock>(dialog).Any(t => t.Text == caption);
                await Wait(() => Has("并发安装 4 个服务") && plan.All(p => Has(Catalog.ByKey(p.Product).Name)), "four install rows");
                await Wait(() => Has("启动中") && Has("已就绪"), "fast service ready while another starts");
                await Save("lab-parallel");
                await Done(); clock.Stop();
                Console.WriteLine($"BATCH seconds {clock.Elapsed.TotalSeconds:0.0}");
                var persisted = new Storage(store.Root).Settings.Installs;
                if (persisted.Count != 4 || plan.Any(p => !persisted.Any(i => i.Token == p.Token && i.Name == p.Name && !i.Archived))) throw new Exception("Lost install records");
                var items = (List<Instance>)Get("services")!;
                var owned = items.Where(i => i.Name.StartsWith(prefix) && i.Owned && i.Running).ToArray();
                if (owned.Length != 4) throw new Exception("Incorrect panel scope");
                var started = new List<DateTimeOffset>();
                foreach (var item in owned)
                {
                    var time = (await Docker.Run(["container", "inspect", "--format", "{{.State.StartedAt}}", item.ControlId])).Require();
                    started.Add(DateTimeOffset.Parse(time));
                }
                double spread = (started.Max() - started.Min()).TotalSeconds;
                Console.WriteLine($"PASS 4 local services persisted, start spread {spread:0.00}s");
                if (spread >= clock.Elapsed.TotalSeconds * .8) throw new Exception("Startup did not overlap");
                foreach (var line in File.ReadLines(store.LogFile)) Console.WriteLine(line);
                var fake = new Instance(Catalog.ByKey("mysql"), Origin.Windows, "LabWindows", "LabWindows", "8.4", 3399, 0, false);
                items.Add(fake); Call("UpdateHome"); await Pause(250);
                if (Children<Button>(body).Count(b => Children<TextBlock>(b).Any(t => t.Text == "管理")) != 3 || fake.HasTools) throw new Exception("Windows service exposed an admin action.");
                Console.WriteLine("PASS Windows service has no admin UI");
                var menus = Children<Border>(body).Select(b => b.ContextMenu).OfType<ContextMenu>().ToList();
                MenuItem[] Commands(Instance row) => menus.Single(m => (string)m.Tag == row.Key).Items.OfType<MenuItem>().ToArray();
                if (!Commands(fake).Select(m => m.Header).SequenceEqual(new[] {"启动","重启"}) || Commands(fake).Last().IsEnabled)
                    throw new Exception("Unexpected Windows service context menu");
                foreach (var row in owned)
                    if (Commands(row).Any(m => (string)m.Header == "打开管理面板") != row.HasTools ||
                        Commands(row).Any(m => (string)m.Header == "切换版本") != row.CanSwitch)
                        throw new Exception("Context menu permissions incorrect: " + row.Title);
                var mysqlMenu = Commands(owned.Single(row => row.Package.Key == "mysql"));
                mysqlMenu.Single(m => (string)m.Header == "服务详情").RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                await Pause();
                if (!dialog.IsVisible || !Children<TextBlock>(dialog).Any(t => t.Text.Contains(prefix + "mysql")))
                    throw new Exception("Service details from context menu failed");
                Call("Dismiss");
                Console.WriteLine("PASS context menus and service details");
                await Save("lab-list"); items.Remove(fake);
                await Press("Nginx 配置"); await Save("lab-nginx");
                var editor = Children<TextBox>(body).Single(t => t.AcceptsReturn);
                editor.Text += "\n# EP1Kit verification";
                await Press("保存并重载", body); await Done();
                if ((bool)Get("dirtyConfig")!) throw new Exception("Save failed");
                Console.WriteLine("PASS UI save Nginx");
                await Press("MySQL 数据库");
                await Wait(() => Children<Button>(body).Any(b => b.IsEnabled && Children<TextBlock>(b).Any(t => t.Text == "新建表")), "MySQL loaded");
                await Press("新建表", body);
                var name = Children<TextBox>(dialog).First(t => !t.AcceptsReturn); name.Text = "sample_items";
                await Press("创建表", dialog); await Done();
                await Wait(() => Children<DataGrid>(body).Any(), "MySQL table view");
                await Press("表结构", body); await Wait(() => Children<DataGrid>(body).Any(g => g.Items.Count >= 3), "MySQL schema");
                await Save("lab-mysql");
                await Press("SQL 查询", body); await Press("运行查询", body);
                await Wait(() => Children<DataGrid>(body).Any(g => g.Items.Count == 1), "SQL query");
                await Save("lab-query");
                await Press("RabbitMQ 面板"); await Wait(() => Children<DataGrid>(body).Any(), "RabbitMQ loaded");
                await Press("新建队列", body); Children<TextBox>(dialog).Last().Text = "stackport.events"; await Press("新建队列", dialog); await Done();
                await Wait(() => Children<DataGrid>(body).Any(g => g.Items.Count > 0), "RabbitMQ queue creation");
                await Save("lab-broker");
                await Press("交换机", body); await Wait(() => Children<DataGrid>(body).Any(g => g.Items.Count > 0), "exchange view");
                w.Width = 960; w.Height = 650; await Save("lab-broker-small");
                Console.WriteLine("PASS ALL PANELS");
            }
            catch (Exception e) { Console.WriteLine(e); await Save("lab-error"); Environment.ExitCode = 4; }
            finally
            {
                foreach (var r in plan.Concat(store.Settings.Installs).Distinct().Where(i => i.Token.Length == 32 && i.Name.StartsWith(prefix)))
                {
                    if ((await Docker.Run(["container", "inspect", "--format", "{{index .Config.Labels \"io.stackport.token\"}}", r.Name])).Output == r.Token)
                        Console.WriteLine((await Docker.Run(["rm", "-f", r.Name])).Require());
                    if ((await Docker.Run(["volume", "inspect", "--format", "{{index .Labels \"io.stackport.token\"}}", r.Volume])).Output == r.Token)
                        Console.WriteLine((await Docker.Run(["volume", "rm", r.Volume])).Require());
                }
                typeof(MainWindow).GetField("dirtyConfig", flags)!.SetValue(w, false); w.Close(); app.Shutdown();
            }
        };
        app.MainWindow = w;
        app.Run(w);
    }
}

