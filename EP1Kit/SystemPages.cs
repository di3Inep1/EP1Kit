using Microsoft.Win32;
namespace EP1Kit;
public partial class MainWindow
{
    private void LogPage()
    {
        Actions.Put(Btn("打开日志目录", () => OpenPath(store.LogDirectory), "folder"), Btn("刷新", DrawPage, "refresh").MarginOf(10));
        var feed = V();
        var view = Scroll(feed);
        var logs = store.ReadLog();
        void Filter(string term)
        {
            feed.Children.Clear();
            foreach (var entry in logs.Where(s => s.Contains(term.Trim(), StringComparison.OrdinalIgnoreCase)))
            {
                var parts = entry.Split('\t', 3);
                if (parts.Length != 3) continue;
                var level = Txt(parts[1], 12, parts[1] == "错误" ? Danger : parts[1] == "成功" ? Green : Hint, true);
                feed.Put(Rule(), Cols("166 62 *", Mono(parts[0], 13, Hint), level, Txt(parts[2], 13, BodyInk, false, true)).MarginOf(20, 13, 20, 13));
            }
            if (feed.Children.Count == 0) feed.Put(Txt(logs.Length == 0 ? "还没有操作记录。安装、启停和归档记录会出现在这里。" : "未找到匹配的记录。", 13, Hint, false, true).MarginOf(20, 28, 20));
            view.ScrollToTop();
        }
        Filter("");
        var top = Pair(Txt("本机操作记录", 15, Ink, true), Search("搜索操作记录", Filter)).MarginOf(20, 14, 20, 14);
        var labels = Pad(Cols("166 62 *", Txt("时间", 12, Hint), Txt("级别", 12, Hint), Txt("操作内容", 12, Hint)), 20, 10);
        Body.Content = Box(Rows("a a *", top, Box(labels, Pale, 0, ""), view), White, 12);
    }
    private static Border Section(string title, params UIElement[] children)
    {
        var panel = V(Txt(title, 15, Ink, true).MarginOf(0, 0, 0, 12)); panel.Put(children);
        var card = Box(panel, White, 12, Line); card.Padding = new Thickness(20, 16, 20, 16);
        return card.MarginOf(0, 0, 0, 13);
    }
    private static Grid SettingRow(string name, string note, FrameworkElement control)
    {
        return Pair(V(Txt(name, 13, Ink, true), Txt(note, 12, Hint, false, true).MarginOf(0, 5, 15)).Centered(), control).MarginOf(0, 8, 0, 8);
    }
    private FrameworkElement EnvironmentContent()
    {
        var content = V();
        var action = engine.Ready ? Btn("打开 Docker Desktop", () => OpenDesktop(), "open") : Btn(Docker.Installed ? "启动引擎" : "准备运行环境", Setup, "bolt", "primary");
        var status = H(Badge(engine.Message, engine.Ready, !engine.Ready), Txt(engine.Ready ? "Linux 容器  ·  " + engine.Version : "", 12, Hint).MarginOf(12));
        var machine = Environment.OSVersion.Version;
        bool admin = Native.IsAdministrator();
        var detail = V(Pair(status, action), Txt("新装实例使用本机 Docker 引擎。镜像会带上各服务所需的运行库，RabbitMQ 包含 Erlang 和 Web 管理控制台。", 13, BodyInk, false, true).MarginOf(0, 15, 0, 14));
        if (!engine.Ready) detail.Put(HintBar(EngineNotice, true).MarginOf(0, 0, 0, 12));
        detail.Put(Rule(), SettingRow("安装帮助", "查看 Docker Desktop 的 Windows 安装要求。", Btn("官方指南", () => Runner.Open("https://docs.docker.com/desktop/setup/install/windows-install/"), "open", "link")));
        content.Put(Section("Docker 运行环境", detail), Section("本机信息",
            DataRow("主机名", Environment.MachineName),
            DataRow("操作系统", $"Windows {(machine.Build >= 22000 ? "11" : "10")}  ·  {machine.Build}  ·  {(Environment.Is64BitOperatingSystem ? "x64" : "x86")}"),
            DataRow("当前权限", admin ? "管理员" : "普通用户，启停 Windows 服务时可能需要授权"),
            DataRow("系统服务", $"已读取 {windows.Count} 个 Windows 服务，已接入 {services.Count(x => x.Origin == Origin.Windows)} 个"),
            DataRow("运行时", ".NET " + Environment.Version + "  ·  Windows Desktop")));
        content.Put(WorkspacePanel());
        return Scroll(content);
    }
    private void OpenDesktop()
    {
        if (File.Exists(Docker.Desktop)) Runner.Open(Docker.Desktop);
        else Toast("未找到 Docker Desktop，请检查安装位置。", true);
    }
    private void Setup()
    {
        async void Start() => await Perform("准备运行环境", p => Docker.Prepare(p, true));
        if (!Docker.Installed) Ask("准备 Docker 运行环境", "将检查或安装 WSL，再通过 WinGet 安装 Docker Desktop。可能需要管理员授权、重启或完成 Docker 的首次许可提示。", "继续安装", Start);
        else Start();
    }
    private Border WorkspacePanel()
    {
        var path = Txt(store.Root, 15, Ink, true).Tip(store.Root);
        var folder = Box(Glyph("folder", 22, Green), Light, 10, ""); folder.Width = folder.Height = 43;
        var actions = H(Btn("打开目录", () => OpenPath(store.Root), "open").MarginOf(0, 0, 9), Btn("更改目录", WorkspaceDialog, "folder", "primary"));
        var title = Cols("57 * a", folder.Left(), V(path, Txt("配置、日志和新实例文件的保存位置", 12, Hint).MarginOf(0, 4)).Centered(), actions);
        var parts = new UniformGrid { Columns = 4, Rows = 1 }.MarginOf(-4, 0, -4);
        foreach (var (name, dir) in new[] { ("服务数据", "data"), ("网站", "sites"), ("配置", "config"), ("操作日志", "logs") })
        {
            string location = Path.Combine(store.Root, dir);
            var b = Btn("", () => OpenPath(location), "", "flat", 43); b.Width = double.NaN;
            b.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            b.Padding = new Thickness(11, 0, 10, 0);
            b.Content = Pair(H(Glyph("folder", 15, Green).MarginOf(0, 0, 8), Txt(name, 12, BodyInk)), Txt(dir, 11, Hint));
            b.Background = B(Pale);
            b.Tip(location); parts.Put(b.MarginOf(4, 0, 4));
        }
        return Section("工作目录", title.MarginOf(0, 0, 0, 16), parts);
    }
    private void WorkspaceDialog()
    {
        var path = Input(store.Root, 235);
        var status = Txt("", 12, Danger, false, true);
        status.Visibility = Visibility.Collapsed;
        void Browse()
        {
            var picker = new OpenFolderDialog { Title = "选择新的 EP1Kit 工作目录", Multiselect = false, InitialDirectory = Directory.Exists(path.Text) ? path.Text : store.Root };
            if (picker.ShowDialog(this) == true) path.Text = picker.FolderName;
        }
        var body = V(Txt("新工作目录", 12, BodyInk, true).MarginOf(0, 0, 0, 8),
            Cols("* 10 a", path, new Border(), Btn("浏览", Browse, "folder")), status.MarginOf(0, 8),
            Txt("请选择空文件夹或新路径。EP1Kit 会复制配置、偏好与日志，历史备份保留在原目录。", 12, Hint, false, true).MarginOf(0, 10),
            HintBar("新实例使用新目录，已安装的实例继续使用原路径。要搬迁已有数据，请先停止并归档实例，再到「服务商店 → 归档」复制数据。").MarginOf(0, 16));
        async void Change()
        {
            string dest;
            try
            {
                dest = Storage.Normalize(path.Text);
                if (Storage.Equal(dest, store.Root)) { Dismiss(); return; }
            }
            catch (Exception ex) { status.Text = ex.Message; status.Visibility = Visibility.Visible; return; }
            await Perform("更改工作目录", async report =>
            {
                report("检查写入权限并复制配置和日志…");
                await Task.Run(() => store.ChangeRoot(dest));
            }, () => { DrawPage(); }, "工作目录已更改为 " + dest);
        }
        Pop("更改工作目录", body, [Btn("取消", Dismiss), Btn("保存并切换", Change, "check", "primary")], 565);
    }
}

