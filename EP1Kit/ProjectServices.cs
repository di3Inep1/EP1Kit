namespace EP1Kit;

public sealed partial class Storage
{
    internal static string ProjectRunsPath(string root) => Path.Combine(root, "config", "project-runs.json");
    internal void WriteProjectRuns(string json)
    {
        lock (gate) WriteAtomic(ProjectRunsPath(Root), json);
    }
}

public sealed class ProjectServices(Storage store)
{
    // Usage survives a window/app restart. Ownership follows a single Docker
    // start, even after the project that performed it has released its share.
    private sealed record Use(string Token, string Name, bool Started);
    private sealed record Lease(string ContainerId, string StartedAt);
    private sealed class State
    {
        public string WorkspaceId { get; set; } = "";
        public Dictionary<string, List<Use>> Projects { get; set; } = [];
        public Dictionary<string, Lease> Owned { get; set; } = [];
        public bool Last(string id, string token) =>
            Owned.ContainsKey(token) && !Projects.Any(p => p.Key != id && p.Value.Any(u => u.Token == token));
    }
    private sealed record Service(InstallRecord Record, Instance Instance, string Site);
    private static readonly SemaphoreSlim Changes = new(1,1);

    private State Read() => Read(store.Root,store.Settings.WorkspaceId);
    private static State Read(string root,string workspaceId)
    {
        try
        {
            var path = Storage.ProjectRunsPath(root);
            if (!File.Exists(path)) return new State { WorkspaceId = workspaceId };
            var file = new FileInfo(path);
            if (file.Attributes.HasFlag(FileAttributes.ReparsePoint) || file.Length > 4*1024*1024)
                throw new InvalidDataException();
            string encoded = JsonSerializer.Deserialize<string>(File.ReadAllText(path)) ?? "";
            var state = JsonSerializer.Deserialize<State>(Storage.Unseal(encoded));
            if (state == null || state.WorkspaceId != workspaceId ||
                state.Projects == null || state.Owned == null ||
                state.Projects.Values.Any(uses => uses == null || uses.Any(u => u == null || !Guid.TryParseExact(u.Token,"N",out _))) ||
                state.Owned.Any(pair => pair.Value == null || !state.Projects.Values.Any(uses => uses.Any(u => u.Token == pair.Key))))
                throw new InvalidDataException();
            return state;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or
                                    CryptographicException or FormatException or InvalidDataException)
        {
            throw new IOException("无法验证当前工作区的项目运行记录，请检查 config\\project-runs.json 或恢复原文件。");
        }
    }
    private void Save(State state) =>
        store.WriteProjectRuns(JsonSerializer.Serialize(Storage.Seal(JsonSerializer.Serialize(state))));

    public static bool HasActive(string root,string workspaceId) => Read(root,workspaceId).Projects.Count > 0;
    public IReadOnlySet<string> ActiveIds => Read().Projects.Keys.ToHashSet();
    public bool AnyActive
    {
        get { try { return Read().Projects.Count > 0; } catch (IOException) { return true; } }
    }
    public bool Active(string projectId)
    {
        try { return Read().Projects.ContainsKey(projectId); } catch (IOException) { return false; }
    }
    public IReadOnlyList<string> Started(string projectId)
    {
        try { return Read().Projects.GetValueOrDefault(projectId)?.Where(u => u.Started).Select(u => u.Name).ToArray() ?? []; }
        catch (IOException) { return []; }
    }
    public IReadOnlyList<string> WillStop(string projectId)
    {
        var state = Read();
        return state.Projects.GetValueOrDefault(projectId)?.Where(u => state.Last(projectId,u.Token)).Select(u => u.Name).ToArray() ?? [];
    }

    private static string Ports(Instance row) =>
        row.ConsolePort > 0 ? $"{row.Port} / {row.ConsolePort}" : row.Port.ToString();

    private void Verify(Service service)
    {
        var (rec, row, site) = service;
        if (!rec.Active || !store.Settings.Installs.Contains(rec) || !row.Owned || row.Origin != Origin.Docker ||
            row.ContainerId == null || row.Id != rec.Name || row.Version != rec.Tag || row.Package.Key != rec.Product)
            throw new InvalidOperationException("安装记录或版本已变化，请重新绑定实例。");
        if (row.Status is not ("运行中" or "已停止" or "待启动"))
            throw new InvalidOperationException($"当前状态为{row.Status}，请先在服务管理中处理。");
        rec.PrepareDirectory(true);
        if (string.IsNullOrEmpty(site)) return;
        if (rec.Product != "nginx") throw new InvalidOperationException("只有 Nginx 可以绑定站点。");
        var admin = new SiteAdmin(new LocalAdmin(store,row));
        string path = admin.FilePath(site);
        if (!File.Exists(path) || !admin.Files().Contains(site,StringComparer.Ordinal))
            throw new IOException($"找不到站点配置 {site}，请重新绑定。");
        foreach (var item in new[] {admin.Root, admin.Conf, path})
            if (File.GetAttributes(item).HasFlag(FileAttributes.ReparsePoint))
                throw new IOException("站点配置或目录不能是链接。");
    }

