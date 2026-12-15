namespace EP1Kit;

public partial class MainWindow
{
    private FrameworkElement VersionCell(Instance x)
    {
        string tooltip = x.Owned ? (x.BuildVersion == null ? "镜像标签  " : "已安装 " + x.DisplayVersion + "  ·  ") + x.Package.ImageFor(x.Version)
            : x.DisplayVersion == "—" ? "未识别到版本" : x.DisplayVersion;
        if (!x.CanSwitch) return Mono(x.DisplayVersion, 13).MarginOf(7, 0, 3).Tip(tooltip);
        var button = Btn("", () => SwitchDialog(x), "", "flat", 29);
        button.Width = 88; button.Padding = new Thickness(7, 0, 6, 0);
        button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        button.Background = B("#EFF5FA");
        button.Content = Cols("* 18", Mono(x.DisplayVersion, 13, "#285879", true), Glyph("down", 13, "#557990").Right());
        return button.Left().Tip(tooltip + "  ·  切换版本");
    }
    private void SwitchDialog(Instance x)
    {
        if (!x.CanSwitch || working) return;
        var change = new VersionSwitch(store, x);
        var pkg = x.Package;
        var body = V(Pair(Cols("54 *", Logo(pkg, 41).Left().Centered(),
            V(Txt(pkg.Name + "  " + x.DisplayVersion, 16, Ink, true), Txt(x.Name + "  ·  " + x.Endpoint, 12, Hint).MarginOf(0, 4))), Badge(x.Status, x.Running)));
        body.Put(Txt("选择目标版本", 13, Ink, true).MarginOf(0, 21, 0, 10));
        var picks = new List<(string Tag, RadioButton Radio, Border Border)>();
        var hint = Txt("", 12.5, BodyInk, false, true);
        var confirm = Btn("确认切换", async () =>
        {
            var chosen = picks.SingleOrDefault(p => p.Radio.IsChecked == true);
            if (chosen.Tag == null) { Toast("请选择目标版本。"); return; }
            using var cancel = new CancellationTokenSource();
            string? nextName = null;
            var title = $"切换 {pkg.Name}  {x.Version} → {chosen.Tag}";
            await Perform(title, async report =>
            {
                nextName = await change.Apply(chosen.Tag, step => report(step.Message), cancel.Token);
            }, () =>
            {
                var next = services.FirstOrDefault(i => i.Owned && i.Id == nextName);
                if (next != null && IsToolPage && next.HasTools) OpenTool(next);
                else Navigate("home");
            }, $"已切换到 {pkg.Name} {chosen.Tag}，端口仍为 {x.Port}", download: cancel);
        }, "swap", "primary");
        void Update()
        {
            foreach (var (tag, radio, box) in picks)
            {
                bool selected = radio.IsChecked == true;
                box.BorderBrush = B(selected ? "#4AB69F" : Line);
                box.Background = B(selected ? "#F1FBF8" : White);
                if (!selected) continue;
                string data = change.Saved(tag) != null
                    ? "将重新使用该版本上次保存的数据。"
                    : pkg.Key == "nginx" ? "首次切换会新建独立站点和配置，原站点会保留。"
                    : pkg.Key is "mysql" or "mariadb" ? "首次使用会创建空的 app 库，不会复制原数据库。"
                    : "首次切换使用独立的数据空间，原有数据不会自动复制。";
                string mode = x.Running ? "切换时连接会短暂中断，启动失败将尝试恢复原版本。" : "切换后保持停止，启动时再初始化服务。";
                hint.Text = data + (change.Saved(tag) == null ? "切回后可继续用原数据。" : "") + "\n" + mode;
            }
        }
        foreach (string tag in pkg.Versions.Where(t => t != x.Version))
        {
            var saved = change.Saved(tag);
            var option = new RadioButton { GroupName = "version", VerticalAlignment = VerticalAlignment.Center, Foreground = B(Green) };
            var caption = pkg.Key == "mysql" && tag == "5.7" ? "5.7  ·  旧项目兼容" : tag;
            var note = saved == null ? "首次使用" : saved.Archived ? "待恢复" : "已安装";
            var choice = Pair(Cols("26 *", option, Txt(caption, 14, Ink, true)), Txt(note, 12, saved == null ? Hint : Green));
            var card = Box(choice, White, 8, Line, 13).MarginOf(0, 0, 0, 9);
            card.Cursor = Cursors.Hand;
            card.MouseLeftButtonUp += (_, _) => option.IsChecked = true;
            card.Tip(saved == null ? pkg.ImageFor(tag) : saved.Name + "  ·  " + (saved.InstanceDirectory ?? saved.Volume));
            System.Windows.Automation.AutomationProperties.SetName(option, pkg.Name + " " + tag);
            picks.Add((tag, option, card)); option.Checked += (_, _) => Update();
            body.Put(card);
        }
        body.Put(Cols("24 *", Glyph("info", 16, Green).Left(), Txt(pkg.SecretEnv == null
            ? "保留本机端口和自启动设置。各版本独立保存配置。"
            : "保留本机端口、自启动设置和 EP1Kit 生成的初始密码。", 12, Green, false, true)).MarginOf(0, 8, 0, 12));
        body.Put(Box(hint, Pale, 8, "", 13));
        picks[0].Radio.IsChecked = true;
        Pop("切换版本", body, [Btn("取消", Dismiss), confirm], 530);
    }
}

