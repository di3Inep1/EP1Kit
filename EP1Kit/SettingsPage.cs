namespace EP1Kit;

public partial class MainWindow
{
    private string settingsTab = "general";
    private static readonly string[] StartTitles = ["服务管理", "Docker 管理", "开发环境", "服务商店", "操作日志", "终端"];
    private static readonly string[] CloseTitles = ["每次询问", "收起到系统托盘", "退出程序"];
    private static readonly string[] ShellTitles = ["命令提示符 (CMD)", "Windows PowerShell", "PowerShell 7"];
    private static string PickTitle(string[] keys, string[] labels, string key) => labels[Math.Max(0,Array.IndexOf(keys,key))];
    private static string RefreshTitle(int sec) => sec == 0 ? "关闭" : $"每 {sec} 秒";
    private static ComboBox Selector(string[] keys, string[] labels, string active, Action<string> choose, double width = 178)
    {
        var input = new ComboBox { Width = width, ItemsSource = labels, SelectedIndex = Array.IndexOf(keys, active), Height = 36 };
        input.SelectionChanged += (_, _) => { if (input.SelectedIndex >= 0) choose(keys[input.SelectedIndex]); };
        return input;
    }
    private bool SavePref(Action<Preferences> edit, string message = "偏好设置已保存")
    {
        try { store.EditPreferences(edit); SetTimer(); Toast(message); return true; }
        catch (Exception e)
        {
            Dismiss(); DrawPage(); ReportError("未保存更改", App.ErrorMessage(e)); return false;
        }
    }
    private void SettingsPage()
    {
        Actions.Put(Btn("关于 EP1Kit", AboutDialog, "info", "link"), Btn("退出程序", () =>
        {
            Ask("退出 EP1Kit", "关闭工具箱后，已经启动的服务和容器会继续运行。"+ExitTerminalNotice, "退出程序", () =>
            {
                if (working || !ConfirmLeave()) return;
                exitApproved = true; Close();
            });
        }, "open").MarginOf(10));
        var tabs = H();
        foreach (var (key, title, icon) in new[] { ("general","常规","settings"), ("services","服务与容器","layers"),
                 ("developer","开发与终端","terminal"), ("backup","备份与恢复","archive") })
            tabs.Put(Btn(title, () => { settingsTab = key; DrawPage(); }, icon, settingsTab == key ? "soft" : "flat", 34).MarginOf(0,0,10));
        var body = settingsTab switch
        {
            "services" => ServicePreferences(),
            "developer" => DeveloperPreferences(),
            "backup" => BackupPreferences(),
            _ => GeneralPreferences()
        };
        Body.Content = Rows("a *", tabs.MarginOf(0,0,0,15), Scroll(body));
    }
    private StackPanel GeneralPreferences()
    {
        var intervals = new[] { 0, 5, 10, 30, 60, 120, 300 }.Append(Opt.Refresh).Distinct().Order().ToArray();
        var refresh = Selector(intervals.Select(i => i.ToString()).ToArray(), intervals.Select(RefreshTitle).ToArray(), Opt.Refresh.ToString(),
            key => SavePref(p => p.Refresh = int.Parse(key), "刷新频率已更新"));
        var home = Selector(Storage.StartPages, StartTitles, Opt.StartPage, key => SavePref(p => p.StartPage = key, "已保存，下次启动生效"));
        var close = Selector(Storage.CloseModes, CloseTitles, Opt.CloseMode, key => SavePref(p => p.CloseMode = key, "关闭行为已更新"));
        return V(WorkspacePanel(), Section("启动与窗口",
            SettingRow("启动后打开", "选择下次打开 EP1Kit 时首先显示的页面。", home), Rule(),
            SettingRow("点击关闭按钮时", "收起后单击右下角托盘图标可恢复，右键可退出程序。", close), Rule(),
            SettingRow("自动刷新", "定时更新服务管理、服务商店和 Docker 列表。按 F5 可手动刷新。", refresh)));
    }
    private async Task RefreshServicePrefs()
    {
        while (scanning && !closed) await Task.Delay(75);
        if (!closed) await RefreshAll();
    }
    private StackPanel ServicePreferences()
    {
        var detect = Check("自动识别", Opt.ScanWindows);
        detect.Click += async (_, _) =>
        {
            bool enabled = detect.IsChecked == true;
            if (SavePref(p => p.ScanWindows = enabled, "已更新 Windows 服务识别范围")) await RefreshServicePrefs();
        };
        var fold = Check("默认收起", Opt.FoldServices);
        fold.Click += (_, _) => SavePref(p => p.FoldServices = fold.IsChecked == true, "重新进入 Docker 管理时生效");
        var added = V();
        if (Opt.WindowsServices.Count == 0)
            added.Put(Box(Txt("尚未手动接入服务。可从本机已注册的 Windows 服务中选择。", 12.5, Hint, false, true), Pale, 8, "", 13));
        foreach (var (name, _) in Opt.WindowsServices.OrderBy(i => i.Key))
        {
            var win = windows.FirstOrDefault(x => string.Equals(x.Id,name,StringComparison.OrdinalIgnoreCase));
            bool auto = Opt.ScanWindows && Catalog.MatchWindows(name) != null;
            var info = V(Txt(win?.Display ?? name,13,Ink,true).Tip(name),
                Txt(name + (auto ? "  ·  同时符合自动识别规则" : ""), 12, Hint).MarginOf(0,4));
            var remove = Btn("取消接入", () => Ask("取消手动接入", "仅从手动接入列表移除 " + name + "，服务会保留当前状态。" +
                (auto ? "此服务仍会被自动识别。" : ""), "确认移除", async () =>
                {
                    if (!SavePref(p => p.WindowsServices.Remove(name), "已移除手动接入记录")) return;
                    Dismiss(); DrawPage(); await RefreshServicePrefs();
                }), "", "link", 30);
            added.Put(Rule(), Cols("* 108 a", info.MarginOf(0,0,10), Badge(win?.Status ?? "未找到", win?.Running == true, win == null), remove).MarginOf(0,12,0,12));
        }
        return V(Section("识别范围",
            SettingRow("Windows 中间件服务", "在服务管理中显示本机中间件。关闭自动识别后，手动接入的服务仍会显示。", detect), Rule(),
            SettingRow("EP1Kit 服务容器", "进入 Docker 管理时将这些容器收在列表底部，优先显示其他容器。", fold)),
            Section($"手动接入  ·  {Opt.WindowsServices.Count}",
                SettingRow("其他 Windows 服务", "可查看状态、启动、停止和重启。接入和移除都不会更改服务状态。", Btn("添加服务", SelectWindows, "plus")),
                added),
            HintBar("Nginx、MySQL 和 RabbitMQ 专用面板只连接 EP1Kit 安装的本机实例。Docker 管理可查看本机全部容器。"));
    }
    private void SelectWindows()
    {
        var list = new ListBox { Height = 256, BorderBrush = B(Line), BorderThickness = new Thickness(1), Padding = new Thickness(5) };
        ScrollViewer.SetHorizontalScrollBarVisibility(list, ScrollBarVisibility.Disabled);
        var picked = Txt("请选择一个服务", 12, Hint);
        var choices = windows.Where(x => !Opt.WindowsServices.Keys.Contains(x.Id, StringComparer.OrdinalIgnoreCase)
            && (!Opt.ScanWindows || Catalog.MatchWindows(x.Id) == null) && !x.Id.StartsWith("phpstudy",StringComparison.OrdinalIgnoreCase)
            && !x.Display.Contains("phpstudy", StringComparison.OrdinalIgnoreCase) && !x.Path.Contains(@"\phpstudy",StringComparison.OrdinalIgnoreCase))
            .OrderBy(x => x.Display).ToList();
        void SearchSvc(string text)
        {
            list.Items.Clear();
            foreach (var entry in choices.Where(x => (x.Id + " " + x.Display).Contains(text.Trim(), StringComparison.OrdinalIgnoreCase)))
            {
                list.Items.Add(new ListBoxItem { Tag = entry, HorizontalContentAlignment = HorizontalAlignment.Stretch, Padding = new Thickness(8,6,8,6),
                    Content = Pair(V(Txt(entry.Display, 12.5, Ink, true), Txt(entry.Id,11.5,Hint).MarginOf(0,2)).MarginOf(0,0,12), Badge(entry.Status, entry.Running)) });
            }
            picked.Text = list.Items.Count > 0 ? $"{list.Items.Count} 个可接入的服务" : "未找到可接入的服务，请尝试其他名称。";
        }
        SearchSvc("");
        void Add()
        {
            if (list.SelectedItem is not ListBoxItem { Tag: WinEntry entry }) return;
            if (Native.ImagePath(entry.Id).Contains(@"\phpstudy",StringComparison.OrdinalIgnoreCase))
            { Toast("请选择独立安装的 Windows 服务。", true); return; }
            if (!SavePref(p => p.WindowsServices.Add(entry.Id, Catalog.MatchWindows(entry.Id)?.Port ?? 0), "已接入 " + entry.Id)) return;
            Dismiss(); DrawPage(); _ = RefreshServicePrefs();
        }
        var add = Btn("添加到面板", Add, "plus", "primary"); add.IsEnabled = false;
        list.SelectionChanged += (_, _) =>
        {
            add.IsEnabled = list.SelectedItem is ListBoxItem { Tag: WinEntry };
            if (list.SelectedItem is ListBoxItem { Tag: WinEntry item }) picked.Text = item.Id + "  ·  " + item.Status;
        };
        var search = Search("搜索未接入的服务名或显示名称", SearchSvc, "", 496);
        Pop("接入 Windows 服务", V(search, list.MarginOf(0, 12), picked.MarginOf(0, 10)), [Btn("取消", Dismiss), add], 550);
    }
    private void AboutDialog()
    {
        var title = V(Txt("EP1Kit", 24, Ink, true), Txt("你的本地开发工具箱", 13, Hint).MarginOf(0, 4));
        var badge = Box(Glyph("layers", 30, Green), Light, 12, ""); badge.Width = badge.Height = 56;
        var content = V(Cols("72 *", badge.Left(), title), Rule().MarginOf(0,20,0,10),
            DataRow("作者", "die in ep1"), DataRow("版本", "v" + typeof(App).Assembly.GetName().Version!.ToString(3) + "  ·  Windows x64"),
            DataRow("运行时", ".NET " + Environment.Version), DataRow("工作目录", store.Root, () => Copy(store.Root)));
        Pop("关于 EP1Kit", content, [Btn("第三方许可", Licenses, "info"), Btn("关闭", Dismiss, "", "primary")], 490);
    }
    private void Licenses()
    {
        using var stream = typeof(App).Assembly.GetManifestResourceStream("EP1Kit.ThirdPartyNotices.txt") ?? throw new IOException("无法读取许可信息。");
        using var reader = new StreamReader(stream);
        var terms = LogBox(reader.ReadToEnd(), 360); terms.TextWrapping = TextWrapping.Wrap; terms.HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
        Pop("第三方许可", terms, [Btn("返回", AboutDialog), Btn("关闭", Dismiss, "", "primary")], 695);
    }
}

