using System.Windows;
using System.Runtime.InteropServices;
namespace EP1Kit;
public partial class App : Application
{
    private Mutex? _mutex;
    private const string RestoreSignal = @"Local\EP1Kit-RestoreWindow-v1";
    private EventWaitHandle? _restore;
    private RegisteredWaitHandle? _listener;
    [DllImport("user32")] private static extern bool SetForegroundWindow(IntPtr handle);
    [DllImport("user32")] private static extern bool ShowWindow(IntPtr handle, int command);
    [DllImport("user32")] private static extern bool IsIconic(IntPtr handle);
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        // An embedding host can supply an already configured window and its own workspace.
        if (MainWindow != null) return;
        _mutex = new Mutex(true, @"Local\StackPort-Desktop-v1", out bool created);
        if (!created)
        {
            try
            {
                if (EventWaitHandle.TryOpenExisting(RestoreSignal, out var signal))
                {
                    using (signal) signal.Set();
                    _mutex?.Dispose(); _mutex = null; Shutdown(); return;
                }
            }
            catch (UnauthorizedAccessException) { }
            using var current = Process.GetCurrentProcess();
            foreach (var other in Process.GetProcessesByName(current.ProcessName).Concat(Process.GetProcessesByName("StackPort")))
            {
                using (other)
                {
                    var handle = other.MainWindowHandle;
                    if (other.Id == current.Id || handle == IntPtr.Zero) continue;
                    if (IsIconic(handle)) ShowWindow(handle, 9);
                    SetForegroundWindow(handle); break;
                }
            }
            _mutex?.Dispose(); _mutex = null; Shutdown(); return;
        }
        try
        {
            _restore = new EventWaitHandle(false, EventResetMode.AutoReset, RestoreSignal);
            Storage store;
            try { store = new Storage(); }
            catch (Exception loadError) when (loadError is IOException or UnauthorizedAccessException or InvalidDataException or JsonException or ArgumentException)
            {
                if (MessageBox.Show("工作目录不可用。\n" + loadError.Message + "\n\n要重新选择工作目录吗？原文件将保留。", "EP1Kit", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
                { Shutdown(1); return; }
                var picker = new Microsoft.Win32.OpenFolderDialog { Title = "选择 EP1Kit 工作目录", Multiselect = false };
                if (picker.ShowDialog() != true) { Shutdown(1); return; }
                store = new Storage(picker.FolderName, recover: true);
            }
            var shell = new MainWindow(store);
            DispatcherUnhandledException += (_, a) =>
            {
                a.Handled = true;
                string reason = ErrorMessage(a.Exception);
                store.Write(reason, "错误");
                shell.ReportError("未能完成操作", reason);
            };
            MainWindow = shell;
            shell.Show();
            _listener = ThreadPool.RegisterWaitForSingleObject(_restore, (_, _) =>
            {
                if (!Dispatcher.HasShutdownStarted) Dispatcher.InvokeAsync(shell.RestoreFromTray);
            }, null, Timeout.Infinite, false);
        }
        catch (Exception ex)
        {
            MessageBox.Show("无法打开 EP1Kit。\n" + ex.Message + "\n\n请检查工作目录和 %LOCALAPPDATA%\\EP1Kit 的读写权限。", "EP1Kit", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
        }
    }
    internal static string ErrorMessage(Exception error)
    {
        var root = error.GetBaseException();
        if (root is FileNotFoundException { FileName: string file } && file.Contains("PublicKeyToken=", StringComparison.OrdinalIgnoreCase))
            return "未能加载程序组件 " + file.Split(',')[0] + "。如果刚刚更新过程序，请退出旧窗口，再打开新版 EP1Kit。";
        if (!string.IsNullOrWhiteSpace(root.Message)) return root.Message;
        return $"操作失败（{root.GetType().Name}，0x{root.HResult:X8}）。请重启 EP1Kit 后重试。";
    }
    protected override void OnExit(ExitEventArgs e)
    {
        _listener?.Unregister(null); _restore?.Dispose();
        _mutex?.ReleaseMutex(); _mutex?.Dispose();
        base.OnExit(e);
    }
}

