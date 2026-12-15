namespace EP1Kit;

public record DevKind(string Key, string Title, string Commands, string Color, string? HomeKey = null)
{
    public string[] Files => Commands.Split('|');
}
public record DevInstall(DevKind Kind, string FilePath, string Version, string Vendor, bool InPath, bool Manual, bool Managed = false, string Requirement = "")
{
    public string? Dependency => Kind.Key switch
    {
        "npm" or "yarn" => "node",
        "pnpm" when !(Managed && FilePath.EndsWith(".exe",StringComparison.OrdinalIgnoreCase)) => "node",
        "composer" => "php", "maven" or "gradle" => "jdk", _ => null
    };
    public string Bin => Path.GetDirectoryName(FilePath)!;
    public string Home => Path.GetFileName(Bin).Equals("bin", StringComparison.OrdinalIgnoreCase) &&
        Kind.Key is "jdk" or "go" or "maven" or "gradle" ? Path.GetDirectoryName(Bin)! : Bin;
    public string Display => string.IsNullOrWhiteSpace(Version) ? "版本未知" : Version;
}
public static class DevTools
{
    public static readonly DevKind[] Kinds =
    [
        new("jdk", "Java JDK", "javac.exe", "#C65331", "JAVA_HOME"),
        new("node", "Node.js", "node.exe", "#388443", "NODE_HOME"),
        new("go", "Go", "go.exe", "#0984B1", "GOROOT"),
        new("php", "PHP", "php.exe", "#626AAD", "PHP_HOME"),
        new("npm", "npm", "npm.cmd|npm.exe", "#C13C35"),
        new("composer", "Composer", "composer.bat|composer.cmd|composer.exe", "#976329"),
        new("python", "Python", "python.exe", "#386B9E"),
        new("dotnet", ".NET SDK", "dotnet.exe", "#7050BA", "DOTNET_ROOT"),
        new("pnpm", "pnpm", "pnpm.cmd|pnpm.exe", "#B47517"),
        new("yarn", "Yarn", "yarn.cmd|yarn.exe", "#2678A5"),
        new("maven", "Maven", "mvn.cmd|mvn.bat", "#B54559", "MAVEN_HOME"),
        new("gradle", "Gradle", "gradle.bat", "#24766B", "GRADLE_HOME"),
        new("git", "Git", "git.exe", "#CA512D")
    ];
    public static readonly StringComparer Paths = StringComparer.OrdinalIgnoreCase;
    public static bool Allowed(string path) => !string.IsNullOrWhiteSpace(path) && Path.IsPathFullyQualified(path) &&
        Regex.IsMatch(path, @"^[A-Za-z]:[\\/]") && path.IndexOfAny([';', '"', '\r', '\n', '\0']) < 0 &&
        !Regex.IsMatch(path, @"(?i)[\\/](?:phpstudy(?:[-_ .]*(?:pro|v?\d)[^\\/]*)?|phpstudy[^\\/]*[\\/](?:extensions|php|software)|\.codex|codex-runtimes|WindowsApps)(?:[\\/]|$)");
    public static IEnumerable<string> Split(string? value)
    {
        foreach (var part in (value ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var path = Environment.ExpandEnvironmentVariables(part.Trim('"'));
            if (!Allowed(path)) continue;
            string dir;
            try { dir = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path)); } catch { continue; }
            yield return dir;
        }
    }
    public static string? First(DevKind kind, IEnumerable<string> dirs)
    {
        foreach (var dir in dirs)
            foreach (var exe in kind.Files)
            {
                var full = Path.Combine(dir, exe);
                if (File.Exists(full)) return full;
            }
        return null;
    }
    private static string[] Children(string dir, string pattern = "*")
    {
        try { return Directory.EnumerateDirectories(dir, pattern).Take(160).ToArray(); }
        catch { return []; }
    }
    private static string ReadText(string file, int limit = 1024 * 1024)
    {
        if (!File.Exists(file) || new FileInfo(file).Length > limit) return "";
        return File.ReadAllText(file);
    }
    private static string FileVersion(string path)
    {
        try { return Regex.Match(FileVersionInfo.GetVersionInfo(path).ProductVersion ?? "", @"\d+\.\d+(?:[._]\d+){0,4}").Value; }
        catch { return ""; }
    }
    private static string PackageVersion(string folder)
    {
        string file = ReadText(Path.Combine(folder, "package.json"));
        if (file == "") return "";
        using var json = JsonDocument.Parse(file);
        return json.RootElement.TryGetProperty("version", out var v) ? v.GetString() ?? "" : "";
    }
    private static (string Version, string Vendor) Metadata(DevKind kind, string path)
    {
        string bin = Path.GetDirectoryName(path)!;
        string parent = Path.GetDirectoryName(bin) ?? bin;
        try
        {
            if (kind.Key == "jdk")
            {
                string release = ReadText(Path.Combine(parent, "release"));
                string Get(string key) => Regex.Match(release, "(?m)^" + key + "=\"([^\"]+)\"").Groups[1].Value;
                string java = Get("JAVA_VERSION"), maker = Get("IMPLEMENTOR");
                if (maker == "" && parent.Contains("corretto", StringComparison.OrdinalIgnoreCase)) maker = "Amazon Corretto";
                return (java.Length > 0 ? java : FileVersion(path), maker);
            }
            if (kind.Key == "go")
            {
                string version = Regex.Match(ReadText(Path.Combine(parent, "VERSION")), @"^go(\S+)").Groups[1].Value;
                return (version.Length > 0 ? version : FileVersion(path), "");
            }
            if (kind.Key is "npm" or "yarn" or "pnpm")
            {
                string version = PackageVersion(Path.Combine(bin, "node_modules", kind.Key));
                return (version.Length > 0 ? version : FileVersion(path), "");
            }
            if (kind.Key == "composer")
            {
                string phar = Path.Combine(bin, "composer.phar");
                if (File.Exists(phar) && new FileInfo(phar).Length < 16_000_000)
                {
                    string text = Encoding.Latin1.GetString(File.ReadAllBytes(phar));
                    var version = Regex.Match(text, @"class Composer extends PartialComposer[\s\S]{0,2048}?const VERSION\s*=\s*'([0-9][^']{0,35})'").Groups[1].Value;
                    if (version != "") return (version, "");
                }
            }
            if (kind.Key == "dotnet")
            {
                string sdk = Children(Path.Combine(bin,"sdk")).Select(Path.GetFileName).Where(n => Version.TryParse(n, out _))
                    .OrderByDescending(n => Version.Parse(n!)).FirstOrDefault() ?? "";
                return (sdk, "");
            }
            if (kind.Key is "maven" or "gradle")
            {
                string prefix = kind.Key == "maven" ? "maven-core-" : "gradle-core-";
                var file = Directory.EnumerateFiles(Path.Combine(parent,"lib"), prefix + "*.jar").FirstOrDefault();
                if (file != null) return (Regex.Match(Path.GetFileName(file), @"\d[\d.]*\d").Value, "");
            }
            return (FileVersion(path), "");
        }
        catch { return ("", ""); }
    }

    // Discovery reads metadata only. No third-party executables or scripts are launched.
    public static List<DevInstall> Scan(IEnumerable<string> customFolders, IEnumerable<string>? managedRoots = null)
    {
        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        string roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        string common = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
        string program = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        string[] programRoots = [program, Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86)];
        var path = Split(Environment.GetEnvironmentVariable("Path", EnvironmentVariableTarget.Machine))
            .Concat(Split(Environment.GetEnvironmentVariable("Path", EnvironmentVariableTarget.User))).Distinct(Paths).ToArray();
        var dirs = new HashSet<string>(Paths);
        var manual = new HashSet<string>(Paths);
        void Add(string? root, bool user = false)
        {
            if (root == null || !Allowed(root) || !Directory.Exists(root)) return;
            string baseDir = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
            foreach (string d in new[] { baseDir, Path.Combine(baseDir, "bin"), Path.Combine(baseDir, "cmd") })
            {
                if (!Directory.Exists(d)) continue;
                dirs.Add(d); if (user) manual.Add(d);
            }
        }
        foreach (string p in path.Concat(Split(Environment.GetEnvironmentVariable("Path")))) if (Directory.Exists(p)) dirs.Add(p);
        foreach (var key in Kinds.Select(k => k.HomeKey).OfType<string>().Concat(["NVM_SYMLINK","PNPM_HOME","M2_HOME"]))
            Add(Environment.GetEnvironmentVariable(key));
        foreach (string root in programRoots)
        {
            foreach (string child in new[] { "nodejs", "Go", "PHP", "dotnet", "Git" }) Add(Path.Combine(root, child));
            foreach (string folder in new[] { "Java", "Eclipse Adoptium", "Amazon Corretto", "Zulu", "BellSoft", "Microsoft", "Semeru" })
                foreach (string version in Children(Path.Combine(root, folder))) Add(version);
            foreach (string pattern in new[] { "php*", "Python*", "apache-maven*", "gradle*" })
                foreach (string item in Children(root, pattern)) Add(item);
        }
        foreach (string folder in new[] { Path.Combine(home, ".jdks"), Path.Combine(home, "sdk"), Path.Combine(local, "Python"),
            Path.Combine(local, "Programs", "Python"), Path.Combine(roaming,"nvm"), Path.Combine(local,"nvm"), Path.Combine(home,".nvm"),
            Path.Combine(home,".ai-manager","runtimes","node"), Path.Combine(home,".volta","tools","image","node"), @"C:\php", @"D:\php" })
            foreach (var child in Children(folder)) Add(child);
        foreach (string? root in new[] { Environment.GetEnvironmentVariable("NVM_HOME"), Path.Combine(home,".sdkman","candidates","java"),
            Path.Combine(home,".sdkman","candidates","gradle"), Path.Combine(home,".sdkman","candidates","maven") })
            if (!string.IsNullOrWhiteSpace(root) && Allowed(root))
                foreach (var version in Children(root)) Add(version);
        foreach (var parent in new[] { Path.Combine(home,"scoop","apps"), Path.Combine(common,"scoop","apps") })
            foreach (var folder in Children(parent).Where(f => Regex.IsMatch(Path.GetFileName(f), @"^(?:openjdk|temurin|corretto|nodejs|go(?:\d|$)|php|python|maven|gradle|git|zulu)", RegexOptions.IgnoreCase)))
                foreach (var dir in Children(folder).Where(p => !Paths.Equals(Path.GetFileName(p), "current"))) Add(dir);
        foreach (string root in new[] { roaming, local })
            foreach (var version in Children(Path.Combine(root, "fnm", "node-versions"))) Add(Path.Combine(version,"installation"));
        foreach (string direct in new[] {Path.Combine(common, "ComposerSetup", "bin"), Path.Combine(roaming,"Composer","vendor","bin"),
            Path.Combine(roaming, "npm"), Path.Combine(local, "pnpm"), @"C:\Go", @"D:\Go", @"C:\php", @"D:\php" }) Add(direct);
        foreach (string custom in customFolders) Add(custom,true);
        var owned = new Dictionary<string,(KitTool Info, DateTime Added)>(Paths);
        foreach (string root in (managedRoots ?? []).Where(Allowed).Distinct(Paths))
        {
            var tools = Path.Combine(root,"tools");
            bool Plain(string folder) => Directory.Exists(folder) && !new DirectoryInfo(folder).Attributes.HasFlag(FileAttributes.ReparsePoint);
            if (!Plain(root) || !Plain(tools)) continue;
            foreach (var type in Kinds)
            {
                var parent = Path.Combine(tools,type.Key);
                if (!Plain(parent)) continue;
                foreach (var folder in Children(parent))
                {
                    if (Path.GetFileName(folder).StartsWith('.') || !Allowed(folder)) continue;
                    var info = ToolInstaller.ReadMarker(folder);
                    if (info == null || info.Key != type.Key) continue;
                    var bin = Path.GetDirectoryName(Path.Combine(folder,info.Entry))!;
                    dirs.Add(bin);
                    owned[bin] = (info,Directory.GetCreationTimeUtc(folder));
                }
            }
        }
        var found = new List<DevInstall>();
        foreach (var kind in Kinds)
        {
            string? effective = First(kind, path);
            foreach (string dir in dirs)
            {
                string? exe = First(kind, [dir]);
                if (exe == null) continue;
                if (kind.Key == "jdk" && (!File.Exists(Path.Combine(dir, "java.exe")) || dir.Contains(@"\Oracle\Java\javapath",StringComparison.OrdinalIgnoreCase))) continue;
                if (kind.Key == "python" && dir.EndsWith(@"\Python\bin", StringComparison.OrdinalIgnoreCase)) continue;
                if (kind.Key == "git" && dir.EndsWith(@"\Git\bin", StringComparison.OrdinalIgnoreCase) && File.Exists(Path.Combine(dir, "..", "cmd", "git.exe"))) continue;
                bool managed = owned.TryGetValue(dir, out var origin);
                if (managed && origin.Info.Key != kind.Key && !(origin.Info.Key == "node" && kind.Key == "npm")) continue;
                var (version, vendor) = managed && origin.Info.Key == kind.Key ? (origin.Info.Version, origin.Info.Flavor) : Metadata(kind,exe);
                if (managed && kind.Key=="npm" && origin.Info.Key=="node") vendor = "随 Node.js " + origin.Info.Version + " 安装";
                if (kind.Key == "dotnet" && version == "") continue;
                if (kind.Key is "pnpm" or "yarn" && version == "" && File.Exists(Path.Combine(dir, "corepack.cmd"))) continue;
                bool active = Paths.Equals(exe, effective);
                if (!active && kind.Key == "jdk" && effective != null && effective.Contains(@"\Oracle\Java\javapath", StringComparison.OrdinalIgnoreCase))
                    active = vendor.Contains("Oracle") && FileVersion(effective) == FileVersion(exe);
                found.Add(new(kind,exe,version,vendor,active,manual.Contains(dir),managed,
                    managed && origin.Info.Key==kind.Key ? origin.Info.Requirement : ""));
            }
        }
        // Keep an existing default when an extra version is installed alongside it.
        return found.OrderByDescending(i => i.InPath).ThenBy(i => i.Managed).ThenBy(i => owned.GetValueOrDefault(i.Bin).Added)
            .ThenByDescending(i => Regex.Replace(i.Version, @"\d+", m => m.Value.PadLeft(10, '0')), StringComparer.Ordinal)
            .ThenBy(i => i.Bin).ToList();
    }
    public static DevInstall? Selected(DevKind kind, List<DevInstall> list, Dictionary<string,string> choices)
    {
        var matches = list.Where(i => i.Kind == kind);
        return matches.FirstOrDefault(i => Paths.Equals(i.FilePath, choices.GetValueOrDefault(kind.Key))) ?? matches.FirstOrDefault();
    }
    public static List<DevInstall> Resolve(List<DevInstall> list, Dictionary<string,string> choices)
    {
        var selected = Kinds.Select(k => Selected(k, list, choices)).OfType<DevInstall>().ToList();
        var node = selected.FirstOrDefault(s => s.Kind.Key == "node");
        var npm = selected.FirstOrDefault(s => s.Kind.Key == "npm");
        if (node != null && npm != null && !Paths.Equals(npm.FilePath, choices.GetValueOrDefault("npm")) && list.FirstOrDefault(s => s.Kind.Key == "npm" && Paths.Equals(s.Bin,node.Bin)) is DevInstall paired)
            selected[selected.IndexOf(npm)] = paired;
        return selected;
    }
    public static void Choose(DevInstall item, List<DevInstall> list, Dictionary<string,string> choices, DevInstall? companionChoice = null)
    {
        if (item.Dependency is string dep && item.Requirement.Length>0)
        {
            bool Matches(DevInstall i) => i.Kind.Key==dep && ToolInstaller.Compatible(i.Version,item.Requirement);
            var selected=Resolve(list,choices);
            if (!selected.Any(Matches) || companionChoice!=null && !selected.Contains(companionChoice))
            {
                var companion=(companionChoice!=null && Matches(companionChoice) ? companionChoice : list.FirstOrDefault(Matches)) ?? throw new InvalidOperationException(
                    $"请先安装兼容的 {Kinds.First(k=>k.Key==dep).Title} {item.Requirement}。");
                if (dep=="node")
                {
                    var npm=selected.FirstOrDefault(t=>t.Kind.Key=="npm");
                    if (npm!=null && (File.Exists(Path.Combine(npm.Bin,"node.exe")) || !ToolInstaller.Compatible(companion.Version,npm.Requirement)))
                        choices.Remove("npm");
                }
                choices[dep]=companion.FilePath;
            }
        }
        choices[item.Kind.Key] = item.FilePath;
        if (item.Kind.Key is "node" or "npm")
        {
            string other = item.Kind.Key == "node" ? "npm" : "node";
            if (list.FirstOrDefault(t => t.Kind.Key == other && Paths.Equals(t.Bin, item.Bin)) is DevInstall pair) choices[other] = pair.FilePath;
            else if (other == "npm") choices.Remove("npm");
        }
    }
    public static string ShellBinary(string shell) => shell switch
    {
        "powershell" => Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"),
        "pwsh" => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), @"PowerShell\7\pwsh.exe"),
        "cmd" => Path.Combine(Environment.SystemDirectory, "cmd.exe"),
        _ => throw new ArgumentException("请选择受支持的终端。")
    };
    public static ProcessStartInfo Terminal(string directory, IEnumerable<DevInstall> selected, string shell = "cmd")
    {
        if (!Directory.Exists(directory) || !Regex.IsMatch(directory, @"^[A-Za-z]:[\\/]"))
            throw new DirectoryNotFoundException("终端起始目录不可用，请在「偏好设置 → 开发与终端」中重新选择。");
        string binary = ShellBinary(shell);
        if (!File.Exists(binary)) throw new FileNotFoundException("未找到所选终端，请到偏好设置中切换。");
        var si = new ProcessStartInfo(binary)
        { WorkingDirectory = directory, UseShellExecute = false, CreateNoWindow = false, WindowStyle = ProcessWindowStyle.Normal };
        if (shell == "cmd") { si.ArgumentList.Add("/D"); si.ArgumentList.Add("/K"); }
        else { si.ArgumentList.Add("-NoLogo"); si.ArgumentList.Add("-NoProfile"); si.ArgumentList.Add("-NoExit"); }
        var tools = selected.ToList();
        var bins = new List<string>();
        foreach (var item in tools)
        {
            if (!Allowed(item.FilePath) || !File.Exists(item.FilePath)) throw new IOException(item.Kind.Title + " 路径不可用，请重新扫描。");
            if (item.Kind.HomeKey is string variable) si.Environment[variable] = item.Home;
        }
        // Put independent package managers ahead of any Node.js bundle containing competing commands.
        var pending = tools.Select(t => t.Bin).Distinct(Paths).ToList();
        while (pending.Count > 0)
        {
            var ready = pending.FirstOrDefault(bin => !tools.Any(t => !Paths.Equals(t.Bin,bin) &&
                pending.Contains(t.Bin,Paths) && First(t.Kind,[bin]) != null));
            if (ready == null) throw new IOException("所选版本的命令相互覆盖，请在开发环境中重新选择配套版本。");
            bins.Add(ready); pending.Remove(ready);
        }
        // A shared bin can contain another selected command. Reject inconsistent pairs instead of silently using the wrong version.
        foreach (var t in tools)
            if (!Paths.Equals(First(t.Kind, bins), t.FilePath))
                throw new IOException(t.Kind.Title + " 的命令被另一套工具覆盖。请在开发环境中重新选择配套的版本。");
        var inherited = (si.Environment["PATH"] ?? "").Split(';').Where(p => !p.Contains("phpstudy", StringComparison.OrdinalIgnoreCase));
        si.Environment["PATH"] = string.Join(';', bins.Concat(inherited).Distinct(Paths));
        return si;
    }
}

