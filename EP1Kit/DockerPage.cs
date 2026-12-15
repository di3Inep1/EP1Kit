namespace EP1Kit;

public partial class MainWindow
{
    private string dockerTab = "containers", dockerFilter = "";
    private int dockerState, dockerRead;
    private bool showManaged;
    private bool? searchExpansion;
    private Grid? dockerHeader;
    private DockerInventory? inventory;
    private ContentControl? dockerRows;
    private TextBlock? dockerSummary, dockerCount, imageCount;

    private void DockerPage()
    {
        bool ready = engine.Ready;
        Actions.Put(Btn(ready ? "刷新" : "重新检测", async () => await RefreshAll(true), "refresh"));
        if (ready)
            Actions.Put(Btn("拉取镜像", PullDialog, "install").MarginOf(7), Btn("创建容器", () => CreateDialog(), "plus", "primary").MarginOf(7));
        string current = ready ? dockerTab : "runtime";
        var tabs = H();
        foreach (var (key, name, icon) in new[] { ("containers","容器","box"), ("images","镜像","layers"), ("terminal","终端","terminal"), ("runtime","运行环境","engine") })
        {
            bool active = current == key;
            var button = StripTab(name, () => {
                if (key=="terminal") { Navigate("terminal"); return; }
                dockerTab = key; dockerFilter = ""; dockerState = 0; DrawPage();
            }, active, icon);
            button.Tag=key;
            if (key != "runtime")
            {
                var number = Txt("", 12, active ? Green : Hint, true).MarginOf(6);
                ((StackPanel)button.Content).Put(number);
                if (key == "containers") dockerCount = number;
                else if (key == "images") imageCount = number;
                else terminalCount = number;
                button.IsEnabled = ready || key=="terminal";
            }
            tabs.Put(button);
        }
        UpdateDockerCounts();
        if (!ready || current == "runtime")
        {
            Body.Content = Rows("40 1 *", InventoryToolbar(tabs,new Border()), Rule(), EnvironmentContent());
            return;
        }
        bool containers = current == "containers";
        var search = Search(containers ? "搜索容器、镜像或端口" : "搜索仓库、标签或 ID", text => { dockerFilter = text; searchExpansion = null; DrawDockerRows(); }, dockerFilter, 204);
        var filters = H();
        if (containers)
        {
            var state = new ComboBox { ItemsSource = new[] { "全部状态", "运行中", "未运行" }, SelectedIndex = dockerState, Width = 104, MinHeight = 28, Height = 28, FontSize = 12 };
            state.SelectionChanged += (_, _) => { dockerState = state.SelectedIndex; DrawDockerRows(); };
            filters.Put(state.MarginOf(0, 0, 8));
        }
        filters.Put(search);
        dockerHeader = containers
            ? ContainerLine(Txt("容器名称",12,Hint), Txt("镜像",12,Hint), Txt("状态",12,Hint), Txt("端口映射",12,Hint), Txt("来源",12,Hint), Txt("操作",12,Hint).MarginOf(7))
            : ImageLine(Txt("镜像仓库",12,Hint), Txt("标签",12,Hint), Txt("镜像 ID",12,Hint), Txt("大小",12,Hint), Txt("创建日期",12,Hint), Txt("操作",12,Hint).MarginOf(7));
        dockerRows = new ContentControl { HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch };
        dockerSummary = Txt("", 12, Hint);
        Body.Content = Rows("40 30 * 1 32", InventoryToolbar(tabs,filters), InventoryHeader(dockerHeader),
            dockerRows, Rule(), dockerSummary.MarginOf(16,0,12));
        if (inventory == null) dockerRows.Content = Loading("正在读取本机 Docker…");
        else DrawDockerRows();
        _ = LoadDocker();
    }
    private void UpdateDockerCounts()
    {
        if (terminalCount!=null) terminalCount.Text=terminalTabs.Count.ToString();
        if (dockerCount != null) dockerCount.Text = engine.Ready ? inventory?.Containers.Count.ToString() ?? "" : "";
        if (imageCount != null) imageCount.Text = engine.Ready ? inventory?.Images.Count.ToString() ?? "" : "";
    }
    private async Task LoadDocker()
    {
        int ticket = ++dockerRead, epoch = toolEpoch;
        bool Current() => !closed && page == "engine" && epoch == toolEpoch && ticket == dockerRead && dockerTab is "containers" or "images";
        try
        {
            var data = await DockerManager.Read(Opt);
            if (!Current()) return;
            inventory = data; DrawDockerRows();
        }
        catch (Exception ex)
        {
            if (!Current() || dockerRows == null) return;
            inventory = null; UpdateDockerCounts();
            if (dockerSummary != null) dockerSummary.Text = "未能读取本机 Docker";
            dockerRows.Content = V(HintBar(App.ErrorMessage(ex), true), Btn("重新检测", async () => await RefreshAll(true), "refresh").Left().MarginOf(0, 13)).MarginOf(18, 18, 18);
        }
    }
    private static Grid ContainerLine(params UIElement[] items) => Cols("1.6* 1.55* 86 1.15* 78 186", items);
    private static Grid ImageLine(params UIElement[] items) => Cols("1.65* 1.35* 110 86 105 104", items);
    private void DrawDockerRows()
    {
        if (inventory == null || dockerRows == null || dockerSummary == null || dockerHeader == null) return;
        UpdateDockerCounts();
        string term = dockerFilter.Trim();
        var list = V();
        var old = (dockerRows.Content as ScrollViewer)?.VerticalOffset ?? 0;
        if (dockerTab == "containers")
        {
            var all = inventory.Containers;
            var rows = all.Where(x => (dockerState == 0 || (dockerState == 1) == x.Running) &&
                $"{x.Name} {x.Image} {x.Id} {x.Source} {x.Project} {string.Join(" ", x.Ports)}".Contains(term, StringComparison.OrdinalIgnoreCase)).ToArray();
            var regular = rows.Where(x => !x.Service).ToArray();
            var managed = rows.Where(x => x.Service).ToArray();
            dockerSummary.Text = $"共 {all.Count} 个容器  ·  {all.Count(i => i.Running)} 个运行中" +
                (term.Length > 0 || dockerState != 0 ? $"  ·  匹配 {rows.Length} 个" : "");
            foreach (var row in regular) list.Put(ContainerItem(row));
            if (regular.Length == 0)
                list.Put(Txt(term.Length > 0 || dockerState != 0 ? "没有匹配的普通容器" : "暂无其他容器，可从本机镜像创建。", 13, Hint).MarginOf(20, 23, 20, 23));
            if (managed.Length > 0)
            {
                bool expanded = term == "" ? showManaged : searchExpansion ?? true;
                var fold = Btn("", () =>
                {
                    if (dockerFilter.Trim() != "") searchExpansion = !expanded;
                    else showManaged = !showManaged;
                    DrawDockerRows();
                }, "", "flat", 34);
                fold.Width = double.NaN; fold.Padding = new Thickness(15,0,16,0); fold.Background = B(Pale);
                fold.HorizontalContentAlignment = HorizontalAlignment.Stretch;
                fold.Content = Pair(H(Glyph(expanded ? "down" : "right", 15, BodyInk).MarginOf(0, 0, 9),
                    Txt("EP1Kit 服务容器", 13, BodyInk, true), Txt($"  ({managed.Length})", 12, Hint)),
                    Txt($"{managed.Count(r => r.Running)} 个运行中", 12, Hint));
                fold.Tip(expanded ? "收起 EP1Kit 服务容器" : "展开 EP1Kit 服务容器");
                list.Put(fold);
                if (expanded) foreach (var row in managed) list.Put(ContainerItem(row));
            }
        }
        else
        {
            var filtered = inventory.Images.Where(i => (i.Reference + " " + i.Id).Contains(term, StringComparison.OrdinalIgnoreCase)).ToArray();
            dockerSummary.Text = $"共 {inventory.Images.Count} 条本机镜像记录" + (term != "" ? $"  ·  匹配 {filtered.Length} 条" : "");
            foreach (var image in filtered)
            {
                var name = Cols("28 *", Glyph("layers",18,Hint).Left(), Txt(image.Repository,13,Ink,true).Tip(image.Reference).MarginOf(0,0,10));
                var row = ImageLine(name, Mono(image.Tag,12.5).MarginOf(0,0,10).Tip(image.Tag), Mono(image.ShortId,12.5,Hint).Tip(image.Id),
                    Mono(image.Size,12.5).Tip(image.Size), Txt(image.Date,12,BodyInk),
                    H(Btn("创建", () => CreateDialog(image.Reference), "plus", "link", 28), Symbol("copy", "复制镜像名", () => Copy(image.Reference), 28).MarginOf(4)));
                list.Put(InventoryRow(row));
            }
            if (filtered.Length == 0) list.Put(Txt("没有匹配的镜像，可使用右上角的「拉取镜像」。", 13, Hint).MarginOf(20, 24));
        }
        dockerRows.Content=InventoryScroll(list,dockerHeader,old);
    }
    private Border ContainerItem(ContainerRow x)
    {
        var name = Cols("28 *", Glyph("box",18,x.Service?Green:Hint).Left(),Txt(x.Name,13,Ink,true).MarginOf(0,0,10));
        name.Tip(x.Name + "\n" + x.Image + "\n查看容器详情"); name.Background = Brushes.Transparent;
        name.Cursor = Cursors.Hand; name.MouseLeftButtonUp += (_, _) => ContainerDetails(x);
        var image = Mono(x.Image,12.5,BodyInk).MarginOf(0,0,12).Tip(x.Image);
        var status = Badge(x.Standby && !x.Running ? "备用" : x.Status, x.Running, x.State is "dead" or "paused" or "restarting");
        var ports = Mono(x.Ports.Length == 0 ? "—" : x.Ports[0] + (x.Ports.Length > 1 ? $" +{x.Ports.Length - 1}" : ""), 12.5).MarginOf(0, 0, 8);
        if (x.Bindings.Length > 0) ports.Tip(string.Join("\n", x.Bindings));
        var src = Txt(x.Source, 12, BodyInk).MarginOf(0,0,5).Tip(x.Project.Length > 0 ? "Compose 项目  " + x.Project : x.Source);
        bool stop = x.Running || x.State == "restarting";
        var control = Btn(stop ? "停止" : x.State == "paused" ? "恢复" : "启动", () => DockerAction(x, stop ? "stop" : "start"),
            stop ? "stop" : "start", stop ? "flat" : "link", 28);
        control.Width = 63;
        control.IsEnabled = stop || (!x.Standby && x.State is "created" or "paused" or "exited");
        if (x.Standby) control.Tip("备用版本请在服务管理页切换");
        var restart = Symbol("restart", "重启容器", () => DockerAction(x, "restart"), 28).MarginOf(4);
        restart.IsEnabled = x.Running && !x.Standby;
        var terminal = Btn("终端", () => TerminalDialog(x), "", "link", 28);
        terminal.Tag=x;
        terminal.IsEnabled = x.Running;
        terminal.Tip(x.Running ? "打开容器终端" : "请先启动容器");
        var actions = H(control, restart, Btn("日志", async () => await ContainerLogs(x), "", "link", 28), terminal);
        return InventoryRow(ContainerLine(name, image, status, ports, src, actions));
    }
}

