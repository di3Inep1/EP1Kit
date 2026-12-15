using System.IO.Pipes;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Principal;

namespace EP1Kit;

// One Engine exec session per tab. The HTTP/1.1 upgrade returns raw, bidirectional PTY bytes.
public sealed class ContainerTerminal : ITerminalConnection
{
    private static readonly HashSet<Task> PendingCloses = [];
    internal static readonly HttpClient Engine = new(new SocketsHttpHandler
    {
        UseProxy = false, AllowAutoRedirect = false, UseCookies = false,
        ConnectCallback = async (_, ct) =>
        {
            const string prefix = "npipe:////./pipe/";
            if (!Docker.Host.StartsWith(prefix, StringComparison.Ordinal)) throw new IOException("终端仅支持本机 Docker 引擎。");
            var pipe = new NamedPipeClientStream(".", Docker.Host[prefix.Length..], PipeDirection.InOut,
                PipeOptions.Asynchronous, TokenImpersonationLevel.Identification);
            try
            {
                await pipe.ConnectAsync(ct).ConfigureAwait(false);
                return pipe;
            }
            catch { pipe.Dispose(); throw; }
        }
    })
    {
        BaseAddress = new Uri("http://localhost/"), Timeout = Timeout.InfiniteTimeSpan,
        MaxResponseContentBufferSize = 1024 * 1024
    };
    private readonly HttpResponseMessage response;
    private readonly Stream stream;
    private readonly string execPath;
    private readonly SemaphoreSlim writes = new(1,1), resizes = new(1,1);
    private int disposed;

    private ContainerTerminal(HttpResponseMessage response, Stream stream, string execPath)
        => (this.response,this.stream,this.execPath) = (response,stream,execPath);

    private static bool ValidId(string value) => Regex.IsMatch(value,@"^[a-f0-9]{64}\z");
    private static void Validate(ContainerRow row, string shell)
    {
        if (!row.Running || !ValidId(row.Id) || shell is not ("/bin/sh" or "/bin/bash"))
            throw new InvalidOperationException("请选择正在运行的本机容器和有效的 Shell。");
    }
    public static void External(ContainerRow row, string shell) => Launch(row,shell,[]);
    public static async Task ExternalAsync(ContainerRow row, string shell, ContainerEnvironment? environment = null)
    {
        Validate(row,shell);
        Launch(row,shell,await ContainerTools.VerifiedVariables(row,environment,CancellationToken.None));
    }
    private static void Launch(ContainerRow row, string shell, string[] variables)
    {
        Validate(row,shell);
        var start = new ProcessStartInfo(Docker.Cli) { UseShellExecute = false };
        foreach (var key in new[] { "DOCKER_CONTEXT", "DOCKER_HOST", "DOCKER_TLS_VERIFY", "DOCKER_CERT_PATH" }) start.Environment.Remove(key);
        foreach (var arg in new[] { "--host", Docker.Host, "exec", "-it" }) start.ArgumentList.Add(arg);
        foreach (var setting in variables)
        {
            start.ArgumentList.Add("--env");
            start.ArgumentList.Add(setting);
        }
        start.ArgumentList.Add(row.Id);
        start.ArgumentList.Add(shell);
        using var launched = Process.Start(start) ?? throw new IOException("无法启动本机终端。");
    }

