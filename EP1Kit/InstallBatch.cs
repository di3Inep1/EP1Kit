namespace EP1Kit;

public enum InstallStage { Waiting, Checking, Downloading, Preparing, Creating, Starting, Ready, Failed, Canceled }
public sealed record InstallProgress(InstallStage Stage, string Message)
{
    public bool Finished => Stage is InstallStage.Ready or InstallStage.Failed or InstallStage.Canceled;
}

public sealed class InstallBatch : IDisposable
{
    public const int MaxParallel = 4;
    private readonly InstallRecord[] specs;
    private readonly CancellationTokenSource[] cancellations;
    private readonly Storage store;
    private bool started;

    public InstallBatch(Storage store, IEnumerable<InstallRecord> plan)
    {
        this.store = store;
        specs = plan.ToArray();
        if (specs.Length == 0) throw new ArgumentException("请先选择要安装的服务。");
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var ports = new HashSet<int>();
        foreach (var spec in specs)
        {
            if (!names.Add(spec.Name)) throw new ArgumentException($"本次安装中有重复的实例名 {spec.Name}。");
            foreach (var port in new[] { spec.Port, spec.ConsolePort })
                if (port > 0 && !ports.Add(port)) throw new ArgumentException($"本次安装中有多个服务使用端口 {port}。");
        }
        cancellations = specs.Select(_ => new CancellationTokenSource()).ToArray();
    }

    public void Cancel(int index) => cancellations[index].Cancel();

    // The caller prepares the shared engine once. Each service owns its download and its result.
    public async Task<InstallProgress[]> RunAsync(Action<int, InstallProgress> update, bool restore = false)
    {
        if (started) throw new InvalidOperationException("安装任务已经执行。");
        started = true;
        using var slots = new SemaphoreSlim(MaxParallel);
        async Task<InstallProgress> RunOne(int index)
        {
            var spec = specs[index];
            var ct = cancellations[index].Token;
            var watch = Stopwatch.StartNew();
            InstallProgress result;
            try
            {
                await slots.WaitAsync(ct);
                try
                {
                    update(index, new(InstallStage.Checking, "检查端口和本地镜像…"));
                    await Docker.InstallCore(store, spec, p => update(index, p), restore, ct);
                    result = new(InstallStage.Ready, $"127.0.0.1:{spec.Port}  ·  {watch.Elapsed.TotalSeconds:0.0} 秒");
                    store.Write($"{spec.Name} 已就绪  {result.Message}", "成功");
                }
                finally { slots.Release(); }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                result = new(InstallStage.Canceled, "已取消，未创建实例。");
                store.Write(spec.Name + " · 已取消安装");
            }
            catch (Exception ex)
            {
                result = new(InstallStage.Failed, ex.Message);
                store.Write(spec.Name + " · " + ex.Message, "错误");
            }
            update(index, result);
            return result;
        }
        return await Task.WhenAll(Enumerable.Range(0, specs.Length).Select(RunOne));
    }
    public void Dispose()
    {
        foreach (var source in cancellations) source.Dispose();
    }
}

