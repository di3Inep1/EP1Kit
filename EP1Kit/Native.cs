using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace EP1Kit;

public record WinEntry(string Id, string Display, int State, int Pid, string Path)
{
    public bool Running => State == 4;
    public string Status => State switch { 1 => "已停止", 2 => "启动中", 3 => "停止中", 4 => "运行中", 5 => "继续中", 6 => "暂停中", 7 => "已暂停", _ => "未知" };
}

public static class Native
{
    [DllImport("shell32.dll", EntryPoint = "IsUserAnAdmin")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool IsAdministrator();
    [StructLayout(LayoutKind.Sequential)]
    private struct ServiceRow
    {
        public IntPtr Name, Display;
        public int Type, State, Controls, WinExit, Code, CheckPoint, WaitHint, Pid, Flags;
    }
    [DllImport("advapi32", EntryPoint = "OpenSCManagerW", SetLastError = true)]
    private static extern IntPtr OpenSCManager(IntPtr host, IntPtr db, int access);
    [DllImport("advapi32", EntryPoint = "EnumServicesStatusExW", SetLastError = true)]
    private static extern bool EnumServicesStatusEx(IntPtr sc, int level, int type, int state, IntPtr data, int size, out int needed, out int count, ref int resume, IntPtr group);
    [DllImport("advapi32")] private static extern bool CloseServiceHandle(IntPtr handle);
    [DllImport("iphlpapi", SetLastError = true)]
    private static extern int GetExtendedTcpTable(IntPtr table, ref int size, bool sort, int family, int tableClass, int reserved);

    public static List<WinEntry> Services()
    {
        var result = new List<WinEntry>();
        var h = OpenSCManager(IntPtr.Zero, IntPtr.Zero, 4);
        if (h == IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error());
        const int size = 256 * 1024;
        IntPtr buf = Marshal.AllocHGlobal(size);
        try
        {
            int resume = 0;
            do
            {
                bool ok = EnumServicesStatusEx(h, 0, 0x30, 3, buf, size, out int need, out int count, ref resume, IntPtr.Zero);
                int err = Marshal.GetLastWin32Error();
                if (!ok && (err != 234 || count == 0)) throw new Win32Exception(err);
                for (int i = 0; i < count; i++)
                {
                    var r = Marshal.PtrToStructure<ServiceRow>(buf + i * Marshal.SizeOf<ServiceRow>());
                    var id = Marshal.PtrToStringUni(r.Name) ?? "";
                    var display = Marshal.PtrToStringUni(r.Display) ?? id;
                    string path = "";
                    if (id.StartsWith("phpstudy", StringComparison.OrdinalIgnoreCase)) continue;
                    if (Catalog.MatchWindows(id) != null)
                        path = ImagePath(id);
                    result.Add(new(id, display, r.State, r.Pid, path));
                }
                if (ok) break;
            } while (resume != 0);
        }
        finally { Marshal.FreeHGlobal(buf); CloseServiceHandle(h); }
        return result;
    }
    public static string ImagePath(string name)
    {
        try
        {
            using var k = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\" + name);
            string cmd = k?.GetValue("ImagePath") as string ?? "";
            return Regex.Match(cmd.TrimStart(), @"^""?(.+?\.exe)(?:""|\s|$)", RegexOptions.IgnoreCase).Groups[1].Value;
        }
        catch { return ""; }
    }
    public static Dictionary<int, int> Ports()
    {
        var map = new Dictionary<int, int>();
        int n = 0;
        GetExtendedTcpTable(IntPtr.Zero, ref n, false, 2, 3, 0);
        if (n < 4) return map;
        IntPtr buf = Marshal.AllocHGlobal(n);
        try
        {
            if (GetExtendedTcpTable(buf, ref n, false, 2, 3, 0) != 0) return map;
            int count = Marshal.ReadInt32(buf);
            for (int i = 0; i < count; i++)
            {
                int offset = 4 + i * 24;
                int port = Marshal.ReadByte(buf, offset + 8) * 256 + Marshal.ReadByte(buf, offset + 9);
                if (Marshal.ReadInt32(buf, offset + 4) is 0 or 16777343)
                    map[port] = Marshal.ReadInt32(buf, offset + 20);
            }
        }
        finally { Marshal.FreeHGlobal(buf); }
        return map;
    }
    private static int ParsePort(string file, bool redis, int fallback)
    {
        try
        {
            bool section = redis;
            foreach (string l in File.ReadLines(file))
            {
                string s = l.Trim();
                if (!redis && s.StartsWith('[')) section = s.Equals("[mysqld]", StringComparison.OrdinalIgnoreCase);
                var m = Regex.Match(s, redis ? @"^port\s+(\d+)\b" : @"^port\s*=\s*(\d+)\b", RegexOptions.IgnoreCase);
                if (section && m.Success && int.TryParse(m.Groups[1].Value, out int n) && n is > 0 and <= 65535) return n;
            }
        }
        catch { }
        return fallback;
    }
    public static List<Instance> Scan(Options opts, List<WinEntry> all)
    {
        var result = new List<Instance>();
        var ports = Ports();
        foreach (var svr in all)
        {
            var package = Catalog.MatchWindows(svr.Id);
            bool hasPort = opts.WindowsServices.TryGetValue(svr.Id, out int port);
            if (!hasPort && (!opts.ScanWindows || package == null)) continue;
            package ??= Catalog.Generic;
            if (!hasPort) port = package.Port;
            string binary = string.IsNullOrEmpty(svr.Path) ? ImagePath(svr.Id) : svr.Path;
            if (binary.Contains(@"\phpstudy", StringComparison.OrdinalIgnoreCase)) continue;
            string? folder = !string.IsNullOrEmpty(binary) ? Path.GetDirectoryName(binary) : null;
            string version = "";
            int web = 0;
            string? cfg = null, log = null;
            if (package.Key == "rabbitmq")
            {
                string baseDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "RabbitMQ Server");
                if (Directory.Exists(baseDir))
                {
                    var candidates = Directory.GetDirectories(baseDir, "rabbitmq_server-*");
                    if (candidates.Length == 1) { folder = candidates[0]; version = Path.GetFileName(folder).Replace("rabbitmq_server-", ""); }
                }
                int target = ports.GetValueOrDefault(port);
                if (target > 0 && target == ports.GetValueOrDefault(15672)) web = 15672;
                string roaming = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "RabbitMQ");
                if (File.Exists(Path.Combine(roaming, "rabbitmq.conf"))) cfg = Path.Combine(roaming, "rabbitmq.conf");
                if (Directory.Exists(Path.Combine(roaming, "log"))) log = Directory.GetFiles(Path.Combine(roaming, "log"), "*.log").OrderByDescending(File.GetLastWriteTimeUtc).FirstOrDefault();
            }
            else if (package != Catalog.Generic && File.Exists(binary))
            {
                try { version = FileVersionInfo.GetVersionInfo(binary).ProductVersion?.Split(' ')[0] ?? ""; } catch { }
                if (folder != null)
                {
                    string config = package.Key == "redis" ? "redis.conf" : "my.ini";
                    var path = new[] { Path.Combine(folder, config), Path.Combine(folder, "..", config) }.FirstOrDefault(File.Exists);
                    if (path != null && package.Key is "mysql" or "mariadb" or "redis")
                    {
                        cfg = Path.GetFullPath(path);
                        if (!hasPort) port = ParsePort(cfg, package.Key == "redis", port);
                    }
                }
            }
            result.Add(new(package, Origin.Windows, svr.Id, svr.Id, version, port, web, svr.Running, svr.Status, svr.Pid, folder, cfg, log, binary));
        }
        return result;
    }
    public static async Task ControlWindows(Instance x, bool start)
    {
        var e = Services().FirstOrDefault(v => v.Id == x.Id) ?? throw new InvalidOperationException("未找到对应的 Windows 服务。");
        if (e.State == (start ? 4 : 1)) return;
        string sc = Path.Combine(Environment.SystemDirectory, "sc.exe");
        bool admin = IsAdministrator();
        var si = new ProcessStartInfo(sc) { UseShellExecute = !admin, CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden };
        if (!admin) si.Verb = "runas";
        si.ArgumentList.Add(start ? "start" : "stop"); si.ArgumentList.Add(x.Id);
        using var p = Process.Start(si) ?? throw new IOException("无法打开服务控制器。");
        await p.WaitForExitAsync();
        if (p.ExitCode != 0 && p.ExitCode != (start ? 1056 : 1062)) throw new Win32Exception(p.ExitCode);
        for (int i = 0; i < 90; i++)
        {
            await Task.Delay(500);
            var status = Services().FirstOrDefault(t => t.Id == x.Id);
            if (status?.State == (start ? 4 : 1)) return;
            if (start && status?.State == 1 && i > 4) throw new InvalidOperationException("服务启动后退出，请检查 Windows 事件日志。");
        }
        throw new TimeoutException("Windows 服务暂未完成状态切换，请稍后刷新。");
    }
}

