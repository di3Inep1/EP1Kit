namespace EP1Kit;

public partial class MainWindow
{
    private void EditProject(ProjectProfile? original)
    {
        // The per-row records are immutable. Cancel discards all three edited lists.
        var draft = original == null
            ? new ProjectProfile { Shells = [new(Opt.ShellKind)] }
            : new ProjectProfile
            {
                Id = original.Id, Name = original.Name, Directory = original.Directory,
                Tools = [..original.Tools], Services = [..original.Services], Shells = [..original.Shells]
            };
        var name = ProjectInput(draft.Name, "project-name", 40);
        var folder = ProjectInput(draft.Directory, "project-directory");
        void ShowLastFolder()
        {
            if (folder.IsKeyboardFocused) return;
            folder.CaretIndex = folder.Text.Length;
            folder.ScrollToHorizontalOffset(double.MaxValue);
        }
        folder.Loaded += (_,_) => ShowLastFolder();
        folder.TextChanged += (_,_) => ShowLastFolder();
        string lastSuggestion = "";
        void Browse()
        {
            var current = folder.Text.Trim().Trim('"');
            var picker = new Microsoft.Win32.OpenFolderDialog { Title = "选择本机项目目录", Multiselect = false };
            if (Regex.IsMatch(current, @"^[A-Za-z]:[\\/]") && Directory.Exists(current)) picker.InitialDirectory = current;
            if (picker.ShowDialog(this) != true) return;
            folder.Text = picker.FolderName;
            if (string.IsNullOrWhiteSpace(name.Text) || name.Text == lastSuggestion)
            {
                string basename = Path.GetFileName(Path.TrimEndingDirectorySeparator(folder.Text));
                lastSuggestion = name.Text = basename[..Math.Min(name.MaxLength, basename.Length)];
            }
        }
        var browse = Btn("", Browse, "folder").Tip("选择已有项目目录");
        browse.Tag = "project-browse";
        var fields = Cols("191 *", Field("项目名称", name).MarginOf(0,0,12),
            Field("项目目录", Pair(folder, browse.MarginOf(7))));

        var tabs = H();
        var count = Txt("", 12, Hint);
        var rows = V();
        var viewer = Scroll(rows);
        viewer.Height = Math.Clamp(ActualHeight - 311, 170, 356);
        var help = Txt("", 11.5, Hint, false, true);
        string active = "tools";
        void Count() => count.Text = active switch
        {
            "tools" => $"固定 {draft.Tools.Count} 项",
            "services" => $"已选 {draft.Services.Count} 个实例",
            _ => $"{draft.Shells.Count} / 6 个标签"
        };
        void Draw()
        {
            rows.Children.Clear();
            Count();
            switch (active)
            {
                case "tools": ProjectToolRows(draft, rows, Draw, help); break;
                case "services": ProjectServiceRows(draft, rows, Draw, Count); break;
                case "shells": ProjectShellRows(draft, rows, Draw); break;
            }
        }
        void ShowTab(string key)
        {
            active = key;
            help.Foreground = B(Hint);
            tabs.Children.Clear();
            foreach (var (id, label, icon) in new[] { ("tools","工具版本","layers"), ("services","服务与站点","services"), ("shells","终端标签","terminal") })
            {
                var tab = StripTab(label, () => ShowTab(id), key == id, icon);
                tab.Tag = "project-tab-" + id;
                tabs.Put(tab);
            }
            help.Text = key switch
            {
                "tools" => "未固定的工具跟随「开发环境」。项目版本只用于本项目的终端，不修改 Windows 设置。",
                "services" => "只列出 EP1Kit 安装的实例。选择 Nginx 站点后，启动时会检查对应配置，不改写站点文件。",
                _ => "从上到下依次打开标签。目录留空时从项目根目录启动，可填写相对路径，例如 src\\api。"
            };
            Draw();
            viewer.ScrollToTop();
        }
        void Save()
        {
            draft.Name = name.Text.Trim();
            draft.Directory = folder.Text.Trim().Trim('"');
            SaveProject(draft);
        }
        var save = Btn("保存项目", Save, "", "primary");
        save.Tag = "project-save";
        var cancel = Btn("取消", Dismiss);
        cancel.Tag = "project-cancel";
        ShowTab(active);
        Pop(original == null ? "新建项目" : "编辑项目", V(fields, Pair(tabs, count).MarginOf(0,9,3,4),
            Box(viewer, White, 4, Line, 4), help.MarginOf(0,9)), [cancel, save], 704, dense:true);
        if (original == null) name.Focus();
    }