    private async Task<List<ProjectPlanItem>> Plan(ProjectProfile project, State state, List<Service> services)
    {
        List<ProjectPlanItem> items = [];
        bool active = state.Projects.TryGetValue(project.Id, out var uses);
        if (active && !uses!.Select(u => u.Token).ToHashSet().SetEquals(project.Services.Select(s => s.Token)))
            items.Add(new("服务绑定已变化","请先停止项目，释放上次运行记录。",true));
        if (project.Services.Count == 0) return items;
        var engine = await Docker.Status();
        var rows = engine.Ready ? await Docker.Scan(store.Settings) : [];
        HashSet<string> seen = [];
        HashSet<int> ports = [];
        foreach (var binding in project.Services)
        {
            var title = binding.Name;
            try
            {
                if (!seen.Add(binding.Token)) throw new InvalidOperationException("同一实例不可重复绑定。");
                var rec = store.Settings.Installs.SingleOrDefault(r => r.Token == binding.Token);
                if (rec == null || !rec.Active || rec.Name != binding.Name || rec.Tag != binding.Tag)
                    throw new InvalidOperationException($"原实例 {binding.Tag} 已移除、归档或切换版本，请重新绑定。");
                if (!engine.Ready) throw new InvalidOperationException($"Docker {engine.Message}，请先在 Docker 管理中准备引擎。");
                var row = rows.SingleOrDefault(r => r.Id == rec.Name)
                    ?? throw new InvalidOperationException("容器、镜像或端口与本机安装记录不符，请检查服务。");
                title = $"{row.Title} {row.DisplayVersion} · {rec.Name}";
                var service = new Service(rec,row,binding.Site);
                Verify(service);
                if (active && !row.Running) throw new InvalidOperationException("服务已停止，请先停止项目以释放记录，再重新启动。");
                foreach (var port in row.ConsolePort > 0 ? new[]{row.Port,row.ConsolePort} : new[]{row.Port})
                {
                    if (!ports.Add(port)) throw new InvalidOperationException($"项目中多个服务使用端口 {port}。");
                    if (!row.Running && !NetCheck.Available(port))
                        throw new InvalidOperationException($"端口 {port} 已被占用或不可用，请先释放端口。");
                }
                var action = row.Running ? "复用运行中实例" : "启动并等待就绪";
                if (!string.IsNullOrEmpty(binding.Site)) action += "，检查站点 " + binding.Site;
                items.Add(new(title,$"端口 {Ports(row)}  ·  {action}"));
                services.Add(service);
            }
            catch (Exception ex) { items.Add(new(title,ex.Message,true)); }
        }
        return items;
    }

    public async Task<List<ProjectPlanItem>> Inspect(ProjectProfile project)
    {
        try { return await Plan(project,Read(),[]); }
        catch (Exception ex) { return [new("检查项目服务",ex.Message,true)]; }
    }

    private async Task<IEnumerable<Service>> CheckedPlan(ProjectProfile project, State state)
    {
        var services = new List<Service>();
        var issues = (await Plan(project,state,services)).Where(i => i.Blocked).Select(i => i.Title + " · " + i.Detail).ToArray();
        if (issues.Length != 0) throw new InvalidOperationException(string.Join(Environment.NewLine,issues));
        return services.OrderBy(s => s.Record.Product == "nginx");
    }

