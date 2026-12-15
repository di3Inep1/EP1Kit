namespace EP1Kit;

public sealed partial class Storage
{
    // Publish the new active member and the restart preference in one atomic settings write.
    internal void ActivateVersion(InstallRecord old, InstallRecord next, bool auto)
    {
        lock (gate)
        {
            if (!Settings.Installs.Contains(old) || !Settings.Installs.Contains(next) ||
                !old.Active || !next.Standby || next.Archived || old.VersionGroup != next.VersionGroup ||
                old.Product != next.Product || old.Port != next.Port || old.ConsolePort != next.ConsolePort)
                throw new InvalidOperationException("版本记录已变化，请刷新服务列表。");
            var previous = (old.AutoStart, next.AutoStart);
            old.Standby = true; old.AutoStart = false;
            next.Standby = false; next.AutoStart = auto;
            try { Save(); }
            catch
            {
                old.Standby = false; next.Standby = true;
                (old.AutoStart, next.AutoStart) = previous;
                throw;
            }
        }
    }
}

public sealed class VersionSwitch
{
    private readonly Storage store;
    private readonly Instance current;
    private readonly InstallRecord source;
    private readonly Package pkg;
    public VersionSwitch(Storage store, Instance current)
    {
        if (!current.CanSwitch) throw new InvalidOperationException("该服务不支持切换版本。");
        this.store = store; this.current = current; pkg = current.Package;
        source = store.Settings.Installs.SingleOrDefault(i => i.Active && i.Name == current.Id &&
            i.Product == pkg.Key && i.Tag == current.Version && i.Port == current.Port && i.ConsolePort == current.ConsolePort)
            ?? throw new InvalidOperationException("找不到当前安装记录，请刷新。");
    }
    public InstallRecord? Saved(string tag) => store.Settings.Installs.SingleOrDefault(i =>
        i.VersionGroup == source.VersionGroup && i.Product == source.Product && i.Port == source.Port &&
        i.ConsolePort == source.ConsolePort && i.Tag == tag);

    private InstallRecord Plan(string tag)
    {
        var first = store.Settings.Installs.Single(i => i.Token == source.VersionGroup);
        string suffix = "-v" + Regex.Replace(tag.ToLowerInvariant(), "[^a-z0-9]+", "-");
        string stem = first.Name[..Math.Min(first.Name.Length, 42 - suffix.Length)].TrimEnd('-') + suffix;
        string name = stem;
        for (int n = 2; store.Settings.Installs.Any(i => i.Name == name) ||
            Directory.Exists(Path.Combine(store.DataRoot, name)) || Directory.Exists(Path.Combine(store.SiteRoot, name)); n++)
            name = stem + "-" + n;
        return new InstallRecord { Product = source.Product, Tag = tag, Name = name, Port = source.Port,
            ConsolePort = source.ConsolePort, VersionOf = source.VersionGroup, Standby = true };
    }

    private static async Task<Instance> Inspect(InstallRecord rec)
    {
        if (rec.Archived) throw new InvalidOperationException("版本已归档，不能直接启用。");
        rec.PrepareDirectory(true);
        var match = (await Docker.Scan(new Options { Installs = [rec] }, includeStandby: true)).SingleOrDefault()
            ?? throw new InvalidOperationException(rec.Name + " 的容器、镜像或端口与安装记录不符，已停止切换。");
        if (rec.NeedsVolume)
        {
            var owner = await Docker.Run(["volume", "inspect", "--format", "{{index .Labels \"io.stackport.token\"}}", rec.Volume]);
            if (owner.Code != 0 || owner.Output != rec.Token) throw new IOException("数据卷归属校验失败。");
        }
        if (match.Status is not ("运行中" or "已停止" or "待启动"))
            throw new InvalidOperationException("实例当前状态不允许切换版本。");
        return match;
    }
    private static async Task RestartPolicy(Instance item, bool auto)
        => (await Docker.Run(["update", "--restart", auto ? "unless-stopped" : "no", item.ControlId])).Require();

