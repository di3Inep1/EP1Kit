namespace EP1Kit;

public record PreferenceBackup(string WorkspaceId, DateTimeOffset When, string Reason, Preferences Values);

public sealed partial class Storage
{
    public string PreferencesDirectory => Path.Combine(Root, "backups", "preferences");
    public static readonly string[] StartPages = ["home", "engine", "dev", "store", "logs", "terminal", "projects"];
    public static readonly string[] CloseModes = ["ask", "minimize", "exit"];
    public static readonly string[] ShellKinds = ["cmd", "powershell", "pwsh"];
    private static void ValidatePrefs(Preferences values)
    {
        if (!StartPages.Contains(values.StartPage) || !CloseModes.Contains(values.CloseMode) || !ShellKinds.Contains(values.ShellKind)
            || values.Refresh is < 0 or > 600 || (values.Refresh > 0 && values.Refresh < 5) || values.ShellFolder == null
            || values.TerminalFontSize is < Preferences.SmallestTerminalFont or > Preferences.LargestTerminalFont
            || values.DevChoices == null || values.DevFolders == null || values.WindowsServices == null
            || values.DevFolders.Any(string.IsNullOrWhiteSpace) || values.DevChoices.Values.Any(string.IsNullOrWhiteSpace)
            || values.WindowsServices.Any(p => p.Key.StartsWith("phpstudy",StringComparison.OrdinalIgnoreCase) || p.Value is < 0 or > 65535)
            || (values.ShellFolder.Length > 0 && !Regex.IsMatch(values.ShellFolder, @"^[A-Za-z]:[\\/]")))
            throw new InvalidDataException("偏好设置格式无效，已保留现有设置。");
    }
    // Serialize only the preference contract, never the installation registry or its credentials.
    private static T PrefCopy<T>(Preferences p) where T: Preferences => JsonSerializer.Deserialize<T>(JsonSerializer.Serialize<Preferences>(p))!;
    public Preferences CurrentPreferences() { lock (gate) return PrefCopy<Preferences>(Settings); }
    public void EditPreferences(Action<Preferences> edit)
    {
        lock (gate)
        {
            var next = CurrentPreferences(); edit(next); StorePreferences(next);
        }
    }
    private void StorePreferences(Preferences values)
    {
        ValidatePrefs(values);
        var next = PrefCopy<Options>(values);
        next.WorkspaceId = Settings.WorkspaceId;
        next.Installs = Settings.Installs;
        next.ToolRoots = Settings.ToolRoots;
        WriteAtomic(ConfigFile, JsonSerializer.Serialize(next, JsonOptions));
        Settings = next;
    }
    private void PreparePrefsDirectory(bool create)
    {
        foreach (var dir in new[] { Path.GetDirectoryName(PreferencesDirectory)!, PreferencesDirectory })
        {
            if (create) Directory.CreateDirectory(dir);
            if (Directory.Exists(dir) && File.GetAttributes(dir).HasFlag(FileAttributes.ReparsePoint))
                throw new IOException("偏好备份目录不能是链接。");
        }
    }
    public string SavePreferenceBackup(string reason)
    {
        lock (gate)
        {
            PreparePrefsDirectory(true);
            var snapshot = new PreferenceBackup(Settings.WorkspaceId, DateTimeOffset.Now, reason, CurrentPreferences());
            var file = Path.Combine(PreferencesDirectory, $"prefs-{DateTime.Now:yyyyMMdd-HHmmss-fff}-{Guid.NewGuid():N}.spbak");
            WriteAtomic(file, Seal(JsonSerializer.Serialize(snapshot)));
            return file;
        }
    }
    public List<PreferenceBackup> PreferenceBackups(out int skipped)
    {
        lock (gate)
        {
            skipped = 0;
            var list = new List<PreferenceBackup>();
            PreparePrefsDirectory(false);
            if (!Directory.Exists(PreferencesDirectory)) return list;
            foreach (var file in Directory.EnumerateFiles(PreferencesDirectory, "prefs-*.spbak").OrderDescending())
            {
                try
                {
                    if (File.GetAttributes(file).HasFlag(FileAttributes.ReparsePoint) || new FileInfo(file).Length > 4_000_000)
                        throw new InvalidDataException();
                    var item = JsonSerializer.Deserialize<PreferenceBackup>(Unseal(File.ReadAllText(file)));
                    if (item == null || item.WorkspaceId != Settings.WorkspaceId) throw new InvalidDataException();
                    ValidatePrefs(item.Values); list.Add(item);
                }
                catch { skipped++; }
            }
            return list.OrderByDescending(s => s.When).ToList();
        }
    }
    public void ReplacePreferences(PreferenceBackup? source)
    {
        lock (gate)
        {
            if (source != null && source.WorkspaceId != Settings.WorkspaceId) throw new InvalidOperationException("备份不属于当前工作区。");
            var values = source?.Values ?? new Preferences();
            ValidatePrefs(values);
            SavePreferenceBackup(source == null ? "重置前自动备份" : "恢复前自动备份");
            StorePreferences(values);
        }
    }
}

