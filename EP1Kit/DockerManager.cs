namespace EP1Kit;

public sealed record ContainerRow(string Id, string Name, string Image, string State, string[] Ports, string[] Bindings,
    string Source, string Project, bool Service, bool Standby, string Policy, string Created, string ImageId)
{
    public bool Running => State == "running";
    public string Status => State switch
    {
        "running" => "运行中", "paused" => "已暂停", "restarting" => "重启中", "removing" => "移除中",
        "created" => "待启动", "dead" => "异常", "exited" => "已停止", _ => State
    };
}
public sealed record ImageRow(string Id, string Repository, string Tag, string Size, string Date)
{
    public string Reference => Tag == "<none>" || Repository == "<none>" ? Id : Repository + ":" + Tag;
    public string ShortId => Id.Replace("sha256:", "")[..12];
}
public sealed record ContainerPlan(string Name, string Image, string Ports, string Variables, string Volumes,
    string Command, bool AutoStart, bool StartNow);
public sealed record DockerInventory(List<ContainerRow> Containers, List<ImageRow> Images);

public static class DockerManager
{
    private static bool ContainerId(string id) => Regex.IsMatch(id, @"^[a-f0-9]{64}\z");
    private const string ContainerTemplate = """
        {{.Id}}|{{.Name}}|{{.Config.Image}}|{{.State.Status}}|{{json .HostConfig.PortBindings}}|{{json .NetworkSettings.Ports}}|{{index .Config.Labels "io.stackport.token"}}|{{index .Config.Labels "com.docker.compose.project"}}|{{index .Config.Labels "io.stackport.creator"}}|{{.HostConfig.RestartPolicy.Name}}|{{.Created}}|{{.Image}}
        """;
    private static string Label(string value) => value == "<no value>" ? "" : value;
    private static string LocalDate(string value) => DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
        ? date.ToLocalTime().ToString("yyyy-MM-dd HH:mm") : value;

