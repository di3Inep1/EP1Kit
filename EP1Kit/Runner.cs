using System.Net.Http;
namespace EP1Kit;

public record Result(int Code, string Output)
{
    public string Require()
    {
        if (Code != 0) throw new InvalidOperationException(string.IsNullOrWhiteSpace(Output) ? $"命令执行失败，代码 {Code}。" : Output.Trim());
        return Output;
    }
}

public static class Runner
{
    public static async Task<Result> Exec(string exe, IEnumerable<string> args, int seconds = 20,
        Dictionary<string, string?>? env = null, Action<string>? progress = null, CancellationToken cancellation = default)
    {
        var psi = new ProcessStartInfo(exe)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            WorkingDirectory = Path.GetDirectoryName(exe) ?? Environment.SystemDirectory
        };
        foreach (var a in args) psi.ArgumentList.Add(a);
        if (env != null) foreach (var (k, v) in env) if (v == null) psi.Environment.Remove(k); else psi.Environment[k] = v;
        using var p = new Process { StartInfo = psi };
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(seconds));
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(timeout.Token, cancellation);
        cancel.Token.ThrowIfCancellationRequested();
        p.Start();
        var output = new StringBuilder();
        async Task Read(StreamReader reader)
        {
            while (await reader.ReadLineAsync().ConfigureAwait(false) is string line)
            {
                lock (output)
                {
                    if (output.Length > 1024 * 1024) output.Remove(0, 512 * 1024);
                    output.AppendLine(line);
                }
                progress?.Invoke(line);
            }
        }
        var stdout = Read(p.StandardOutput);
        var stderr = Read(p.StandardError);
        try
        {
            await p.WaitForExitAsync(cancel.Token).ConfigureAwait(false);
            await Task.WhenAll(stdout, stderr).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            try { if (!p.HasExited) p.Kill(true); } catch { }
            if (cancellation.IsCancellationRequested) throw;
            throw new TimeoutException($"等待 {Path.GetFileNameWithoutExtension(exe)} 超时，请检查运行环境或网络连接。");
        }
        return new(p.ExitCode, output.ToString().TrimEnd());
    }
    public static void Open(string path, string? args = null)
    {
        var info = new ProcessStartInfo(path) { UseShellExecute = true };
        if (args != null) info.Arguments = args;
        Process.Start(info);
    }
}

public record EngineState(bool Ready, string Version, string Message)
{
    public static EngineState Checking => new(false, "", "检查中");
}

