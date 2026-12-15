namespace EP1Kit;

// The environment belongs exclusively to the child process. No writes to the
// parent environment, registry, project, tool installations or user profiles.
internal static class LocalProfiles
{
    internal static void Apply(ProcessStartInfo start, List<DevInstall> tools, string? workspace)
    {
        var env = start.Environment;
        foreach (var item in tools)
        {
            if (!DevTools.Allowed(item.FilePath) || !File.Exists(item.FilePath) ||
                item.Kind.Key == "jdk" && !File.Exists(Path.Combine(item.Bin, "java.exe")))
                throw new IOException(item.Kind.Title + " 路径不可用，请重新扫描或选择其他版本。");
            if (item.Kind.HomeKey is string variable) env[variable] = item.Home;
            switch (item.Kind.Key)
            {
                case "jdk": env["JDK_HOME"] = item.Home; break;
                case "maven": env["M2_HOME"] = item.Home; break;
                case "dotnet": env["DOTNET_ROOT_X64"] = item.Home; break;
                case "git": env.Remove("GIT_EXEC_PATH"); break;
                case "python": env.Remove("PYTHONHOME"); break;
                case "php":
                    string ini = Path.Combine(item.Bin, "php.ini");
                    if (File.Exists(ini)) env["PHPRC"] = ini;
                    else env.Remove("PHPRC");
                    if (env.TryGetValue("PHP_INI_SCAN_DIR", out var scan) &&
                        scan?.Contains("phpstudy", StringComparison.OrdinalIgnoreCase) == true) env.Remove("PHP_INI_SCAN_DIR");
                    break;
            }
        }
        if (tools.Count > 0)
        {
            // Keep project-local executables from silently shadowing the selected tools in CMD.
            env["NoDefaultCurrentDirectoryInExePath"] = "1";
            env["ComSpec"] = DevTools.ShellBinary("cmd");
        }

        var node = tools.FirstOrDefault(t => t.Kind.Key == "node");
        var npm = tools.FirstOrDefault(t => t.Kind.Key == "npm");
        var npmBin = npm == null ? null : Path.Combine(npm.Bin, "node_modules", "npm", "bin");
        bool pinNpm = workspace != null && node != null && npmBin != null &&
            File.Exists(Path.Combine(npmBin, "npm-cli.js")) && File.Exists(Path.Combine(npmBin, "npx-cli.js"));
        var bins = Prioritize(pinNpm ? tools.Where(t => t != npm).ToList() : tools,
            !DevTools.Paths.Equals(Path.GetFileName(start.FileName), "cmd.exe"));
        if (pinNpm)
        {
            // The stock npm.cmd / npm.ps1 may delegate to the globally-installed
            // npm instead. Invoke this selection directly without changing prefix.
            bins.Insert(0, NpmLaunchers(workspace!));
            env["EP1KIT_NODE_EXE"] = node!.FilePath;
            env["EP1KIT_NPM_BIN"] = npmBin;
        }
        var python = tools.FirstOrDefault(t => t.Kind.Key == "python");
        if (python != null && Directory.Exists(Path.Combine(python.Bin, "Scripts"))) bins.Add(Path.Combine(python.Bin, "Scripts"));
        var inherited = (env["PATH"] ?? "").Split(';').Where(p => !p.Contains("phpstudy", StringComparison.OrdinalIgnoreCase));
        env["PATH"] = string.Join(';', bins.Concat(inherited).Distinct(DevTools.Paths));
    }

    // A selected bin may also contain commands supplied by a different selected
    // tool. Order bins by these constraints rather than the order of UI choices.
    private static List<string> Prioritize(List<DevInstall> tools, bool powershell)
    {
        // A different installation may provide a command through a script shim
        // even when discovery looks only for the actual executable (e.g. git.exe).
        string[] extensions = powershell ? [".exe", ".cmd", ".bat", ".com", ".ps1"] : [".exe", ".cmd", ".bat", ".com"];
        var commands = tools.ToDictionary(t => t.Kind, t =>
            (t.Kind.Key == "jdk" ? new[] { "java", "javac" } : [Path.GetFileNameWithoutExtension(t.FilePath)])
            .SelectMany(name => extensions.Select(ext => name + ext)).ToArray());
        var dirs = tools.Select(t => t.Bin).Distinct(DevTools.Paths).ToList();
        var blockedBy = dirs.ToDictionary(dir => dir, dir => tools.Where(t =>
            !DevTools.Paths.Equals(t.Bin, dir) && commands[t.Kind].Any(name => File.Exists(Path.Combine(dir, name))))
            .ToList(), DevTools.Paths);
        var ordered = new List<string>();
        while (dirs.Count > 0)
        {
            var ready = dirs.FirstOrDefault(bin => blockedBy[bin].All(t => ordered.Contains(t.Bin, DevTools.Paths)));
            if (ready == null)
            {
                string names = string.Join("、", tools.Where(t => dirs.Contains(t.Bin, DevTools.Paths)).Select(t => t.Kind.Title));
                throw new IOException(names + " 的命令相互覆盖。请选择配套的版本或使用系统环境。");
            }
            ordered.Add(ready);
            dirs.Remove(ready);
        }
        foreach (var item in tools)
            if (!DevTools.Paths.Equals(DevTools.First(item.Kind, ordered), item.FilePath))
                throw new IOException(item.Kind.Title + " 的命令被其他工具覆盖，请重新选择版本。");
        return ordered;
    }

    private static readonly object LauncherLock = new();
    private static string NpmLaunchers(string workspace)
    {
        lock (LauncherLock)
        {
            var root = new DirectoryInfo(Storage.Normalize(workspace));
            if (!root.Exists || !DevTools.Allowed(root.FullName))
                throw new IOException("当前工作目录不适合创建 npm 入口。请选择其他工作目录或使用系统环境。");
            for (var ancestor = root; ancestor != null; ancestor = ancestor.Parent)
                if (ancestor.Attributes.HasFlag(FileAttributes.ReparsePoint))
                    throw new IOException("npm 入口所在的工作目录不能包含链接。");
            var folder = root;
            foreach (string part in new[] { "cache", "terminal-tools", "npm-v1" })
            {
                folder = Directory.CreateDirectory(Path.Combine(folder.FullName, part));
                if (folder.Attributes.HasFlag(FileAttributes.ReparsePoint)) throw new IOException("终端工具缓存目录不能是链接。");
            }
            // Never put an unknown executable or a modified wrapper ahead of the
            // system PATH. FileMode.CreateNew also prevents following an old link.
            var scripts = new[] { "npm", "npx" }.ToDictionary(command => command + ".cmd", command =>
                Encoding.ASCII.GetBytes("@echo off\r\nsetlocal DisableDelayedExpansion\r\n" +
                    "\"%EP1KIT_NODE_EXE%\" \"%EP1KIT_NPM_BIN%\\" + command + "-cli.js\" %*\r\n"), DevTools.Paths);
            foreach (var entry in folder.EnumerateFileSystemInfos())
            {
                if (entry is not FileInfo file || file.Attributes.HasFlag(FileAttributes.ReparsePoint) ||
                    !scripts.Remove(file.Name, out var expected) || file.Length != expected.Length ||
                    !File.ReadAllBytes(file.FullName).SequenceEqual(expected))
                    throw new IOException("npm 入口目录存在未知文件，已保留原文件。请检查 " + folder.FullName);
            }
            foreach (var (file, bytes) in scripts)
            {
                using var output = new FileStream(Path.Combine(folder.FullName, file), FileMode.CreateNew, FileAccess.Write, FileShare.None);
                output.Write(bytes);
            }
            return folder.FullName;
        }
    }
}