    private static TextBox ProjectInput(string value, string tag, int max = 32767)
    {
        var input = Input(value, max);
        input.Tag = tag;
        input.Height = 30; input.FontSize = 12;
        input.ToolTip = value;
        input.TextChanged += (_,_) => input.ToolTip = input.Text;
        return input;
    }

    private void ProjectToolRows(ProjectProfile draft, StackPanel rows, Action redraw, TextBlock help)
    {
        var defaults = DevTools.Resolve(projectTools, Opt.DevChoices);
        DevInstall? Exact(ProjectTool pin) => projectTools.FirstOrDefault(t => t.Kind.Key == pin.Key &&
            DevTools.Paths.Equals(t.FilePath, pin.FilePath) && t.Version == pin.Version);

        void Choose(DevKind kind, DevInstall? choice)
        {
            // Only pin the explicit selection and the dependencies it changes.
            // Never copy the entire current toolchain into a project.
            var before = new Dictionary<string,string>(Opt.DevChoices);
            foreach (var pin in draft.Tools) before[pin.Key] = pin.FilePath;
            var next = new Dictionary<string,string>(before);
            var keys = new HashSet<string> { kind.Key };
            if (choice != null)
            {
                DevTools.Choose(choice, projectTools, next);
                foreach (var other in DevTools.Kinds)
                    if (!DevTools.Paths.Equals(before.GetValueOrDefault(other.Key), next.GetValueOrDefault(other.Key)))
                        keys.Add(other.Key);
                if (kind.Key is "node" or "npm")
                {
                    string paired = kind.Key == "node" ? "npm" : "node";
                    if (projectTools.Any(t => t.Kind.Key == paired && DevTools.Paths.Equals(t.Bin, choice.Bin)))
                        keys.Add(paired);
                }
            }
            else
            {
                next.Remove(kind.Key);
                if (kind.Key is "node" or "npm")
                {
                    var pair = draft.Tools.Where(t => t.Key is "node" or "npm").Select(Exact).OfType<DevInstall>().ToList();
                    if (pair.Count == 2 && DevTools.Paths.Equals(pair[0].Bin, pair[1].Bin))
                    {
                        string paired = kind.Key == "node" ? "npm" : "node";
                        next.Remove(paired);
                        keys.Add(paired);
                    }
                }
            }
            foreach (var old in draft.Tools.Where(t => t.Key != kind.Key && keys.Contains(t.Key)))
                if (Exact(old) == null)
                    throw new InvalidOperationException($"请先解除或重新选择失效的 {old.Key} 绑定。");
            draft.Tools.RemoveAll(t => keys.Contains(t.Key));
            foreach (var item in projectTools.Where(t => keys.Contains(t.Kind.Key) &&
                DevTools.Paths.Equals(next.GetValueOrDefault(t.Kind.Key), t.FilePath)))
                draft.Tools.Add(new(item.Kind.Key, item.FilePath, item.Version));
            help.Foreground = B(Green);
            var affected = string.Join("、", DevTools.Kinds.Where(k => keys.Contains(k.Key)).Select(k => k.Title));
            help.Text = choice == null ? affected + " 已切换为跟随开发环境。" :
                (keys.Count > 1 ? "已同步匹配 " : "已选择 ") + affected + "，只影响这个项目。";
        }

        foreach (var kind in DevTools.Kinds)
        {
            var pin = draft.Tools.FirstOrDefault(t => t.Key == kind.Key);
            var current = pin == null ? defaults.FirstOrDefault(t => t.Kind == kind) : Exact(pin);
            var matches = projectTools.Where(t => t.Kind == kind).ToArray();
            var combo = new ComboBox();
            var inherited = defaults.FirstOrDefault(t => t.Kind == kind);
            combo.Items.Add(VersionOption("跟随 · " + (inherited?.Display ?? "未安装"), "跟随开发环境的版本选择", null));
            combo.SelectedIndex = 0;
            foreach (var tool in matches)
            {
                var same = matches.Where(x => x.Display == tool.Display).ToList();
                var label = tool.Display + (same.Count > 1 ? "  ·  " + (same.IndexOf(tool) + 1) : "");
                var option = VersionOption(label, tool.FilePath, tool);
                combo.Items.Add(option);
                if (pin != null && tool == current) combo.SelectedItem = option;
            }
            var path = current?.Bin ?? "可在「开发环境 → 下载与更新」中安装";
            if (pin != null && current == null)
            {
                var missing = VersionOption("失效 · " + pin.Version, pin.FilePath, pin);
                combo.Items.Add(missing);
                combo.SelectedItem = missing;
                path = "请重新选择版本或改为跟随开发环境";
            }
            combo.IsEnabled = matches.Length > 0 || pin != null;
            var row = VersionRow(kind, combo, path, null);
            combo.Tag = "project-tool-" + kind.Key;
            if (pin != null) combo.Foreground = B(current == null ? Danger : Green);
            combo.SelectionChanged += (_,_) =>
            {
                if (combo.SelectedItem is not ComboBoxItem option || option.Tag is ProjectTool) return;
                try { Choose(kind, option.Tag as DevInstall); }
                catch (Exception ex) { help.Text = App.ErrorMessage(ex); help.Foreground = B(Danger); }
                redraw();
            };
            if (rows.Children.Count > 0) rows.Put(Rule());
            rows.Put(row);
        }
    }

