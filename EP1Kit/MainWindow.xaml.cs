using System.ComponentModel;
using System.Runtime.InteropServices;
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
    private readonly string[] titles = ["服务管理", "服务商店", "操作日志", "Nginx 配置", "MySQL 数据库", "RabbitMQ 面板", "Docker 管理", "开发环境", "终端", "偏好设置", "项目管理"];
    private readonly string[] pages = ["home", "store", "logs", "nginx", "mysql", "rabbitmq", "engine", "dev", "terminal", "settings", "projects"];
    private readonly string[] navIcons = ["services", "shop", "log", "web", "database", "queue", "engine", "layers", "terminal", "settings", "folder"];
    private ContentControl? homeTable, homeHistory;
    private StackPanel? homeTabs;
    private Button? scanButton;
    private Grid? tableHeading;
    private bool compact;
    public MainWindow(Storage data)
    {
        store = data; projectServices = new ProjectServices(store); InitializeComponent();
        Width = Math.Min(Width, SystemParameters.WorkArea.Width - 20); Height = Math.Min(Height, SystemParameters.WorkArea.Height - 20);
        if (SystemParameters.WorkArea.Height < MinHeight + 15) MinHeight = Math.Max(520, SystemParameters.WorkArea.Height - 15);
        ReleaseNumber.Text="v"+typeof(App).Assembly.GetName().Version!.ToString(3);
        Machine.Put(Glyph("desktop",14,Hint),Txt(Environment.MachineName,11.5,Hint).MarginOf(6));
        BuildDesktopMenu();
        void WindowCommands()
        {
            FrameCommands.Children.Clear();
            var max = WindowState == WindowState.Maximized;
            foreach (var b in new[]{Symbol("minus","最小化",()=>WindowState=WindowState.Minimized,34),
                Symbol(max?"restore":"max",max?"还原":"最大化",()=>WindowState=max?WindowState.Normal:WindowState.Maximized,34),Symbol("close","关闭窗口",Close,34)})
            { b.Width = 44; b.Focusable = false; FrameCommands.Children.Add(b); }
        }
        StateChanged += (_, _) =>
        {
            if (WindowState != WindowState.Minimized)
            {
                restoreState = WindowState;
                UpdateWindowFrame(VisualTreeHelper.GetDpi(this));
            }
            WindowCommands();
        };
        DpiChanged += (_, e) => UpdateWindowFrame(e.NewDpi);
        WindowCommands();
        SizeChanged += (_, e) =>
        {
            bool small = e.NewSize.Height < 735;
            if (small == compact) return;
            compact = small;
            if (page == "home") { UpdateTable(); DrawRecentActivity(); }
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
    [DllImport("user32.dll")]
    private static extern int GetSystemMetricsForDpi(int index, uint dpi);

    private void UpdateWindowFrame(DpiScale scale)
    {
        if (WindowState == WindowState.Minimized) return;
        if (WindowState == WindowState.Normal)
        {
            Outer.Margin = new Thickness(0);
            Outer.BorderThickness = new Thickness(1);
            return;
        }

        // Windows reserves the taskbar. Only inset the invisible resize frame
        // that WindowChrome extends past the work area, in this monitor's DIPs.
        const int SM_CXSIZEFRAME = 32, SM_CYSIZEFRAME = 33, SM_CXPADDEDBORDER = 92;
        uint dpi = (uint)Math.Round(scale.PixelsPerInchX);
        int padding = GetSystemMetricsForDpi(SM_CXPADDEDBORDER, dpi);
        double x = (GetSystemMetricsForDpi(SM_CXSIZEFRAME, dpi) + padding) / scale.DpiScaleX;
        double y = (GetSystemMetricsForDpi(SM_CYSIZEFRAME, dpi) + padding) / scale.DpiScaleY;
        Outer.BorderThickness = new Thickness(0);
        Outer.Margin = new Thickness(x, y, x, y);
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
        DrawPage();
    }
    private void DrawPage()
    {
        toolEpoch++; dirtyConfig = false;
        BuildNavigation();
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
            case "projects": ProjectsPage(); break;
            case "terminal": Body.Content=null; ShowTerminalDeck(); break;
            case "settings": SettingsPage(); break;
        }
        DrawSide(); DrawFooter();
    }
    private void DrawFooter()
    {
        Footer.Children.Clear();
        if (OnTerminalPage)
        {
            Footer.Put(Pair(H(Glyph("terminal",15,Hint).MarginOf(0,0,7),
                Txt($"{terminalTabs.Count(t=>t.State=="已连接")} 个会话已连接",11.5,Hint)),
                Txt("Ctrl+Tab 切换    Ctrl+Shift+C / V 复制粘贴    Ctrl+C 中断",11.5,Hint)));
            return;
        }
        var scanTime = page == "dev" ? devScanned : lastScan;
        var left = H(Glyph("clock", 13, Hint).MarginOf(0, 0, 6), Txt(scanTime == default ? "正在扫描本机…" : $"上次刷新  {scanTime:HH:mm:ss}", 11.5, Hint));
        var right = Txt(page == "settings" ? "偏好设置修改后自动保存" : page == "projects" ? "本机项目  ·  F5 刷新实例状态" : page == "dev" ? "仅检测 Windows 本机工具  ·  F5 重新扫描" : IsToolPage ? "仅限 EP1Kit 本机实例  ·  F5 刷新" : page == "logs" ? "最近 300 条操作" : Opt.Refresh == 0 ? "自动刷新已关闭" : $"每 {Opt.Refresh} 秒自动刷新", 11.5, Hint);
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
            else if (page == "projects" && !Modal) ProjectsPage();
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
    private static Grid TableLine(params UIElement[] parts) => Cols("1.95* 1.16* 1* 0.74* 1.05* 190", parts).MarginOf(16, 0, 12);
    private void UpdateTable()
    {
        if (homeTable == null) return;
        var list = V();
        var items = services.Where(x => (filter == "" || (filter == "on") == x.Running) && (x.Title + " " + x.Name + " " + x.Source + " " + x.Port + " " + x.Version + " " + x.DisplayVersion + " " + (x.ConsolePort == 0 ? "" : x.ConsolePort.ToString())).Contains(query.Trim(), StringComparison.OrdinalIgnoreCase)).ToArray();

        foreach (var x in items)
        {
            if (list.Children.Count != 0) list.Put(Rule());
            string caption = x.Package == Catalog.Generic ? "系统服务" : x.Name;
            var label = V(Txt(x.Title, 12.5, Ink, true), Txt(caption, 11, Hint)).Centered();
            var title = Cols("36 *", Logo(x.Package, 26).Left().Centered(), label.MarginOf(0, 0, 6));
            if (x.Owned) { title.Cursor = Cursors.Hand; title.Background = Brushes.Transparent; title.MouseLeftButtonUp += (_, _) => Details(x); }
            title.Tip(x.Name + (x.Owned ? " · 打开详情" : " · 仅支持启停和重启"));
            var version = VersionCell(x);
            var status = Badge(x.Status, x.Running, x.State is "端口占用" or "引擎离线" or "异常" or "重启中");
            var port = Mono(x.Port == 0 ? "—" : x.Port.ToString(), 13, BodyInk).Left();
            if (x.Port > 0) { port.Cursor = Cursors.Hand; port.Tip("复制 " + x.Endpoint); port.MouseLeftButtonUp += (_, _) => Copy(x.Endpoint); }
            var src = Txt(x.Source, 12, BodyInk).Tip(x.Source);
            var control = Btn(x.Running ? "停止" : "启动", () => ControlRequest(x, x.Running ? "stop" : "start"), x.Running ? "stop" : "start", x.Running ? "stop" : "start", 26);
            control.Width = 61; control.Padding=new Thickness(5,0,5,0); control.Background=Brushes.Transparent; control.BorderThickness=new Thickness(0);
            var restart = Symbol("restart", "重启服务", () => ControlRequest(x, "restart"), 27).MarginOf(3);
            restart.IsEnabled = x.Running;
            var more = Btn("详情", () => Details(x), "", "flat", 28).MarginOf(5);
            var actions = H(control, restart);
            if (x.Owned) actions.Put(more);
            if (x.HasTools) actions.Put(Btn("管理", () => OpenTool(x), "", "link", 28).Tip("打开" + x.Title + " 专用面板"));
            var row = TableLine(title, version, status, port, src, actions);
            var line=Box(row,"Transparent",0,"");line.Height=compact ? 41 : 44;
            line.ContextMenu=ServiceCommands(x);
            line.MouseEnter+=(_,_)=>line.Background=B("#F0F6FA");
            line.MouseLeave+=(_,_)=>line.Background=Brushes.Transparent;
            list.Put(line);
        }
        if (tableHeading != null) tableHeading.MarginOf(16, 0, 12);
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
            tableHeading.MarginOf(16, 0, 12 + gutter);
        }
        viewer.ScrollChanged += (_, _) => AlignHeading();
        viewer.Loaded += (_, _) => AlignHeading();
        homeTable.Content = viewer;
        if (pos > 0) viewer.ScrollToVerticalOffset(pos);
    }
}