public static class Docker
{
    private static string Base => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Docker", "Docker");
    public static string Desktop => Path.Combine(Base, "Docker Desktop.exe");
    public static string Cli
    {
        get
        {
            string standard = Path.Combine(Base, "resources", "bin", "docker.exe");
            if (File.Exists(standard)) return standard;
            string? path = Environment.GetEnvironmentVariable("PATH");
            return path?.Split(Path.PathSeparator).Where(Path.IsPathFullyQualified).Select(d => Path.Combine(d, "docker.exe")).FirstOrDefault(File.Exists) ?? standard;
        }
    }
    public static bool Installed => File.Exists(Cli) || File.Exists(Desktop);
    internal const string Host = "npipe:////./pipe/docker_engine";
    public static Task<Result> Run(IEnumerable<string> args, int seconds = 20, Dictionary<string, string?>? env = null, Action<string>? progress = null, CancellationToken ct = default)
    {
        var vars = new Dictionary<string, string?> { ["DOCKER_CONTEXT"] = null, ["DOCKER_HOST"] = null, ["DOCKER_TLS_VERIFY"] = null, ["DOCKER_CERT_PATH"] = null };
        if (env != null) foreach (var (k, v) in env) vars[k] = v;
        return Runner.Exec(Cli, ["--host", Host, .. args], seconds, vars, progress, ct);
    }
    public static async Task<EngineState> Status()
    {
        if (!File.Exists(Cli)) return new(false, "", "未安装");
        try
        {
            var r = await Run(["version", "--format", "{{.Server.Os}}|{{.Server.Version}}"], 6);
            var line = r.Output.Split('\n').FirstOrDefault(l => l.StartsWith("linux|") || l.StartsWith("windows|"));
            if (r.Code == 0 && line != null)
            {
                string version = line.Split('|')[1].Trim();
                return line.StartsWith("linux|") ? new(true, version, "已连接") : new(false, version, "请切换至 Linux 容器");
            }
        }
        catch { }
        return new(false, "", "未连接");
    }
    public static async Task Prepare(Action<string> update, bool allowSetup)
    {
        var state = await Status();
        if (state.Ready) return;
        if (state.Version != "") throw new InvalidOperationException("请从 Docker Desktop 托盘菜单切换到 Linux 容器。");
        if (!Installed && allowSetup)
        {
            var wsl = Path.Combine(Environment.SystemDirectory, "wsl.exe");
            if (!File.Exists(wsl)) throw new InvalidOperationException("此系统未提供 WSL 安装工具。请先更新 Windows。");
            update("检查 WSL 运行环境…");
            var status = await Runner.Exec(wsl, ["--status"], 20);
            if (status.Code != 0)
            {
                update("正在准备 WSL，可能需要 Windows 授权…");
                var info = new ProcessStartInfo(wsl) { UseShellExecute = true, Verb = "runas", WindowStyle = ProcessWindowStyle.Hidden };
                info.ArgumentList.Add("--install"); info.ArgumentList.Add("--no-distribution"); info.ArgumentList.Add("--no-launch");
                using var p = Process.Start(info) ?? throw new IOException("未能启动 WSL 安装。");
                await p.WaitForExitAsync();
                if (p.ExitCode != 0) throw new InvalidOperationException("WSL 安装未完成。请检查虚拟化设置，按系统提示重启后重试。");
            }
            string winget = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "WindowsApps", "winget.exe");
            if (!File.Exists(winget)) throw new InvalidOperationException("未找到 WinGet，请先从 Microsoft Store 安装“应用安装程序”。");
            update("正在通过 WinGet 安装 Docker Desktop…");
            var r = await Runner.Exec(winget, ["install", "--id", "Docker.DockerDesktop", "--exact", "--source", "winget", "--accept-source-agreements", "--disable-interactivity"], 1200);
            if (r.Code != 0 && !File.Exists(Desktop)) throw new InvalidOperationException("Docker Desktop 安装未完成，请打开安装指南检查系统要求和授权。" + Environment.NewLine + r.Output);
        }
        if (!File.Exists(Desktop)) throw new InvalidOperationException("未找到 Docker Desktop，请在「运行环境」中准备引擎。");
        update("正在启动 Docker Desktop，请完成首次运行提示…");
        Runner.Open(Desktop);
        for (int n = 0; n < 50; n++)
        {
            await Task.Delay(3000);
            if ((await Status()).Ready) return;
        }
        throw new TimeoutException("引擎尚未就绪。请完成 Docker Desktop 的首次设置，必要时重启 Windows 后重试。");
    }

    public static async Task<List<Instance>> Scan(Options options, bool includeStandby = false)
    {
        var result = new List<Instance>();
        var ids = options.Installs.Where(i => !i.Archived && (includeStandby || !i.Standby) && Regex.IsMatch(i.Name, @"^sp-[a-z0-9][a-z0-9-]{0,44}$") && Guid.TryParseExact(i.Token, "N", out _)).Select(i => i.Name).Distinct().ToArray();
        if (ids.Length == 0) return result;
        const string format = "{{.Id}}|{{.Name}}|{{.Config.Image}}|{{.State.Status}}|{{.HostConfig.RestartPolicy.Name}}|{{json .HostConfig.PortBindings}}|{{index .Config.Labels \"io.stackport.token\"}}";
        // Read only named version variables, including when the container is stopped.
        const string versions = """|{{range .Config.Env}}{{$k := index (split . "=") 0}}{{if or (eq $k "MYSQL_VERSION") (eq $k "REDIS_VERSION") (eq $k "RABBITMQ_VERSION") (eq $k "NGINX_VERSION") (eq $k "PG_VERSION") (eq $k "MONGO_VERSION") (eq $k "MARIADB_VERSION") (eq $k "MEMCACHED_VERSION")}}{{.}};{{end}}{{end}}""";
        foreach (var group in ids.Chunk(100))
        {
            var info = await Run(["container", "inspect", "--format", format + versions, .. group], 15);
            foreach (var line in info.Output.Split('\n'))
            {
                var f = line.Trim().Split('|');
                if (f.Length != 8 || !Regex.IsMatch(f[0], "^[a-f0-9]{64}$")) continue;
                string name = f[1].TrimStart('/');
                var rec = options.Installs.FirstOrDefault(i => i.Name == name && i.Token == f[6] && i.Token.Length > 15);
                if (rec == null || rec.Archived || (rec.Standby && !includeStandby)) continue;
                var pkg = Catalog.ByKey(rec.Product);
                if (pkg == Catalog.Generic || f[2] != pkg.ImageFor(rec.Tag)) continue;
                string tag = f[2].Split('/').Last().Contains(':') ? f[2].Split(':').Last() : "latest";
                var prefix = pkg.Key == "postgres" ? "PG" : pkg.Key.ToUpperInvariant();
                var build = Regex.Match(f[7], @"(?:^|;)" + prefix + @"_VERSION=(?:\d+:)?(\d+(?:\.\d+){1,4})(?=[-+~;]|$)");
                string? bind = null;
                using var json = JsonDocument.Parse(f[5]);
                int Map(int port)
                {
                    if (json.RootElement.ValueKind == JsonValueKind.Object && json.RootElement.TryGetProperty(port + "/tcp", out var list) && list.ValueKind == JsonValueKind.Array)
                        foreach (var b in list.EnumerateArray())
                        {
                            string ip = b.GetProperty("HostIp").GetString() ?? "";
                            if (!int.TryParse(b.GetProperty("HostPort").GetString(), out int mapped)) continue;
                            if (ip != "127.0.0.1") return 0;
                            if (port == pkg.Port) bind = ip;
                            return mapped;
                        }
                    return 0;
                }
                int hostPort = Map(pkg.Port), consolePort = Map(pkg.ConsolePort);
                if (hostPort != rec.Port || hostPort <= 0 || consolePort != rec.ConsolePort) continue;
                bool live = f[3] == "running";
                string status = f[3] switch { "running" => "运行中", "paused" => "已暂停", "restarting" => "重启中", "created" => "待启动", "dead" => "异常", _ => "已停止" };
                result.Add(new(pkg, Origin.Docker, name, name, tag, hostPort, consolePort, live, status,
                    Owned: true, ContainerId: f[0], AutoStart: f[4] is "always" or "unless-stopped", BindAddress: bind, BuildVersion: build.Success ? build.Groups[1].Value : null));
            }
        }
        return result;
    }

    public static async Task Control(Instance x, string op)
    {
        string id = x.ControlId;
        if (op == "start" && x.Status == "已暂停") op = "unpause";
        string[] args = op switch
        {
            "stop" => ["stop", "--time", "45", id],
            "restart" => ["restart", "--time", "45", id],
            "start" => ["start", id],
            "unpause" => ["unpause", id],
            _ => throw new ArgumentOutOfRangeException(nameof(op))
        };
        (await Run(args, 90)).Require();
        if (op != "stop" && x.Owned) await WaitReady(id, x.Package, x.Port, x.ConsolePort);
    }
    public static async Task WaitReady(string id, Package pkg, int port, int console)
    {
        for (int i = 0; i < 90; i++)
        {
            if (i > 0) await Task.Delay(1000);
            if (i % 4 == 0)
            {
                var state = (await Run(["container", "inspect", "--format", "{{.State.Status}}", id], 10)).Require().Trim();
                if (state is "exited" or "dead") throw new InvalidOperationException($"{pkg.Name} 启动后退出，请查看实例日志。");
            }
            if (port > 0 && !await NetCheck.Ping(port, 600)) continue;
            string? command = pkg.Key switch
            {
                "mysql" => "MYSQL_PWD=\"$MYSQL_ROOT_PASSWORD\" mysqladmin --protocol=tcp -h 127.0.0.1 -uroot ping",
                "mariadb" => "MYSQL_PWD=\"$MARIADB_ROOT_PASSWORD\" mariadb-admin --protocol=tcp -h 127.0.0.1 -uroot ping",
                "redis" => "REDISCLI_AUTH=\"$STACKPORT_PASSWORD\" redis-cli ping | grep -q PONG",
                "postgres" => "pg_isready -h 127.0.0.1 -U postgres",
                "mongo" => "mongosh --quiet --eval 'db.runCommand({ ping: 1 }).ok' | grep -q 1",
                "rabbitmq" => "rabbitmq-diagnostics -q check_port_connectivity",
                _ => null
            };
            if ((pkg.Key == "rabbitmq" && console > 0) || pkg.Key == "nginx")
            {
                try
                {
                    using var client = new HttpClient(new HttpClientHandler { UseProxy = false, AllowAutoRedirect = false }) { Timeout = TimeSpan.FromMilliseconds(1200) };
                    int web = pkg.Key == "nginx" ? port : console;
                    using var response = await client.GetAsync($"http://127.0.0.1:{web}/", HttpCompletionOption.ResponseHeadersRead);
                    if (pkg.Key != "nginx" && !response.IsSuccessStatusCode) continue;
                }
                catch { continue; }
            }
            if (command != null)
            {
                try { if ((await Run(["exec", id, "sh", "-ec", command], 12)).Code != 0) continue; } catch (TimeoutException) { continue; }
            }
            return;
        }
        throw new TimeoutException("实例已创建，但在等待时间内未通过就绪检查。请在服务详情中查看日志。");
    }
    private static async Task CheckImage(string image, Action<InstallProgress> report, CancellationToken ct)
    {
        var local = await Run(["image", "inspect", "--format", "{{.Id}}", image], 15, ct: ct);
        if (local.Code == 0) return;
        report(new(InstallStage.Downloading, "正在拉取镜像 " + image + "…"));
        int layers = 0;
        var pull = await Run(["pull", image], 1200, progress: line =>
        {
            if (line.Contains("Pull complete", StringComparison.OrdinalIgnoreCase))
                report(new(InstallStage.Downloading, $"正在下载 {image}，已就绪 {Interlocked.Increment(ref layers)} 层…"));
        }, ct: ct);
        if (pull.Code != 0) throw new InvalidOperationException("下载镜像失败，请检查网络或镜像标签。\n" + string.Join("\n", pull.Output.Split('\n').TakeLast(3)));
    }

    public static Task Install(Storage store, InstallRecord spec, Action<string> report, bool restore = false, CancellationToken ct = default)
        => InstallCore(store, spec, p => report(p.Message), restore, ct);

    internal static async Task InstallCore(Storage store, InstallRecord spec, Action<InstallProgress> report, bool restore, CancellationToken ct, InstallRecord? versionOf = null)
    {
        ct.ThrowIfCancellationRequested();
        var pkg = Catalog.ByKey(spec.Product);
        if (!pkg.Versions.Contains(spec.Tag)) throw new ArgumentException("不支持的镜像版本。");
        if (!Regex.IsMatch(spec.Name, @"^sp-[a-z0-9][a-z0-9-]{0,44}$")) throw new ArgumentException("实例名应以 sp- 开头，后面使用小写字母、数字或连字符，最长 48 个字符。");
        bool staging = versionOf != null;
        if (staging && (!versionOf!.Active || !store.Settings.Installs.Contains(versionOf) || !spec.Standby
            || spec.VersionGroup != versionOf.VersionGroup || spec.Product != versionOf.Product || spec.Tag == versionOf.Tag
            || spec.Port != versionOf.Port || spec.ConsolePort != versionOf.ConsolePort || spec.AutoStart))
            throw new InvalidOperationException("版本与原实例不匹配。");
        if (!staging && spec.Standby) throw new InvalidOperationException("请从当前实例的版本列表中切换。");
        if (!staging && !NetCheck.Available(spec.Port)) throw new InvalidOperationException($"端口 {spec.Port} 被占用或不可用。");
        if (!staging && pkg.ConsolePort != 0 && (!NetCheck.Available(spec.ConsolePort) || spec.ConsolePort == spec.Port)) throw new InvalidOperationException("管理端口不可用，请另选端口。");
        if (pkg.ConsolePort == 0) spec.ConsolePort = 0;
        store.CheckInstall(spec, restore);
        string image = pkg.ImageFor(spec.Tag);
        await CheckImage(image, report, ct);
        ct.ThrowIfCancellationRequested();
        report(new(InstallStage.Preparing, "镜像已就绪，正在检查实例名称和数据目录…"));
        if ((await Run(["container", "inspect", "--format", "{{.Id}}", spec.Name], ct: ct)).Code == 0)
            throw new InvalidOperationException("Docker 中已有同名容器，请换一个实例名。");
        if (!restore)
        {
            spec.Token = Guid.NewGuid().ToString("N");
            spec.Home = InstallRecord.SupportsDirectory(pkg.Key) || pkg.Key == "nginx" ? store.Root : null;
        }
        if (spec.NeedsVolume)
        {
            var existing = await Run(["volume", "inspect", "--format", "{{index .Labels \"io.stackport.token\"}}", spec.Volume], ct: ct);
            if (!restore && existing.Code == 0) throw new InvalidOperationException("发现同名数据卷，请更换实例名以保护原数据。");
            if (restore && (existing.Code != 0 || existing.Output.Trim() != spec.Token))
                throw new InvalidOperationException("数据卷不存在或归属不符，已停止恢复。");
        }
        var env = new Dictionary<string, string?>();
        if (pkg.SecretEnv != null)
        {
            if (!restore) spec.Secret = versionOf?.Secret ?? Storage.Seal(Storage.GeneratePassword());
            var password = Storage.Unseal(spec.Secret);
            if (password == "") throw new InvalidOperationException("无法读取此实例的连接密码。");
            env[pkg.SecretEnv] = password;
        }
        string label = "io.stackport.token=" + spec.Token;
        var args = new List<string>{"create","--name",spec.Name,"--hostname",spec.Name,"--label",label,
            "--restart",spec.AutoStart?"unless-stopped":"no","--publish",$"127.0.0.1:{spec.Port}:{pkg.Port}"};
        if (pkg.ConsolePort > 0) args.AddRange(["--publish", $"127.0.0.1:{spec.ConsolePort}:{pkg.ConsolePort}"]);
        if (spec.NeedsVolume) args.AddRange(["--mount", $"type=volume,source={spec.Volume},target={pkg.Mount}"]);
        // From this point, finish creation and startup even if a download was canceled elsewhere.
        ct.ThrowIfCancellationRequested();
        report(new(InstallStage.Creating, "创建独立实例和端口映射…"));
        spec.PrepareDirectory(restore);
        if (spec.DataDirectory is string dataDir)
        {
            string mount = pkg.Key == "rabbitmq" ? "/stackport-data" : pkg.Mount!;
            args.AddRange(["--mount", $"type=bind,source={dataDir},target={mount}"]);
            if (pkg.Key == "rabbitmq") args.AddRange(["--env", "RABBITMQ_MNESIA_BASE=/stackport-data"]);
        }
        if (pkg.Key == "nginx") Nginx.PrepareSite(store, spec, args, restore);
        if (pkg.SecretEnv != null) args.AddRange(["--env", pkg.SecretEnv]);
        switch (pkg.Key)
        {
            case "mysql": args.AddRange(["-e", "MYSQL_ROOT_HOST=%", "-e", "MYSQL_DATABASE=app"]); break;
            case "mariadb": args.AddRange(["-e", "MARIADB_DATABASE=app"]); break;
            case "postgres": args.AddRange(["-e", "POSTGRES_DB=app"]); break;
            case "rabbitmq": args.AddRange(["-e", "RABBITMQ_DEFAULT_USER=admin"]); break;
            case "mongo": args.AddRange(["-e", "MONGO_INITDB_ROOT_USERNAME=admin"]); break;
        }
        args.Add(image);
        if (pkg.Key == "redis") args.AddRange(["sh", "-ec", "exec /usr/local/bin/docker-entrypoint.sh redis-server --appendonly yes --requirepass \"$STACKPORT_PASSWORD\""]);
        if (!restore) store.RegisterPending(spec);
        bool created = false;
        try
        {
            if (spec.NeedsVolume && !restore)
            {
                (await Run(["volume", "create", "--label", label, spec.Volume])).Require();
                string owner = (await Run(["volume", "inspect", "--format", "{{index .Labels \"io.stackport.token\"}}", spec.Volume])).Require();
                if (owner != spec.Token) throw new InvalidOperationException("数据卷归属校验失败。");
            }
            string output = (await Run(args, 60, env)).Require();
            string id = output.Split('\n').Last().Trim();
            if (!Regex.IsMatch(id, "^[0-9a-f]{64}$")) throw new InvalidOperationException("未能确认容器编号，请刷新服务列表。");
            created = true;
            store.SetArchived(spec, false);
            if (staging) return;
            report(new(InstallStage.Starting, "正在启动，等待服务就绪…"));
            (await Run(["start", id], 60)).Require();
            await WaitReady(id, pkg, spec.Port, spec.ConsolePort);
        }
        catch
        {
            if (!created && !restore && spec.Home == null)
            {
                var volume = await Run(["volume", "inspect", "--format", "{{index .Labels \"io.stackport.token\"}}", spec.Volume]);
                if (volume.Code != 0 || volume.Output != spec.Token) store.ForgetPending(spec);
            }
            throw;
        }
    }
    public static async Task Archive(Storage store, Instance x)
    {
        if (!x.Owned || x.Origin != Origin.Docker || x.Running || x.ContainerId == null) throw new InvalidOperationException("只能归档已停止的自建实例。");
        var rec = store.Settings.Installs.Single(i => i.Active && i.Name == x.Id);
        var token = (await Run(["container", "inspect", "--format", "{{index .Config.Labels \"io.stackport.token\"}}", x.ContainerId])).Require().Trim();
        if (rec.Token != token) throw new InvalidOperationException("容器归属已变化，请重新扫描。");
        (await Run(["rm", x.ContainerId])).Require();
        store.SetArchived(rec, true);
    }
}