    public static async Task<DockerInventory> Read(Options settings)
    {
        var images = Images();
        var containers = Containers(settings);
        await Task.WhenAll(images, containers);
        return new(await containers, await images);
    }
    public static async Task<List<ImageRow>> Images()
    {
        string output = (await Docker.Run(["image", "ls", "--no-trunc", "--format",
            "{{.ID}}|{{.Repository}}|{{.Tag}}|{{.Size}}|{{.CreatedAt}}"], 25)).Require();
        return output.Split('\n').Select(l => l.Trim().Split('|'))
            .Where(f => f.Length == 5 && Regex.IsMatch(f[0], "^sha256:[a-f0-9]{64}$"))
            .Select(f => new ImageRow(f[0], f[1], f[2], f[3], f[4].Split(' ')[0]))
            .OrderBy(x => x.Repository).ThenBy(x => x.Tag).ToList();
    }
    public static async Task<List<ContainerRow>> Containers(Options settings)
    {
        var list = (await Docker.Run(["container", "ls", "--all", "--quiet", "--no-trunc"], 25)).Require();
        return await Inspect(settings, list.Split('\n', StringSplitOptions.TrimEntries).Where(ContainerId));
    }
    private static async Task<List<ContainerRow>> Inspect(Options settings, IEnumerable<string> ids)
    {
        var rows = new List<ContainerRow>();
        foreach (var chunk in ids.Chunk(80))
        {
            var result = await Docker.Run(["container", "inspect", "--format", ContainerTemplate, .. chunk], 25);
            if (result.Code != 0 && !result.Output.Contains("No such", StringComparison.OrdinalIgnoreCase)) result.Require();
            foreach (var line in result.Output.Split('\n'))
            {
                var f = line.Trim().Split('|');
                if (f.Length != 12 || !chunk.Contains(f[0])) continue;
                string name = f[1].TrimStart('/');
                var rec = settings.Installs.FirstOrDefault(i => i.Name == name && i.Token == f[6] && Guid.TryParseExact(i.Token, "N", out _));
                string project = Label(f[7]);
                string source = rec != null ? "EP1Kit" : f[8] == "panel" ? "面板创建" : project.Length > 0 ? "Compose" : "其他";
                var ports = new List<string>(); var bindings = new List<string>();
                void ReadPorts(string raw)
                {
                    using var doc = JsonDocument.Parse(raw);
                    if (doc.RootElement.ValueKind != JsonValueKind.Object) return;
                    foreach (var target in doc.RootElement.EnumerateObject())
                    {
                        if (target.Value.ValueKind != JsonValueKind.Array) continue;
                        foreach (var host in target.Value.EnumerateArray())
                        {
                            string ip = host.GetProperty("HostIp").GetString() ?? "";
                            string port = host.GetProperty("HostPort").GetString() ?? "";
                            if (port.Length == 0) continue;
                            string endpoint = ip == "" ? "0.0.0.0" : ip.Contains(':') ? "[" + ip + "]" : ip;
                            string mapping = port + " → " + target.Name.Replace("/tcp", "");
                            if (!ports.Contains(mapping)) ports.Add(mapping);
                            bindings.Add($"{endpoint}:{port} → {target.Name}");
                        }
                    }
                }
                ReadPorts(f[5]); if (ports.Count == 0) ReadPorts(f[4]);
                rows.Add(new(f[0], name, f[2], f[3], ports.ToArray(), bindings.ToArray(), source, project,
                    rec != null, rec?.Standby == true, f[9], LocalDate(f[10]), f[11]));
            }
        }
        return rows.OrderBy(x => x.Service).ThenByDescending(x => x.Running).ThenBy(x => x.Name).ToList();
    }
    public static async Task<ContainerRow> Current(Options settings, ContainerRow row)
    {
        if (!ContainerId(row.Id)) throw new ArgumentException("无效的容器 ID。");
        var now = (await Inspect(settings, [row.Id])).SingleOrDefault();
        if (now == null || now.Name != row.Name || now.Id != row.Id || now.ImageId != row.ImageId)
            throw new InvalidOperationException("容器已移除或发生变化，请刷新后再操作。");
        return now;
    }
    public static async Task Control(Options settings, ContainerRow row, string operation)
    {
        var now = await Current(settings, row);
        if (now.Standby && operation != "stop") throw new InvalidOperationException("这是保留的备用版本。请在服务管理中切换版本，避免端口冲突。");
        if (now.State != row.State) throw new InvalidOperationException("容器状态发生变化，请刷新。");
        string[] args = operation switch
        {
            "start" when now.State == "paused" => ["unpause", now.Id],
            "start" when now.State is "exited" or "created" => ["start", now.Id],
            "stop" when now.State is "running" or "restarting" or "paused" => ["stop", "--time", "45", now.Id],
            "restart" when now.Running => ["restart", "--time", "45", now.Id],
            _ => throw new InvalidOperationException("当前容器状态不支持该操作，请刷新。")
        };
        (await Docker.Run(args, 100)).Require();
    }
    public static string ImageReference(string value)
    {
        string image = value.Trim();
        if (image.Length > 320 || !Regex.IsMatch(image, @"^[a-zA-Z0-9][a-zA-Z0-9._:/-]*(?:@sha256:[a-fA-F0-9]{64})?\z") ||
            image.Contains("://") || image.Contains("//") || image.EndsWith('/') || image.EndsWith(':'))
            throw new ArgumentException("请填写镜像名称和标签，例如 nginx:alpine。");
        return image;
    }
    public static async Task Pull(string image, Action<string> progress, CancellationToken ct)
    {
        image = ImageReference(image);
        progress("正在拉取镜像 " + image + "…");
        int layers = 0;
        var result = await Docker.Run(["pull", image], 1800, progress: line =>
        {
            if (line.Contains("Pull complete", StringComparison.OrdinalIgnoreCase) || line.Contains("Already exists", StringComparison.OrdinalIgnoreCase))
                progress($"正在下载 {image}，已就绪 {Interlocked.Increment(ref layers)} 层…");
        }, ct: ct);
        if (result.Code != 0) throw new InvalidOperationException("镜像拉取失败。\n" + string.Join("\n", result.Output.Split('\n').TakeLast(4)));
    }

