using System.Windows.Media.Imaging;
namespace EP1Kit;

public partial class MainWindow
{
    private List<DevInstall>? devInstalls;
    private ContentControl? devRows;
    private StackPanel? devTabs;
    private Grid? devHead;
    private TextBlock? devSummary;
    private Button? devRefresh, devLaunch, devDownloads;
    private TextBox? devSearch;
    private string devQuery = "";
    private int devFilter, devRead;
    private DateTime devScanned;
    private UserEnvironment UserEnv => new(store.Root, new RegistryVariables());
    private List<DevInstall> DevSelection => DevTools.Resolve(devInstalls ?? [], Opt.DevChoices);

    private void DevPage()
    {
        devQuery = ""; devFilter = 0;
        devRefresh = Btn("重新扫描", async () => await ScanDev(true), "refresh");
        devLaunch = Btn("打开终端", LaunchDev, "terminal", "primary");
        devDownloads = Btn("下载与更新", () => DownloadCenter(), "install", "soft");
        Actions.Put(devRefresh, Btn("添加目录", AddDevFolder, "plus").MarginOf(9), devDownloads.MarginOf(9), devLaunch.MarginOf(9));
        devTabs = H();
        devRows = new ContentControl { HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch };
        devSummary = Txt("", 12, Hint);
        var toolbar = Pair(devTabs, Search("搜索工具、版本或路径", s => { devQuery = s; DrawDev(); }, "", 199, box => devSearch = box)).MarginOf(18, 0, 19);
        devHead = DevLine(Txt("开发工具", 12, Hint), Txt("终端版本", 12, Hint).Tip("从 EP1Kit 新开的终端使用此版本"),
            Txt("Windows PATH", 12, Hint).Tip("按系统和用户 PATH 顺序检测到的版本"), Txt("安装位置", 12, Hint), Txt("操作", 12, Hint).MarginOf(4));
        var head = Box(devHead, Pale, 0, ""); head.BorderThickness = new Thickness(0,1,0,1); head.BorderBrush = B("#E9EEF3");
        var bottom = Pair(devSummary, H(Btn("扫描目录", DevFoldersDialog, "folder", "link", 30),
            Btn("环境备份", BackupDialog, "archive", "link", 30).MarginOf(7))).MarginOf(20, 0, 12);
        var note = H(Glyph("terminal", 17, Green).MarginOf(0, 0, 8), Txt("切换版本默认只影响 EP1Kit 新开的终端。可在「管理」中单独设置 Windows 用户默认版本。", 12.5, BodyInk));
        Body.Content = Rows("a *", note.MarginOf(1, 0, 0, 16), Box(Rows("58 38 * 1 45", toolbar, head, devRows, Rule(), bottom), White, 12));
        _ = ScanDev(false);
    }
    private async Task ScanDev(bool manual)
    {
        if (page != "dev" || devRefresh == null || devRows == null || devLaunch == null || devDownloads == null) return;
        int ticket = ++devRead, epoch = toolEpoch;
        bool Current() => !closed && page == "dev" && epoch == toolEpoch && ticket == devRead;
        devDownloads.IsEnabled = devRefresh.IsEnabled = devLaunch.IsEnabled = false;
        var folders = Opt.DevFolders.ToArray();
        string[] roots = [store.Root, ..Opt.ToolRoots];
        devInstalls = null;
        devRows.Content = Loading("正在查找已安装的开发工具…");
        try
        {
            var found = await Task.Run(() => DevTools.Scan(folders,roots));
            if (!Current()) return;
            devInstalls = found; devScanned = DateTime.Now;
            DrawDev(); DrawFooter();
            if (manual) Toast($"扫描完成，发现 {DevSelection.Count} 种工具，共 {found.Count} 套安装");
        }
        catch (Exception e)
        {
            if (Current()) devRows.Content = V(HintBar(App.ErrorMessage(e), true)).MarginOf(18, 18, 18);
        }
        finally
        {
            if (Current()) { devRefresh.IsEnabled = true; devLaunch.IsEnabled = devInstalls?.Count > 0; devDownloads.IsEnabled = devInstalls != null; }
        }
    }
    private static Grid DevLine(params UIElement[] items) => Cols("1.45* 1.08* 1.15* 2.05* 107", items).MarginOf(19, 0, 11);
    private static readonly Dictionary<string, BitmapImage> devIcons = new();
    private static FrameworkElement DevMark(DevKind kind)
    {
        if (!devIcons.TryGetValue(kind.Key, out var image))
        {
            image = new BitmapImage(new Uri($"pack://application:,,,/EP1Kit;component/ToolIcons/{kind.Key}.png"));
            image.Freeze();
            devIcons[kind.Key] = image;
        }
        int size = kind.Key switch { "go" or "npm" or "php" => 32, "composer" or "jdk" => 29, "gradle" => 28, _ => 25 };
        var logo = new Image { Source = image, Height = size, Width = size, Stretch = Stretch.Uniform };
        RenderOptions.SetBitmapScalingMode(logo, BitmapScalingMode.HighQuality);
        var mark = Box(logo, "#0D" + kind.Color[1..], 9, "");
        mark.Width = mark.Height = 36;
        return mark.Left().Centered().Tip(kind.Title);
    }
    private void DrawDev()
    {
        if (devInstalls == null || devTabs == null || devRows == null || devSummary == null || devHead == null) return;
        var chosen = DevSelection;
        var kinds = DevTools.Kinds;
        int Count(DevKind k) => devInstalls.Count(t => t.Kind == k);
        int multi = kinds.Count(k => Count(k) > 1);
        devTabs.Children.Clear();
        foreach (var (index, label) in new[] { (0, $"已检测  {chosen.Count}"), (1, $"多版本  {multi}"), (2, $"未检测  {kinds.Length - chosen.Count}") })
            devTabs.Put(Btn(label, () => { devFilter = index; DrawDev(); }, "", index == devFilter ? "soft" : "flat", 32).MarginOf(0, 0, 10));
        var rows = V();
        string search = devQuery.Trim();
        bool Match(string label) => label.Contains(search, StringComparison.OrdinalIgnoreCase);
        int visible = 0;
        foreach (var kind in kinds)
        {
            var matches = devInstalls.Where(i => i.Kind == kind).ToList();
            if (devFilter == 2 ? matches.Count > 0 : matches.Count <= devFilter) continue;
            if (!Match(kind.Title + " " + kind.Key) && !matches.Any(i => Match(i.FilePath + " " + i.Version + " " + i.Vendor))) continue;
            var current = chosen.FirstOrDefault(i => i.Kind == kind);
            var active = matches.FirstOrDefault(i => i.InPath);
            var info = V(Txt(kind.Title, 13.5, Ink, true), Txt(matches.Count == 0 ? "未检测到" : matches.Count == 1 ? "已安装" : $"{matches.Count} 个版本", 11.5, matches.Count > 1 ? Green : Hint).MarginOf(0, 2)).Centered();
            var name = Cols("45 *", DevMark(kind), info);
            var picked = Mono(current?.Display ?? "—", 14, current == null ? Muted : Green, true).MarginOf(0, 0, 5);
            if (current != null) picked.Tip("EP1Kit 终端  ·  " + current.FilePath);
            var system = active == null ? Txt("未匹配", 12, Muted).Tip("未在 Windows PATH 中匹配到独立安装的工具。启动器或别名可能仍可使用。") : Mono(active.Display, 13.5, BodyInk).Tip(active.FilePath);
            var path = Txt(current?.Home ?? "可在线安装或添加目录", 12, current == null ? Muted : BodyInk).MarginOf(0, 0, 12);
            var actions = H();
            if (current == null) actions.Put(Btn("安装", () => ToolPicker(kind), "install", "link", 30), Symbol("folder","添加本机安装目录",AddDevFolder,30).MarginOf(4));
            else
            {
                path.Tip("点击复制  " + current.Home); path.Cursor = Cursors.Hand;
                path.MouseLeftButtonUp += (_, _) => Copy(current.Home);
                actions.Put(Btn("管理", () => DevVersions(kind), "swap", "link", 30).Tip("管理 " + kind.Title + " 版本"),
                    Symbol("folder", "打开安装目录", () => OpenPath(current.Home), 30).MarginOf(4));
            }
            if (visible++ > 0) rows.Put(Rule().MarginOf(19, 0, 16));
            var row = DevLine(name, picked, system, path, actions);
            row.Height = compact ? 49 : 59; row.Background = Brushes.Transparent;
            row.MouseEnter += (_, _) => row.Background = B("#F9FCFC"); row.MouseLeave += (_, _) => row.Background = Brushes.Transparent;
            rows.Put(row);
        }
        devSummary.Text = $"共 {visible} 种工具  ·  已添加 {Opt.DevFolders.Count} 个扫描目录";
        devHead.MarginOf(19, 0, 11);
        if (visible == 0)
        {
            devRows.Content = Loading(search.Length > 0 ? "没有匹配的工具" : devFilter == 1 ? "尚未发现多版本工具" :
                devFilter == 2 ? "已检测到全部支持的工具" : "没有发现开发工具，可添加本机安装目录。");
            return;
        }
        var viewer = Scroll(rows);
        void Align()
        {
            if (devRows.Content == viewer && viewer.ViewportWidth > 0)
                devHead.MarginOf(19, 0, 11 + Math.Max(0, viewer.ActualWidth - viewer.ViewportWidth));
        }
        viewer.ScrollChanged += (_, _) => Align(); viewer.Loaded += (_, _) => Align();
        devRows.Content = viewer;
    }
    private void LaunchDev()
    {
        try
        {
            var selection = DevSelection;
            if (selection.Count == 0) return;
            using var proc = Process.Start(DevTools.Terminal(Opt.ShellFolder == "" ? store.Root : Opt.ShellFolder, selection, Opt.ShellKind));
            if (proc == null) throw new IOException("无法打开终端。");
            Toast("已打开 EP1Kit 终端，Windows 默认设置保持不变");
        }
        catch (Exception ex) { ReportError("终端启动失败", App.ErrorMessage(ex)); }
    }
    private void SaveDevSettings(Dictionary<string,string> choices, List<string> folders)
    {
        store.EditPreferences(p => { p.DevChoices = choices; p.DevFolders = folders; });
    }
    private async void AddDevFolder()
    {
        var picker = new Microsoft.Win32.OpenFolderDialog { Title = "选择工具的安装目录或 bin 目录", Multiselect = false };
        if (picker.ShowDialog(this) != true) return;
        string folder = Path.TrimEndingDirectorySeparator(picker.FolderName);
        if (!DevTools.Allowed(folder) || !Directory.Exists(folder))
        { Toast("请选择独立的本机开发工具目录。", true); return; }
        if (!Opt.DevFolders.Contains(folder, DevTools.Paths))
            SaveDevSettings(Opt.DevChoices, [.. Opt.DevFolders, folder]);
        Dismiss();
        if (page == "settings") { DrawPage(); Toast("已添加扫描目录"); return; }
        devFilter = 0; devSearch?.Clear();
        await ScanDev(false);
        if (page != "dev" || devInstalls == null) return;
        int found = devInstalls.Count(i => DevTools.Paths.Equals(i.Bin, folder) || DevTools.Paths.Equals(Path.GetDirectoryName(i.Bin),folder));
        Toast(found == 0 ? "已加入扫描目录，未找到支持的工具。请选择具体版本的安装目录。" : $"已在该目录检测到 {found} 个安装", found == 0);
    }
    private void DevFoldersDialog()
    {
        var list = V(HintBar("自动检查 PATH、常见安装位置和下列目录。移除扫描目录会保留磁盘上的所有文件。"));
        if (Opt.DevFolders.Count == 0) list.Put(Txt("暂未添加额外目录。", 13, Hint).MarginOf(0, 20));
        foreach (var folder in Opt.DevFolders)
        {
            var remove = Btn("移除", async () =>
            {
                SaveDevSettings(Opt.DevChoices, Opt.DevFolders.Where(f => !DevTools.Paths.Equals(f, folder)).ToList());
                Dismiss(); if (page == "settings") DrawPage(); else await ScanDev(false);
            }, "", "link", 30);
            list.Put(Pair(Txt(folder, 12.5, BodyInk, false, true).MarginOf(0,0,12), remove).MarginOf(0, 12), Rule().MarginOf(0, 9));
        }
        Pop("扫描目录", list, [Btn("关闭", Dismiss), Btn("添加目录", AddDevFolder, "plus", "primary")], 610);
    }
}

