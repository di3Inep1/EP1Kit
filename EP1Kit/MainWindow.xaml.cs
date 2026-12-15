using System.ComponentModel;
using System.Windows.Threading;

namespace EP1Kit;
public partial class MainWindow : Window
{
    private readonly Storage store;
    private Options Opt => store.Settings;
    private readonly DispatcherTimer refreshTimer = new(), toastTimer = new();
    private EngineState engine = EngineState.Checking;
    private List<Instance> services = [];
    private List<WinEntry> windows = [];
    private bool scanning, working, closed;
    private bool Modal => Shade.Visibility == Visibility.Visible || ChoosingClose;
    private DateTime lastScan;
    private string page = "home", filter = "", query = "", shopCategory = "";
    private readonly string[] titles = ["服务管理", "服务商店", "操作日志", "Nginx 配置", "MySQL 数据库", "RabbitMQ 面板", "Docker 管理", "开发环境", "终端", "偏好设置"];
    private readonly string[] pages = ["home", "store", "logs", "nginx", "mysql", "rabbitmq", "engine", "dev", "terminal", "settings"];
    private readonly string[] navIcons = ["grid", "shop", "log", "web", "database", "queue", "engine", "layers", "terminal", "settings"];
    private readonly List<Button> navItems = [];
    private ContentControl? homeTable, homeMetrics;
    private StackPanel? homeTabs;
    private Button? scanButton;
    private TextBlock? totalLabel;
    private Grid? homeLayout, tableHeading;
    private bool compact;
    public MainWindow(Storage data)
    {
        store = data; InitializeComponent();
        Width = Math.Min(Width, SystemParameters.WorkArea.Width - 20); Height = Math.Min(Height, SystemParameters.WorkArea.Height - 20);
        if (SystemParameters.WorkArea.Height < MinHeight + 15) MinHeight = Math.Max(520, SystemParameters.WorkArea.Height - 15);
        Machine.Put(Glyph("desktop", 15, Hint).MarginOf(0, 0, 8), Txt("本机工作区", 12, Hint),
            Txt("/", 12, "#A8B4C2").MarginOf(10, 0, 10), Txt(Environment.MachineName, 12, Hint));
        void WindowCommands()
        {
            FrameCommands.Children.Clear();
            var max = WindowState == WindowState.Maximized;
            foreach (var b in new[]{Symbol("minus","最小化",()=>WindowState=WindowState.Minimized,38),
                Symbol(max?"restore":"max",max?"还原":"最大化",()=>WindowState=max?WindowState.Normal:WindowState.Maximized,38),Symbol("close","关闭窗口",Close,38)})
            { b.Width = 44; b.Focusable = false; FrameCommands.Children.Add(b); }
        }
        StateChanged += (_, _) => { if (WindowState != WindowState.Minimized) restoreState = WindowState; Outer.Margin = WindowState == WindowState.Maximized ? new Thickness(7) : new Thickness(0); WindowCommands(); };
        WindowCommands();
        for (int i = 0; i < pages.Length; i++)
        {
            if (i is 0 or 3 or 6) Nav.Put(Txt(i == 0 ? "工作台" : i == 3 ? "服务工具" : "系统", 11, "#899DB4", true).MarginOf(15, i == 0 ? 0 : 17, 0, 7));
            int index = i;
            var nav = new Button { Height = 36, BorderThickness = new Thickness(0), HorizontalContentAlignment = HorizontalAlignment.Left, Padding = new Thickness(14, 0, 0, 0) }.MarginOf(0, 0, 0, 3);
            nav.Click += (_, _) => Navigate(pages[index]); navItems.Add(nav); Nav.Put(nav);
        }
        SizeChanged += (_, e) =>
        {
            bool small = e.NewSize.Height < 735;
            if (small == compact) return;
            compact = small;
            foreach (var nav in navItems) nav.Height = compact ? 27 : 36;
            foreach (var group in Nav.Children.OfType<TextBlock>())
                group.MarginOf(15, group.Text == "工作台" ? 0 : compact ? 9 : 17, 0, compact ? 5 : 7);
            if (page == "home") { SizeHome(); UpdateTable(); }
            if (page == "engine" && dockerTab is "containers" or "images" && engine.Ready) DrawDockerRows();
            if (page == "dev") DrawDev();
        };
        toastTimer.Interval = TimeSpan.FromSeconds(3);
        toastTimer.Tick += (_, _) => { toastTimer.Stop(); Notice.Visibility = Visibility.Collapsed; };
        refreshTimer.Tick += async (_, _) => { if (!working && !Modal && !scanning && (page is "home" or "engine" or "store")) await RefreshAll(); };
        PreviewKeyDown += async (_, e) =>
        {
            if (ChoosingClose)
            {
                if (e.Key == Key.Escape) { HideClosePrompt(); e.Handled = true; }
                return;
            }
            if (e.Key == Key.Escape && Modal && !working) { Dismiss(); e.Handled = true; }
            if (OnTerminalPage && !Modal && !working && TerminalShortcut(e)) { e.Handled=true; return; }
            if (e.Key == Key.F5 && !working && !Modal && !OnTerminalPage) { if (page == "dev") await ScanDev(true); else if (IsToolPage) await ReloadTool(); else await RefreshAll(true); e.Handled = true; }
        };
        Closing += OnCloseRequested;
        Closed += (_, _) => { closed = true; DisposeTerminals(); EndToolLookup(); tray?.Dispose(); refreshTimer.Stop(); toastTimer.Stop(); };
        Navigate(Storage.StartPages.Contains(Opt.StartPage) ? Opt.StartPage : "home");
        Loaded += async (_, _) => { await RefreshAll(); SetTimer(); };
    }
    private void SetTimer()
    {
        refreshTimer.Stop();
        if (Opt.Refresh > 0) { refreshTimer.Interval = TimeSpan.FromSeconds(Math.Clamp(Opt.Refresh, 5, 600)); refreshTimer.Start(); }
        DrawFooter();
    }
    private void Navigate(string target)
    {
        if (working || !ConfirmLeave()) return;
        if (target == "engine" && page != target)
        {
            dockerTab = "containers";
            dockerFilter = ""; dockerState = 0; showManaged = !Opt.FoldServices; searchExpansion = null;
        }
        if (target == "settings" && page != target) settingsTab = "general";
        page = target; filter = ""; query = ""; shopCategory = "";
        for (int i = 0; i < pages.Length; i++)
        {
            bool active = pages[i] == target;
            string fg = active ? "#73ECD1" : "#C4D1DF";
            navItems[i].Background = B(active ? "#194448" : "Transparent");
            navItems[i].Content = H(Glyph(navIcons[i], 18, fg).MarginOf(0, 0, 13), Txt(titles[i], 13.5, fg, active));
        }
        DrawPage();
    }
    private void DrawPage()
    {
        toolEpoch++; dirtyConfig = false;
        PageTitle.Text = titles[Array.IndexOf(pages, page)];
        Actions.Children.Clear();
        TerminalDeck.Visibility = OnTerminalPage ? Visibility.Visible : Visibility.Collapsed;
        switch (page)
        {
            case "home": Home(); break;
            case "store": Shop(); break;
            case "logs": LogPage(); break;
            case "nginx": case "mysql": case "rabbitmq": ToolPage(); break;
            case "engine": DockerPage(); break;
            case "dev": DevPage(); break;
            case "terminal": Body.Content=null; ShowTerminalDeck(); break;
            case "settings": SettingsPage(); break;
        }
        DrawSide(); DrawFooter();
    }
    private void DrawSide()
    {
        SideFooter.Children.Clear();
        string color = engine.Ready ? "#55E3B7" : "#EFC07C";
        var card = new Button { Background = B("#1C3044"), BorderBrush = B("#2C4255"), Height = 79, Padding = new Thickness(13, 10, 11, 10), HorizontalContentAlignment = HorizontalAlignment.Stretch };
        card.Content = V(Pair(H(Glyph("engine", 16, "#B6C9DD").MarginOf(0, 0, 7), Txt("Docker 引擎", 13, "#E0EAF2", true)), Glyph("right", 14, "#869CB3")),
            H(Dot(color, 6).MarginOf(1, 0, 7), Txt(engine.Ready ? "就绪  ·  " + engine.Version : engine.Message, 11, color)).MarginOf(0, 10, 0, 0));
        card.Click += (_, _) => { dockerTab = "containers"; Navigate("engine"); };
        var rootLink = Btn("", () => OpenPath(store.Root), "", "flat", 38);
        rootLink.Width = double.NaN;
        rootLink.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        rootLink.Padding = new Thickness(10, 0, 10, 0);
        rootLink.Content = Cols("24 *", Glyph("folder", 16, "#A6BED4").Left(), Txt(store.Root, 12, "#B9CCDD"));
        rootLink.Tip("打开工作目录  " + store.Root);
        var version = typeof(App).Assembly.GetName().Version!.ToString(3);
        SideFooter.Put(rootLink.MarginOf(0, 0, 0, 9), card, Pair(Txt("EP1Kit", 11, "#8398AE"), Txt("v" + version, 11, "#8398AE")).MarginOf(6, 16, 6, 0));
    }
    private void DrawFooter()
    {
        Footer.Children.Clear();
        if (OnTerminalPage)
        {
            Footer.Put(Pair(H(Glyph("terminal",15,Hint).MarginOf(0,0,7),
                Txt($"{terminalTabs.Count(t=>t.State=="已连接")} 个会话已连接",12,Hint)),
                Txt("Ctrl+Tab 切换   ·   Ctrl+Shift+C / V 复制粘贴   ·   Ctrl+C 中断",12,Hint)));
            return;
        }
        var scanTime = page == "dev" ? devScanned : lastScan;
        var left = H(Glyph("clock", 14, Muted).MarginOf(0, 0, 6), Txt(scanTime == default ? "正在扫描本机…" : $"上次刷新  {scanTime:HH:mm:ss}", 12, Hint));
        var right = Txt(page == "settings" ? "偏好设置修改后自动保存" : page == "dev" ? "仅检测 Windows 本机工具  ·  F5 重新扫描" : IsToolPage ? "仅限 EP1Kit 本机实例  ·  F5 刷新" : page == "logs" ? "最近 300 条操作" : Opt.Refresh == 0 ? "自动刷新已关闭" : $"每 {Opt.Refresh} 秒自动刷新", 12, Hint);
        Footer.Put(Pair(left, right));
    }
    public async Task RefreshAll(bool manual = false)
    {
        if (scanning || closed) return;
        scanning = true;
        if (scanButton != null) scanButton.IsEnabled = false;
        try
        {
            var options = JsonSerializer.Deserialize<Options>(JsonSerializer.Serialize(Opt))!;
            var snapshots = await Task.Run(async () =>
            {
                var statusTask = Docker.Status();
                var win = Native.Services();
                var list = Native.Scan(options, win);
                var state = await statusTask;
                if (state.Ready)
                {
                    try { list.AddRange(await Docker.Scan(options)); }
                    catch (Exception ex)
                    {
                        if (engine.Ready) store.Write("读取容器失败  " + ex.Message, "错误");
                        state = new(false, "", "读取失败");
                    }
                }
                if (!state.Ready) foreach (var rec in options.Installs.Where(i => i.Active))
                        list.Add(new(Catalog.ByKey(rec.Product), Origin.Docker, rec.Name, rec.Name, rec.Tag, rec.Port, rec.ConsolePort, false, "引擎离线", Owned: true));
                return (win, list, state);
            });
            if (closed) return;
            bool changed = engine != snapshots.state;
            engine = snapshots.state; windows = snapshots.win;
            var order = new[] { "mysql", "redis", "rabbitmq", "nginx", "postgres", "mongo", "mariadb", "memcached", "service" };
            services = snapshots.list.OrderBy(x => Array.IndexOf(order, x.Package.Key)).ThenBy(x => x.Origin).ThenBy(x => x.Name).ToList();
            lastScan = DateTime.Now;
            DrawSide(); DrawFooter();
            if (page == "home") UpdateHome();
            else if (page == "settings" && !Modal && settingsTab == "services") DrawPage();
            else if (page == "engine" && !Modal)
            {
                if (changed || (manual && dockerTab == "runtime")) DrawPage();
                else if (engine.Ready && dockerTab is "containers" or "images") await LoadDocker();
            }
            else if (!Modal && page == "store") DrawPage();
            if (manual && page != "engine") Toast($"已刷新，发现 {services.Count} 个服务");
        }
        catch (Exception ex)
        {
            store.Write("刷新失败  " + ex.Message, "错误"); Toast("刷新失败，" + ex.Message, true);
        }
        finally { scanning = false; if (scanButton != null) scanButton.IsEnabled = true; }
    }
    private void Home()
    {
        scanButton = Btn("刷新", async () => await RefreshAll(true), "refresh").Tip("刷新服务状态 (F5)"); scanButton.IsEnabled = !scanning;
        Actions.Put(scanButton, Btn("安装服务", () => Navigate("store"), "plus", "primary").MarginOf(10));
        homeMetrics = new ContentControl { HorizontalContentAlignment = HorizontalAlignment.Stretch };
        homeTable = new ContentControl { HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch };
        homeTabs = H();
        var search = Search("搜索名称、版本或端口", s => { query = s; UpdateTable(); }, query, 213);
        var toolbar = Pair(homeTabs, search).MarginOf(21, 0, 20);
        tableHeading = TableLine(Txt("服务名称", 12, Hint), Txt("版本", 12, Hint).MarginOf(7), Txt("状态", 12, Hint), Txt("端口", 12, Hint), Txt("来源", 12, Hint), Txt("操作", 12, Hint).MarginOf(4));
        var header = Box(tableHeading, "#F7F9FB", 0, ""); header.BorderThickness = new Thickness(0, 1, 0, 1); header.BorderBrush = B("#EDF0F4");
        totalLabel = Txt("", 12, Hint);
        var bottom = Pair(totalLabel, Btn("批量操作", Batch, "layers", "link", 30)).MarginOf(21, 0, 15);
        var card = Box(Rows("60 39 * 1 46", toolbar, header, homeTable, Rule(), bottom), White, 12);
        Body.Content = homeLayout = Rows("91 17 *", homeMetrics, new Border(), card);
        SizeHome(); UpdateHome();
    }
    private void SizeHome()
    {
        if (homeLayout == null) return;
        homeLayout.RowDefinitions[0].Height = new GridLength(compact ? 75 : 91);
        homeLayout.RowDefinitions[1].Height = new GridLength(compact ? 12 : 17);
    }
    private void UpdateHome()
    {
        if (homeMetrics == null || homeTabs == null) return;
        int count = services.Count, run = services.Count(x => x.Running);
        var stats = new UniformGrid { Rows = 1, Columns = 3 }.MarginOf(-7, 0, -7);
        Border Metric(string title, int n, string icon, string color, string bg)
        {
            var shape = Box(Glyph(icon, 23, color), bg, 12, ""); shape.Width = shape.Height = 45;
            var labels = V(Txt(title, 13, Hint), Number(n.ToString(), 29).MarginOf(0, 1)).Centered();
            var grid = Pair(labels, shape.Centered()).MarginOf(21, 0, 21);
            return Box(grid, White, 12).MarginOf(7, 0, 7);
        }
        stats.Put(Metric("服务总数", count, "layers", "#4778CD", "#EBF2FE"),
            Metric("运行中", run, "run", "#0D9C81", "#E2F7F0"),
            Metric("未运行", count - run, "pause", "#7A8AA0", "#F0F3F7"));
        homeMetrics.Content = stats;
        homeTabs.Children.Clear();
        foreach (var pair in new[] { ("", "全部服务"), ("on", "运行中"), ("off", "未运行") })
        {
            bool active = filter == pair.Item1;
            var button = Btn("", () => { filter = pair.Item1; UpdateHome(); }, "", "flat", 56);
            button.Width = double.NaN; button.Padding = new Thickness(1, 2, 1, 0);
            button.Content = Txt(pair.Item2, 13, active ? Green : Hint, active);
            var b = Box(button, "Transparent", 0, ""); b.BorderThickness = new Thickness(0, 0, 0, active ? 2 : 0); b.BorderBrush = B(Green);
            homeTabs.Put(b.MarginOf(0, 0, 26));
        }
        UpdateTable();
    }
    private static Grid TableLine(params UIElement[] parts) => Cols("1.72* 1.16* 1* 0.71* 1* 198", parts).MarginOf(21, 0, 14);
    private void UpdateTable()
    {
        if (homeTable == null) return;
        var list = V();
        var items = services.Where(x => (filter == "" || (filter == "on") == x.Running) && (x.Title + " " + x.Name + " " + x.Source + " " + x.Port + " " + x.Version + " " + x.DisplayVersion + " " + (x.ConsolePort == 0 ? "" : x.ConsolePort.ToString())).Contains(query.Trim(), StringComparison.OrdinalIgnoreCase)).ToArray();
        if (totalLabel != null) totalLabel.Text = $"共 {items.Length} 个服务";
        foreach (var x in items)
        {
            if (list.Children.Count != 0) list.Put(Rule().MarginOf(21, 0, 19));
            string caption = x.Package == Catalog.Generic ? "系统服务" : x.Name;
            var label = V(Txt(x.Title, 14, Ink, true), Txt(caption, 11.5, Hint).MarginOf(0, 3)).Centered();
            var title = Cols("47 *", Logo(x.Package, 36).Left().Centered(), label.MarginOf(0, 0, 6));
            if (x.Owned) { title.Cursor = Cursors.Hand; title.Background = Brushes.Transparent; title.MouseLeftButtonUp += (_, _) => Details(x); }
            title.Tip(x.Name + (x.Owned ? " · 打开详情" : " · 仅支持启停和重启"));
            var version = VersionCell(x);
            var status = Badge(x.Status, x.Running, x.State is "端口占用" or "引擎离线" or "异常" or "重启中");
            var port = Mono(x.Port == 0 ? "—" : x.Port.ToString(), 14, BodyInk).Left();
            if (x.Port > 0) { port.Cursor = Cursors.Hand; port.Tip("复制 " + x.Endpoint); port.MouseLeftButtonUp += (_, _) => Copy(x.Endpoint); }
            var src = Txt(x.Source, 12.5, BodyInk);
            var control = Btn(x.Running ? "停止" : "启动", () => ControlRequest(x, x.Running ? "stop" : "start"), x.Running ? "stop" : "start", x.Running ? "stop" : "start", 30);
            control.Width = 69;
            var restart = Symbol("restart", "重启服务", () => ControlRequest(x, "restart"), 30).MarginOf(8);
            restart.IsEnabled = x.Running;
            var more = Btn("详情", () => Details(x), "", "link", 31).MarginOf(6);
            var actions = H(control, restart);
            if (x.Owned) actions.Put(more);
            if (x.HasTools) actions.Put(Btn("管理", () => OpenTool(x), "", "link", 31).Tip("打开" + x.Title + " 专用面板"));
            var row = TableLine(title, version, status, port, src, actions);
            row.Height = compact ? 59 : 71; row.Background = Brushes.Transparent;
            row.MouseEnter += (_, _) => row.Background = B("#FBFDFD");
            row.MouseLeave += (_, _) => row.Background = Brushes.Transparent;
            list.Put(row);
        }
        if (tableHeading != null) tableHeading.MarginOf(21, 0, 14);
        if (items.Length == 0)
        {
            var empty = V();
            empty.HorizontalAlignment = HorizontalAlignment.Center;
            if (lastScan != default && services.Count == 0)
            {
                var marks = H();
                foreach (var p in Packages.Take(4)) marks.Put(Logo(p, 40).MarginOf(5, 0, 5));
                marks.HorizontalAlignment = HorizontalAlignment.Center;
                var header = Txt("搭建本地开发环境", 17, Ink, true);
                header.TextAlignment = TextAlignment.Center;
                var sub = Txt("选择需要的服务，自动安装依赖并分配本机端口。", 12.5, Hint);
                sub.TextAlignment = TextAlignment.Center;
                var buttons = H(Btn("快速搭建", Quick, "bolt", "primary"), Btn("浏览服务商店", () => Navigate("store")).MarginOf(10));
                buttons.HorizontalAlignment = HorizontalAlignment.Center;
                empty.Put(marks, header.MarginOf(0, 13), sub.MarginOf(0, 6), buttons.MarginOf(0, 17));
            }
            else empty.Put(Glyph("layers", 31, Muted), Txt(lastScan == default ? "正在扫描本机服务…" : "未找到匹配的服务", 14, Hint).MarginOf(0, 10));
            homeTable.Content = empty.Centered(); return;
        }
        double pos = (homeTable.Content as ScrollViewer)?.VerticalOffset ?? 0;
        var viewer = Scroll(list);
        void AlignHeading()
        {
            if (tableHeading == null || homeTable.Content != viewer || viewer.ViewportWidth <= 0) return;
            double gutter = Math.Max(0, viewer.ActualWidth - viewer.ViewportWidth);
            tableHeading.MarginOf(21, 0, 14 + gutter);
        }
        viewer.ScrollChanged += (_, _) => AlignHeading();
        viewer.Loaded += (_, _) => AlignHeading();
        homeTable.Content = viewer;
        if (pos > 0) viewer.ScrollToVerticalOffset(pos);
    }
}

