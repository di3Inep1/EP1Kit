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
        if (!OnTerminalPage) Actions.Put(Btn(ready ? "刷新" : "重新检测", async () => await RefreshAll(true), "refresh"));
        if (ready && !OnTerminalPage)
            Actions.Put(Btn("拉取镜像", PullDialog, "install").MarginOf(9), Btn("创建容器", () => CreateDialog(), "plus", "primary").MarginOf(9));
        string current = ready || OnTerminalPage ? dockerTab : "runtime";
        var tabs = H();
        foreach (var (key, name, icon) in new[] { ("containers","容器","box"), ("images","镜像","layers"), ("terminal","终端","terminal"), ("runtime","运行环境","engine") })
        {
            bool active = current == key;
            var button = Btn(name, () => { dockerTab = key; dockerFilter = ""; dockerState = 0; DrawPage(); }, icon, active ? "soft" : "flat", 34);
            button.Tag=key;
            if (key != "runtime")
            {
                var number = Txt("", 12, active ? Green : Hint, true).MarginOf(6);
                ((StackPanel)button.Content).Put(number);
                if (key == "containers") dockerCount = number;
                else if (key == "images") imageCount = number;
                else terminalCount = number;
                button.IsEnabled = ready || key=="terminal" && terminalTabs.Count>0;
            }
            tabs.Put(button.MarginOf(0, 0, 9));
        }
        var connection = H(Dot(ready ? "#17AB85" : "#DA9037", 7).MarginOf(0, 0, 7),
            Txt(ready ? "本机引擎  ·  Linux " + engine.Version : engine.Message, 12, Hint));
        var top = Pair(tabs, connection).MarginOf(0, 0, 3, 15);
        UpdateDockerCounts();
        if (OnTerminalPage)
        {
            Body.Content=Rows("a *",top,new Border());
            ShowTerminalDeck();
            return;
        }
        if (!ready || current == "runtime")
        {
            UpdateDockerCounts();
            Body.Content = Rows("a *", top, EnvironmentContent());
            return;
        }
        bool containers = current == "containers";
        var search = Search(containers ? "搜索容器、镜像或端口" : "搜索仓库、标签或 ID", text => { dockerFilter = text; searchExpansion = null; DrawDockerRows(); }, dockerFilter, 208);
        var filters = H();
        if (containers)
        {
            var state = new ComboBox { ItemsSource = new[] { "全部状态", "运行中", "未运行" }, SelectedIndex = dockerState, Width = 105, MinHeight = 34, Height = 34 };
            state.SelectionChanged += (_, _) => { dockerState = state.SelectedIndex; DrawDockerRows(); };
            filters.Put(state.MarginOf(0, 0, 10));
        }
        filters.Put(search);
        var title = Pair(Txt(containers ? "本机容器" : "本机镜像", 15, Ink, true), filters).MarginOf(19, 13, 19, 13);
        var head = containers ? ContainerLine(Txt("名称 / 镜像",12,Hint), Txt("状态",12,Hint), Txt("端口映射",12,Hint), Txt("来源",12,Hint), Txt("操作",12,Hint).MarginOf(5))
            : ImageLine(Txt("镜像仓库 / ID",12,Hint), Txt("标签",12,Hint), Txt("大小",12,Hint), Txt("创建日期",12,Hint), Txt("操作",12,Hint));
        dockerHeader = head;
        var header = Box(head, Pale, 0, ""); header.Height = 38; header.BorderThickness = new Thickness(0, 1, 0, 1); header.BorderBrush = B("#E9EEF3");
        dockerRows = new ContentControl { HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch };
        dockerSummary = Txt("", 12, Hint);
        var bottom = Pair(dockerSummary, Btn("运行环境", () => { dockerTab = "runtime"; DrawPage(); }, "settings", "link", 30)).MarginOf(19, 0, 12);
        Body.Content = Rows("a *", top, Box(Rows("a a * 1 44", title, header, dockerRows, Rule(), bottom), White, 12));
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
    private static Grid ContainerLine(params UIElement[] items) => Cols("2.5* 1.02* 1.38* 1.04* 196", items).MarginOf(19, 0, 12);
    private static Grid ImageLine(params UIElement[] items) => Cols("2.25* 1.65* .9* 1.12* 106", items).MarginOf(19, 0, 12);
    private void DrawDockerRows()
    {
        if (inventory == null || dockerRows == null || dockerSummary == null) return;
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
            foreach (var row in regular) list.Put(ContainerItem(row), Rule().MarginOf(19, 0, 18));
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
                }, "", "flat", 44);
                fold.Width = double.NaN; fold.Padding = new Thickness(17, 0, 20, 0); fold.Background = B("#F7FAFC");
                fold.HorizontalContentAlignment = HorizontalAlignment.Stretch;
                fold.Content = Pair(H(Glyph(expanded ? "down" : "right", 15, BodyInk).MarginOf(0, 0, 9),
                    Txt("EP1Kit 服务容器", 13, BodyInk, true), Txt($"  ({managed.Length})", 12, Hint)),
                    Txt($"{managed.Count(r => r.Running)} 个运行中", 12, Hint));
                fold.Tip(expanded ? "收起 EP1Kit 服务容器" : "展开 EP1Kit 服务容器");
                list.Put(fold);
                if (expanded) foreach (var row in managed) list.Put(ContainerItem(row), Rule().MarginOf(19, 0, 18));
            }
        }
        else
        {
            var filtered = inventory.Images.Where(i => (i.Reference + " " + i.Id).Contains(term, StringComparison.OrdinalIgnoreCase)).ToArray();
            dockerSummary.Text = $"共 {inventory.Images.Count} 条本机镜像记录" + (term != "" ? $"  ·  匹配 {filtered.Length} 条" : "");
            foreach (var image in filtered)
            {
                var labels = V(Txt(image.Repository, 13.5, Ink, true).Tip(image.Reference), Mono(image.ShortId, 12, Hint).MarginOf(0, 3)).Centered();
                var icon = Box(Glyph("layers", 18, "#4778CD"), "#EDF4FE", 8, ""); icon.Width = icon.Height = 34;
                var name = Cols("45 *", icon.Left().Centered(), labels.MarginOf(0, 0, 10));
                var row = ImageLine(name, Txt(image.Tag, 12.5, BodyInk).MarginOf(0, 0, 10).Tip(image.Tag), Mono(image.Size,13), Txt(image.Date,12,Hint),
                    H(Btn("创建", () => CreateDialog(image.Reference), "plus", "start", 30), Symbol("copy", "复制镜像名", () => Copy(image.Reference), 29).MarginOf(4)));
                row.Height = 63; list.Put(row, Rule().MarginOf(19, 0, 18));
            }
            if (filtered.Length == 0) list.Put(Txt("没有匹配的镜像，可使用右上角的「拉取镜像」。", 13, Hint).MarginOf(20, 24));
        }
        var scroll = Scroll(list);
        void AlignHeader()
        {
            if (dockerHeader == null || dockerRows.Content != scroll || scroll.ViewportWidth <= 0) return;
            dockerHeader.MarginOf(19, 0, 12 + Math.Max(0, scroll.ActualWidth - scroll.ViewportWidth));
        }
        scroll.ScrollChanged += (_, _) => AlignHeader();
        scroll.Loaded += (_, _) => AlignHeader();
        dockerRows.Content = scroll;
        if (old > 0) scroll.ScrollToVerticalOffset(old);
    }
    private Grid ContainerItem(ContainerRow x)
    {
        var mark = Box(Glyph("box", 19, x.Service ? Green : "#4778CD"), x.Service ? Light : "#EDF4FE", 9, "");
        mark.Width = mark.Height = 35;
        var name = Cols("46 *", mark.Left().Centered(), V(Txt(x.Name, 13.5, Ink, true), Txt(x.Image, 11.5, Hint).MarginOf(0, 3)).Centered().MarginOf(0, 0, 9));
        name.Tip(x.Name + "\n" + x.Image + "\n查看容器详情"); name.Background = Brushes.Transparent;
        name.Cursor = Cursors.Hand; name.MouseLeftButtonUp += (_, _) => ContainerDetails(x);
        var status = Badge(x.Standby && !x.Running ? "备用" : x.Status, x.Running, x.State is "dead" or "paused" or "restarting");
        var ports = Mono(x.Ports.Length == 0 ? "—" : x.Ports[0] + (x.Ports.Length > 1 ? $" +{x.Ports.Length - 1}" : ""), 12.5).MarginOf(0, 0, 8);
        if (x.Bindings.Length > 0) ports.Tip(string.Join("\n", x.Bindings));
        var src = Txt(x.Source, 12, BodyInk).Tip(x.Project.Length > 0 ? "Compose 项目  " + x.Project : x.Source);
        bool stop = x.Running || x.State == "restarting";
        var control = Btn(stop ? "停止" : x.State == "paused" ? "恢复" : "启动", () => DockerAction(x, stop ? "stop" : "start"),
            stop ? "stop" : "start", stop ? "normal" : "start", 29);
        control.Width = 66;
        control.IsEnabled = stop || (!x.Standby && x.State is "created" or "paused" or "exited");
        if (x.Standby) control.Tip("备用版本请在服务管理页切换");
        var restart = Symbol("restart", "重启容器", () => DockerAction(x, "restart"), 28).MarginOf(4);
        restart.IsEnabled = x.Running && !x.Standby;
        var terminal = Btn("终端", () => TerminalDialog(x), "", "link", 30);
        terminal.Tag=x;
        terminal.IsEnabled = x.Running;
        terminal.Tip(x.Running ? "打开容器终端" : "请先启动容器");
        var actions = H(control, restart, Btn("日志", async () => await ContainerLogs(x), "", "link", 30), terminal);
        var row = ContainerLine(name, status, ports, src, actions);
        row.Height = compact ? 57 : 65;
        return row;
    }
}

