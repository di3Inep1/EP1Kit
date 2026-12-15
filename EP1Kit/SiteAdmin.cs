namespace EP1Kit;
public sealed class SiteAdmin(LocalAdmin app)
{
    public string Root => app.Record.InstanceDirectory ?? throw new IOException("没有找到站点目录。");
    public string Web => Path.Combine(Root, "www");
    public string Conf => Path.Combine(Root, "conf.d");
    public string History => Path.Combine(Root, "history");
    private static void CheckFile(string filename)
    {
        if (!Regex.IsMatch(filename, @"^[a-zA-Z0-9][a-zA-Z0-9_.-]{0,96}\.conf$") || filename.Contains("..")) throw new ArgumentException("文件名需要以 .conf 结尾，只可使用英文字母、数字、下划线、点和连字符。");
    }
    public string FilePath(string name) { CheckFile(name); return Path.Combine(Conf, name); }
    public string[] Files() => Directory.GetFiles(Conf, "*.conf").Select(x => Path.GetFileName(x)).Where(x => x.EndsWith(".conf", StringComparison.Ordinal)).OrderBy(n => n != "default.conf").ThenBy(n => n).ToArray();
    public string[] Backups(string name)
    {
        CheckFile(name);
        var dir = Path.Combine(History, name);
        return Directory.Exists(dir) ? Directory.GetFiles(dir, "*.bak").OrderDescending().ToArray() : [];
    }
    public static string Read(string path)
    {
        var info = new FileInfo(path);
        if (info.Attributes.HasFlag(FileAttributes.ReparsePoint) || info.Length > 2 * 1024 * 1024) throw new IOException("不能编辑链接或超过 2 MB 的配置文件。");
        return File.ReadAllText(path);
    }
    private static void WriteFile(string path, string text)
    {
        string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try { File.WriteAllText(temp, text.Replace("\r\n", "\n"), new UTF8Encoding(false)); File.Move(temp, path, true); }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }
    private void CheckChanged(string name, string? old)
    {
        string path = FilePath(name);
        if (old == null ? File.Exists(path) : !File.Exists(path) || Read(path) != old)
            throw new IOException("文件已在其他地方修改，已取消写入。请保留草稿并刷新后再试。");
    }
    public async Task<string> Validate(string name, string text)
    {
        CheckFile(name);
        if (string.IsNullOrWhiteSpace(text) || text.Length > 2 * 1024 * 1024) throw new ArgumentException("请输入有效配置，最大 2 MB。");
        await app.Verify(false);
        string folder = Path.Combine(Root, ".check-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        var tempFiles = new List<string>();
        try
        {
            foreach (var path in Directory.GetFileSystemEntries(Conf))
            {
                var info = new FileInfo(path);
                if ((info.Attributes & (FileAttributes.ReparsePoint | FileAttributes.Directory)) != 0) throw new IOException("站点目录中的子目录或链接无法安全预检。");
                if (string.Equals(info.Name, name, StringComparison.OrdinalIgnoreCase)) continue;
                string copy = Path.Combine(folder, info.Name);
                File.Copy(path, copy, false); tempFiles.Add(copy);
            }
            string candidate = Path.Combine(folder, name);
            WriteFile(candidate, text); tempFiles.Add(candidate);
            var image = (await Docker.Run(["container", "inspect", "--format", "{{.Image}}", app.Instance.ControlId])).Require().Trim();
            if (!Regex.IsMatch(image, @"^sha256:[a-f0-9]{64}$")) throw new IOException("无法确认实例使用的镜像。");
            var check = await Docker.Run(["run","--rm","--pull","never","--entrypoint","nginx",
                "--mount",$"type=bind,source={folder},target=/etc/nginx/conf.d,readonly",
                "--mount",$"type=bind,source={Web},target=/usr/share/nginx/html,readonly",image,"-t"], 45);
            return check.Require();
        }
        finally
        {
            foreach (var temp in tempFiles) if (File.Exists(temp)) File.Delete(temp);
            if (Directory.Exists(folder) && !Directory.EnumerateFileSystemEntries(folder).Any()) Directory.Delete(folder);
        }
    }
    public async Task Apply(string name, string? previous, string draft, Action<string> report)
    {
        CheckChanged(name, previous);
        report("正在用相同的 Nginx 镜像检查整套站点配置…");
        await Validate(name, draft);
        await app.Verify(app.Instance.Running);
        CheckChanged(name, previous);
        string file = FilePath(name);
        if (previous != null)
        {
            string dir = Path.Combine(History, name); Directory.CreateDirectory(dir);
            File.Copy(file, Path.Combine(dir, DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss-fff") + ".bak"), false);
        }
        report("正在保存配置" + (app.Instance.Running ? "并平滑重载…" : "…"));
        WriteFile(file, draft);
        try { if (app.Instance.Running) await Nginx.Test(app.Instance, true); }
        catch (Exception e)
        {
            if (previous == null) File.Delete(file); else WriteFile(file, previous);
            try { if (app.Instance.Running) await Nginx.Test(app.Instance, true); } catch { }
            throw new IOException("重载没有完成，已还原原文件。\n" + e.Message);
        }
    }
}

