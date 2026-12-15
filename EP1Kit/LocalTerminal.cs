using Microsoft.Win32.SafeHandles;
using System.ComponentModel;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.Principal;

namespace EP1Kit;

// ConPTY speaks UTF-8 + VT on its pipes. Keep that byte stream intact all the way to xterm.js.
internal sealed class LocalTerminal : ITerminalConnection
{
    private const string Kernel = "kernel32.dll";
    private const int ExtendedStartupInfoPresent = 0x80000, CreateUnicodeEnvironment = 0x400;
    private const int PseudoConsoleAttribute = 0x20016;
    private const int StartUseStdHandles = 0x100;
    private static readonly HashSet<Task> PendingCloses = [];
    private readonly CancellationTokenSource stopping = new();
    private readonly SemaphoreSlim writes = new(1, 1), resizes = new(1, 1);
    private readonly NamedPipeServerStream input, output;
    private readonly ExitSignal process;
    private readonly RegisteredWaitHandle exitWatcher;
    private readonly PseudoConsole console;
    private int disposed, closing;

    private LocalTerminal(NamedPipeServerStream input, NamedPipeServerStream output, PseudoConsole console, ExitSignal process)
    {
        this.input = input;
        this.output = output;
        this.console = console;
        this.process = process;
        // Older Windows builds keep the console open even after the shell exits.
        // Close the console to signal EOF, still allowing the renderer to drain the last output.
        lock (PendingCloses)
            exitWatcher = ThreadPool.RegisterWaitForSingleObject(process, (_, _) => CloseConsole(), null, Timeout.Infinite, true);
    }

    // Only the ends passed to ConPTY must be synchronous. The app ends support cancellable
    // overlapped I/O so an idle tab doesn't hold a worker thread or block the UI on shutdown.
    private static NamedPipeServerStream Pipe(PipeDirection direction, out string name) => new(
        name = "ep1kit-pty-" + Guid.NewGuid().ToString("N"), direction, 1, PipeTransmissionMode.Byte,
        PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly, 65536, 65536);

    private static NamedPipeClientStream Attach(NamedPipeServerStream host, string name, PipeDirection direction)
    {
        var client = new NamedPipeClientStream(".", name, direction,
            PipeOptions.CurrentUserOnly, TokenImpersonationLevel.Identification);
        try
        {
            client.Connect(2000);
            host.WaitForConnection();
            return client;
        }
        catch { client.Dispose(); throw; }
    }

    public static Task<LocalTerminal> ConnectAsync(ProcessStartInfo start, int cols, int rows, CancellationToken ct)
        => Task.Run(() => Connect(start, cols, rows, ct), ct);