    private static StringContent Json(object payload) => new(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");
    private static async Task Check(HttpResponseMessage result, CancellationToken ct)
    {
        if (result.IsSuccessStatusCode) return;
        string reason = result.ReasonPhrase ?? "";
        try
        {
            var bytes = new byte[4096];
            var body = await result.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
            int count = await body.ReadAsync(bytes,ct).ConfigureAwait(false);
            using var doc = JsonDocument.Parse(bytes.AsMemory(0,count));
            if (doc.RootElement.TryGetProperty("message",out var error) && error.ValueKind==JsonValueKind.String)
                reason = error.GetString() ?? reason;
        }
        catch (Exception e) when (e is IOException or JsonException or HttpRequestException) { }
        throw new IOException($"Docker 终端请求失败 ({(int)result.StatusCode})  {reason}");
    }
    private static int Size(int value) => Math.Clamp(value,1,4096);
    private static async Task<string> Field(HttpResponseMessage result,string field,CancellationToken ct)
    {
        await Check(result,ct).ConfigureAwait(false);
        using var doc = JsonDocument.Parse(await result.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false));
        return doc.RootElement.GetProperty(field).GetString() ?? "";
    }
    public static async Task<ContainerTerminal> ConnectAsync(ContainerRow row, string shell, int cols, int rows, CancellationToken ct,
        ContainerEnvironment? environment = null)
    {
        Validate(row,shell);
        var variables = await ContainerTools.VerifiedVariables(row,environment,ct);
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromSeconds(15));
        var token = deadline.Token;
        try
        {
            using var version = await Engine.GetAsync("version",token).ConfigureAwait(false);
            var api = await Field(version,"ApiVersion",token).ConfigureAwait(false);
            if (!Regex.IsMatch(api,@"^1\.\d{1,3}\z")) throw new IOException("本机 Docker API 版本无效。");
            int[] size = [Size(rows), Size(cols)];
            using var spec = Json(new
            {
                AttachStdin=true, AttachStdout=true, AttachStderr=true, Tty=true, ConsoleSize=size,
                Cmd=new[] { shell }, Env=new[] { "TERM=xterm-256color" }.Concat(variables).ToArray()
            });
            using var create = await Engine.PostAsync($"v{api}/containers/{row.Id}/exec",spec,token).ConfigureAwait(false);
            var id = await Field(create,"Id",token).ConfigureAwait(false);
            if (!ValidId(id)) throw new IOException("Docker 引擎返回了无效的终端会话 ID。");
            string path = $"v{api}/exec/{id}";
            using var start = new HttpRequestMessage(HttpMethod.Post,path+"/start")
            {
                Content = Json(new { Detach=false, Tty=true, ConsoleSize=size })
            };
            start.Headers.Connection.Add("Upgrade");
            start.Headers.Upgrade.Add(new ProductHeaderValue("tcp"));
            // Allow an in-flight upgrade to complete when a tab closes. A cancelled upgrade
            // can strand a shell on Docker after the request has already reached the daemon.
            token.ThrowIfCancellationRequested();
            using var handshake = new CancellationTokenSource(TimeSpan.FromSeconds(6));
            var channel = await Engine.SendAsync(start,HttpCompletionOption.ResponseHeadersRead,handshake.Token).ConfigureAwait(false);
            ContainerTerminal session;
            try
            {
                if (channel.StatusCode != HttpStatusCode.SwitchingProtocols)
                {
                    await Check(channel,handshake.Token).ConfigureAwait(false);
                    throw new IOException("Docker 引擎未开启交互式终端连接。");
                }
                var stream = await channel.Content.ReadAsStreamAsync(handshake.Token).ConfigureAwait(false);
                if (!stream.CanWrite || !stream.CanRead) throw new IOException("本机 Docker 引擎未提供双向终端。");
                session = new ContainerTerminal(channel,stream,path);
            }
            catch { channel.Dispose(); throw; }
            if (!token.IsCancellationRequested) return session;
            session.Dispose();
            throw new OperationCanceledException(token);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw new TimeoutException("连接容器终端超时，请检查 Docker 引擎。"); }
    }

    // Passing a cancellation token directly to the upgraded HTTP stream aborts the
    // entire pipe before we can signal terminal EOF. Treat cancellation as tab close.
    public async Task<int> ReadAsync(Memory<byte> data, CancellationToken ct)
    {
        using var cancel = ct.Register(Dispose);
        ct.ThrowIfCancellationRequested();
        try
        {
            int count = await stream.ReadAsync(data,CancellationToken.None).ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
            return count;
        }
        catch (Exception e) when (ct.IsCancellationRequested && e is IOException or ObjectDisposedException)
        { throw new OperationCanceledException(ct); }
    }
    public async Task WriteAsync(ReadOnlyMemory<byte> data, CancellationToken ct)
    {
        await writes.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            ObjectDisposedException.ThrowIf(Volatile.Read(ref disposed)!=0,this);
            using var cancel = ct.Register(Dispose);
            ct.ThrowIfCancellationRequested();
            await stream.WriteAsync(data,CancellationToken.None).ConfigureAwait(false);
        }
        finally { writes.Release(); }
    }
    public async Task ResizeAsync(int cols, int rows, CancellationToken ct)
    {
        await resizes.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (Volatile.Read(ref disposed)!=0) return;
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
            deadline.CancelAfter(TimeSpan.FromSeconds(5));
            using var result = await Engine.PostAsync($"{execPath}/resize?h={Size(rows)}&w={Size(cols)}",null,deadline.Token).ConfigureAwait(false);
            await Check(result,deadline.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw new TimeoutException("调整容器终端大小超时。"); }
        finally { resizes.Release(); }
    }
    public void Dispose()
    {
        if (Interlocked.Exchange(ref disposed,1)!=0) return;
        var close = CloseAsync();
        lock (PendingCloses) PendingCloses.Add(close);
        _ = close.ContinueWith(t => { lock (PendingCloses) PendingCloses.Remove(t); },
            CancellationToken.None,TaskContinuationOptions.ExecuteSynchronously,TaskScheduler.Default);
    }
    public static void WaitForPendingCloses()
    {
        Task[] pending;
        lock (PendingCloses) pending = PendingCloses.ToArray();
        try { Task.WaitAll(pending,850); }
        catch (AggregateException) { } // Best effort if Docker is already shutting down.
    }
    private async Task CloseAsync()
    {
        // Closing the transport alone only detaches Docker exec. Interrupt the foreground
        // command and send terminal EOF. Never inject a command or signal the container.
        using var timeout = new CancellationTokenSource(750);
        try
        {
            await writes.WaitAsync(timeout.Token).ConfigureAwait(false);
            try
            {
                await stream.WriteAsync(new byte[] { 3 },timeout.Token).ConfigureAwait(false);
                await Task.Delay(160,timeout.Token).ConfigureAwait(false);
                await stream.WriteAsync(new byte[] { 4, 4 },timeout.Token).ConfigureAwait(false);
                await Task.Delay(80,timeout.Token).ConfigureAwait(false);
            }
            finally { writes.Release(); }
        }
        catch (Exception e) when (e is IOException or ObjectDisposedException or OperationCanceledException or InvalidOperationException) { }
        finally { response.Dispose(); }
    }
}

