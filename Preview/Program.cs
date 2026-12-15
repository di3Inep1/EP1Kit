using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using System.IO;
using System.Reflection;
using System.Text;
using EP1Kit;
public class Program
{
    [STAThread]
    public static void Main()
    {
        Console.OutputEncoding = Encoding.UTF8;
        var app = new App();
        app.InitializeComponent();
        app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
        bool production = Environment.GetCommandLineArgs().Contains("real");
        bool terminalTest = Environment.GetCommandLineArgs().Any(s=>s is "--terminal" or "--unified" or "--maximize" or "--projects");
        bool editorTest=Environment.GetCommandLineArgs().Contains("--project-editor");
        if (production && (terminalTest || editorTest || Environment.GetCommandLineArgs().Contains("e2e"))) throw new InvalidOperationException("Use a separate test workspace.");
        var sandbox = Path.GetFullPath("preview-" + Guid.NewGuid().ToString("N")[..8]);
        string pref = sandbox + ".path";
        var storage = production ? new Storage() : new Storage(sandbox, pref);
        var w = new MainWindow(storage) { ShowInTaskbar = false, ShowActivated = false, WindowStartupLocation = WindowStartupLocation.Manual, Left = -16000, Top = -16000 };
        app.DispatcherUnhandledException += (_, e) =>
        {
            Console.WriteLine(e.Exception);
            if (!terminalTest) Environment.Exit(2);
            // Keep the dispatcher alive so the terminal test can clean up its private containers.
            e.Handled = true; Environment.ExitCode = 2;
        };
        w.Loaded += async (_, _) =>
        {
            try
            {
                var flags = BindingFlags.Instance | BindingFlags.NonPublic;
                object? Get(string name) => typeof(MainWindow).GetField(name, flags)!.GetValue(w);
                void Call(string name, params object[] args) => typeof(MainWindow).GetMethod(name, flags)!.Invoke(w, args);
                async Task Save(string key)
                {
                    await w.Dispatcher.InvokeAsync(() => w.UpdateLayout(), DispatcherPriority.ApplicationIdle);
                    await Task.Delay(125);
                    w.UpdateLayout();
                    var visual = (FrameworkElement)w.Content;
                    var bmp = new RenderTargetBitmap((int)visual.ActualWidth, (int)visual.ActualHeight, 96, 96, PixelFormats.Pbgra32);
                    bmp.Render(visual);
                    var png = new PngBitmapEncoder(); png.Frames.Add(BitmapFrame.Create(bmp)); using var f = File.Create("preview-" + key + ".png"); png.Save(f);
                    Console.WriteLine(key + " " + bmp.PixelWidth + "x" + bmp.PixelHeight);
                }
                for (int i = 0; i < 150 && ((bool)Get("scanning")! || ((DateTime)Get("lastScan")!) == default); i++) await Task.Delay(100);
                var items = (List<Instance>)Get("services")!;
                Console.WriteLine("Found " + items.Count + " services. Screen " + SystemParameters.WorkArea.Width + "x" + SystemParameters.WorkArea.Height);
                if (editorTest) { await ProjectEditorCheck.Run(w,storage,Save); return; }
                if (terminalTest)
                {
                    if(Environment.GetCommandLineArgs().Contains("--projects"))
                    {
                        await ProjectCheck.Run(w,storage);
                        return;
                    }
                    await TerminalCheck.Run(w,storage);
                    return;
                }
                await Save("home");
                if (Environment.GetCommandLineArgs().Contains("--desktop"))
                {
                    if (production) throw new InvalidOperationException("Desktop tests require their own workspace.");
                    var body=(ContentControl)Get("Body")!;
                    var menu=(Menu)Get("DesktopMenu")!;
                    IEnumerable<T> Find<T>(DependencyObject root) where T:DependencyObject
                    {
                        if(root is T value) yield return value;
                        for(int i=0;i<VisualTreeHelper.GetChildrenCount(root);i++)
                            foreach(var element in Find<T>(VisualTreeHelper.GetChild(root,i)))yield return element;
                    }
                    void Command(string group,string text)
                    {
                        var parent=menu.Items.OfType<MenuItem>().Single(m=>(string)m.Header==group);
                        parent.Items.OfType<MenuItem>().Single(m=>(string)m.Header==text).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                        w.UpdateLayout();
                    }
                    bool Shows(string text)=>Find<TextBlock>(body).Any(t=>t.Text==text);
                    storage.Write("启动开发环境","成功");
                    storage.Write("端口已被占用","错误");
                    storage.Write("服务状态已刷新");
                    Command("视图","服务管理");
                    void ToggleHistory()
                    {
                        Find<Button>(body).Single(b=>b.Tag as string=="activity-toggle").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                        w.UpdateLayout();
                    }
                    if(!Shows("端口已被占用"))throw new Exception("Recent operations missing");
                    ToggleHistory();
                    if(Shows("端口已被占用"))throw new Exception("Recent operations not collapsed");
                    ToggleHistory();
                    Command("视图","操作日志");
                    Find<ComboBox>(body).Single().SelectedItem="错误";
                    w.UpdateLayout();
                    if(!Shows("端口已被占用") || Shows("启动开发环境"))throw new Exception("Log severity filter");
                    Find<TextBox>(body).Single().Text="开发";
                    w.UpdateLayout();
                    if(Shows("端口已被占用") || Shows("启动开发环境"))throw new Exception("Combined log filters");
                    Find<ComboBox>(body).Single().SelectedIndex=0;
                    w.UpdateLayout();
                    if(!Shows("启动开发环境"))throw new Exception("Log search");
                    Command("工具","快速搭建");
                    if(!((Border)Get("Dialog")!).IsVisible || Get("page") is not "store")throw new Exception("Quick setup menu");
                    Call("Dismiss");
                    Command("文件","新建终端");
                    if(!((Border)Get("Dialog")!).IsVisible || Get("page") is not "terminal")throw new Exception("New terminal menu");
                    await Task.Delay(700);
                    await Save("new-terminal");
                    Call("Dismiss");
                    Console.WriteLine("PASS desktop menus, activity and log filters");
                    return;
                }
                if (Environment.GetCommandLineArgs().Contains("--prefs"))
                {
                    await SettingsCheck.Run(w, storage, production, Save);
                    return;
                }
                if (Environment.GetCommandLineArgs().Contains("--dev") || Environment.GetCommandLineArgs().Contains("--downloads"))
                {
                    await DevCheck.Run(w, storage, production, Save);
                    return;
                }
                if (Environment.GetCommandLineArgs().Contains("--docker"))
                {
                    var side = (StackPanel)Get("SideFooter")!;
                    var card = side.Children.OfType<Button>().Last();
                    card.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    for (int attempt = 0; attempt < 120 && Get("inventory") == null; attempt++) await Task.Delay(100);
                    var inv = (DockerInventory?)Get("inventory") ?? throw new Exception("Docker inventory missing");
                    Console.WriteLine($"PASS Docker entry, {inv.Containers.Count} containers, {inv.Images.Count} images, {inv.Containers.Count(c => c.Service)} managed");
                    await Save("docker");
                    w.Width = 960; w.Height = 650; await Save("docker-small");
                    w.Width = 1160; w.Height = 770; await Task.Delay(120);
                    Call("CreateDialog", "nginx:alpine"); await Save("docker-create"); Call("Dismiss");
                    Call("PullDialog"); await Save("docker-pull"); Call("Dismiss");
                    void Set(string name, object value) => typeof(MainWindow).GetField(name, flags)!.SetValue(w,value);
                    Set("showManaged", true); Call("DrawDockerRows"); await Save("docker-expanded");
                    Set("dockerTab", "images"); Call("DrawPage"); await Save("docker-images");
                    Set("dockerTab", "runtime"); Call("DrawPage"); await Save("docker-runtime");
                    Set("engine", new EngineState(false, "", "未连接")); Call("DrawPage"); await Save("docker-offline");
                    if (((Border)Get("Shade")!).Visibility == Visibility.Visible) throw new Exception("Unexpected modal on engine page");
                    Console.WriteLine("PASS Docker tabs and offline");
                    return;
                }
                if (Environment.GetCommandLineArgs().Contains("--close"))
                {
                    var closeShade = (Border)Get("CloseShade")!;
                    var card = (Border)Get("CloseCard")!;
                    var dialog = (Border)Get("Dialog")!;
                    var frame = (StackPanel)Get("FrameCommands")!;
                    void Check(bool ok, string text)
                    {
                        if (!ok) throw new InvalidOperationException(text);
                        Console.WriteLine("PASS " + text);
                    }
                    void Set(string key, bool value) => typeof(MainWindow).GetField(key, flags)!.SetValue(w, value);
                    IEnumerable<T> Descendants<T>(DependencyObject root) where T : DependencyObject
                    {
                        if (root is T first) yield return first;
                        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
                            foreach (var v in Descendants<T>(VisualTreeHelper.GetChild(root, i))) yield return v;
                    }
                    Button Choice(string text) => Descendants<Button>(card).Single(b => Descendants<TextBlock>(b).Any(t => t.Text == text));
                    async Task Press(Button b)
                    {
                        if (!b.IsEnabled || !b.IsVisible) throw new Exception("Button not available");
                        b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                        await Task.Delay(120);
                        if (w.IsLoaded) w.UpdateLayout();
                    }
                    async Task Request()
                    {
                        SystemCommands.CloseWindow(w);
                        await Task.Delay(150); w.UpdateLayout();
                        Check(closeShade.IsVisible && w.IsLoaded, "system close intercepted");
                    }
                    await Press((Button)frame.Children[2]);
                    Check(closeShade.IsVisible && Choice("收起到系统托盘").IsDefault && Choice("退出程序").IsEnabled, "X shows choices, minimize is default");
                    await Save("close");
                    var firstCard = card.Child;
                    await Request();
                    Check(firstCard == card.Child, "no duplicate prompt");
                    await Press(Choice("取消"));
                    Check(!closeShade.IsVisible && w.WindowState == WindowState.Normal, "cancel stays open");
                    await Press((Button)frame.Children[0]);
                    Check(w.WindowState == WindowState.Minimized && !closeShade.IsVisible, "normal minimize keeps original behavior");
                    w.WindowState = WindowState.Normal; await Task.Delay(120);
                    Call("Quick"); await Task.Delay(150);
                    var original = dialog.Child;
                    var check = Descendants<CheckBox>(dialog).First();
                    check.IsChecked = false;
                    await Request();
                    await Press(Choice("收起到系统托盘"));
                    Check(!w.IsVisible && w.IsLoaded && TrayProbe.Registered(w), "real Shell tray icon registered and window hidden");
                    TrayProbe.Click(w); await Task.Delay(220);
                    Check(w.IsVisible && w.WindowState == WindowState.Normal && !TrayProbe.Registered(w), "tray callback restores window and removes icon");
                    w.WindowState = WindowState.Minimized; await Task.Delay(120);
                    await Request();
                    Check(w.WindowState == WindowState.Normal, "close from minimized restores prompt");
                    var esc = new System.Windows.Input.KeyEventArgs(System.Windows.Input.Keyboard.PrimaryDevice,
                        PresentationSource.FromVisual(w), Environment.TickCount, System.Windows.Input.Key.Escape)
                        { RoutedEvent = System.Windows.Input.Keyboard.PreviewKeyDownEvent };
                    w.RaiseEvent(esc);
                    Check(!closeShade.IsVisible && esc.Handled && dialog.Child == original && check.IsChecked == false && dialog.IsVisible,
                        "Escape keeps underlying dialog and selection");
                    Call("Dismiss");
                    Set("dirtyConfig", true);
                    await Request();
                    Check(Descendants<TextBlock>(card).Any(t => t.Text.Contains("未保存")), "draft warning");
                    await Press(Choice("收起到系统托盘"));
                    Check((bool)Get("dirtyConfig")! && !w.IsVisible && TrayProbe.Registered(w), "tray keeps Nginx draft");
                    TrayProbe.ExplorerCreated(w); await Task.Delay(220);
                    Check(!w.IsVisible && TrayProbe.Registered(w), "tray re-register after taskbar notification");
                    Call("RestoreFromTray"); Set("dirtyConfig", false); await Task.Delay(120);
                    Set("working", true);
                    await Request();
                    Check(!Choice("退出程序").IsEnabled && Choice("收起到系统托盘").IsEnabled, "background job disables exit only");
                    await Press(Choice("收起到系统托盘"));
                    Call("ExitFromTray"); await Task.Delay(100);
                    Check(!w.IsVisible && w.IsLoaded, "cannot exit during work from tray");
                    Call("RestoreFromTray"); await Task.Delay(100);
                    await Request();
                    Set("working", false); Call("RefreshClosePrompt");
                    Check(Choice("退出程序").IsEnabled, "completion enables exit");
                    await Press(Choice("退出程序"));
                    Check(!w.IsLoaded && (bool)Get("closed")!, "explicit exit closes window");
                    Console.WriteLine("PASS ALL CLOSE TESTS");
                    return;
                }
                if (production && items.FirstOrDefault(i => i.CanSwitch && i.Package.Key == "mysql") is Instance versioned)
                {
                    Call("SwitchDialog", versioned); await Save("versions"); Call("Dismiss");
                    foreach (var item in items) Console.WriteLine(item.Title + " " + item.DisplayVersion + " " + item.Status);
                }
                if (Environment.GetCommandLineArgs().Contains("e2e"))
                {
                    IEnumerable<T> Descendants<T>(DependencyObject root) where T : DependencyObject
                    {
                        if (root is T first) yield return first;
                        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
                            foreach (var v in Descendants<T>(VisualTreeHelper.GetChild(root, i))) yield return v;
                    }
                    async Task Press(string name, DependencyObject? root = null)
                    {
                        w.UpdateLayout();
                        var btn = Descendants<Button>(root ?? w).First(b => b.IsVisible && b.IsEnabled && Descendants<TextBlock>(b).Any(t => t.Text == name));
                        btn.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                        await Task.Delay(110); w.UpdateLayout();
                    }
                    async Task Done()
                    {
                        for (int n = 0; n < 800 && (bool)Get("working")!; n++) await Task.Delay(150);
                        if ((bool)Get("working")!) throw new TimeoutException();
                        w.UpdateLayout(); await Task.Delay(160);
                    }
                    string testName = "sp-visual-" + Guid.NewGuid().ToString("N")[..9];
                    var dialog = (Border)Get("Dialog")!;
                    try
                    {
                        await Press("偏好设置");
                        await Press("更改目录");
                        var field = Descendants<TextBox>(dialog).Single();
                        var newFolder = sandbox + " 工作目录";
                        field.Text = newFolder;
                        await Press("保存并切换", dialog); await Done();
                        if (!Storage.Equal(storage.Root, newFolder) || !Storage.Equal(new Storage(null, pref).Root, newFolder))
                            throw new Exception("Directory setting was not persisted.");
                        if (!File.Exists(storage.LogFile)) throw new Exception("Activity log was not copied.");
                        Console.WriteLine("PASS UI switch workspace, copy logs and reload preference");
                        await Press("服务管理"); await Press("安装服务");
                        var buttons = Descendants<Button>(w).Where(b => Descendants<TextBlock>(b).Any(t => t.Text == "安装")).ToList();
                        buttons[3].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                        await Task.Delay(200); w.UpdateLayout();
                        var inputs = Descendants<TextBox>(dialog).ToList();
                        inputs[0].Text = testName; inputs[1].Text = NetCheck.Suggest(39080, []).ToString();
                        await Press("一键安装", dialog); await Done();
                        var original = storage.Settings.Installs.Single(i => i.Name == testName);
                        if (original.Product != "nginx" || !(await Docker.Scan(storage.Settings)).Any(i => i.Id == testName && i.Running && i.Owned)) throw new Exception("Install failed");
                        await Save("e2e"); Console.WriteLine("PASS UI install and inspect");
                        await Press("检查配置", dialog); await Done(); await Press("返回详情", dialog);
                        Console.WriteLine("PASS UI configuration check");
                        await Press("平滑重载", dialog); await Done(); await Press("返回详情", dialog);
                        Console.WriteLine("PASS UI graceful reload");
                        await Press("停止服务", dialog); await Press("确认停止", dialog); await Done();
                        var stopped = (await Docker.Scan(storage.Settings)).Single(x => x.Id == testName);
                        if (stopped.Running) throw new Exception("Stop failed");
                        Console.WriteLine("PASS UI stop");
                        Call("Details", stopped); await Press("归档实例", dialog); await Press("归档", dialog); await Done();
                        if (!original.Archived) throw new Exception("Archive failed");
                        Console.WriteLine("PASS UI archive");
                        await Press("偏好设置"); await Press("更改目录");
                        Descendants<TextBox>(dialog).Single().Text = sandbox;
                        await Press("保存并切换", dialog); await Done();
                        await Press("服务商店"); await Press("归档 (1)");
                        await Press("复制到新目录", dialog); await Press("开始复制", dialog); await Done();
                        if (!Storage.Equal(original.Home!, sandbox) || !File.Exists(Path.Combine(sandbox, "sites", testName, "www", "index.html"))) throw new Exception("Migration failed");
                        Console.WriteLine("PASS UI copy and verify site files");
                        await Press("恢复", dialog); await Done();
                        var restored = (await Docker.Scan(storage.Settings)).Single(x => x.Id == testName);
                        if (!restored.Owned || !restored.Running) throw new Exception("Restoring migrated instance failed.");
                        Console.WriteLine("PASS UI restore migrated Nginx");
                        await Press("停止服务", dialog); await Press("确认停止", dialog); await Done();
                        Call("Navigate", "home");
                    }
                    finally
                    {
                        var owned = storage.Settings.Installs.FirstOrDefault(i => i.Name == testName);
                        if (owned != null && owned.Token.Length == 32 && (await Docker.Run(["container", "inspect", "--format", "{{index .Config.Labels \"io.stackport.token\"}}", testName])).Output == owned.Token)
                            (await Docker.Run(["rm", "-f", testName])).Require();
                        storage.Settings.Installs.RemoveAll(i => i.Name == testName);
                        storage.Save();
                    }
                }
                if (items.Count > 0) { Call("Details", items[0]); await Save("details"); }
                Call("Dismiss"); Call("Navigate", "store"); await Save("store");
                Call("InstallDialog", Catalog.ByKey("rabbitmq")); await Save("install");
                Call("Dismiss"); Call("Quick"); await Save("quick"); Call("Dismiss");
                Call("Navigate", "settings"); await Save("settings"); Call("WorkspaceDialog"); await Save("location"); Call("Dismiss");
                Call("Navigate", "engine"); await Save("engine");
                Call("Navigate", "logs"); await Save("logs");
                Call("Navigate", "home");
                w.Width = 960; w.Height = 650; await Save("small");
                if (items.Count > 0) { Call("Batch"); await Save("batch"); Call("Dismiss"); }
                Call("Navigate", "settings"); await Save("smallsettings");
            }
            catch (Exception ex) { Console.WriteLine(ex.ToString()); Environment.ExitCode = 3; }
            finally { app.Shutdown(); }
        };
        app.MainWindow = w;
        app.Run(w);
    }
}