    private async Task<Instance> CheckSource()
    {
        if (!source.Active || !store.Settings.Installs.Contains(source)) throw new InvalidOperationException("当前版本已变化，请刷新。");
        var before = await Inspect(source);
        if (before.ControlId != current.ControlId || before.Running != current.Running || before.AutoStart != current.AutoStart)
            throw new InvalidOperationException("服务状态已变化，请刷新后重试。");
        return before;
    }

    public async Task<string> Apply(string tag, Action<InstallProgress> report, CancellationToken ct = default)
    {
        if (!pkg.Versions.Contains(tag) || tag == source.Tag) throw new ArgumentException("请选择另一个可用版本。");
        await CheckSource();
        var destination = Saved(tag) ?? Plan(tag);
        if (!destination.Standby || destination.AutoStart)
            throw new InvalidOperationException("备用版本记录不一致，请检查实例。");
        if (destination.Token == "" || destination.Archived)
        {
            // Prepare a stopped container before releasing the original port. No data is shared.
            await Docker.InstallCore(store, destination, report, destination.Archived, ct, source);
        }
        ct.ThrowIfCancellationRequested();
        var next = await Inspect(destination);
        if (next.Running || next.AutoStart) throw new InvalidOperationException("目标版本在面板外启动或更改过重启策略，请先检查 Docker。");
        var old = await CheckSource();
        ct.ThrowIfCancellationRequested();
        bool activated = false;
        try
        {
            if (old.AutoStart) await RestartPolicy(old, false);
            if (old.Running)
            {
                report(new(InstallStage.Starting, "正在停止 " + current.Title + " " + current.DisplayVersion + "…"));
                await Docker.Control(old, "stop");
            }
            store.ActivateVersion(source, destination, old.AutoStart);
            activated = true;
            if (old.Running)
            {
                report(new(InstallStage.Starting, "正在启动 " + current.Title + " " + tag + "，等待就绪检查…"));
                await Docker.Control(next, "start");
                if (pkg.Key == "mysql")
                {
                    var sql = new DatabaseAdmin(new LocalAdmin(store, next));
                    var version = (await sql.Query(null, "SELECT VERSION()")).Rows.Single()[0];
                    if (!version.StartsWith(tag + ".", StringComparison.Ordinal))
                        throw new InvalidOperationException("MySQL 返回的实际版本与目标版本不符。");
                }
            }
            if (old.AutoStart) await RestartPolicy(next, true);
            store.Write($"{source.Name}  {source.Tag} → {destination.Tag}  ·  {destination.Name}  ·  {current.Endpoint}", "成功");
            return destination.Name;
        }
        catch (Exception cause)
        {
            report(new(InstallStage.Starting, "未能切换，正在恢复原版本和启动状态…"));
            try
            {
                if (activated)
                {
                    var after = await Inspect(destination);
                    if (after.ControlId != next.ControlId) throw new IOException("目标容器身份已变化。");
                    if (after.AutoStart) await RestartPolicy(after, false);
                    if (after.Running) await Docker.Control(after, "stop");
                    store.ActivateVersion(destination, source, old.AutoStart);
                }
                var original = await Inspect(source);
                if (original.ControlId != old.ControlId) throw new IOException("原容器身份已变化。");
                if (original.AutoStart != old.AutoStart) await RestartPolicy(original, old.AutoStart);
                if (old.Running && !original.Running) await Docker.Control(original, "start");
            }
            catch (Exception rollback)
            {
                throw new InvalidOperationException($"切换失败，未能完全恢复。请检查 {source.Name} 和 {destination.Name} 的状态。数据目录均已保留。\n{cause.Message}\n{rollback.Message}", cause);
            }
            throw new InvalidOperationException("切换失败，已恢复原版本和启动状态。\n" + cause.Message, cause);
        }
    }
}

