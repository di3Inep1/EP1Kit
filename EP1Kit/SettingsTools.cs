namespace EP1Kit;
public partial class MainWindow
{
    private StackPanel DeveloperPreferences()
    {
        var shell = Selector(Storage.ShellKinds, ShellTitles, Opt.ShellKind, key =>
        {
            if (!File.Exists(DevTools.ShellBinary(key))) { DrawPage(); Toast("未找到所选终端，请先安装或改用其他终端。", true); return; }
            SavePref(p => p.ShellKind = key, "新开的开发终端将使用 " + PickTitle(Storage.ShellKinds, ShellTitles, key));
        }, 192);
        void PickFolder()
        {
            var pick = new Microsoft.Win32.OpenFolderDialog { Title = "选择开发终端起始目录", Multiselect = false,
                InitialDirectory = Directory.Exists(Opt.ShellFolder) ? Opt.ShellFolder : store.Root };
            if (pick.ShowDialog(this) != true) return;
            if (!Regex.IsMatch(pick.FolderName, @"^[A-Za-z]:[\\/]")) { Toast("请选择本机目录。", true); return; }
            if (SavePref(p => p.ShellFolder = pick.FolderName)) DrawPage();
        }
        var folderActions = H();
        if (Opt.ShellFolder.Length > 0)
            folderActions.Put(Btn("跟随工作目录", () => { if (SavePref(p => p.ShellFolder = "")) DrawPage(); }, "", "link", 31).MarginOf(0,0,8));
        folderActions.Put(Btn("选择目录", PickFolder, "folder"));
        string start = Opt.ShellFolder.Length == 0 ? store.Root + "  ·  跟随工作目录" : Opt.ShellFolder;
        var pinned = V();
        foreach (var kind in DevTools.Kinds.Where(k => Opt.DevChoices.ContainsKey(k.Key)))
        {
            string file = Opt.DevChoices[kind.Key];
            var label = Cols("154 *", Txt(kind.Title,12.5,Ink,true), Txt(file,12,File.Exists(file) ? Hint : Danger).Tip(file));
            bool node = kind.Key is "node" or "npm";
            pinned.Put(Rule(), Pair(label.MarginOf(0,0,12), Btn("取消固定", () =>
            {
                Ask("取消固定版本", node ? "将同时取消 Node.js 和 npm 的固定版本，重新自动配对。Windows 用户变量保持不变。" :
                    $"新开的终端将自动选择 {kind.Title}。Windows 用户变量保持不变。", "取消固定", () =>
                {
                    if (SavePref(p =>
                    {
                        p.DevChoices.Remove(kind.Key);
                        if (node) { p.DevChoices.Remove("node"); p.DevChoices.Remove("npm"); }
                    })) { Dismiss(); DrawPage(); }
                });
            }, "", "link", 28)).MarginOf(0,3,0,3));
        }
        return V(Section("开发终端",
            SettingRow("默认终端", "新建本机标签时使用，可在每个标签里单独切换。", shell),
            Rule(), SettingRow("起始目录", start, folderActions)),
            Section("工具与版本",
            SettingRow("附加扫描目录", $"已添加 {Opt.DevFolders.Count} 个目录。扫描工具时仅读取文件信息。", Btn("扫描目录", DevFoldersDialog, "folder")), Rule(),
            SettingRow($"终端固定版本  ·  {Opt.DevChoices.Count}", "仅影响新开的终端。未固定时优先匹配 Windows PATH。", Btn("管理版本", () => Navigate("dev"), "swap")), pinned),
            Section("Windows 用户环境", SettingRow("环境变量与恢复", "在开发环境中设置用户默认版本，应用前会确认并加密备份。", Btn("环境备份", BackupDialog, "archive"))));
    }
    private StackPanel BackupPreferences()
    {
        var list = V();
        List<PreferenceBackup> history;
        int skipped;
        try { history = store.PreferenceBackups(out skipped); }
        catch (Exception ex) { return V(HintBar(App.ErrorMessage(ex),true)); }
        if (skipped > 0) list.Put(Txt($"已跳过 {skipped} 个无法读取或不属于当前工作区的备份。", 12, Danger, false, true).MarginOf(0,0,0,11));
        if (history.Count == 0)
            list.Put(Txt("还没有偏好备份。恢复或重置前会自动创建备份。",12,Hint,false,true).MarginOf(0,6));
        foreach (var saved in history)
        {
            var label = Cols("154 165 *", Txt(saved.Reason,12.5,Ink,true), Mono($"{saved.When.ToLocalTime():yyyy-MM-dd HH:mm:ss}",12.5,BodyInk),
                Txt($"{saved.Values.WindowsServices.Count} 个手动服务  ·  {saved.Values.DevChoices.Count} 个固定版本", 12, Hint));
            list.Put(Rule(),Pair(label, Btn("预览恢复", () => PreviewPreferenceChange(saved), "restore", "link", 28)).MarginOf(0,4,0,4));
        }
        void SaveCopy()
        {
            try { store.SavePreferenceBackup("手动备份"); DrawPage(); Toast("已加密备份当前偏好设置"); }
            catch (Exception ex) { ReportError("备份失败", App.ErrorMessage(ex)); }
        }
        var open = Btn("打开目录", () => OpenPath(store.PreferencesDirectory), "folder", "link", 30);
        open.IsEnabled = Directory.Exists(store.PreferencesDirectory);
        return V(Section("偏好设置",
            SettingRow("创建偏好备份", "保存窗口、服务接入、终端和工具偏好。仅当前用户可读取。", Btn("立即备份", SaveCopy, "archive", "primary")),
            Rule(), SettingRow("恢复默认偏好", "保留工作目录、实例、站点、数据库和系统环境。", Btn("恢复默认", () => PreviewPreferenceChange(null), "restore"))),
            Section("Windows 用户环境", SettingRow("用户环境变量备份", "单独恢复 EP1Kit 调整过的用户 PATH 和相关变量。", Btn("环境备份", BackupDialog, "archive"))),
            Section($"偏好备份记录  ·  {history.Count}", Pair(Txt(store.PreferencesDirectory, 12, Hint).Tip(store.PreferencesDirectory), open).MarginOf(0,0,0,3), list));
    }
    private void PreviewPreferenceChange(PreferenceBackup? saved)
    {
        bool reset = saved == null;
        var next = saved?.Values ?? new Preferences();
        var summary = V(HintBar("操作前会自动备份当前偏好。不会改动工作目录、安装记录、服务状态、业务数据或 Windows 用户环境变量。"));
        Grid LineOf(string name, string before, string after, bool title = false)
        {
            return Cols("126 * *", Txt(name, 12.5, title ? Hint : BodyInk, title),
                Txt(before, 12.5, title ? Hint : BodyInk, title).MarginOf(0,0,10).Tip(before),
                Txt(after, 12.5, title || before == after ? Hint : Green, title || before != after).Tip(after)).MarginOf(0,6,0,6);
        }
        string Home(Preferences p) => PickTitle(Storage.StartPages,StartTitles,p.StartPage);
        string CloseAction(Preferences p) => PickTitle(Storage.CloseModes,CloseTitles,p.CloseMode);
        string Shell(Preferences p) => PickTitle(Storage.ShellKinds,ShellTitles,p.ShellKind);
        string Folder(Preferences p) => p.ShellFolder == "" ? "跟随工作目录" : p.ShellFolder;
        string Services(Preferences p) => (p.ScanWindows ? "自动识别" : "仅手动") + $" · 手动 {p.WindowsServices.Count} 个";
        string DockerGroups(Preferences p) => p.FoldServices ? "默认收起" : "默认展开";
        string Dev(Preferences p) => $"{p.DevFolders.Count} 个目录 · {p.DevChoices.Count} 个固定版本";
        summary.Put(LineOf("设置项", "当前", reset ? "默认" : "备份值", true), Rule(),
            LineOf("启动页面", Home(Opt), Home(next)), LineOf("关闭行为", CloseAction(Opt), CloseAction(next)),
            LineOf("自动刷新", RefreshTitle(Opt.Refresh), RefreshTitle(next.Refresh)), LineOf("Windows 服务", Services(Opt), Services(next)),
            LineOf("服务容器", DockerGroups(Opt),DockerGroups(next)), LineOf("默认终端", Shell(Opt),Shell(next)),
            LineOf("终端字号", Opt.TerminalFontSize+" px",next.TerminalFontSize+" px"),
            LineOf("导航栏",Opt.CompactNavigation?"仅图标":"完整",next.CompactNavigation?"仅图标":"完整"),
            LineOf("终端起始目录", Folder(Opt),Folder(next)), LineOf("开发工具", Dev(Opt),Dev(next)));
        var details = V();
        foreach (var (label,p) in new[] { ("当前", (Preferences)Opt), ("恢复后", next) })
        {
            var all = p.WindowsServices.Keys.Concat(p.DevFolders).Concat(p.DevChoices.Select(e => e.Key + "  ·  " + e.Value));
            details.Put(Txt(label, 12, Ink, true).MarginOf(0,9), Txt(string.Join("\n", all.DefaultIfEmpty("无")),12,BodyInk,false,true).MarginOf(0,5));
        }
        summary.Put(new Expander { Header = "查看接入服务、扫描目录和固定版本", Content = details, FontSize = 12, Foreground = B(Hint) }.MarginOf(0,7));
        async void Apply()
        {
            try
            {
                store.ReplacePreferences(saved); Dismiss(); SetTimer(); DrawPage();
                Toast("已备份并" + (reset ? "恢复默认偏好" : "恢复所选偏好"));
                await RefreshServicePrefs();
            }
            catch (Exception ex) { ReportError("无法恢复偏好", App.ErrorMessage(ex)); }
        }
        Pop(reset ? "恢复默认偏好" : $"恢复 {saved!.When.ToLocalTime():yyyy-MM-dd HH:mm:ss} 的偏好", summary,
            [Btn("取消", Dismiss), Btn(reset ? "备份并重置" : "备份并恢复", Apply, "restore", "primary")], 625);
    }
}

