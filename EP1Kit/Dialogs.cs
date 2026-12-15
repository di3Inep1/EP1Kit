namespace EP1Kit;

public partial class MainWindow
{
    private void Toast(string message, bool error = false)
    {
        Notice.Child = Cols("25 *", Glyph(error ? "info" : "ok", 17, error ? "#FFB6A9" : "#7AF5D3").Left(), Txt(message, 13, White, false, true));
        Notice.Visibility = Visibility.Visible;
        toastTimer.Stop(); toastTimer.Start();
    }
    private void Copy(string text)
    {
        try { Clipboard.SetText(text); Toast("已复制到剪贴板"); } catch { Toast("剪贴板正忙，请重试。", true); }
    }
    private void OpenPath(string path)
    {
        if (!Directory.Exists(path) && !File.Exists(path)) { Toast("路径不存在，请先检查服务安装目录。", true); return; }
        Runner.Open(path);
    }
    private void EditConfig(string path)
    {
        if (!File.Exists(path)) { Toast("未找到配置文件。", true); return; }
        var si = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "notepad.exe")) { UseShellExecute = false };
        si.ArgumentList.Add(path); Process.Start(si);
    }
    private void Dismiss()
    {
        if (working) return;
        EndToolLookup();
        Shade.Visibility = Visibility.Collapsed; Shell.IsEnabled = true; Dialog.Child = null;
        if (OnTerminalPage) FocusTerminal();
    }
    private void Pop(string title, FrameworkElement content, IEnumerable<Button>? buttons = null, double width = 520, bool locked = false, bool dense = false)
    {
        EndToolLookup();
        Notice.Visibility = Visibility.Collapsed;
        Dialog.Padding=dense ? new Thickness(17,12,17,15) : new Thickness(20,16,20,18);
        var heading = Pair(Txt(title, dense ? 15 : 16, Ink, true).Tip(title), locked ? new Border() : Symbol("close", "关闭", Dismiss, 27)).MarginOf(0, 0, 0, dense?9:13);
        var bottom = H().Right();
        if (buttons != null) foreach (var b in buttons) { b.MarginOf(9); bottom.Put(b); }
        if (bottom.Children.Count > 0) bottom.MarginOf(0,dense?12:16);
        Dialog.Width = width; Dialog.Child = Rows("a * a", heading, Scroll(content), bottom);
        Shade.Visibility = Visibility.Visible; Shell.IsEnabled = false;
        KeyboardNavigation.SetTabNavigation(Dialog, KeyboardNavigationMode.Cycle);
    }
    public void ReportError(string title, string text)
    {
        working = false; RefreshClosePrompt();
        if (string.IsNullOrWhiteSpace(text)) text = "未收到具体错误信息，请刷新后重试。如刚更新过程序，请重新打开 EP1Kit。";
        if (text.Length > 2500) text = text[..2500] + "…";
        Pop(title, V(HintBar(text, true).MarginOf(0, 0, 1)), [Btn("复制错误", () => Copy(text), "copy"), Btn("知道了", Dismiss, "", "primary")]);
    }
    private void Ask(string title, string note, string confirm, Action ok, bool danger = false)
    {
        Pop(title, Txt(note, 13, BodyInk, false, true), [Btn("取消", Dismiss), Btn(confirm, ok, "", danger ? "danger" : "primary")], 465);
    }
    private async Task Perform(string task, Func<Action<string>, Task> run, Action? after = null, string? done = null, Action<Exception>? onError = null, CancellationTokenSource? download = null)
    {
        if (working) return;
        working = true;
        var status = Txt("正在准备…", 13, BodyInk, false, true);
        var bar = new ProgressBar { Height = 5, Foreground = B(Accent), Background = B("#E7F3EF"), BorderThickness = new Thickness(0), IsIndeterminate = true };
        var block = V(status, bar.MarginOf(0, 17, 0, 6));
        var cancel = Btn("取消下载", () => download?.Cancel());
        cancel.Visibility = Visibility.Collapsed;
        Pop(task, block, download == null ? null : [cancel], 500, true);
        store.Write(task + " · 开始");
        void Progress(string text) => Dispatcher.InvokeAsync(() =>
        {
            status.Text = text;
            cancel.Visibility = download != null && (text.StartsWith("正在下载") || text.StartsWith("正在拉取"))
                ? Visibility.Visible : Visibility.Collapsed;
        });
        Exception? error = null;
        try
        {
            while (scanning) await Task.Delay(80);
            await run(Progress);
            store.Write(task + " · 完成", "成功");
        }
        catch (Exception ex)
        {
            error = ex;
            store.Write(task + " · " + (ex is OperationCanceledException ? "已取消" : App.ErrorMessage(ex)), ex is OperationCanceledException ? "信息" : "错误");
        }
        finally
        {
            await RefreshAll(); working = false; Dismiss(); RefreshClosePrompt();
        }
        if (error != null)
        {
            if (page == "engine") DrawPage();
            if (onError != null) onError(error);
            else if (error is OperationCanceledException) Toast("已取消下载");
            else ReportError(task + "未完成", App.ErrorMessage(error));
            return;
        }
        if (after != null) after(); else DrawPage();
        if (!Modal) Toast(done ?? task + "成功");
    }
    private static string OpName(string operation) => operation switch { "start" => "启动", "stop" => "停止", "restart" => "重启", _ => "管理" };
    private async Task ControlOne(Instance x, string operation, Action<string> report)
    {
        report($"正在{OpName(operation)} {x.Title}（{x.Name}）…");
        if (x.Origin == Origin.Docker)
        {
            var item = x;
            if (!engine.Ready || x.ContainerId == null)
            {
                await Docker.Prepare(report, false);
                item = (await Docker.Scan(Opt)).FirstOrDefault(i => i.Id == x.Id && i.Owned) ?? throw new InvalidOperationException("未找到原容器，请检查 Docker Desktop 中的实例。");
            }
            await Docker.Control(item, operation);
        }
        else
        {
            Task Set(bool start) => Task.Run(() => Native.ControlWindows(x, start));
            if (operation != "start") await Set(false);
            if (operation != "stop") await Set(true);
        }
    }
    private void ControlRequest(Instance x, string op)
    {
        string title = OpName(op) + " " + x.Title;
        async void Run() => await Perform(title, p => ControlOne(x, op, p));
        if (op != "start") Ask(title, $"将{OpName(op)} {x.Name}，正在使用它的本地应用可能暂时断开连接。", "确认" + OpName(op), () => Run(), op == "stop");
        else if (x.Origin == Origin.Windows && x.Package == Catalog.Generic) Ask(title, "启动 Windows 服务 " + x.Id + " 可能需要管理员权限。", "确认启动", () => Run());
        else Run();
    }
    private void Batch()
    {
        if (services.Count == 0) { Toast("还没有可操作的服务。"); return; }
        var body = V();
        var mode = new ComboBox { ItemsSource = new[] { "启动已停止的服务", "停止运行中的服务", "重启运行中的服务" }, SelectedIndex = 0 };
        body.Put(mode);
        var selections = new List<(Instance, CheckBox)>();
        var choices = V().MarginOf(0, 14);
        void Redraw()
        {
            selections.Clear(); choices.Children.Clear();
            foreach (var x in services.Where(i => i.Running == (mode.SelectedIndex != 0)))
            {
                var box = Check(x.Title + "  ·  " + (x.Origin == Origin.Docker ? x.Name : x.Source), false);
                choices.Put(Pair(box, Txt(x.Port == 0 ? "—" : x.Port.ToString(), 12, Hint)).MarginOf(0, 7, 2, 7));
                selections.Add((x, box));
            }
            if (selections.Count == 0) choices.Put(Txt("当前没有符合条件的服务。", 13, Hint).MarginOf(0, 8));
        }
        mode.SelectionChanged += (_, _) => Redraw(); Redraw();
        body.Put(choices, Btn("全选可操作项", () => { foreach (var (_, c) in selections) if (c.IsEnabled) c.IsChecked = true; }, "check", "link", 30).Left().MarginOf(0, 8));
        async void ApplyBatch()
        {
            string op = new[] { "start", "stop", "restart" }[mode.SelectedIndex];
            var selected = selections.Where(t => t.Item2.IsChecked == true).Select(t => t.Item1).ToArray();
            if (selected.Length == 0) { Toast("请先勾选服务。", true); return; }
            await Perform("批量" + OpName(op), async report =>
            {
                var failed = new List<string>();
                foreach (var x in selected)
                {
                    try { await ControlOne(x, op, report); store.Write(OpName(op) + " " + x.Name, "成功"); }
                    catch (Exception e) { failed.Add(x.Name + "  " + e.Message); }
                }
                if (failed.Count > 0) throw new InvalidOperationException(string.Join("\n", failed));
            });
        }
        Pop("批量操作", body, [Btn("取消", Dismiss), Btn("执行所选操作", ApplyBatch, "", "primary")]);
    }
    private static FrameworkElement DataRow(string name, string value, Action? copy = null, bool mono = false)
    {
        var label = mono ? Mono(value) : Txt(value, 13, Ink);
        label.Tip(value);
        var row = Cols("92 * 32", Txt(name, 12, Hint), label, copy == null ? new Border() : Symbol("copy", "复制" + name, copy, 28)); row.MinHeight = 35;
        return row;
    }
    private void Details(Instance x)
    {
        if (!x.Owned || x.Origin != Origin.Docker) return;
        var pkg = x.Package;
        var item = Opt.Installs.FirstOrDefault(i => i.Name == x.Id && x.Owned);
        var top = Pair(Cols("58 *", Logo(pkg, 44).Left(), V(Txt(x.Title, 17, Ink, true), Txt(x.Name, 12, Hint).MarginOf(0, 2)).Centered()), Badge(x.Status, x.Running));
        var body = V(top, Rule().MarginOf(0, 16, 0, 10));
        body.Put(DataRow("服务来源", x.Source));
        body.Put(Cols("92 * a", Txt("服务版本", 12, Hint), Txt(x.DisplayVersion + "   ·   " + pkg.ImageFor(x.Version), 13, Ink).Tip(pkg.ImageFor(x.Version)),
            x.CanSwitch ? Btn("切换版本", () => SwitchDialog(x), "swap", "link", 32) : new Border()).MarginOf(0, 3, 0, 3));
        if (x.Port > 0) body.Put(DataRow("连接地址", x.Endpoint, () => Copy(x.Endpoint), true));
        if (x.Pid > 0) body.Put(DataRow("进程 PID", x.Pid.ToString(), null, true));
        if (x.ConsolePort > 0) body.Put(DataRow("管理控制台", $"http://127.0.0.1:{x.ConsolePort}", () => Copy($"http://127.0.0.1:{x.ConsolePort}"), true));
        string? folder = x.Folder, cfg = x.Config;
        if (item != null && pkg.Key == "nginx")
        {
            string site = item.InstanceDirectory ?? throw new IOException("缺少站点路径。");
            folder = Path.Combine(site, "www"); cfg = Path.Combine(site, "conf.d", "default.conf");
        }
        if (item?.DataDirectory is string dataPath)
        {
            folder = dataPath;
        }
        else if (item != null && pkg.Mount != null) body.Put(DataRow("数据卷", item.Volume, () => Copy(item.Volume), true));
        if (folder != null) body.Put(DataRow(pkg.Key == "nginx" && x.Owned ? "网站目录" : item?.DataDirectory != null ? "数据目录" : "安装位置", folder, () => Copy(folder)));
        if (item?.Secret != null)
        {
            body.Put(DataRow("用户名", pkg.Account, () => Copy(pkg.Account), true));
            body.Put(DataRow("连接密码", "••••••••••••••••", () => Copy(Storage.Unseal(item.Secret))));
            if (pkg.Key is "mysql" or "mariadb" or "postgres" or "mongo") body.Put(DataRow("默认数据库", pkg.Key == "mongo" ? "admin" : "app"));
        }
        if (x.Owned && item != null && engine.Ready)
        {
            var auto = Check("随 Docker 引擎启动", x.AutoStart);
            auto.Click += async (_, _) =>
            {
                bool enabled = auto.IsChecked == true;
                await Perform("修改自启动", async report =>
                {
                    report("更新容器重启策略…");
                    (await Docker.Run(["update", "--restart", enabled ? "unless-stopped" : "no", x.ControlId])).Require();
                    item.AutoStart = enabled; store.Save();
                }, () => Details(services.FirstOrDefault(i => i.Key == x.Key) ?? x));
            };
            body.Put(auto.MarginOf(0, 12, 0, 4));
        }
        var shortcuts = new WrapPanel().MarginOf(-4, 13, 0, 0);
        void Tool(string text, string icon, Action run) => shortcuts.Children.Add(Btn(text, run, icon, "normal", 32).MarginOf(4, 0, 4, 8));
        if (x.HasTools) Tool(pkg.Key == "nginx" ? "配置管理" : pkg.Key == "rabbitmq" ? "RabbitMQ 面板" : "数据库管理", pkg.Key == "nginx" ? "web" : pkg.Key == "rabbitmq" ? "queue" : "database", () => { Dismiss(); OpenTool(x); });
        if (x.HasConsole) Tool(pkg.Key == "nginx" ? "打开站点" : "管理控制台", "open", () => Runner.Open($"http://127.0.0.1:{(x.ConsolePort > 0 ? x.ConsolePort : x.Port)}/"));
        if (folder != null) Tool(pkg.Key == "nginx" && x.Owned ? "网站目录" : item?.DataDirectory != null ? "数据目录" : "打开目录", "folder", () => OpenPath(folder));
        if (cfg != null && pkg.Key != "nginx") Tool("编辑配置", "settings", () => EditConfig(cfg));
        if (pkg.Key == "nginx" && x.Origin == Origin.Docker && x.Running)
        {
            async void CheckConfig(bool reload)
            {
                string output = "";
                await Perform(reload ? "平滑重载 Nginx" : "检查 Nginx 配置", async p => { p("正在验证 Nginx 配置…"); output = await Nginx.Test(x, reload); },
                    () => Pop(reload ? "Nginx 已平滑重载" : "配置检查通过", Txt(output, 13, BodyInk, false, true), [Btn("返回详情", () => Details(x), "", "primary")]));
            }
            Tool("检查配置", "check", () => CheckConfig(false));
            if (x.Running) Tool("平滑重载", "refresh", () => CheckConfig(true));
        }
        Tool("查看日志", "log", async () => await InstanceLogs(x));
        if (x.Port > 0 && x.Running) Tool("测试端口", "pulse", async () => { bool ok = await NetCheck.Ping(x.Port, 1800); Toast(ok ? "本机 TCP 端口可连接" : "未能连接本机端口", !ok); });
        if (item != null && !x.Running && x.ContainerId != null)
            Tool("归档实例", "archive", () => Ask("归档 " + x.Name, "移除已停止的容器，保留数据目录、数据卷和连接信息。容器可写层中的其他改动不会保留，可从服务商店恢复。", "归档", async () => await Perform("归档实例", p => Docker.Archive(store, x)), true));
        body.Put(shortcuts);
        var buttons = new List<Button> { Btn("关闭", Dismiss) };
        if (x.Running) buttons.Add(Btn("重启", () => ControlRequest(x, "restart"), "restart"));
        buttons.Add(Btn(x.Running ? "停止服务" : "启动服务", () => ControlRequest(x, x.Running ? "stop" : "start"), x.Running ? "stop" : "start", x.Running ? "warn" : "primary"));
        Pop("服务详情", body, buttons, 565);
    }
    private async Task InstanceLogs(Instance x)
    {
        string output;
        if (x.Origin == Origin.Docker)
        {
            try { output = (await Docker.Run(["logs", "--tail", "200", x.ControlId], 15)).Require(); }
            catch (Exception e) { output = e.Message; }
        }
        else if (x.Log != null && File.Exists(x.Log)) output = Storage.Tail(x.Log);
        else output = "未找到可读的服务日志文件。以下为面板中与此服务相关的操作记录。\r\n\r\n" +
            string.Join("\r\n", store.ReadLog().Where(l => l.Contains(x.Title, StringComparison.OrdinalIgnoreCase) || l.Contains(x.Name, StringComparison.OrdinalIgnoreCase)));
        if (string.IsNullOrWhiteSpace(output)) output = "还没有日志。";
        var text = LogBox(output, 330);
        Pop(x.Title + " · 服务日志", text, [Btn("返回详情", () => Details(x)), Btn("刷新", async () => await InstanceLogs(x), "refresh", "primary")], 750);
        text.ScrollToEnd();
    }
    private static TextBox LogBox(string value, double height) => new()
    {
        Text = value,
        IsReadOnly = true,
        FontFamily = new FontFamily("Consolas, Microsoft YaHei UI"),
        Background = B("#15283A"),
        Foreground = B("#DEEBF5"),
        FontSize = 13,
        Padding = new Thickness(15),
        BorderThickness = new Thickness(0),
        AcceptsReturn = true,
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
        Height = height,
        VerticalContentAlignment = VerticalAlignment.Top
    };
}