    private static string[] Lines(string input) => input.Split(['\n', ','], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);

    public static List<string> Validate(ContainerPlan plan)
    {
        ImageReference(plan.Image);
        var args = new List<string> { "create", "--label", "io.stackport.creator=panel", "--restart", plan.AutoStart ? "unless-stopped" : "no" };
        if (plan.Name.Length > 0)
        {
            if (!Regex.IsMatch(plan.Name, @"^[a-zA-Z0-9][a-zA-Z0-9_.-]{0,127}\z")) throw new ArgumentException("容器名请使用字母、数字、下划线、点或连字符，首字符须为字母或数字。");
            args.AddRange(["--name", plan.Name]);
        }
        var hosts = new HashSet<int>();
        foreach (string mapping in Lines(plan.Ports))
        {
            var pair = mapping.Split(':', StringSplitOptions.TrimEntries);
            if (pair.Length != 2 || !int.TryParse(pair[0], out int local) || !int.TryParse(pair[1], out int inside) ||
                local is < 1 or > 65535 || inside is < 1 or > 65535)
                throw new ArgumentException("端口映射格式为 本机端口:容器端口，多个映射用逗号分隔。");
            if (!hosts.Add(local) || !NetCheck.Available(local)) throw new ArgumentException($"本机端口 {local} 已占用、重复或不可用。");
            args.AddRange(["--publish", $"127.0.0.1:{local}:{inside}/tcp"]);
        }
        foreach (var volume in Lines(plan.Volumes))
        {
            var pair = volume.Split(':', 2, StringSplitOptions.TrimEntries);
            if (pair.Length != 2 || !Regex.IsMatch(pair[0], @"^[A-Za-z0-9][A-Za-z0-9_.-]*\z") ||
                !Regex.IsMatch(pair[1], @"^/[^,\r\n:]*\z") || pair[1].Contains(".."))
                throw new ArgumentException("请填写命名卷和容器内路径，例如 app-data:/data。");
            args.AddRange(["--mount", $"type=volume,source={pair[0]},target={pair[1]}"]);
        }
        foreach (var line in plan.Variables.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
            if (!Regex.IsMatch(line, "^[A-Za-z_][A-Za-z0-9_]*=") || line.Contains('\0') || line.Contains('\r'))
                throw new ArgumentException("环境变量请每行填写一组 KEY=value。");
        return args;
    }

    public static async Task<string> Create(ContainerPlan plan, Action<string> progress, CancellationToken ct)
    {
        var args = Validate(plan);
        var image = ImageReference(plan.Image);
        if ((await Docker.Run(["image", "inspect", "--format", "{{.Id}}", image], 18, ct: ct)).Code != 0)
            await Pull(image, progress, ct);
        ct.ThrowIfCancellationRequested();
        progress("正在创建本机容器…");
        string? envFile = null;
        string id;
        try
        {
            if (!string.IsNullOrWhiteSpace(plan.Variables))
            {
                envFile = Path.Combine(Path.GetTempPath(), "EP1Kit-" + Guid.NewGuid().ToString("N") + ".env");
                using (var file = new FileStream(envFile, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    file.Write(Encoding.UTF8.GetBytes(plan.Variables));
                args.AddRange(["--env-file", envFile]);
            }
            if (!string.IsNullOrWhiteSpace(plan.Command)) args.AddRange(["--entrypoint", "/bin/sh"]);
            args.Add(image);
            if (!string.IsNullOrWhiteSpace(plan.Command)) args.AddRange(["-c", plan.Command]);
            string output = (await Docker.Run(args, 90)).Require();
            id = output.Split('\n').Last().Trim();
            if (!ContainerId(id)) throw new IOException("无法确认创建结果，请刷新查看新容器。");
        }
        finally { if (envFile != null && File.Exists(envFile)) File.Delete(envFile); }
        if (plan.StartNow)
        {
            progress("容器已创建，正在启动…");
            var started = await Docker.Run(["start", id], 90);
            if (started.Code != 0) throw new InvalidOperationException("容器已创建，但未能启动。请在列表中查看日志。\n" + started.Output);
        }
        return id;
    }
}