    // The CLI treats "already running" as success. A Docker Engine 304 means
    // another caller won the race, so this project must never claim that start.
    private static async Task<bool> Launch(Instance row)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(90));
        var engine = ContainerTerminal.Engine;
        using var about = await engine.GetAsync("version",timeout.Token);
        using var json = JsonDocument.Parse(await about.EnsureSuccessStatusCode().Content.ReadAsByteArrayAsync(timeout.Token));
        string api = json.RootElement.GetProperty("ApiVersion").GetString() ?? "";
        if (!Regex.IsMatch(api,@"^1\.\d{1,3}\z")) throw new IOException("Docker API 版本无效。");
        using var result = await engine.PostAsync($"v{api}/containers/{row.ControlId}/start",null,timeout.Token);
        if (result.StatusCode == HttpStatusCode.NotModified) return false;
        if (result.StatusCode == HttpStatusCode.NoContent) return true;
        string error = result.ReasonPhrase ?? "";
        try
        {
            using var detail = JsonDocument.Parse(await result.Content.ReadAsByteArrayAsync(timeout.Token));
            if (detail.RootElement.TryGetProperty("message",out var message)) error = message.GetString() ?? error;
        }
        catch (JsonException) { }
        throw new IOException($"{row.Name} 启动失败（{(int)result.StatusCode}） {error}");
    }

    private static async Task<string> RunningSince(Instance row)
    {
        const string format = "{{.State.Status}}|{{.State.StartedAt}}";
        var info = (await Docker.Run(["container","inspect","--format",format,row.ControlId])).Require().Trim().Split('|');
        if (info.Length != 2 || info[0] != "running" || !DateTimeOffset.TryParse(info[1], out var when) || when.Year < 1970)
            throw new IOException($"{row.Name} 未在运行，或无法确认本次启动时间。");
        return info[1];
    }

    private async Task Acquire(Service service, State state, List<Use> uses, Action<string> report)
    {
        var (rec, before, _) = service;
        var row = (await Docker.Scan(new Options { Installs=[rec] })).SingleOrDefault();
        if (row == null || row.ContainerId != before.ContainerId || before.Running && !row.Running)
            throw new IOException($"{rec.Name} 容器或运行状态已变化，请重新检查。");
        Verify(service with { Instance = row });
        report((row.Running ? "正在检查 " : "正在启动 ") + rec.Name);
        bool started = !row.Running && await Launch(row);
        if (started)
        {
            string stamp = await RunningSince(row);
            state.Owned[rec.Token] = new(row.ControlId,stamp);
        }
        uses.Add(new(rec.Token,rec.Name,started));
        Save(state);
        store.Write($"项目服务 {rec.Name} · " + (started ? "已启动" : "复用运行中实例"));
        await WaitForService(service with { Instance = row with { Running=true, State="运行中" } }, report);
    }

    private async Task WaitForService(Service service, Action<string> report)
    {
        var (rec, row, site) = service;
        report("正在等待 " + rec.Name + " 就绪…");
        await Docker.WaitReady(row.ControlId,row.Package,row.Port,row.ConsolePort);
        if (!string.IsNullOrEmpty(site))
        {
            Verify(service);
            await Nginx.Test(row);
        }
        report($"{rec.Name} 已就绪");
    }

    public async Task Resume(ProjectProfile project, Action<string> report)
    {
        await Changes.WaitAsync();
        try
        {
            var state = Read();
            if (!state.Projects.ContainsKey(project.Id)) throw new InvalidOperationException("该项目已停止，请重新启动。");
            foreach (var service in await CheckedPlan(project,state))
                await WaitForService(service,report);
        }
        finally { Changes.Release(); }
    }

    public async Task Start(ProjectProfile project, Action<string> report)
    {
        await Changes.WaitAsync();
        try
        {
            var state = Read();
            if (state.Projects.ContainsKey(project.Id)) throw new InvalidOperationException("此项目已启动。");
            var services = await CheckedPlan(project,state);
            var uses = state.Projects[project.Id] = [];
            Save(state);
            try
            {
                foreach (var service in services)
                    await Acquire(service,state,uses,report);
            }
            catch (Exception failure)
            {
                try { await Release(project.Id,state,_ => { }); }
                catch (Exception error) { throw new IOException($"{failure.Message}\n回退未完成，请重试停止项目。{error.Message}"); }
                throw;
            }
        }
        finally { Changes.Release(); }
    }

    private async Task StopOwned(Use use, Lease lease, Action<string> report)
    {
        var rec = store.Settings.Installs.SingleOrDefault(r => r.Active && r.Token == use.Token && r.Name == use.Name);
        if (rec == null) return;
        if (!(await Docker.Status()).Ready) throw new IOException("Docker 未就绪，请恢复连接后重试停止项目。");
        var row = (await Docker.Scan(new Options { Installs=[rec] })).SingleOrDefault();
        if (row == null || row.ContainerId != lease.ContainerId || !row.Running)
        {
            store.Write($"项目服务 {rec.Name} · 已停止或容器状态变化，未执行停止");
            return;
        }
        report("正在核对 " + use.Name + " 的启动时间…");
        if (await RunningSince(row) != lease.StartedAt)
        {
            store.Write($"项目服务 {rec.Name} · 检测到外部重启，保留当前实例");
            return;
        }
        await Docker.Control(row,"stop");
        store.Write($"项目服务 {rec.Name} · 已停止");
    }

    private async Task Release(string id, State state, Action<string> report)
    {
        if (!state.Projects.TryGetValue(id,out var uses)) return;
        List<string> errors = [];
        foreach (var use in uses.AsEnumerable().Reverse().ToArray())
        {
            try
            {
                if (state.Last(id,use.Token))
                {
                    await StopOwned(use,state.Owned[use.Token],report);
                    state.Owned.Remove(use.Token);
                }
                else store.Write($"项目服务 {use.Name} · 原先已运行或其他项目正在使用，予以保留");
                uses.Remove(use);
            }
            catch (Exception ex) { errors.Add(use.Name + " · " + ex.Message); }
        }
        if (uses.Count == 0) state.Projects.Remove(id);
        Save(state);
        if (errors.Count != 0) throw new IOException(string.Join(Environment.NewLine,errors));
    }

    public async Task Stop(string projectId, Action<string> report)
    {
        await Changes.WaitAsync();
        try { await Release(projectId,Read(),report); }
        finally { Changes.Release(); }
    }
}
