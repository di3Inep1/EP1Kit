namespace EP1Kit;

public sealed partial class Storage
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
    private readonly object gate = new();
    private readonly string? pointer;
    public string Root { get; private set; }
    public string LogDirectory => Path.Combine(Root, "logs");
    public string LogFile => Path.Combine(LogDirectory, "activity.log");
    public string ConfigFile => ConfigAt(Root);
    public string SiteRoot => Path.Combine(Root, "sites");
    public string DataRoot => Path.Combine(Root, "data");
    public Options Settings { get; private set; }
    public event Action? Logged;
    // Continue using the same pointer on upgraded installations, including custom workspaces.
    public static string Local
    {
        get
        {
            string parent = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string current = Path.Combine(parent,"EP1Kit"), legacy = Path.Combine(parent,"StackPort");
            return !File.Exists(Path.Combine(current,"workspace.path")) &&
                (File.Exists(Path.Combine(legacy,"workspace.path")) || File.Exists(Path.Combine(legacy,"settings.json"))) ? legacy : current;
        }
    }
    public static string DefaultRoot => File.Exists(ConfigAt(@"D:\StackPort")) ? @"D:\StackPort"
        : Directory.Exists(@"D:\") ? @"D:\EP1Kit" : Path.Combine(Local, "Workspace");
    private static string ConfigAt(string root) => Path.Combine(root, "config", "settings.json");
    private static string Pointer => Path.Combine(Local, "workspace.path");
    public static bool Equal(string a, string b) => StringComparer.OrdinalIgnoreCase.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(a)), Path.TrimEndingDirectorySeparator(Path.GetFullPath(b)));
    public static string Normalize(string input)
    {
        if (string.IsNullOrWhiteSpace(input) || !Path.IsPathFullyQualified(input.Trim()) || !Regex.IsMatch(input.Trim(), @"^[a-zA-Z]:[\\/]"))
            throw new ArgumentException(@"请选择本机磁盘上的独立文件夹，例如 D:\EP1Kit。");
        string path = Path.TrimEndingDirectorySeparator(Path.GetFullPath(input.Trim()));
        if (path.Contains(',') || path.Contains('"') || path.Contains('\n') || path.Contains('\r') || path[2..].Contains(':'))
            throw new ArgumentException("目录名不能包含逗号、引号或额外的冒号，以免影响 Docker 目录挂载。");
        if (Equal(path, Path.GetPathRoot(path)!)) throw new ArgumentException("请在磁盘下创建独立文件夹。");
        if (!Directory.Exists(Path.GetPathRoot(path))) throw new DirectoryNotFoundException("目标磁盘不可用。");
        return path;
    }
    private static Options Read(string file)
    {
        var config = JsonSerializer.Deserialize<Options>(File.ReadAllText(file)) ?? throw new InvalidDataException("配置文件为空。");
        if (config.Installs == null || config.WindowsServices == null || config.DevFolders == null || config.DevChoices == null || !Guid.TryParseExact(config.WorkspaceId, "N", out _)) throw new InvalidDataException("工作目录配置无效。");
        foreach (var i in config.Installs)
        {
            if (!Regex.IsMatch(i.Name, @"^sp-[a-z0-9][a-z0-9-]{0,44}$") || !Guid.TryParseExact(i.Token, "N", out _) || Catalog.ByKey(i.Product) == Catalog.Generic)
                throw new InvalidDataException("实例配置无效，已保留原文件。");
            if (i.Home != null)
            {
                if (!Path.IsPathFullyQualified(i.Home)) throw new InvalidDataException("实例目录需要完整路径。");
                i.Home = Path.TrimEndingDirectorySeparator(Path.GetFullPath(i.Home));
            }
        }
        foreach (var id in config.WindowsServices.Keys.Where(x => x.StartsWith("phpstudy", StringComparison.OrdinalIgnoreCase)).ToArray()) config.WindowsServices.Remove(id);
        if (!StartPages.Contains(config.StartPage)) config.StartPage = "home";
        if (!CloseModes.Contains(config.CloseMode)) config.CloseMode = "ask";
        if (!ShellKinds.Contains(config.ShellKind)) config.ShellKind = "cmd";
        if (config.TerminalFontSize is < Preferences.SmallestTerminalFont or > Preferences.LargestTerminalFont)
            config.TerminalFontSize=Preferences.DefaultTerminalFont;
        config.ShellFolder ??= "";
        config.ToolRoots = (config.ToolRoots ?? []).Where(p => !string.IsNullOrWhiteSpace(p) &&
            Regex.IsMatch(p, @"^[a-zA-Z]:[\\/]")).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (config.Refresh != 0) config.Refresh = Math.Clamp(config.Refresh, 5, 600);
        return config;
    }
    private static void WriteAtomic(string file, string content)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        string temp = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try { File.WriteAllText(temp, content); File.Move(temp, file, true); }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }
    private static void CreateLayout(string root)
    {
        Directory.CreateDirectory(root);
        foreach (string part in new[] { "config", "logs", "data", "sites" })
        {
            var dir = Directory.CreateDirectory(Path.Combine(root, part));
            if (dir.Attributes.HasFlag(FileAttributes.ReparsePoint)) throw new IOException("工作目录中的 " + part + " 不能是链接。");
            using var probe = new FileStream(Path.Combine(dir.FullName, ".write-test-" + Guid.NewGuid().ToString("N")), FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose);
        }
    }
    private static void CheckDestination(string root, string? expectedId = null)
    {
        if (!Directory.Exists(root)) return;
        if (File.Exists(ConfigAt(root)))
        {
            var found = Read(ConfigAt(root));
            if (expectedId != null && found.WorkspaceId != expectedId) throw new IOException("这里已有另一套 EP1Kit 配置，请选择空目录。");
            return;
        }
        foreach (var item in Directory.EnumerateFileSystemEntries(root))
        {
            if (new[] { "EP1Kit.exe", "StackPort.exe" }.Contains(Path.GetFileName(item), StringComparer.OrdinalIgnoreCase) && File.Exists(item)) continue;
            if (Directory.Exists(item) && new[] { "config", "logs", "data", "sites" }.Contains(Path.GetFileName(item)) && !Directory.EnumerateFileSystemEntries(item).Any()) continue;
            throw new IOException("目标文件夹已有其他文件。请选择新的或空的独立文件夹，以免覆盖原数据。");
        }
    }
    public Storage(string? root = null, string? preferenceFile = null, bool recover = false)
    {
        pointer = preferenceFile ?? (root == null || recover ? Pointer : null);
        bool remembered = root == null && pointer != null && File.Exists(pointer);
        Root = Normalize(root ?? (remembered ? File.ReadAllText(pointer!).Trim() : DefaultRoot));
        if (remembered && !File.Exists(ConfigFile)) throw new DirectoryNotFoundException("找不到上次使用的配置文件。\n" + ConfigFile + "\n请确认磁盘已连接，或选择已有工作目录。");
        CheckDestination(Root);
        CreateLayout(Root);
        bool exists = File.Exists(ConfigFile);
        string legacy = Path.Combine(Local, "settings.json");
        bool upgrade = !exists && !remembered && root == null && preferenceFile == null && File.Exists(legacy);
        Settings = exists ? Read(ConfigFile) : upgrade ? Read(legacy) : new Options();
        if (upgrade)
        {
            foreach (var rec in Settings.Installs.Where(i => i.Product == "nginx" && i.Home == null))
            {
                rec.Home = Local; rec.LegacySite = true;
            }
        }
        if (!exists && !remembered && root == null && preferenceFile == null)
            CopyLog(Path.Combine(Local, "activity.log"), LogFile);
        if (!exists || File.ReadAllText(ConfigFile).Contains("\"ScanDocker\"", StringComparison.Ordinal)) Save();
        if (pointer != null && !remembered) WriteAtomic(pointer, Root);
    }
    public void Save()
    {
        lock (gate) WriteAtomic(ConfigFile, JsonSerializer.Serialize(Settings, JsonOptions));
    }
    // Keep each record mutation and its JSON snapshot together. Docker I/O runs outside this lock.
    internal void CheckInstall(InstallRecord item, bool restore)
    {
        lock (gate)
        {
            if (restore && (!item.Archived || !Settings.Installs.Contains(item)))
                throw new InvalidOperationException("未找到有效的归档记录。");
            if (!restore && Settings.Installs.Any(i => i.Name == item.Name))
                throw new InvalidOperationException("实例名已存在或有同名归档，请换一个名称。");
        }
    }
    internal void RegisterPending(InstallRecord item)
    {
        lock (gate)
        {
            CheckInstall(item, false);
            item.Archived = true;
            Settings.Installs.Add(item);
            try { Save(); }
            catch { Settings.Installs.Remove(item); throw; }
        }
    }
    internal void SetArchived(InstallRecord item, bool archived)
    {
        lock (gate)
        {
            item.Archived = archived;
            Save();
        }
    }
    internal void ForgetPending(InstallRecord item)
    {
        lock (gate)
        {
            if (item.Archived && Settings.Installs.Remove(item)) Save();
        }
    }
    private static void CopyLog(string from, string to)
    {
        if (!File.Exists(from)) return;
        if (File.Exists(to)) File.Copy(to, to + "." + Guid.NewGuid().ToString("N") + ".bak", false);
        WriteAtomic(to, File.ReadAllText(from));
    }
    partial void ValidateProjectMove(string target);
    public void ChangeRoot(string target)
    {
        lock (gate)
        {
            string destination = Normalize(target);
            if (Equal(destination, Root)) return;
            if (destination.StartsWith(Root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) ||
               Root.StartsWith(destination + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                throw new IOException("新旧工作目录不能互相包含，请另选同级文件夹。");
            foreach (var item in Settings.Installs)
                if (item.InstanceDirectory is string dir && (Equal(dir, destination) || destination.StartsWith(dir + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)))
                    throw new IOException("不能将实例的数据目录设为工作目录。");
            CheckDestination(destination, Settings.WorkspaceId);
            ValidateProjectMove(destination);
            CreateLayout(destination);
            var config = ConfigAt(destination);
            if (File.Exists(config)) File.Copy(config, config + "." + Guid.NewGuid().ToString("N") + ".bak", false);
            CopyLog(LogFile, Path.Combine(destination, "logs", "activity.log"));
            CopyLog(LogFile + ".1", Path.Combine(destination, "logs", "activity.log.1"));
            var next = JsonSerializer.Deserialize<Options>(JsonSerializer.Serialize(Settings, JsonOptions))!;
            if (Directory.Exists(Path.Combine(Root, "tools")) && !next.ToolRoots.Contains(Root, StringComparer.OrdinalIgnoreCase))
                next.ToolRoots.Add(Root);
            next.ToolRoots.RemoveAll(path => StringComparer.OrdinalIgnoreCase.Equals(path, destination));
            string profiles = Path.Combine(Root, "config", "projects.json");
            string targetProfiles = Path.Combine(destination, "config", "projects.json");
            if (File.Exists(targetProfiles))
                File.Copy(targetProfiles, targetProfiles + "." + Guid.NewGuid().ToString("N") + ".bak", false);
            if (File.Exists(profiles) || File.Exists(targetProfiles))
                WriteAtomic(targetProfiles, File.Exists(profiles) ? File.ReadAllText(profiles) : "[]");
            WriteAtomic(config, JsonSerializer.Serialize(next, JsonOptions));
            if (Read(config).WorkspaceId != Settings.WorkspaceId) throw new IOException("新配置校验失败，继续使用原目录。");
            if (pointer != null) WriteAtomic(pointer, destination);
            Settings.ToolRoots = next.ToolRoots;
            Root = destination;
        }
    }
    public bool CanRelocate(InstallRecord item) => item.Archived && item.Home != null && !Equal(Root, item.Home) && !item.LegacySite;
    public void RelocateArchive(InstallRecord item, Action<string> report)
    {
        if (!Settings.Installs.Contains(item) || !CanRelocate(item)) throw new InvalidOperationException("只能复制尚未迁移的已归档实例。");
        item.PrepareDirectory(true);
        string origin = item.InstanceDirectory!, originalHome = item.Home!;
        string parent = item.Product == "nginx" ? SiteRoot : DataRoot;
        string final = Path.Combine(parent, item.Name);
        if (Directory.Exists(final) || File.Exists(final)) throw new IOException("目标目录已存在。为保护原数据，本次复制已取消。");
        string staged = Path.Combine(parent, ".copy-" + Guid.NewGuid().ToString("N"));
        int count = 0;
        void CopyTree(string source, string dest)
        {
            if (File.GetAttributes(source).HasFlag(FileAttributes.ReparsePoint)) throw new IOException("目录中有链接，已停止复制。");
            Directory.CreateDirectory(dest);
            foreach (var entry in Directory.EnumerateFileSystemEntries(source))
            {
                var attr = File.GetAttributes(entry);
                if (attr.HasFlag(FileAttributes.ReparsePoint)) throw new IOException("数据中存在链接，请手动核对。");
                string file = Path.Combine(dest, Path.GetFileName(entry));
                if (attr.HasFlag(FileAttributes.Directory)) { CopyTree(entry, file); continue; }
                File.Copy(entry, file, false);
                using var a = File.OpenRead(entry); using var b = File.OpenRead(file);
                if (!SHA256.HashData(a).SequenceEqual(SHA256.HashData(b))) throw new IOException("校验失败，继续使用原数据。");
                if (++count % 20 == 0) report($"正在复制并校验 {item.Name}，已完成 {count} 个文件…");
            }
        }
        report("正在复制数据，原文件将保留…");
        CopyTree(origin, staged);
        if (!Equal(Path.GetDirectoryName(staged)!, parent) || !Equal(Path.GetDirectoryName(final)!, parent)) throw new IOException("目标路径校验失败。");
        Directory.Move(staged, final);
        item.Home = Root;
        try { item.PrepareDirectory(true); Save(); }
        catch { item.Home = originalHome; throw; }
    }
}

