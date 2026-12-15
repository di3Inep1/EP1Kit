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
        Actions.Put(devRefresh, Btn("添加目录", AddDevFolder, "plus").MarginOf(7), devDownloads.MarginOf(7), devLaunch.MarginOf(7));
        devTabs = H();
        devRows = new ContentControl { HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch };
        devSummary = Txt("", 12, Hint);
        var search = Search("搜索工具、版本或路径", s => { devQuery = s; DrawDev(); }, "", 222, box => devSearch = box);
        devHead = DevLine(Txt("开发工具",12,Hint), Txt("安装数",12,Hint), Txt("终端版本",12,Hint).Tip("默认只影响新开的 EP1Kit 终端。可在「管理」中单独设置 Windows 用户默认版本。"),
            Txt("Windows PATH",12,Hint).Tip("按系统和用户 PATH 顺序检测到的版本"), Txt("安装目录",12,Hint), Txt("操作",12,Hint).MarginOf(7));
        var bottom = Pair(devSummary, H(Btn("扫描目录", DevFoldersDialog, "folder", "link", 27),
            Btn("环境备份", BackupDialog, "archive", "link", 27).MarginOf(7))).MarginOf(16,0,10);
        Body.Content = Rows("40 30 * 1 32", InventoryToolbar(devTabs, search), InventoryHeader(devHead), devRows, Rule(), bottom);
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
            if (Current()) { devRefresh.IsEnabled = true; devLaunch.IsEnabled = devDownloads.IsEnabled = devInstalls != null; }
        }
    }
    // Tool, service catalogue and Docker lists share the same edge-to-edge layout.
    private static Grid InventoryToolbar(StackPanel tabs, FrameworkElement filters)
    {
        tabs.VerticalAlignment=VerticalAlignment.Bottom;
        return Pair(tabs, filters.Centered()).MarginOf(6,0,14);
    }
    private static Border InventoryHeader(Grid columns)
    {
        var header=Box(columns.MarginOf(16,0,12),Pale,0,"");
        header.BorderThickness=new Thickness(0,1,0,1); header.BorderBrush=B(Line);
        return header;
    }
    private Border InventoryRow(Grid columns)
    {
        var row=Box(columns.MarginOf(16,0,12),White,0,"");
        row.Height=compact?41:44;
        row.BorderThickness=new Thickness(0,0,0,1);
        row.BorderBrush=B("#EDF0F4");
        row.MouseEnter+=(_,_)=>row.Background=B("#F2F7FA");
        row.MouseLeave+=(_,_)=>row.Background=Brushes.White;
        return row;
    }
    private static ScrollViewer InventoryScroll(StackPanel rows, Grid header, double offset=0)
    {
        var scroll=Scroll(rows);
        header.MarginOf(16,0,12);
        void Align()
        {
            if (scroll.IsLoaded && scroll.ViewportWidth>0)
                header.MarginOf(16,0,12+Math.Max(0,scroll.ActualWidth-scroll.ViewportWidth));
        }
        scroll.ScrollChanged+=(_,_)=>Align();
        scroll.Loaded+=(_,_)=>Align();
        if(offset>0)scroll.ScrollToVerticalOffset(offset);
        return scroll;
    }
    private static Grid DevLine(params UIElement[] items) => Cols("1.40* 62 1* 1.09* 2.12* 103", items);
    private static FrameworkElement DevMark(DevKind kind, int size=26)
    {
        var scale = kind.Key switch { "go" or "npm" or "php" => 1, "composer" or "jdk" => .96, _ => .88 };
        var logo = ProductIcon(kind.Key, Math.Round(size*scale));
        return new Border { Child=logo, Width=size, Height=size }.Left().Centered().Tip(kind.Title);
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
            devTabs.Put(StripTab(label, () => { devFilter = index; DrawDev(); }, index == devFilter));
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
            var name = Cols("36 *", DevMark(kind), Txt(kind.Title,13,Ink,true).MarginOf(0,0,6));
            var count = Mono(matches.Count.ToString(),13,matches.Count>1?Green:Hint).MarginOf(11);
            var picked = Mono(current?.Display ?? "—", 13, current == null ? Muted : Green, true).MarginOf(0, 0, 8);
            if (current != null) picked.Tip("EP1Kit 终端  ·  " + current.FilePath);
            var system = active == null ? Txt("未匹配", 12, Muted).Tip("未在 Windows PATH 中匹配到独立安装的工具。启动器或别名可能仍可使用。") : Mono(active.Display, 13, BodyInk).Tip(active.FilePath);
            var path = Txt(current?.Home ?? "可在线安装或添加目录", 12, current == null ? Muted : BodyInk).MarginOf(0, 0, 12);
            var actions = H();
            if (current == null) actions.Put(Btn("安装", () => ToolPicker(kind), "install", "link", 28), Symbol("folder","添加本机安装目录",AddDevFolder,28).MarginOf(4));
            else
            {
                path.Tip("点击复制  " + current.Home); path.Cursor = Cursors.Hand;
                path.MouseLeftButtonUp += (_, _) => Copy(current.Home);
                actions.Put(Btn("管理", () => DevVersions(kind), "swap", "link", 28).Tip("管理 " + kind.Title + " 版本"),
                    Symbol("folder", "打开安装目录", () => OpenPath(current.Home), 28).MarginOf(4));
            }
            visible++;
            rows.Put(InventoryRow(DevLine(name, count, picked, system.MarginOf(0,0,8), path, actions)));
        }
        devSummary.Text = $"共 {visible} 种工具  ·  已添加 {Opt.DevFolders.Count} 个扫描目录";
        devHead.MarginOf(16,0,12);
        if (visible == 0)
        {
            devRows.Content = Loading(search.Length > 0 ? "没有匹配的工具" : devFilter == 1 ? "尚未发现多版本工具" :
                devFilter == 2 ? "已检测到全部支持的工具" : "没有发现开发工具，可添加本机安装目录。");
            return;
        }
        devRows.Content=InventoryScroll(rows,devHead);
    }
    private void LaunchDev()
    {
        OpenLocal(Opt.ShellKind,DefaultDirectory,DevSelection.ToArray());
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

