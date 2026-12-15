namespace EP1Kit;

public partial class MainWindow
{
    private void DockerAction(ContainerRow row, string op)
    {
        var label = op == "start" && row.State == "paused" ? "恢复" : OpName(op);
        async void Run() => await Perform(label + "容器 " + row.Name, async report =>
        {
            report("正在" + label + " " + row.Name + "…");
            await DockerManager.Control(Opt, row, op);
        });
        if (op == "start") Run();
        else Ask(label + "容器", $"确定{label} {row.Name} 吗？正在使用此容器的应用会断开连接。", "确认" + label, Run, op == "stop");
    }
    private void ContainerDetails(ContainerRow row)
    {
        var info = V(Pair(Txt(row.Name, 16, Ink, true).Tip(row.Name), Badge(row.Status, row.Running)), Rule().MarginOf(0, 15, 0, 12),
            DataRow("容器 ID", row.Id, () => Copy(row.Id), true),
            DataRow("镜像", row.Image, () => Copy(row.Image)), DataRow("来源", row.Project.Length > 0 ? "Compose  ·  " + row.Project : row.Source),
            DataRow("创建时间", row.Created), DataRow("重启策略", row.Policy == "no" ? "不自动重启" : row.Policy));
        if (row.Bindings.Length == 0) info.Put(DataRow("端口映射", "无"));
        else foreach (string port in row.Bindings) info.Put(DataRow("端口映射", port, () => Copy(port), true));
        if (row.Standby) info.Put(HintBar("此容器保留了其他版本的数据。请从「服务管理」切换对应服务的版本。").MarginOf(0, 14));
        var buttons = new List<Button> { Btn("关闭", Dismiss), Btn("查看日志", async () => await ContainerLogs(row), "log") };
        if (row.Running) buttons.Add(Btn("打开终端", () => TerminalDialog(row), "terminal", "primary"));
        Pop("容器详情", info, buttons, 555);
    }
    private async Task ContainerLogs(ContainerRow row)
    {
        var logs = LogBox("正在读取日志…", 332);
        int attempt = 0;
        async Task Read()
        {
            int ticket = ++attempt;
            try
            {
                var current = await DockerManager.Current(Opt, row);
                var result = (await Docker.Run(["logs", "--tail", "200", current.Id], 20)).Require();
                if (ticket != attempt) return;
                logs.Text = string.IsNullOrWhiteSpace(result) ? "还没有日志输出。" : result;
                logs.ScrollToEnd();
            }
            catch (Exception e) { if (ticket == attempt) logs.Text = App.ErrorMessage(e); }
        }
        Pop("容器日志  ·  " + row.Name, V(Txt("最近 200 行", 12, Hint).MarginOf(0, 0, 0, 9), logs),
            [Btn("关闭", Dismiss), Btn("刷新", async () => await Read(), "refresh", "primary")], 768);
        await Read();
    }
    private void PullDialog()
    {
        var reference = Input("", 320);
        var warning = Txt("", 12, Danger, false, true);
        async void Pull()
        {
            string image;
            try { image = DockerManager.ImageReference(reference.Text); }
            catch (Exception ex) { warning.Text = ex.Message; return; }
            using var cancel = new CancellationTokenSource();
            await Perform("拉取镜像 " + image, p => DockerManager.Pull(image, p, cancel.Token),
                () => { dockerTab = "images"; dockerFilter = ""; DrawPage(); }, "已拉取 " + image, download: cancel);
        }
        reference.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; Pull(); } };
        Pop("拉取镜像", V(Field("镜像名称与标签", reference),
            Txt("例如 nginx:alpine、redis:7.4 或 registry.example.com/team/app:1.0", 12, Hint, false, true).MarginOf(0, 8),
            warning.MarginOf(0, 4), HintBar("镜像会保存到本机 Docker 引擎。私有仓库使用本机 Docker 的登录状态。").MarginOf(0, 12)),
            [Btn("取消", Dismiss), Btn("开始拉取", Pull, "install", "primary")], 530);
        Dispatcher.InvokeAsync(() => reference.Focus());
    }
    private void CreateDialog(string image = "")
    {
        var name = Input("", 128); var reference = Input(image, 320);
        var ports = Input("", 256);
        var local = new ComboBox { ItemsSource = new[] { "选择本机镜像" }.Concat(inventory?.Images.Select(i => i.Reference) ?? []).ToArray(),
            SelectedIndex = 0, Height = 37, MaxDropDownHeight = 220 };
        local.SelectionChanged += (_, _) => { if (local.SelectedIndex > 0) reference.Text = (string)local.SelectedItem; };
        var run = Check("创建后立即启动", true);
        var auto = Check("随 Docker 引擎启动", false);
        var vars = Input("", 16384); vars.Height = 78; vars.AcceptsReturn = true;
        vars.VerticalContentAlignment = VerticalAlignment.Top; vars.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        var volumes = Input("", 1024); var command = Input("", 4096);
        var extra = V(Field("环境变量（每行一组 KEY=value）", vars),
            Field("命名卷（例如 app-data:/data，多个用逗号分隔）", volumes).MarginOf(0, 12),
            Field("启动命令（可选，在容器内通过 /bin/sh -c 执行）", command).MarginOf(0, 12)).MarginOf(0, 9);
        extra.Visibility = Visibility.Collapsed;
        var advanced = Btn("高级选项", () => extra.Visibility = extra.IsVisible ? Visibility.Collapsed : Visibility.Visible, "settings", "link", 30).Left();
        var error = Txt("", 12, Danger, false, true);
        error.Visibility = Visibility.Collapsed;
        async void Create()
        {
            var plan = new ContainerPlan(name.Text.Trim(), reference.Text.Trim(), ports.Text, vars.Text,
                volumes.Text, command.Text.Trim(), auto.IsChecked == true, run.IsChecked == true);
            try
            {
                DockerManager.Validate(plan);
                if (Opt.Installs.Any(i => i.Name == plan.Name)) throw new ArgumentException("这个名称已由 EP1Kit 服务或归档保留，请另取名称。");
            }
            catch (Exception ex) { error.Text = ex.Message; error.Visibility = Visibility.Visible; error.BringIntoView(); return; }
            using var cancel = new CancellationTokenSource();
            string id = "";
            await Perform("创建容器 " + plan.Name, async report => id = await DockerManager.Create(plan, report, cancel.Token),
                () =>
                {
                    dockerTab = "containers"; dockerState = 0; dockerFilter = "";
                    inventory = null; DrawPage();
                    store.Write("已创建本机容器 " + id[..12], "成功");
                }, "容器已创建", download: cancel);
        }
        var form = V(Cols("1.2* 12 *", Field("镜像名称与标签", reference), new Border(), Field("本机镜像", local)),
            Txt("可直接输入 nginx:alpine 等镜像名，缺少时会自动拉取。", 12, Hint).MarginOf(0, 7),
            Field("容器名称（可选，留空自动生成）", name).MarginOf(0, 15),
            Field("TCP 端口映射（可选）", ports).MarginOf(0, 15),
            Txt("本机端口:容器端口，例如 8080:80, 8443:443。仅监听 127.0.0.1。", 12, Hint).MarginOf(0, 7),
            H(run, auto.MarginOf(28)).MarginOf(0, 17), Rule().MarginOf(0, 17, 0, 5), advanced, extra,
            error.MarginOf(0, 5), HintBar("新容器显示在普通容器列表中，不会加入 EP1Kit 的专用服务面板。").MarginOf(0, 7));
        Pop("创建容器", form, [Btn("取消", Dismiss), Btn("确认创建", Create, "plus", "primary")], 588);
    }
}

