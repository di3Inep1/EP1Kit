using System.Windows.Data;
namespace EP1Kit;

public partial class MainWindow
{
    private readonly Dictionary<string, string> selectedTools = new();
    private readonly Dictionary<string, string> chosenDb = new();
    private readonly Dictionary<string, string> sqlDrafts = new();
    private readonly Dictionary<string, string> configSelection = new();
    private int toolEpoch;
    private bool dirtyConfig;
    private bool IsToolPage => page is "nginx" or "mysql" or "rabbitmq";
    private static string ToolKey(Instance item) => item.Package.Key == "mariadb" ? "mysql" : item.Package.Key;
    private bool ConfirmLeave()
    {
        if (!dirtyConfig) return true;
        if (MessageBox.Show(this, "Nginx 配置有未保存的更改。确定放弃草稿吗？", "EP1Kit", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes) return false;
        dirtyConfig = false; return true;
    }
    private void OpenTool(Instance x)
    {
        if (!x.HasTools) return;
        var key = ToolKey(x); selectedTools[key] = x.Id; Navigate(key);
    }
    private async Task ReloadTool()
    {
        if (working || !ConfirmLeave()) return;
        int epoch = toolEpoch;
        await RefreshAll();
        if (epoch == toolEpoch && IsToolPage && !Modal && !dirtyConfig) DrawPage();
    }
    private static FrameworkElement CenterNotice(Package pkg, string title, string note, Button? action = null)
    {
        var icon = Logo(pkg, 38);
        var a = Txt(title, 15, Ink, true); a.TextAlignment = TextAlignment.Center;
        var b = Txt(note, 12.5, Hint, false, true); b.MaxWidth = 475; b.TextAlignment = TextAlignment.Center;
        b.LineHeight=21;
        var group = V(icon, a.MarginOf(0, 11), b.MarginOf(0, 6));
        if (action != null) { action.HorizontalAlignment = HorizontalAlignment.Center; group.Put(action.MarginOf(0, 15)); }
        group.HorizontalAlignment = HorizontalAlignment.Center;
        return group.Centered().MarginOf(18,12,18,32);
    }
    private static FrameworkElement Loading(string message = "正在读取本机实例…")
    {
        var label = Txt(message, 12.5, Hint, false, true);
        label.HorizontalAlignment = HorizontalAlignment.Center;
        return Box(label, White, 0, "", 12);
    }
    private void ToolPage()
    {
        var pkg = Catalog.ByKey(page);
        var all = services.Where(x => x.HasTools && ToolKey(x) == page).OrderByDescending(x => x.Running).ThenBy(x => x.Name).ToArray();
        var refresh = Btn("刷新", async () => await ReloadTool(), "refresh");
        if (all.Length == 0)
        {
            Actions.Put(refresh);
            var note = page switch
            {
                "nginx" => "编辑站点配置、检查语法并平滑重载，保存前自动备份。",
                "mysql" => "查看数据库和表结构，创建数据库、查询数据并导出 SQL。",
                _ => "查看消息积压、消费者和连接，管理队列、交换机和绑定。"
            };
            Body.Content = CenterNotice(pkg, "尚未安装 " + pkg.Name + " 实例", note + "\n这里只显示由 EP1Kit 安装的本机实例。", Btn("安装 " + pkg.Name, () => InstallDialog(pkg), "plus", "primary"));
            return;
        }
        int index = Math.Max(0, Array.FindIndex(all, i => i.Id == selectedTools.GetValueOrDefault(page)));
        var x = all[index]; selectedTools[page] = x.Id;
        var select = new ComboBox { ItemsSource = all.Select(s => $"{(s.Name.Length > 13 ? s.Name[..10] + "…" : s.Name)}  ·  {s.DisplayVersion}  ·  {s.Port}").ToArray(), Width = 239, FontSize = 12, MinHeight=30, Height=30, SelectedIndex = index };
        bool resetting = false;
        select.SelectionChanged += (_, _) =>
        {
            if (resetting || select.SelectedIndex < 0) return;
            if (!ConfirmLeave()) { resetting = true; select.SelectedIndex = index; resetting = false; return; }
            selectedTools[page] = all[select.SelectedIndex].Id; DrawPage();
        };
        select.Tip(x.Name + "  ·  " + x.DisplayVersion + "  ·  " + x.Endpoint);
        if (x.CanSwitch && page == "mysql")
            Actions.Put(Btn("切换版本", () => SwitchDialog(x), "swap").MarginOf(0, 0, 10));
        Actions.Put(Badge(x.Status, x.Running).MarginOf(0, 0, 10), select.MarginOf(0, 0, 10), refresh);
        if (x.ContainerId == null || (!x.Running && page != "nginx"))
        {
            Body.Content = CenterNotice(x.Package, x.Name + " · " + x.Status, "启动该本机实例后即可使用管理功能。", Btn("启动实例", () => ControlRequest(x, "start"), "start", "primary")); return;
        }
        var local = new LocalAdmin(store, x);
        switch (page)
        {
            case "nginx": SiteEditor(local); break;
            case "mysql": DatabasePage(local); break;
            case "rabbitmq": BrokerPage(local); break;
        }
    }
    private static TextBox Editor(string value) => new()
    {
        Text = value,
        AcceptsReturn = true,
        AcceptsTab = true,
        TextWrapping = TextWrapping.NoWrap,
        VerticalContentAlignment = VerticalAlignment.Top,
        HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        Background = B("#112033"),
        Foreground = B("#E0EAF5"),
        CaretBrush = B("#7DF5D3"),
        SelectionBrush = B("#468A92"),
        Padding = new Thickness(13,10,13,10),
        BorderThickness = new Thickness(0),
        FontFamily = new FontFamily("Consolas, Microsoft YaHei UI"),
        FontSize = 13
    };
    private static FrameworkElement GridViewOf(GridResult report)
    {
        var table = new DataGrid
        {
            AutoGenerateColumns = false,
            CanUserAddRows = false,
            CanUserDeleteRows = false,
            CanUserResizeRows = false,
            IsReadOnly = true,
            Background = B(White),
            BorderThickness = new Thickness(0),
            RowBackground = B(White),
            AlternatingRowBackground = B("#FAFBFC"),
            GridLinesVisibility = DataGridGridLinesVisibility.Horizontal,
            HorizontalGridLinesBrush = B("#EAF0F4"),
            HeadersVisibility = DataGridHeadersVisibility.Column,
            ColumnHeaderHeight = 29,
            RowHeight = 28,
            FontSize = 12,
            Foreground = B(BodyInk),
            SelectionUnit = DataGridSelectionUnit.CellOrRowHeader,
            ClipboardCopyMode = DataGridClipboardCopyMode.IncludeHeader,
            EnableRowVirtualization = true,
            EnableColumnVirtualization = true
        };
        var hs = new Style(typeof(DataGridColumnHeader));
        hs.Setters.Add(new Setter(Control.BackgroundProperty, B(Pale)));
        hs.Setters.Add(new Setter(Control.ForegroundProperty, B(BodyInk)));
        hs.Setters.Add(new Setter(Control.BorderBrushProperty, B(Line)));
        hs.Setters.Add(new Setter(Control.BorderThicknessProperty, new Thickness(0,0,1,1)));
        hs.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(9,0,8,0)));
        table.ColumnHeaderStyle = hs;
        var item = new Style(typeof(TextBlock));
        item.Setters.Add(new Setter(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center));
        item.Setters.Add(new Setter(FrameworkElement.MarginProperty, new Thickness(8,0,7,0)));
        item.Setters.Add(new Setter(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis));
        item.Setters.Add(new Setter(FrameworkElement.ToolTipProperty, new Binding("Text") { RelativeSource = RelativeSource.Self }));
        for (int i = 0; i < report.Headers.Length; i++)
        {
            var column = new DataGridTextColumn
            {
                Header = Txt(report.Headers[i], 12, BodyInk, true),
                Binding = new Binding($"[{i}]"),
                ElementStyle = item,
                CanUserSort = false,
                Width = new DataGridLength(i == 0 ? 1.6 : 1, DataGridLengthUnitType.Star),
                MinWidth = report.Headers[i] switch { "字段类型" => 155, "排序规则" => 182, "额外属性" => 150, _ => Math.Clamp(report.Headers[i].Length * 11 + 24, i == 0 ? 128 : 82, 215) }
            };
            table.Columns.Add(column);
        }
        table.ItemsSource = report.Rows;
        var overlay = new Grid().Put(table);
        if (report.Rows.Count == 0)
        {
            var empty = Txt("暂无记录", 13, Hint); empty.HorizontalAlignment = HorizontalAlignment.Center; empty.IsHitTestVisible = false;
            overlay.Put(empty.MarginOf(0, 28));
        }
        var caption = Txt((report.Truncated ? $"已显示前 {report.Rows.Count} 条" : $"共 {report.Rows.Count} 条记录") + "   ·   选中单元格后按 Ctrl+C 复制", 11.5, Hint).MarginOf(11, 0, 7);
        return Rows("* 1 26", overlay, Rule(), caption);
    }
    private void SiteEditor(LocalAdmin local)
    {
        var site = new SiteAdmin(local); var x = local.Instance;
        if (!Directory.Exists(site.Conf)) { Body.Content = CenterNotice(x.Package, "未找到站点配置目录", site.Conf); return; }
        var names = site.Files().ToList();
        string current = configSelection.GetValueOrDefault(x.Id) ?? "default.conf";
        if (!names.Contains(current)) current = names.FirstOrDefault() ?? "default.conf";
        var select = new ComboBox { MinWidth=155, MaxWidth=214, MinHeight=28, Height=28, FontSize=12.5 };
        var status = Txt("", 12, Hint);
        var editor = Editor("");
        var fileState = Txt("", 12, Hint);
        var count = Txt("", 11.5, Hint);
        var position = Txt("",11.5,BodyInk);
        string? baseline = null;
        bool loading = false;
        var history = Btn("备份记录", History, "clock", "flat", 28);
        void Mark()
        {
            int lines = editor.Text.Count(c => c == '\n') + 1;
            count.Text = lines + " 行   ·   UTF-8";
            fileState.Text = dirtyConfig ? "有未保存的更改" : "与磁盘同步";
            fileState.Foreground = B(dirtyConfig ? "#AF721F" : Green);
        }
        void LoadFile(string file, string? initial = null)
        {
            string path = site.FilePath(file);
            baseline = File.Exists(path) ? SiteAdmin.Read(path) : null;
            loading = true;
            current = file; configSelection[x.Id] = file;
            names = site.Files().ToList(); if (!names.Contains(file)) names.Add(file);
            select.ItemsSource = names; select.SelectedItem = file;
            editor.Text = initial ?? baseline ?? ""; editor.CaretIndex = 0;
            status.Text = path; status.Tip(path);
            history.IsEnabled = site.Backups(current).Length > 0;
            loading = false; dirtyConfig = baseline == null || initial != null; Mark();
        }
        editor.TextChanged += (_, _) => { if (!loading) { dirtyConfig = true; Mark(); } };
        void Locate()
        {
            if (!editor.IsLoaded || editor.LineCount < 1) return;
            int line = editor.GetLineIndexFromCharacterIndex(editor.CaretIndex);
            if (line < 0) return;
            int column=editor.CaretIndex-editor.GetCharacterIndexFromLineIndex(line);
            position.Text=$"行 {line+1}，列 {column+1}";
        }
        editor.Loaded+=(_,_)=>Locate();
        editor.SelectionChanged+=(_,_)=>Locate();
        select.SelectionChanged += (_, _) =>
        {
            if (loading || select.SelectedItem is not string file || file == current) return;
            if (!ConfirmLeave()) { loading = true; select.SelectedItem = current; loading = false; return; }
            LoadFile(file);
        };
        void NewFile()
        {
            var input = Input("local.conf", 90);
            var domain = Input("demo.local", 160);
            void Create()
            {
                string name = input.Text.Trim(), host = domain.Text.Trim();
                try
                {
                    if (File.Exists(site.FilePath(name))) { Toast("已存在同名配置，请更换文件名。", true); return; }
                    if (!Regex.IsMatch(host, @"^[a-zA-Z0-9][a-zA-Z0-9.-]*$")) { Toast("请输入有效的本地域名。", true); return; }
                    string draft = "server {\n    listen 80;\n    server_name " + host + ";\n    root /usr/share/nginx/html;\n    index index.html;\n\n    location / {\n        try_files $uri $uri/ =404;\n    }\n}\n";
                    if (!ConfirmLeave()) return;
                    Dismiss(); LoadFile(name, draft); editor.Focus();
                }
                catch (Exception e) { Toast(e.Message, true); }
            }
            Pop("新增站点配置", V(Field("配置文件名", input), Field("本地域名", domain).MarginOf(0, 14),
                HintBar("新配置使用当前实例的网站目录。保存后生效，不会自动改写 Windows hosts。").MarginOf(0, 16)),
                [Btn("取消", Dismiss), Btn("生成草稿", Create, "plus", "primary")]);
        }
        void History()
        {
            var backups = site.Backups(current);
            var picker = new ComboBox { ItemsSource = backups.Select(f => Path.GetFileNameWithoutExtension(f).Replace('_', ' ')).ToArray(), SelectedIndex = 0 };
            var view = LogBox("", 240);
            void ReadSelected() { if (picker.SelectedIndex >= 0) view.Text = SiteAdmin.Read(backups[picker.SelectedIndex]); }
            picker.SelectionChanged += (_, _) => ReadSelected(); ReadSelected();
            Pop("备份记录 · " + current, V(picker, view.MarginOf(0, 12), Txt("载入后可先检查内容，点击保存才会替换当前配置。", 12, Hint).MarginOf(0, 12)),
                [Btn("取消", Dismiss), Btn("载入为草稿", () => { if (!ConfirmLeave()) return; editor.Text = view.Text; dirtyConfig = true; Mark(); Dismiss(); }, "restore", "primary")], 680);
        }
        async void Test()
        {
            string output = "";
            await Perform("检查配置", async report => { report("正在独立容器中检查当前草稿…"); output = await site.Validate(current, editor.Text); },
                () => Pop("配置检查通过", Txt(output, 13, BodyInk, false, true), [Btn("返回编辑器", Dismiss, "", "primary")]));
        }
        async void Save()
        {
            var draft = editor.Text;
            await Perform("保存 Nginx 配置", p => site.Apply(current, baseline, draft, p), () => LoadFile(current), x.Running ? "配置已保存并平滑重载" : "配置已保存，启动后生效");
        }
        LoadFile(current);
        var open=Btn("网站目录",()=>OpenPath(site.Web),"folder","flat",28);
        var files=H(select,Btn("新建配置",NewFile,"plus","link",28).MarginOf(5),history.MarginOf(3),open.MarginOf(3));
        var actions=H(Btn("检查配置",Test,"check").MarginOf(0,0,7),Btn(x.Running?"保存并重载":"保存配置",Save,"refresh","primary"));
        var bottom=Pair(status.MarginOf(0,0,10),H(fileState,position.MarginOf(16),count.MarginOf(16)));
        Body.Content=Rows("43 * 29",Pair(files,actions).MarginOf(13,0,13),editor,bottom.MarginOf(13,0,13));
    }
}

