using System.Formats.Tar;
using System.IO.Compression;
namespace EP1Kit;

public sealed record KitTool(string Key, string Version, string Flavor, string Sha, string Entry, string Requirement = "");
public static class ToolInstaller
{
    private const long MaxPackage = 1024L * 1024 * 1024, MaxExpanded = 4 * MaxPackage;
    internal const string Marker = ".ep1kit-tool.json";
    public static string Folder(string root, ToolRelease item) => Path.Combine(root, "tools", item.Key, item.Identity);
    public static string Package(string root, ToolRelease item) => Path.Combine(root,"downloads","tools",item.Key,item.File);
    private static string CheckTree(string root, params string[] components)
    {
        var path = Path.GetFullPath(root);
        if (!DevTools.Allowed(path)) throw new IOException("当前工作目录不适合安装工具，请先选择独立的本机目录。");
        foreach (string part in components.Prepend(""))
        {
            if (part != "") path = Path.Combine(path, part);
            if (Directory.CreateDirectory(path).Attributes.HasFlag(FileAttributes.ReparsePoint))
                throw new IOException("工具安装或下载目录不能是文件链接。");
        }
        return path;
    }
    public static string? ReadEntry(string folder, ToolRelease item)
    {
        var marker = ReadMarker(folder);
        return marker != null && marker.Key == item.Key && marker.Version == item.Version
            && marker.Sha.Equals(item.Digest,StringComparison.OrdinalIgnoreCase) ? Path.Combine(folder,marker.Entry) : null;
    }
    internal static KitTool? ReadMarker(string root)
    {
        try
        {
            string file = Path.Combine(root,Marker);
            if (!File.Exists(file) || new FileInfo(file).Length>4096 ||
                File.GetAttributes(root).HasFlag(FileAttributes.ReparsePoint) || File.GetAttributes(file).HasFlag(FileAttributes.ReparsePoint)) return null;
            var info=JsonSerializer.Deserialize<KitTool>(File.ReadAllText(file));
            if (info==null || !DevTools.Kinds.Any(k=>k.Key==info.Key) || info.Flavor==null || info.Flavor.Length>100 ||
                info.Requirement==null || info.Requirement.Length>256 ||
                !Regex.IsMatch(info.Sha,@"^(?:[a-fA-F0-9]{64}|[a-fA-F0-9]{128})\z") ||
                !Regex.IsMatch(info.Version,@"^\d+(?:\.\d+){1,3}$") || !EntryPoints(info.Key).Contains(info.Entry)) return null;
            string exe=Path.Combine(root,info.Entry);
            if (!File.Exists(exe) || File.GetAttributes(exe).HasFlag(FileAttributes.ReparsePoint) ||
                File.GetAttributes(Path.GetDirectoryName(exe)!).HasFlag(FileAttributes.ReparsePoint)) return null;
            return info;
        }
        catch { return null; }
    }
    private static string[] EntryPoints(string key) => key switch
    {
        "jdk" => [@"bin\javac.exe"], "node" => ["node.exe"], "go" => [@"bin\go.exe"], "php" => ["php.exe"],
        "npm" => ["npm.cmd"], "pnpm" => ["pnpm.exe","pnpm.cmd"], "yarn" => ["yarn.cmd"], "composer" => ["composer.bat"],
        "dotnet" => ["dotnet.exe"], "python" => ["python.exe"], "git" => [@"cmd\git.exe"],
        "maven" => [@"bin\mvn.cmd"], "gradle" => [@"bin\gradle.bat"], _ => []
    };
    public static string? PhpRuntimeIssue(ToolRelease item)
    {
        if (item.Key!="php") return null;
        var file=Path.Combine(Environment.SystemDirectory,"vcruntime140.dll");
        var installed=File.Exists(file) ? FileVersionInfo.GetVersionInfo(file) : null;
        var current=installed==null ? new Version(0,0) : new Version(installed.FileMajorPart,installed.FileMinorPart);
        var required=item.File.Contains("-vs18-") ? new Version(14,51) :
            item.File.Contains("-vs17-") ? new Version(14,40) : new Version(14,29);
        if (current>=required) return null;
        string detected=installed==null ? "未检测到" : "本机为 "+current;
        return $"此 PHP 构建需要 Visual C++ x64 运行库 {required} 或更高版本，{detected}。请切换 PHP 版本，或更新微软运行库后刷新。仍可单独下载。";
    }
    public static string? Dependency(ToolRelease item) => item.Key switch
    {
        "composer" => "php", "npm" or "yarn" => "node", "pnpm" when item.Requirement != "" => "node",
        "maven" or "gradle" => "jdk", _ => null
    };
    public static bool Compatible(string version, string range)
    {
        if (range.Length==0) return true;
        var v=ToolCatalog.Numeric(version);
        if (v.Major == 0) return false;
        return range.Split("||",StringSplitOptions.TrimEntries).Any(clause =>
            clause.Split(' ',StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).All(test =>
            {
                var m = Regex.Match(test, @"^(\^|>=|>|<|<=|~|=)?(\d+(?:\.\d+){0,3})$");
                if (!m.Success) return false;
                string value = m.Groups[2].Value;
                var n = ToolCatalog.Numeric(value.Contains('.') ? value : value+".0");
                return m.Groups[1].Value switch
                {
                    "^" => v>=n && v.Major==n.Major, "~" => v>=n && v.Major==n.Major && v.Minor==n.Minor,
                    ">=" => v>=n, ">" => v>n, "<=" => v<=n, "<" => v<n, _ => v==n
                };
            }));
    }