    private void ProjectServiceRows(ProjectProfile draft, StackPanel rows, Action redraw, Action count)
    {
        var records = Opt.Installs.Where(i => i.Active).ToArray();
        bool Matches(ProjectService binding, InstallRecord i) =>
            binding.Token == i.Token && binding.Name == i.Name && binding.Tag == i.Tag;
        foreach (var stale in draft.Services.Where(binding => !records.Any(i => Matches(binding,i))))
        {
            var remove = Btn("解除绑定", () => { draft.Services.Remove(stale); redraw(); }, "close", "link");
            var label = $"{stale.Name}  ·  {stale.Tag}  已移除、归档或切换版本";
            rows.Put(Pair(Txt(label,12,Danger).Tip(label), remove).MarginOf(8,4,6,4), Rule());
        }
        if (records.Length == 0)
        {
            rows.Put(Txt("暂无可选实例。可先保存项目，再到「服务商店」安装所需服务。", 12, Hint).MarginOf(10,15));
            return;
        }
        foreach (var record in records)
        {
            var pkg = Catalog.ByKey(record.Product);
            var instance = services.FirstOrDefault(s => s.Owned && s.Origin == Origin.Docker &&
                s.Id == record.Name && s.Package == pkg && s.Port == record.Port);
            var saved = draft.Services.FirstOrDefault(binding => Matches(binding,record));
            var check = Check("", saved != null).Tip("启动项目时使用 " + record.Name);
            check.Tag = "project-service-" + record.Name;
            var title = V(Txt(pkg.Name,12.5,Ink,true),Txt(record.Name,11.5,Hint).Tip(record.Name)).Centered();
            var status = Badge(instance?.Status ?? "待检查", instance?.Running == true);
            FrameworkElement extra = new Border();
            string site = saved?.Site ?? "";
            void Update()
            {
                draft.Services.RemoveAll(binding => Matches(binding,record));
                if (check.IsChecked == true) draft.Services.Add(new(record.Token,record.Name,record.Tag,site));
                extra.IsEnabled = check.IsChecked == true;
                count();
            }
            if (pkg.Key == "nginx")
            {
                string[] available = [];
                string detail = "可选择本机已有的 .conf 站点配置";
                try
                {
                    if (instance?.ContainerId == null) throw new IOException("请先刷新服务，确认 Nginx 实例归属。");
                    record.PrepareDirectory(true);
                    var admin = new SiteAdmin(new LocalAdmin(store,instance));
                    if (File.GetAttributes(admin.Root).HasFlag(FileAttributes.ReparsePoint) ||
                        File.GetAttributes(admin.Conf).HasFlag(FileAttributes.ReparsePoint))
                        throw new IOException("站点配置目录不能是链接。");
                    available = admin.Files().Where(f =>
                    {
                        try { return !File.GetAttributes(admin.FilePath(f)).HasFlag(FileAttributes.ReparsePoint); }
                        catch (ArgumentException) { return false; }
                    }).ToArray();
                }
                catch (Exception ex) { detail = App.ErrorMessage(ex); }
                bool missing = site != "" && !available.Contains(site);
                string[] keys = ["", ..available];
                string[] labels = [available.Length == 0 ? "仅启动 · 无可选站点" : "仅启动实例", ..available];
                if (missing) { keys = [..keys,site]; labels = [..labels,"失效 · " + site]; }
                var sites = Selector(keys, labels, site, value => { site = value; Update(); }, 173);
                sites.Tag = "project-site-" + record.Name;
                sites.SelectionChanged += (_,_) => sites.Foreground = B(site != "" && !available.Contains(site) ? Danger : BodyInk);
                if (missing) sites.Foreground = B(Danger);
                extra = sites.Tip(detail);
                extra.IsEnabled = check.IsChecked == true;
            }
            check.Checked += (_,_) => Update();
            check.Unchecked += (_,_) => Update();
            var version = Mono(instance?.DisplayVersion ?? record.Tag,12).Tip(record.Tag);
            var row = Cols("29 34 * 90 68 86 173", check.Left(), Logo(pkg,23).Left(), title.MarginOf(0,0,7),
                version, Mono(record.Port.ToString(),12,Hint).Tip("本机端口"), status, extra);
            rows.Put(row.MarginOf(8,6,7,6),Rule());
        }
    }

