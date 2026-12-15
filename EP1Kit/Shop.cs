namespace EP1Kit;

public partial class MainWindow
{
    private static Package[] Packages => Catalog.All.OrderBy(p => Array.IndexOf(new[] { "mysql", "redis", "rabbitmq", "nginx", "postgres", "mongo", "mariadb", "memcached" }, p.Key)).ToArray();
    private void Shop()
    {
        var archived = Opt.Installs.Count(i => i.Archived && !i.Standby);
        if (archived > 0) Actions.Put(Btn($"归档 ({archived})", ArchiveList, "archive").MarginOf(0, 0, 10));
        Actions.Put(Btn("快速搭建", Quick, "bolt", "primary"));
        var tabs = H();
        foreach (var type in new[] { "", "数据库", "缓存", "消息队列", "Web 服务" })
        {
            var tab = Btn(type == "" ? "全部" : type, () => { shopCategory = type; ShopRedraw(); }, "", shopCategory == type ? "soft" : "normal", 32);
            tabs.Put(tab.MarginOf(0, 0, 8));
        }
        var cards = new UniformGrid { Columns = 3 }.MarginOf(-7);
        foreach (var pkg in Packages.Where(x => shopCategory == "" || x.Category == shopCategory))
        {
            int count = services.Count(s => s.Package.Key == pkg.Key);
            var head = Cols("52 *", Logo(pkg, 41).Left(), V(Txt(pkg.Name, 15, Ink, true), Txt(pkg.Category, 11.5, Hint).MarginOf(0, 3)).Centered());
            var install = Btn("安装", () => InstallDialog(pkg), "plus", "start", 30);
            string label = count > 0 ? $"已接入 {count} 个" : $"端口 {pkg.Port}";
            var card = Box(V(head, Txt(pkg.Summary, 12.5, Hint).MarginOf(0, 10, 0, 12), Rule(), Pair(Txt(label, 12, count > 0 ? Green : Hint), install).MarginOf(0, 10, 0, 0)), White, 12, Line, 16).MarginOf(7, 0, 7, 14);
            cards.Put(card);
        }
        double old = (Body.Content as ScrollViewer)?.VerticalOffset ?? 0;
        var explainer = engine.Ready ? "Docker 引擎已连接" : "Docker 未就绪";
        var top = Pair(tabs, H(Dot(engine.Ready ? "#19B18B" : "#D99834", 7).MarginOf(0, 0, 7), Txt(explainer, 12, Hint)).MarginOf(0, 0, 3));
        var scroller = Scroll(V(top.MarginOf(0, 0, 0, 15), cards, HintBar("新实例仅映射到本机。镜像包含运行依赖，安装时会自动避开已有服务的端口。")));
        Body.Content = scroller;
        if (old > 0) scroller.ScrollToVerticalOffset(old);
        void ShopRedraw() { Actions.Children.Clear(); Shop(); }
    }
    private HashSet<int> Reserved()
    {
        var ports = services.SelectMany(x => new[] { x.Port, x.ConsolePort }).Where(x => x > 0).ToHashSet();
        return ports;
    }
    private InstallRecord DefaultRecord(Package p, HashSet<int> used)
    {
        string baseName = "sp-" + p.Key, name = baseName;
        int i = 2;
        while (Opt.Installs.Any(x => x.Name == name) || services.Any(x => x.Id == name)) name = baseName + "-" + i++;
        int port = NetCheck.Suggest(p.Port, used);
        used.Add(port);
        int console = p.ConsolePort > 0 ? NetCheck.Suggest(p.ConsolePort, used) : 0;
        if (console > 0) used.Add(console);
        return new() { Name = name, Product = p.Key, Tag = p.Tag, Port = port, ConsolePort = console };
    }
    private string EngineNotice => !Docker.Installed ? "需要安装 WSL 和 Docker Desktop。首次安装可能要求系统授权、重启或完成许可提示。" : !engine.Ready ? "将先尝试启动本机 Docker Desktop。" : "";
    private void InstallDialog(Package pkg)
    {
        var spec = DefaultRecord(pkg, Reserved());
        var name = Input(spec.Name, 48); var port = Input(spec.Port.ToString(), 5); var console = Input(spec.ConsolePort.ToString(), 5);
        var versions = new ComboBox { ItemsSource = pkg.Versions, SelectedIndex = 0, Height = 37 };
        var auto = Check("随 Docker 引擎启动", false);
        var info = Cols("56 *", Logo(pkg, 44).Left(), V(Txt(pkg.Name, 16, Ink, true), Txt(pkg.Requirement, 12, Hint, false, true).MarginOf(0, 4)).Centered());
        var body = V(info, Rule().MarginOf(0, 16, 0, 16), Cols("* 14 *", Field("实例名称", name), new Border(), Field("镜像版本", versions)));
        if (pkg.ConsolePort > 0) body.Put(Cols("* 14 *", Field("本机端口", port), new Border(), Field("管理控制台端口", console)).MarginOf(0, 16));
        else body.Put(Field("本机端口", port).MarginOf(0, 16));
        if (pkg.Port != spec.Port || spec.ConsolePort != pkg.ConsolePort)
            body.Put(Txt("默认端口已被使用或已有服务预留，已自动选择其他端口。", 12, Green, false, true).MarginOf(0, 9));
        var location = Txt("", 12, BodyInk, false, true);
        void Location()
        {
            string n = name.Text.Trim();
            location.Text = pkg.Key == "nginx" ? Path.Combine(store.Root, "sites", n) :
                InstallRecord.SupportsDirectory(pkg.Key) ? Path.Combine(store.Root, "data", n, "files") :
                pkg.Mount != null ? "Docker 数据卷  " + n + "-data" : "内存缓存，停止后清空";
        }
        name.TextChanged += (_, _) => Location(); Location();
        body.Put(Cols("24 *", Glyph("folder", 16, Green).Left(), location).MarginOf(0, 15));
        body.Put(auto.MarginOf(0, 15));
        string notice = EngineNotice;
        body.Put(HintBar(notice != "" ? notice : "自动下载缺失的镜像，服务仅通过 127.0.0.1 开放给本机。", notice != "").MarginOf(0, 18));
        void InstallNow()
        {
            spec.Name = name.Text.Trim();
            spec.Tag = (string)versions.SelectedItem;
            spec.AutoStart = auto.IsChecked == true;
            if (!Regex.IsMatch(spec.Name, @"^sp-[a-z0-9][a-z0-9-]{0,44}$")) { Toast("实例名以 sp- 开头，后面使用小写字母、数字或连字符。", true); return; }
            var reserved = Reserved();
            if (!int.TryParse(port.Text, out var n) || !NetCheck.Available(n) || reserved.Contains(n)) { Toast("请填写可用且未预留的端口（1–65535）。", true); return; }
            spec.Port = n;
            if (pkg.ConsolePort > 0)
            {
                if (!int.TryParse(console.Text, out var web) || !NetCheck.Available(web) || reserved.Contains(web) || web == n) { Toast("管理端口不可用，请另选端口。", true); return; }
                spec.ConsolePort = web;
            }
            InstallMany([spec]);
        }
        Pop("安装服务", body, [Btn("取消", Dismiss), Btn(Docker.Installed ? "一键安装" : "准备环境并安装", InstallNow, "install", "primary")], 530);
    }
    private void Quick()
    {
        var body = V(Txt($"最多可同时安装 {InstallBatch.MaxParallel} 项服务。已有实例和数据会保留。", 13, BodyInk, false, true).MarginOf(0, 0, 0, 15));
        var plans = new List<(CheckBox, InstallRecord)>();
        var used = Reserved();
        foreach (var pkg in Packages.Take(4))
        {
            var spec = DefaultRecord(pkg, used);
            var exists = services.Any(i => i.Package == pkg);
            var choose = Check(pkg.Name, !exists);
            plans.Add((choose, spec));
            var dest = Mono(spec.ConsolePort > 0 ? $"{spec.Port} / {spec.ConsolePort}" : spec.Port.ToString(), 13);
            var row = Cols("1.3* 1* 103", choose, Txt(exists ? "已有实例" : "尚未安装", 12, exists ? Green : Hint), dest.Right());
            body.Put(Rule(), row.MarginOf(2, 14, 3, 14));
        }
        body.Put(Rule(), Btn("全选四项", () => { foreach (var (c, _) in plans) c.IsChecked = true; }, "check", "link", 30).Left().MarginOf(0, 9),
            HintBar(EngineNotice != "" ? EngineNotice : "工作目录为 " + store.Root + "。安装完成后可在详情页复制连接信息。", EngineNotice != "").MarginOf(0, 10));
        void Go()
        {
            var selected = plans.Where(t => t.Item1.IsChecked == true).Select(t => t.Item2).ToArray();
            if (selected.Length == 0) { Toast("本机已接入这些服务，请勾选要额外安装的实例。"); return; }
            InstallMany(selected);
        }
        Pop("快速搭建开发环境", body, [Btn("取消", Dismiss), Btn("安装所选服务", Go, "install", "primary")], 530);
    }
    private async void InstallMany(InstallRecord[] specs, bool restore = false)
    {
        bool many = specs.Length > 1;
        string title = restore ? "恢复实例" : many ? $"并发安装 {specs.Length} 个服务" : "安装 " + Catalog.ByKey(specs[0].Product).Name;
        InstallProgress[]? results = null;
        await Perform(title, async report =>
        {
            using var batch = new InstallBatch(store, specs);
            await Docker.Prepare(report, true);
            var view = new InstallView(specs, batch.Cancel);
            Pop(title, view.Body, width: 560, locked: true);
            results = await batch.RunAsync(view.Update, restore);
            if (results.Any(p => p.Stage == InstallStage.Failed))
                throw new InvalidOperationException(string.Join("\n", results.Select((p, i) => (p, i))
                    .Where(x => x.p.Stage == InstallStage.Failed).Select(x => specs[x.i].Name + "  " + x.p.Message)));
            if (results.Any(p => p.Stage == InstallStage.Canceled)) throw new OperationCanceledException();
        }, () =>
        {
            if (IsToolPage && !many && services.FirstOrDefault(i => i.Id == specs[0].Name && i.HasTools) is Instance target) { OpenTool(target); return; }
            Navigate("home");
            if (!many && services.FirstOrDefault(i => i.Id == specs[0].Name && i.Owned) is Instance x) Details(x);
        }, many ? $"{specs.Length} 个服务均已就绪" : null, error =>
        {
            if (!many || results == null)
            {
                if (error is OperationCanceledException) Toast("已取消下载");
                else ReportError(title + "未完成", error.Message);
                return;
            }
            Navigate("home");
            var summary = new InstallView(specs, null);
            for (int i = 0; i < results.Length; i++) summary.Update(i, results[i]);
            var buttons = new List<Button>();
            if (results.Any(p => p.Stage == InstallStage.Failed))
                buttons.Add(Btn("复制错误", () => Copy(error.Message), "copy"));
            buttons.Add(Btn("查看服务", Dismiss, "", "primary"));
            Pop("安装结果", summary.Body, buttons, 560);
        });
    }
    private void ArchiveList()
    {
        var body = V(HintBar("恢复时使用原镜像标签、端口和保留的数据。原端口需处于空闲状态。").MarginOf(0, 0, 0, 14));
        foreach (var spec in Opt.Installs.Where(i => i.Archived && !i.Standby))
        {
            var pkg = Catalog.ByKey(spec.Product);
            var actions = H();
            if (store.CanRelocate(spec))
                actions.Put(Btn("复制到新目录", () => Ask("复制归档数据", $"将 {spec.Name} 的数据复制至 {store.Root}。校验通过后从新位置恢复，原文件会保留。", "开始复制", async () => await Perform("复制归档数据", p => Task.Run(() => store.RelocateArchive(spec, p)), ArchiveList)), "folder", "link", 32).MarginOf(0, 0, 8));
            actions.Put(Btn("恢复", () => InstallMany([spec], true), "restore", "start", 32));
            var labels = V(Txt(spec.Name, 14, Ink, true), Txt(pkg.Name + " · " + spec.Tag + " · " + spec.Port, 12, Hint).MarginOf(0, 3));
            if (spec.InstanceDirectory is string dir) labels.Put(Txt(dir, 11, Hint).Tip(dir).MarginOf(0, 4, 6));
            var row = Cols("48 * a", Logo(pkg, 36).Left(), labels, actions);
            body.Put(row.MarginOf(0, 10, 0, 10), Rule());
        }
        Pop("已归档实例", body, [Btn("关闭", Dismiss)], 640);
    }
}