    private static async Task<bool> ValidFile(string path, ToolRelease item, CancellationToken ct)
    {
        if (File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint) || new FileInfo(path).Length > MaxPackage) return false;
        await using var stream = new FileStream(path, FileMode.Open,FileAccess.Read,FileShare.Read,131072,true);
        var hash = item.Digest.Length == 128 ? await SHA512.HashDataAsync(stream,ct) : await SHA256.HashDataAsync(stream,ct);
        return CryptographicOperations.FixedTimeEquals(hash,Convert.FromHexString(item.Digest));
    }
    public static async Task<string> Download(string root, ToolRelease item, Action<string> report, CancellationToken ct)
    {
        ToolCatalog.Validate(item);
        ct.ThrowIfCancellationRequested();
        var cache = CheckTree(root,"downloads","tools",item.Key);
        string file = Package(root,item);
        if (File.Exists(file))
        {
            report("正在校验本地下载包 " + item.File);
            if (await ValidFile(file,item,ct)) return file;
            throw new IOException("缓存中的同名文件未通过校验，已保留原文件。请移走此文件后重试。\n" + file);
        }
        string part = Path.Combine(cache,"."+Guid.NewGuid().ToString("N")+".part");
        try
        {
            report("正在下载 " + item.Title + "…");
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromMinutes(20));
            using var response = await ToolCatalog.Open(item.Url,timeout.Token);
            long? size=response.Content.Headers.ContentLength;
            if (size is > MaxPackage or 0) throw new InvalidDataException("发布包大小异常。");
            await using (var source = await response.Content.ReadAsStreamAsync(timeout.Token))
            await using (var target = new FileStream(part,FileMode.CreateNew,FileAccess.Write,FileShare.None,131072,true))
            {
                byte[] buffer=new byte[131072];
                var clock=Stopwatch.StartNew();
                long total=0;
                int n;
                while ((n = await source.ReadAsync(buffer,timeout.Token))>0)
                {
                    total+=n;
                    if (total>MaxPackage) throw new InvalidDataException("发布包超过大小限制。");
                    await target.WriteAsync(buffer.AsMemory(0,n),timeout.Token);
                    if (clock.ElapsedMilliseconds<180) continue;
                    clock.Restart();
                    string count = size is >0 ? $" / {size.Value/1048576d:F1} MB  ·  {100d*total/size.Value:F0}%" : " MB";
                    report($"正在下载 {item.Title}   {total/1048576d:F1}" + count);
                }
                if (total == 0 || size.HasValue && size.Value!=total) throw new IOException("发布包下载不完整。");
            }
            report($"正在校验 {item.ChecksumName}  ·  {item.File}");
            if (!await ValidFile(part,item,timeout.Token)) throw new InvalidDataException("下载包校验失败，已取消安装。请重新获取版本后重试。");
            ct.ThrowIfCancellationRequested();
            File.Move(part,file);
            return file;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw new TimeoutException("下载超时，请稍后重试。"); }
        finally { if (File.Exists(part)) File.Delete(part); }
    }
    private static string Target(string folder, string relative)
    {
        string name = relative.Replace('\\','/').TrimEnd('/');
        if (name.Length==0 || name.Split('/').Any(p=>p is "" or "." or ".." || p.Contains(':') ||
            p.EndsWith(' ') || p.EndsWith('.') || p.IndexOfAny(Path.GetInvalidFileNameChars())>=0 ||
            Regex.IsMatch(p,@"^(?:nul|con|aux|prn|com[0-9]|lpt[0-9])(?:\.|$)",RegexOptions.IgnoreCase)))
            throw new InvalidDataException("发布包内有不安全的文件路径。");
        string path = Path.GetFullPath(Path.Combine(folder,name));
        if (!path.StartsWith(folder + Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("发布包路径超出安装目录。");
        return path;
    }
    private static void Extract(string stage, ToolRelease item, Stream source, CancellationToken ct)
    {
        long bytes = 0; int entries = 0;
        void Save(string relative, long size, Stream? data)
        {
            ct.ThrowIfCancellationRequested();
            if (++entries > 120000 || size<0 || size>MaxExpanded-bytes) throw new InvalidDataException("发布包内文件过多或过大。");
            var path = Target(stage,relative);
            if (data == null) { Directory.CreateDirectory(path); return; }
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            using var dest=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None);
            var buffer=System.Buffers.ArrayPool<byte>.Shared.Rent(81920);
            try
            {
                int count;
                while ((count=data.Read(buffer,0,buffer.Length))>0)
                {
                    ct.ThrowIfCancellationRequested();
                    if ((bytes+=count)>MaxExpanded || dest.Position+count>size) throw new InvalidDataException("解压数据大小异常。");
                    dest.Write(buffer,0,count);
                }
                if (dest.Length!=size) throw new InvalidDataException("解压文件长度不正确。");
            }
            finally { System.Buffers.ArrayPool<byte>.Shared.Return(buffer); }
        }
        if (item.Key=="composer")
        {
            Save("composer.phar",source.Length,source);
            File.WriteAllText(Path.Combine(stage,"composer.bat"),"@echo off\r\nsetlocal DisableDelayedExpansion\r\nphp \"%~dp0composer.phar\" %*\r\n", Encoding.ASCII);
        }
        else if (item.File.EndsWith(".tgz"))
        {
            using var gzip = new GZipStream(source,CompressionMode.Decompress,true);
            using var tar=new TarReader(gzip);
            TarEntry? entry;
            bool native = item.Key=="pnpm" && item.Requirement=="";
            while ((entry=tar.GetNextEntry())!=null)
            {
                if (entry.EntryType==TarEntryType.Directory) continue;
                if (entry.EntryType is not (TarEntryType.RegularFile or TarEntryType.V7RegularFile) || !entry.Name.StartsWith("package/"))
                    throw new InvalidDataException("不支持软件包内的链接或特殊文件。");
                string relative=entry.Name[8..];
                string name = native && relative=="pnpm.exe" ? "pnpm.exe" : "node_modules/"+item.Key+"/"+relative;
                Save(name,entry.Length,entry.DataStream ?? Stream.Null);
            }
            if (!native)
            {
                string[] wrappers = item.Key switch { "npm" => ["npm","npx"], "yarn" => ["yarn","yarnpkg"], _ => ["pnpm","pnpx"] };
                foreach (var tool in wrappers)
                {
                    string script = item.Key=="npm" ? tool+"-cli.js" : item.Key=="yarn" ? "yarn.js" : tool+".cjs";
                    string file = @"node_modules\"+item.Key+@"\bin\"+script;
                    if (!File.Exists(Path.Combine(stage,file))) throw new InvalidDataException("未找到软件包入口 " + script);
                    File.WriteAllText(Path.Combine(stage,tool+".cmd"),"@echo off\r\nsetlocal DisableDelayedExpansion\r\nnode \"%~dp0"+file+"\" %*\r\n", Encoding.ASCII);
                }
            }
        }
        else
        {
            using var zip=new ZipArchive(source,ZipArchiveMode.Read,true);
            foreach (var entry in zip.Entries)
            {
                if ((entry.ExternalAttributes & (int)FileAttributes.ReparsePoint)!=0 || ((entry.ExternalAttributes >> 16) & 0xF000)==0xA000)
                    throw new InvalidDataException("发布包包含链接，已停止解压。");
                string name=entry.FullName.Replace('\\','/');
                if (item.Key=="python" && !name.StartsWith("tools/",StringComparison.OrdinalIgnoreCase)) continue;
                if (item.Key is "go" or "node" or "jdk" or "maven" or "gradle" or "python")
                {
                    int slash=name.IndexOf('/');
                    if (slash<=0 || name[..slash] is ".." or ".") throw new InvalidDataException("发布包根目录不正确。");
                    name=name[(slash+1)..];
                }
                if (name.Length==0) continue;
                if (name.EndsWith('/')) { Save(name,0,null); continue; }
                using var data = entry.Open();
                Save(name,entry.Length,data);
            }
        }
    }
    // The only tree removed here is the private, uncommitted GUID directory created by this operation.
    private static void ClearStage(string parent,string stage)
    {
        var dir=new DirectoryInfo(stage);
        if (!dir.Exists || !Storage.Equal(dir.Parent!.FullName,parent) || !Regex.IsMatch(dir.Name,@"^\.staging-[0-9a-f]{32}$")) return;
        void Clear(DirectoryInfo d)
        {
            if (d.Attributes.HasFlag(FileAttributes.ReparsePoint)) throw new IOException("临时目录含链接，已停止清理。");
            foreach (var f in d.EnumerateFileSystemInfos())
            {
                if (f.Attributes.HasFlag(FileAttributes.ReparsePoint)) throw new IOException("临时目录含链接，已停止清理。");
                if (f is DirectoryInfo child) Clear(child); else f.Delete();
            }
            d.Delete();
        }
        Clear(dir);
    }
    public static async Task<string> Install(string root, ToolRelease item, Action<string> report, CancellationToken ct)
    {
        ToolCatalog.Validate(item); ct.ThrowIfCancellationRequested();
        if (PhpRuntimeIssue(item) is string issue) throw new IOException(issue);
        string parent=CheckTree(root,"tools",item.Key);
        string dest=Folder(root,item);
        if (Directory.Exists(dest)) return ReadEntry(dest,item) ?? throw new IOException("目标目录已有其他文件，未覆盖。\n"+dest);
        var file=await Download(root,item,report,ct);
        string stage=Path.Combine(parent,".staging-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(stage);
        try
        {
            report("正在解压并检查 " + item.Title + "…");
            using var source = new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.Read);
            var hash = item.Digest.Length == 128 ? await SHA512.HashDataAsync(source,ct) : await SHA256.HashDataAsync(source,ct);
            if (!CryptographicOperations.FixedTimeEquals(hash,Convert.FromHexString(item.Digest))) throw new InvalidDataException("安装前校验失败。");
            source.Position=0;
            await Task.Run(()=>Extract(stage,item,source,ct),ct);
            string? entry = EntryPoints(item.Key).FirstOrDefault(e=>File.Exists(Path.Combine(stage,e)) && new FileInfo(Path.Combine(stage,e)).Length>0);
            if (entry==null || item.Key=="jdk" && !File.Exists(Path.Combine(stage,@"bin\java.exe")) ||
                item.Key=="node" && !File.Exists(Path.Combine(stage,"npm.cmd")))
                throw new InvalidDataException("发布包缺少预期的工具入口，已取消安装。");
            if (item.Key=="php")
            {
                string ini=Path.Combine(stage,"php.ini");
                if (!File.Exists(ini))
                    File.WriteAllText(ini,"[PHP]\r\nextension_dir = \"ext\"\r\nextension=openssl\r\nextension=mbstring\r\nextension=curl\r\nextension=zip\r\n",Encoding.ASCII);
            }
            var metadata=new KitTool(item.Key,item.Version,item.Flavor,item.Digest,entry,item.Requirement);
            File.WriteAllText(Path.Combine(stage,Marker),JsonSerializer.Serialize(metadata));
            ct.ThrowIfCancellationRequested();
            Directory.Move(stage,dest);
            return Path.Combine(dest,entry);
        }
        finally { ClearStage(parent,stage); }
    }
}