    private static void ProjectShellRows(ProjectProfile draft, StackPanel rows, Action redraw)
    {
        var shells = draft.Shells;
        var add = Btn("添加标签", () =>
        {
            if (shells.Count >= 6) return;
            shells.Add(new(shells.LastOrDefault()?.Shell ?? "cmd"));
            redraw();
        }, "plus","link");
        add.IsEnabled = shells.Count < 6;
        add.Tag = "project-add-shell";
        var header = Cols("27 155 151 * 93", Txt("#",12,Hint),Txt("终端",12,Hint),Txt("标签名（可选）",12,Hint),
            Txt("项目内目录（可选）",12,Hint),add.Right());
        rows.Put(header.MarginOf(8,1,4,2), Rule());
        var available = AvailableShells();
        var names = Storage.ShellKinds.Select(k => LocalShellName(k) + (available.Contains(k) ? "" : "（未安装）")).ToArray();
        for (int index = 0; index < shells.Count; index++)
        {
            int i = index;
            var item = shells[i];
            var shell = Selector(Storage.ShellKinds,names,item.Shell,k=>shells[i]=shells[i] with {Shell=k},146).Left();
            shell.Tag = "project-shell-" + i;
            var title = ProjectInput(item.Title,"project-title-" + i,40);
            title.TextChanged += (_,_) => shells[i] = shells[i] with { Title=title.Text.Trim() };
            var folder = ProjectInput(item.RelativePath,"project-folder-" + i);
            folder.TextChanged += (_,_) => shells[i] = shells[i] with { RelativePath=folder.Text.Trim() };
            void Move(int to)
            {
                (shells[i],shells[to]) = (shells[to],shells[i]);
                redraw();
            }
            var up = Symbol("up","上移标签",()=>Move(i-1),28);
            var down = Symbol("down","下移标签",()=>Move(i+1),28);
            var remove = Symbol("close","移除标签",()=>{shells.RemoveAt(i);redraw();},28);
            up.IsEnabled = i > 0; down.IsEnabled = i + 1 < shells.Count; remove.IsEnabled = shells.Count > 1;
            up.Tag = "project-up-" + i; down.Tag = "project-down-" + i; remove.Tag = "project-remove-" + i;
            var row = Cols("27 155 151 * 93", Mono((i+1).ToString(),12,Hint), shell, title.MarginOf(0,0,9),
                folder, H(up,down,remove).Right());
            rows.Put(row.MarginOf(8,5,4,5),Rule());
        }
    }
}
