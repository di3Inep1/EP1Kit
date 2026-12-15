using Microsoft.Win32;
namespace EP1Kit;
public partial class MainWindow
{
    private void LogPage()
    {
        var feed = V();
        var view = Scroll(feed);
        var counts = Txt("",12,Hint);
        var levels = new ComboBox { Width=104, Height=28, MinHeight=28, FontSize=12 };
        var logs = Array.Empty<string[]>();
        string query = "";
        void Filter(string term)
        {
            query = term;
            var match = term.Trim();
            string? level = levels.SelectedIndex>0 ? levels.SelectedItem as string : null;
            feed.Children.Clear();
            int total=0;
            foreach (var parts in logs)
            {
                if ((level!=null && parts[1]!=level) || !parts.Any(p=>p.Contains(match,StringComparison.OrdinalIgnoreCase))) continue;
                var severity = Txt(parts[1],12,parts[1] switch {"错误"=>Danger,"成功"=>Green,_=>Hint});
                var copy = Symbol("copy","复制此条记录",()=>Copy(string.Join("  ", parts)),24);
                var row = Cols("156 64 * 24",Mono(parts[0],12.5,Hint),severity,
                    Txt(parts[2],12.5,BodyInk,false,true).MarginOf(0,4,8,4), copy).MarginOf(16,3,12,3);
                feed.Put(row, Rule());
                total++;
            }
            counts.Text=total==logs.Length ? $"共 {total} 条" : $"匹配 {total} / {logs.Length} 条";
            if (total==0) feed.Put(Txt(logs.Length == 0 ? "还没有操作记录。安装、启停和归档记录会出现在这里。" : "未找到匹配的记录。", 12.5, Hint, false, true).MarginOf(16, 22, 16));
            view.ScrollToTop();
        }
        bool loading=false;
        void Reload()
        {
            string? selected=levels.SelectedItem as string;
            logs=store.ReadLog().Select(s=>s.Split('\t',3)).Where(parts=>parts.Length==3).ToArray();
            var keys=logs.Select(p=>p[1]).Distinct().Prepend("所有级别").ToArray();
            loading=true;
            levels.ItemsSource=keys;
            levels.SelectedIndex=Math.Max(0,Array.IndexOf(keys,selected));
            loading=false;
            Filter(query);
        }
        levels.SelectionChanged+=(_,_)=>{if(!loading) Filter(query);};
        Actions.Put(Btn("打开日志目录", () => OpenPath(store.LogDirectory), "folder"), Btn("刷新", Reload, "refresh").MarginOf(8));
        Reload();
        var top=Pair(H(levels,counts.MarginOf(12)),Search("搜索操作记录",Filter,"",234)).MarginOf(14,0,14);
        var labels=Cols("156 64 *",Txt("时间",12,Hint),Txt("级别",12,Hint),Txt("操作内容",12,Hint)).MarginOf(16,0,12);
        Body.Content=Rows("42 1 28 1 *",top,Rule(),Box(labels,Pale,0,""),Rule(),view);
    }
    private static Border Section(string title, params UIElement[] children)
    {
        var head=Cols("a *",Txt(title,13,Green,true),Rule().Centered().MarginOf(11));
        var panel=V(head.MarginOf(0,17,0,5));panel.Put(children);
        return Box(panel,White,0,"");
    }
    private static Grid SettingRow(string name, string note, FrameworkElement control)
    {
        var row=Cols("154 * a",Txt(name,12.5,Ink,true),Txt(note,12,Hint,false,true).MarginOf(0,0,14),control);
        row.MinHeight=32;
        return row.MarginOf(0,6,0,6);
    }
    private FrameworkElement EnvironmentContent()
    {
        var content = V();
        var action = engine.Ready ? Btn("打开 Docker Desktop", () => OpenDesktop(), "open") : Btn(Docker.Installed ? "启动引擎" : "准备运行环境", Setup, "bolt", "primary");
        var status = H(Badge(engine.Message, engine.Ready, !engine.Ready), Txt(engine.Ready ? "Linux 容器  ·  " + engine.Version : "", 12, Hint).MarginOf(12));
        var machine = Environment.OSVersion.Version;
        bool admin = Native.IsAdministrator();
        var detail = V(Pair(status, action).MarginOf(0,3),
            Txt("服务运行在本机 Linux 容器内，所需依赖随镜像提供。RabbitMQ 镜像包含 Erlang 和管理控制台。",12,Hint,false,true).MarginOf(0,6,0,10));
        if (!engine.Ready) detail.Put(HintBar(EngineNotice, true).MarginOf(0, 0, 0, 12));
        detail.Put(Rule(), SettingRow("安装帮助", "查看 Docker Desktop 的 Windows 安装要求。", Btn("官方指南", () => Runner.Open("https://docs.docker.com/desktop/setup/install/windows-install/"), "open", "link")));
        content.Put(Section("Docker 运行环境", detail), Section("本机信息",
            DataRow("主机名", Environment.MachineName),
            DataRow("操作系统", $"Windows {(machine.Build >= 22000 ? "11" : "10")}  ·  {machine.Build}  ·  {(Environment.Is64BitOperatingSystem ? "x64" : "x86")}"),
            DataRow("当前权限", admin ? "管理员" : "普通用户，启停 Windows 服务时可能需要授权"),
            DataRow("系统服务", $"已读取 {windows.Count} 个 Windows 服务，已接入 {services.Count(x => x.Origin == Origin.Windows)} 个"),
            DataRow("运行时", ".NET " + Environment.Version + "  ·  Windows Desktop")));
        content.Put(WorkspacePanel());
        return Scroll(content.MarginOf(18,0,18,16));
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
        var path = Mono(store.Root,13.5,Ink,true).Tip(store.Root);
        var actions = H(Btn("打开目录", () => OpenPath(store.Root), "open","link").MarginOf(0,0,8), Btn("更改目录", WorkspaceDialog, "folder"));
        var title = Cols("154 * a", Txt("配置与数据位置",12.5,Ink,true), path.MarginOf(0,0,12), actions);
        var parts = H();
        foreach (var (name, dir) in new[] { ("服务数据", "data"), ("网站", "sites"), ("配置", "config"), ("操作日志", "logs") })
        {
            string location = Path.Combine(store.Root, dir);
            parts.Put(Btn(name,()=>OpenPath(location),"folder","link",28).Tip(location).MarginOf(0,0,10));
        }
        return Section("工作目录",title.MarginOf(0,7,0,7),Rule(),
            Cols("147 *",Txt("快速打开",12.5,Ink,true),parts).MarginOf(0,5,0,3));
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

