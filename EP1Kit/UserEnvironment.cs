using Microsoft.Win32;
using System.Runtime.InteropServices;
namespace EP1Kit;

public record UserVariable(string? Text, RegistryValueKind Type = RegistryValueKind.String);
public record VariableChange(string Key, UserVariable Before, UserVariable After);
public record EnvironmentPlan(string Title, DateTimeOffset When, List<VariableChange> Changes);
public interface IUserVariables
{
    UserVariable Read(string key);
    void Write(string key, UserVariable value);
    void Broadcast();
}
public sealed class RegistryVariables : IUserVariables
{
    public UserVariable Read(string key)
    {
        using var env = Registry.CurrentUser.OpenSubKey("Environment");
        object? raw = env?.GetValue(key, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
        if (raw == null) return new(null);
        if (raw is not string text || env!.GetValueKind(key) is not (RegistryValueKind.String or RegistryValueKind.ExpandString))
            throw new InvalidDataException("无法安全读取用户变量 " + key + "，已取消。");
        return new(text, env.GetValueKind(key));
    }
    public void Write(string key, UserVariable value)
    {
        using var env = Registry.CurrentUser.CreateSubKey("Environment", true);
        if (value.Text == null) env.DeleteValue(key, false);
        else env.SetValue(key, value.Text, value.Type);
        env.Flush();
    }
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr SendMessageTimeout(IntPtr hWnd, uint msg, UIntPtr wParam, string lParam, uint flags, uint timeout, out UIntPtr result);
    public void Broadcast() => SendMessageTimeout(new IntPtr(0xffff), 0x001A, UIntPtr.Zero, "Environment", 2, 1200, out _);
}

public sealed class UserEnvironment(string workspace, IUserVariables variables)
{
    public string BackupDir => Path.Combine(workspace, "backups", "environment");
    private static readonly HashSet<string> Keys = DevTools.Kinds.Select(k => k.HomeKey).OfType<string>().Append("Path").ToHashSet(StringComparer.OrdinalIgnoreCase);
    public static List<DevInstall> Related(DevInstall item, List<DevInstall> installs, Dictionary<string,string> choices)
    {
        var selected = new Dictionary<string,string>(choices);
        DevTools.Choose(item, installs, selected);
        string? needs = item.Dependency;
        List<DevInstall> result = [item];
        if (needs != null)
        {
            var dep = DevTools.Resolve(installs, selected).FirstOrDefault(i => i.Kind.Key == needs);
            if (dep == null) throw new InvalidOperationException("未检测到依赖 " + DevTools.Kinds.First(k => k.Key == needs).Title + "，请先添加安装目录。");
            result.Add(dep);
        }
        return result;
    }
    public static string[] Conflicts(IEnumerable<DevInstall> items)
    {
        var dirs = DevTools.Split(Environment.GetEnvironmentVariable("Path", EnvironmentVariableTarget.Machine)).ToArray();
        var warnings = new List<string>();
        foreach (var item in items)
        {
            var machine = DevTools.First(item.Kind, dirs);
            if (machine != null && !DevTools.Paths.Equals(machine, item.FilePath))
                warnings.Add(item.Kind.Title + " 可能仍优先使用 " + machine);
        }
        return warnings.ToArray();
    }
    public EnvironmentPlan Plan(List<DevInstall> items)
    {
        VerifyTools(items);
        var dirs = items.Select(i => i.Bin).Distinct(DevTools.Paths).ToList();
        var path = variables.Read("Path");
        var original = path.Text ?? "";
        // Keep registry strings, quotes, unknown variables and unrelated entries byte-for-byte.
        var rest = original.Split(';').Where(entry => !dirs.Contains(Path.TrimEndingDirectorySeparator(entry.Trim().Trim('"')), DevTools.Paths));
        var newPath = string.Join(';', original.Length == 0 ? dirs : dirs.Concat(rest));
        var changes = new List<VariableChange>();
        void Add(string name, UserVariable before, string after)
        {
            if (after.Length > 32766) throw new InvalidDataException(name + " 超过长度限制，已取消。");
            if (before.Text != after) changes.Add(new(name, before, new(after, before.Type)));
        }
        foreach (var item in items)
            if (item.Kind.HomeKey is string key) Add(key, variables.Read(key), item.Home);
        Add("Path", path, newPath);
        return new(string.Join(" + ", items.Select(i => i.Kind.Title + " " + i.Display)), DateTimeOffset.Now, changes);
    }
    public static void VerifyTools(IEnumerable<DevInstall> items)
    {
        foreach (var item in items)
            if (!DevTools.Allowed(item.FilePath) || !File.Exists(item.FilePath) || item.FilePath.Contains('%'))
                throw new IOException(item.Kind.Title + " 路径不可用或包含 %，请检查后重新扫描。");
    }
    private void CheckDir(bool create)
    {
        foreach (var dir in new[] { Path.GetDirectoryName(BackupDir)!, BackupDir })
        {
            if (create) Directory.CreateDirectory(dir);
            if (Directory.Exists(dir) && File.GetAttributes(dir).HasFlag(FileAttributes.ReparsePoint))
                throw new IOException("环境备份目录不能是链接。");
        }
    }
    private static void Validate(EnvironmentPlan plan)
    {
        if (plan.Changes.Count is < 1 or > 4 || plan.Changes.Select(c => c.Key).Distinct(StringComparer.OrdinalIgnoreCase).Count() != plan.Changes.Count)
            throw new InvalidDataException("没有可应用的变更或备份格式错误。");
        foreach (var change in plan.Changes)
        {
            if (!Keys.Contains(change.Key)) throw new InvalidDataException("备份含未知变量。");
            foreach (var value in new[] { change.Before, change.After })
                if (value.Type is not (RegistryValueKind.String or RegistryValueKind.ExpandString) || value.Text is { Length: > 32766 } || value.Text?.Contains('\0') == true)
                    throw new InvalidDataException("备份中的变量无效。");
        }
    }
    public List<(string File, EnvironmentPlan Data)> History(out int skipped)
    {
        skipped = 0;
        CheckDir(false);
        var result = new List<(string, EnvironmentPlan)>();
        if (!Directory.Exists(BackupDir)) return result;
        foreach (string file in Directory.EnumerateFiles(BackupDir, "env-*.spbak").OrderDescending())
        {
            try
            {
                if (File.GetAttributes(file).HasFlag(FileAttributes.ReparsePoint) || new FileInfo(file).Length > 2_000_000)
                    throw new InvalidDataException();
                var data = JsonSerializer.Deserialize<EnvironmentPlan>(Storage.Unseal(File.ReadAllText(file))) ?? throw new InvalidDataException();
                Validate(data); result.Add((file, data));
            }
            catch { skipped++; }
        }
        return result;
    }
    public static EnvironmentPlan Undo(EnvironmentPlan plan) => new("恢复 " + plan.Title.Replace("恢复 ", ""), DateTimeOffset.Now,
        plan.Changes.Select(c => new VariableChange(c.Key, c.After, c.Before)).ToList());
    public bool Matches(EnvironmentPlan plan) => plan.Changes.All(c => variables.Read(c.Key) == c.Before);
    public string Apply(EnvironmentPlan plan)
    {
        Validate(plan);
        const string changed = "用户环境变量已变化，为避免覆盖新设置，本次操作已取消。请重新检查或从最新备份开始恢复。";
        if (!Matches(plan)) throw new InvalidOperationException(changed);
        CheckDir(true);
        string file = Path.Combine(BackupDir, $"env-{DateTime.Now:yyyyMMdd-HHmmss-fff}-{Guid.NewGuid():N}.spbak");
        string temp = file + ".tmp";
        try
        {
            var snapshot = plan with { When = DateTimeOffset.Now };
            var bytes = Encoding.UTF8.GetBytes(Storage.Seal(JsonSerializer.Serialize(snapshot)));
            using (var f = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            { f.Write(bytes); f.Flush(true); }
            File.Move(temp, file);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
        var attempted = new List<VariableChange>();
        try
        {
            if (!Matches(plan)) throw new InvalidOperationException(changed);
            foreach (var c in plan.Changes)
            {
                if (variables.Read(c.Key) != c.Before) throw new InvalidOperationException(changed);
                attempted.Add(c); variables.Write(c.Key, c.After);
                if (variables.Read(c.Key) != c.After) throw new IOException("写入后校验失败。");
            }
        }
        catch (Exception error)
        {
            bool complete = true;
            foreach (var c in attempted.AsEnumerable().Reverse())
            {
                try
                {
                    if (variables.Read(c.Key) == c.After) variables.Write(c.Key, c.Before);
                    if (variables.Read(c.Key) != c.Before) complete = false;
                }
                catch { complete = false; }
            }
            if (!complete) throw new IOException("部分变量未能回滚，请核对用户环境变量。备份位于 " + file);
            throw new IOException("变更未应用。" + error.Message);
        }
        variables.Broadcast();
        return file;
    }
}