    private static LocalTerminal Connect(ProcessStartInfo start, int cols, int rows, CancellationToken ct)
    {
        if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 17763))
            throw new PlatformNotSupportedException("内嵌本机终端需要 Windows 10 1809 或更高版本。");
        if (start.UseShellExecute || !Path.IsPathFullyQualified(start.FileName) || !File.Exists(start.FileName))
            throw new FileNotFoundException("未找到本机 Shell，请重新选择。");
        if (!Path.IsPathFullyQualified(start.WorkingDirectory) || !Directory.Exists(start.WorkingDirectory))
            throw new DirectoryNotFoundException("终端起始目录不可用，请重新选择。");

        var input = Pipe(PipeDirection.Out, out var inputName);
        NamedPipeServerStream? output = null;
        PseudoConsole? console = null;
        ExitSignal? process = null;
        try
        {
            output = Pipe(PipeDirection.In, out var outputName);
            using var reader = Attach(input, inputName, PipeDirection.In);
            using var writer = Attach(output, outputName, PipeDirection.Out);
            ct.ThrowIfCancellationRequested();
            Marshal.ThrowExceptionForHR(CreatePseudoConsole(new Size(cols, rows), reader.SafePipeHandle,
                writer.SafePipeHandle, 0, out console));
            ct.ThrowIfCancellationRequested();
            process = StartShell(start, console);
            ct.ThrowIfCancellationRequested();
            return new LocalTerminal(input, output, console, process);
        }
        catch
        {
            input.Dispose();
            output?.Dispose();
            console?.Dispose();
            process?.Dispose();
            throw;
        }
    }

    private static ExitSignal StartShell(ProcessStartInfo start, PseudoConsole console)
    {
        // Do not interpolate paths or tool settings into commands. CreateProcessW takes a
        // Unicode environment block sorted by name and terminated by two null characters.
        var values = start.Environment.Where(x => x.Value != null).OrderBy(x => x.Key, StringComparer.OrdinalIgnoreCase);
        var environment = new StringBuilder();
        foreach (var (name, value) in values)
        {
            if (name.Length == 0 || name.Contains('\0') || name.AsSpan(1).Contains('=') || value!.Contains('\0'))
                throw new ArgumentException("终端环境变量格式无效。");
            environment.Append(name).Append('=').Append(value).Append('\0');
        }
        var command = new StringBuilder().Append('"').Append(start.FileName).Append('"');
        if (start.Arguments.Length != 0) command.Append(' ').Append(start.Arguments);
        foreach (var arg in start.ArgumentList)
        {
            command.Append(' ');
            if (arg.Length > 0 && !arg.Any(c => char.IsWhiteSpace(c) || c == '"')) { command.Append(arg); continue; }
            command.Append('"');
            int slashes = 0;
            foreach (var ch in arg)
            {
                if (ch == '\\') { slashes++; continue; }
                command.Append('\\', ch == '"' ? 2 * slashes + 1 : slashes).Append(ch);
                slashes = 0;
            }
            command.Append('\\', 2 * slashes).Append('"');
        }

        nuint length = 0;
        InitializeProcThreadAttributeList(0, 1, 0, ref length);
        if (length == 0) throw new Win32Exception();
        // Explicit null std handles ask the console host to populate them instead of
        // inheriting redirected handles when EP1Kit itself is launched from a shell.
        var info = new StartupInfoEx { Size = Marshal.SizeOf<StartupInfoEx>(), Flags = StartUseStdHandles,
            Attributes = Marshal.AllocHGlobal(checked((nint)length)) };
        bool initialized = false;
        try
        {
            initialized = InitializeProcThreadAttributeList(info.Attributes, 1, 0, ref length);
            if (!initialized || !UpdateProcThreadAttribute(info.Attributes, 0, PseudoConsoleAttribute,
                console, (nuint)IntPtr.Size, 0, 0)) throw new Win32Exception();
            if (!CreateProcessW(start.FileName, command, 0, 0, false, ExtendedStartupInfoPresent | CreateUnicodeEnvironment,
                environment.Append('\0').ToString(), start.WorkingDirectory, ref info, out var created)) throw new Win32Exception();
            using var thread = new SafeWaitHandle(created.Thread, true);
            return new ExitSignal(created.Process);
        }
        finally
        {
            if (initialized) DeleteProcThreadAttributeList(info.Attributes);
            Marshal.FreeHGlobal(info.Attributes);
        }
    }

    public async Task<int> ReadAsync(Memory<byte> data, CancellationToken ct)
    {
        using var cancel = ct.Register(Dispose);
        ct.ThrowIfCancellationRequested();
        try { return await output.ReadAsync(data, stopping.Token).ConfigureAwait(false); }
        catch (Exception ex) when (ct.IsCancellationRequested && ex is IOException or OperationCanceledException or ObjectDisposedException)
        { throw new OperationCanceledException(ct); }
    }

    public async Task WriteAsync(ReadOnlyMemory<byte> data, CancellationToken ct)
    {
        await writes.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            using var cancel = ct.Register(Dispose);
            ct.ThrowIfCancellationRequested();
            await input.WriteAsync(data, stopping.Token).ConfigureAwait(false);
        }
        finally { writes.Release(); }
    }

    public async Task ResizeAsync(int cols, int rows, CancellationToken ct)
    {
        await resizes.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            await Task.Run(() =>
            {
                if (Volatile.Read(ref closing) == 0)
                    Marshal.ThrowExceptionForHR(ResizePseudoConsole(console, new Size(cols, rows)));
            }, ct).ConfigureAwait(false);
        }
        finally { resizes.Release(); }
    }

    private void CloseConsole()
    {
        lock (PendingCloses)
        {
            if (Interlocked.Exchange(ref closing, 1) != 0) return;
            // On pre-24H2 Windows ClosePseudoConsole can block while the client is exiting.
            var close = Task.Run(() =>
            {
                exitWatcher.Unregister(null);
                console.Dispose();
                using (process) process.WaitOne(800);
            });
            PendingCloses.Add(close);
            _ = close.ContinueWith(t => { lock (PendingCloses) PendingCloses.Remove(t); },
                CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref disposed, 1) != 0) return;
        stopping.Cancel();
        _ = Task.Run(DrainAsync);
        CloseConsole();
    }

    // Closing the read end during a noisy command can strand conhost on Windows 10/11.
    // Continue draining concurrently with ClosePseudoConsole, even after the tab is gone.
    private async Task DrainAsync()
    {
        try
        {
            byte[] discard = new byte[32768];
            while (await output.ReadAsync(discard).ConfigureAwait(false) != 0) { }
        }
        catch (IOException) { }
        finally { output.Dispose(); input.Dispose(); }
    }

    public static void WaitForPendingCloses()
    {
        Task[] pending;
        lock (PendingCloses) pending = PendingCloses.ToArray();
        try { Task.WaitAll(pending, 950); }
        catch (AggregateException) { }
    }

    private sealed class ExitSignal : WaitHandle
    {
        public ExitSignal(nint process) => SafeWaitHandle = new SafeWaitHandle(process, true);
    }

    private sealed class PseudoConsole : SafeHandleZeroOrMinusOneIsInvalid
    {
        public PseudoConsole() : base(true) { }
        protected override bool ReleaseHandle() { ClosePseudoConsole(handle); return true; }
    }

    [StructLayout(LayoutKind.Sequential)]
    private readonly struct Size(int cols, int rows)
    {
        public readonly short X = (short)Math.Clamp(cols, 2, 4096), Y = (short)Math.Clamp(rows, 1, 4096);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct StartupInfoEx
    {
        public int Size;
        public nint Reserved, Desktop, Title;
        public uint X, Y, Width, Height, XCountChars, YCountChars, FillAttribute, Flags;
        public ushort ShowWindow, ReservedSize;
        public nint Reserved2, StdInput, StdOutput, StdError, Attributes;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ProcessInfo
    {
        public nint Process, Thread;
        public uint ProcessId, ThreadId;
    }

    [DllImport(Kernel)]
    private static extern int CreatePseudoConsole(Size size, SafePipeHandle input, SafePipeHandle output, int flags, out PseudoConsole console);
    [DllImport(Kernel)]
    private static extern int ResizePseudoConsole(PseudoConsole console, Size size);
    [DllImport(Kernel)]
    private static extern void ClosePseudoConsole(nint console);
    [DllImport(Kernel, SetLastError = true)]
    private static extern bool InitializeProcThreadAttributeList(nint list, int count, uint flags, ref nuint size);
    [DllImport(Kernel, SetLastError = true)]
    private static extern bool UpdateProcThreadAttribute(nint list, uint flags, nuint attribute, PseudoConsole value,
        nuint size, nint previous, nint returned);
    [DllImport(Kernel)]
    private static extern void DeleteProcThreadAttributeList(nint list);
    [DllImport(Kernel, SetLastError = true, CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern bool CreateProcessW(string application, StringBuilder commandLine, nint processAttributes,
        nint threadAttributes, bool inheritHandles, uint creationFlags, string environment, string directory,
        ref StartupInfoEx startup, out ProcessInfo created);
}
