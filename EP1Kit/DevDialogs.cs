namespace EP1Kit;

public partial class MainWindow
{
    private void DevVersions(DevKind kind) => ShowDevVersions(kind, null);
    private void ShowDevVersions(DevKind kind, DevInstall? selectedItem)
    {
        if (devInstalls == null) return;
        var installs = devInstalls.Where(i => i.Kind == kind).ToArray();
        var current = DevSelection.First(i => i.Kind == kind);
        var pick = selectedItem ?? current;
        var rows = V();
        var note = Txt("", 12, BodyInk, false, true);
        var cards = new List<(Border Box, RadioButton Option, DevInstall Item)>();
        void Update()
        {
            foreach (var c in cards)
            {
                bool selected = c.Item == pick;
                c.Box.BorderBrush = B(selected ? "#54BAA5" : Line);
                c.Box.Background = B(selected ? "#F1FBF8" : White);
            }
            var choices = new Dictionary<string,string>(Opt.DevChoices);
            try { DevTools.Choose(pick, devInstalls, choices); }
            catch (InvalidOperationException e) { note.Text=e.Message; return; }
            var tools = DevTools.Resolve(devInstalls, choices);
            string Partner(string key, string name)
            {
                var dep = tools.FirstOrDefault(i => i.Kind.Key == key);
                return dep == null ? "尚未检测到 " + name + "，请添加其安装目录。" : "配套使用 " + name + " " + dep.Display + "。";
            }
            note.Text = kind.Key switch
            {
                "node" => Partner("npm", "npm"), "pnpm" when pick.Dependency==null => "独立版 pnpm 不需要额外安装 Node.js。",
                "npm" or "pnpm" or "yarn" => Partner("node", "Node.js"),
                "composer" => Partner("php", "PHP"), "php" when tools.Any(i => i.Kind.Key == "composer") => "此终端中的 Composer 会使用所选 PHP。",
                "maven" or "gradle" => Partner("jdk", "Java JDK"),
                _ when kind.HomeKey != null => kind.HomeKey + " 将指向所选安装目录。",
                _ => "只在新开的 EP1Kit 终端中优先使用所选版本。"
            };
        }
        foreach (var item in installs.OrderByDescending(i => i == current))
        {
            var radio = new RadioButton { GroupName = "DevPick", VerticalAlignment = VerticalAlignment.Center, IsChecked = item == pick };
            var top = H(Mono(item.Display, 14.5, Ink, true));
            if (item.Vendor != "") top.Put(Txt(item.Vendor, 12, BodyInk).MarginOf(10));
            if (item == current) top.Put(Txt("终端使用中", 11.5, Green, true).MarginOf(12));
            if (item.InPath) top.Put(Txt("Windows PATH", 11.5, "#4974AD").MarginOf(11));
            if (item.Managed) top.Put(Txt("EP1Kit 安装", 11.5, Green).MarginOf(10));
            else if (item.Manual) top.Put(Txt("已添加", 11.5, Hint).MarginOf(10));
            var line = Cols("26 * 34 32", radio, V(top, Txt(item.FilePath, 12, Hint).MarginOf(0, 4)).Centered().Tip(item.FilePath),
                Symbol("copy", "复制程序路径", () => Copy(item.FilePath), 30), Symbol("folder", "打开安装目录", () => OpenPath(item.Home), 30));
            var box = Box(line, White, 8, Line, 11);
            box.Cursor = Cursors.Hand;
            box.MouseLeftButtonUp += (_, _) => radio.IsChecked = true;
            radio.Checked += (_, _) => { pick = item; Update(); };
            cards.Add((box, radio, item)); rows.Put(box.MarginOf(0, 0, 0, 8));
        }
        Update();
        var list = Scroll(rows); list.MaxHeight = Math.Max(165, Math.Min(385, ActualHeight - 355));
        var intro = Pair(Txt($"找到 {installs.Length} 套 {kind.Title}，选择要使用的版本。", 13, BodyInk),
            H(Btn("下载其他版本", () => ToolPicker(kind), "install", "link", 28), Btn("添加目录", AddDevFolder, "plus", "link", 28).MarginOf(6)));
        var description = V(intro.MarginOf(0,0,0,10), list,
            Box(Cols("24 *", Glyph("info", 15, Green).Left(), note), Pale, 8, "", 11).MarginOf(0,4),
            Txt("「用于终端」只更改 EP1Kit。设置 Windows 用户默认版本前会显示变更并备份。", 12, Hint, false, true).MarginOf(0,12));
        void Choose()
        {
            if (!File.Exists(pick.FilePath)) { Toast("程序已移动，请重新扫描。",true); return; }
            var choices = new Dictionary<string,string>(Opt.DevChoices);
            try { DevTools.Choose(pick, devInstalls, choices); }
            catch (InvalidOperationException e) { Toast(e.Message,true); return; }
            SaveDevSettings(choices, Opt.DevFolders);
            Dismiss(); DrawDev();
            Toast($"新开的 EP1Kit 终端将使用 {kind.Title} {pick.Display}");
        }
        Pop(kind.Title + " 版本管理", description, [Btn("取消", Dismiss), Btn("设为用户默认…", () => UserDefaultDialog(pick), "desktop"),
            Btn("用于终端", Choose, "terminal", "primary")], 687);
    }
    private void UserDefaultDialog(DevInstall item)
    {
        if (devInstalls == null) return;
        try
        {
            var env = UserEnv;
            var items = UserEnvironment.Related(item, devInstalls, Opt.DevChoices);
            var plan = env.Plan(items);
            var conflicts = UserEnvironment.Conflicts(items);
            var content = V(Txt(plan.Title, 15, Ink, true, true), Txt("仅修改当前 Windows 用户的环境变量。系统变量和已固定的终端版本保持不变。", 12.5, BodyInk, false, true).MarginOf(0, 7));
            var back = Btn("返回", () => ShowDevVersions(item.Kind, item));
            if (plan.Changes.Count > 0)
            {
                var list = V();
                foreach (var change in plan.Changes)
                {
                    if (change.Key == "Path")
                    {
                        list.Put(Txt("放到用户 PATH 最前面", 12, Hint, true));
                        foreach (string dir in items.Select(i => i.Bin).Distinct(DevTools.Paths))
                            list.Put(Txt(dir, 12.5, Ink, false, true).MarginOf(0,4));
                    }
                    else list.Put(Txt(change.Key, 12, Hint, true), Txt(change.After.Text!, 12.5, Ink, false, true).MarginOf(0,4), Rule().MarginOf(0,11,0,11));
                }
                content.Put(Box(list, Pale, 8, "", 14).MarginOf(0, 14), ChangeDetails(plan));
            }
            else content.Put(HintBar("该版本已在用户环境变量中优先配置，无需再次写入。").MarginOf(0,14));
            if (conflicts.Length > 0)
                content.Put(HintBar("系统 PATH 优先于用户 PATH，普通终端可能仍使用其他版本。\n" + string.Join("\n", conflicts) +
                    "\n如需确保版本生效，请返回选择「用于终端」。", true).MarginOf(0, 12));
            if (plan.Changes.Count == 0) { Pop("Windows 用户默认版本", content, [back], 665); return; }
            content.Put(Txt("将先加密备份到 " + env.BackupDir + "。请重新打开终端，必要时注销后重新登录。", 12, Hint, false, true).MarginOf(0, 13));
            Pop("确认设置 Windows 用户默认版本", content,
                [back, Btn("备份并应用", () => ApplyEnvironment(env, plan, items), "check", "primary")], 665);
        }
        catch (Exception ex) { ReportError("无法准备用户环境", App.ErrorMessage(ex)); }
    }
    private static Expander ChangeDetails(EnvironmentPlan plan)
    {
        var content = V();
        foreach (var change in plan.Changes)
        {
            content.Put(Txt(change.Key, 12.5, Ink, true).MarginOf(0, 9));
            foreach (var (label, value) in new[] { ("原值", change.Before), ("新值", change.After) })
                content.Put(Txt(label + "  " + (value.Text ?? "（未设置）"), 12, BodyInk, false, true).MarginOf(0, 5));
        }
        return new Expander { Header = "查看全部变更", FontSize = 12, Foreground = B(Hint), Content = content, Margin = new Thickness(0, 12, 0, 0) };
    }
    private async void ApplyEnvironment(UserEnvironment env, EnvironmentPlan plan, List<DevInstall>? items)
    {
        await Perform(items == null ? "恢复用户环境变量" : "设置用户环境变量", async report =>
        {
            report("正在备份并校验用户环境变量…");
            await Task.Run(() => { if (items != null) UserEnvironment.VerifyTools(items); env.Apply(plan); });
        }, () => { if (page == "dev") _ = ScanDev(false); else DrawPage(); }, "已备份并更新用户环境变量，请重新打开终端");
    }
    private void BackupDialog()
    {
        var env = UserEnv;
        var history = env.History(out int skipped);
        var list = V(HintBar("每次应用和恢复前都会加密备份。仅当当前值与备份记录的变更结果一致时才能恢复。"));
        if (history.Count == 0) list.Put(Txt("暂无可恢复的用户环境备份。", 13, Hint).MarginOf(0, 20));
        if (skipped > 0) list.Put(Txt($"已跳过 {skipped} 个无法读取或属于其他用户的备份。",12,Danger).MarginOf(0,10));
        foreach (var (file, data) in history)
        {
            var undo = UserEnvironment.Undo(data);
            var restore = Btn("恢复…", () =>
            {
                var info = V(Txt(data.Title, 14, Ink, true, true),
                    Txt("将恢复到 " + data.When.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss") + " 操作之前的用户设置。", 13, BodyInk, false, true).MarginOf(0,8),
                    Txt("本次会先备份当前值，再恢复 " + string.Join("、", undo.Changes.Select(c => c.Key)) + "。", 13, BodyInk, false, true).MarginOf(0,8),
                    ChangeDetails(undo));
                Pop("确认恢复用户环境变量", info, [Btn("返回", BackupDialog), Btn("备份并恢复", () => ApplyEnvironment(env, undo, null), "restore", "primary")], 648);
            }, "restore", "normal", 31);
            restore.IsEnabled = env.Matches(undo);
            var title = V(Txt(data.Title, 13, Ink, true).Tip(file), Txt(data.When.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss") +
                "  ·  " + (restore.IsEnabled ? string.Join("、", data.Changes.Select(c => c.Key)) : "当前值已变化，无法直接恢复"), 12, Hint).MarginOf(0,4));
            list.Put(Pair(title.MarginOf(0,0,12), restore).MarginOf(0,15), Rule().MarginOf(0,13));
        }
        var open = Btn("打开备份目录", () => OpenPath(env.BackupDir), "folder"); open.IsEnabled = Directory.Exists(env.BackupDir);
        Pop("Windows 用户环境备份", list, [open, Btn("关闭", Dismiss, "", "primary")], 650);
    }
}

