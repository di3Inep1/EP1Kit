namespace EP1Kit;
public partial class MainWindow
{
    private void DatabasePage(LocalAdmin local)
    {
        int epoch = toolEpoch, refresh = 0, tabRequest = 0;
        var db = new DatabaseAdmin(local);
        var x = local.Instance;
        string selected = "", table = "", mode = "data";
        var pick = new ComboBox { MinWidth = 150, MaxWidth = 240, Height=30, MinHeight=30, FontSize=12.5 };
        var tables = V(); var tabs = H();
        var right = new ContentControl { HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch };
        var label = Txt("数据表", 13, Ink, true);
        var hint = Txt("", 12, Hint);
        var sql = Editor(sqlDrafts.GetValueOrDefault(x.Id) ?? "SELECT DATABASE() AS current_database, VERSION() AS server_version;");
        sql.TextChanged += (_, _) => sqlDrafts[x.Id] = sql.Text;
        var sqlResult = new ContentControl { HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch, Content = Loading("运行查询后会在这里显示结果。") };
        string[] names = []; string filterText = ""; bool binding = false;
        bool Current() => toolEpoch == epoch && !closed;
        void Error(Exception e)
        {
            if (Current()) right.Content = HintBar(e.Message, true).MarginOf(12, 12, 12);
        }
        async void RunSql()
        {
            if (!Current() || selected == "") return;
            int request = ++tabRequest;
            sqlResult.Content = Loading("正在执行只读查询…");
            try
            {
                var result = await db.Query(selected, sql.Text);
                if (Current() && request == tabRequest) sqlResult.Content = GridViewOf(result);
            }
            catch (Exception e) { if (Current() && request == tabRequest) sqlResult.Content = HintBar(e.Message, true).MarginOf(0, 5); }
        }
        sql.PreviewKeyDown += (_, e) => { if (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.Control) { e.Handled = true; RunSql(); } };
        var sqlToolbar = Pair(Txt("只读查询  ·  最多显示 200 行", 12, Hint), Btn("运行查询", RunSql, "start", "primary", 28).Tip("运行查询 (Ctrl+Enter)"));
        var sqlPane = Rows("121 39 1 *", sql, sqlToolbar.MarginOf(11,0,11), Rule(), sqlResult);
        void DrawNames()
        {
            tables.Children.Clear();
            foreach (string name in names.Where(n => n.Contains(filterText, StringComparison.OrdinalIgnoreCase)))
            {
                var btn = Btn("", () => { table = name; mode = "data"; DrawNames(); ReadRight(); }, "", "flat", 28);
                btn.Width = double.NaN; btn.HorizontalContentAlignment = HorizontalAlignment.Stretch; btn.Padding = new Thickness(9, 0, 7, 0);
                btn.Content = Cols("22 *", Glyph("grid", 14, name == table ? Green : Muted).Left(), Txt(name, 12.5, name == table ? Green : BodyInk, name == table));
                if (name == table) btn.Background = B(Light); btn.Tip(name); tables.Put(btn.MarginOf(0, 0, 1, 1));
            }
            if (tables.Children.Count == 0) tables.Put(Txt(names.Length == 0 ? "此数据库还没有表" : "未找到匹配的表", 12, Hint).MarginOf(8, 13));
        }
        async void ReadRight()
        {
            int request = ++tabRequest;
            tabs.Children.Clear();
            foreach (var pair in new[] { ("data", "数据预览"), ("schema", "表结构"), ("sql", "SQL 查询") })
            {
                string key = pair.Item1;
                tabs.Put(StripTab(pair.Item2, () => { mode = key; ReadRight(); }, mode == key));
            }
            hint.Text = mode == "sql" ? selected : table;
            if (mode == "sql") { right.Content = sqlPane; return; }
            if (table == "") { right.Content = Loading("选择左侧数据表，或新建一张表。"); return; }
            right.Content = Loading("正在读取 " + table + "…");
            try
            {
                var result = mode == "schema" ? await db.Schema(selected, table) : await db.Preview(selected, table);
                if (Current() && request == tabRequest) right.Content = GridViewOf(result);
            }
            catch (Exception e) { if (request == tabRequest) Error(e); }
        }
        void NewDatabase()
        {
            var name = Input("", 64);
            async void Create()
            {
                string value = name.Text.Trim();
                await Perform("新建数据库", async p => { p("正在创建 " + value + "…"); await db.CreateDatabase(value); chosenDb[x.Id] = value; });
            }
            Pop("新建数据库", V(Field("数据库名称", name), HintBar("创建在 " + x.Name + "，字符集为 utf8mb4。已有同名库会保留。").MarginOf(0, 14)), [Btn("取消", Dismiss), Btn("创建数据库", Create, "plus", "primary")], 470);
            name.Focus();
        }
        void NewTable()
        {
            if (selected == "") return;
            string current = selected;
            var name = Input("", 64);
            var fields = Editor("name VARCHAR(120)\ncreated_at DATETIME"); fields.Height = 130;
            async void Create()
            {
                string value = name.Text.Trim();
                await Perform("新建数据表", async p => { p("正在创建 " + current + "." + value + "…"); await db.CreateTable(current, value, fields.Text); },
                    () => { table = value; mode = "data"; LoadTables(); });
            }
            Pop("新建数据表 · " + current, V(Field("表名", name), Field("字段与类型，每行一个", fields).MarginOf(0, 15),
                HintBar("默认创建自增主键 id。可使用 INT、BIGINT、VARCHAR(n)、DECIMAL(m,n)、TEXT、JSON、DATE 或 DATETIME 等类型。").MarginOf(0, 14)),
                [Btn("取消", Dismiss), Btn("创建表", Create, "plus", "primary")]);
        }
        async void Backup()
        {
            if (selected == "") return;
            string current = selected, output = "";
            await Perform("导出数据库", async p => { p("正在将 " + current + " 写入本机 SQL 文件…"); output = await db.Backup(current); },
                () => Pop("数据库已导出", V(Txt(output, 13, BodyInk, false, true), Txt($"文件大小  {new FileInfo(output).Length:N0} 字节", 12, Hint).MarginOf(0, 10)),
                [Btn("关闭", Dismiss), Btn("打开备份目录", () => { Dismiss(); OpenPath(db.BackupRoot); }, "folder", "primary")]));
        }
        Button addTable = null!, backup = null!;
        addTable = Btn("新建表", NewTable, "plus", "link", 29);
        backup = Btn("导出 SQL", Backup, "install");
        var create = Btn("新建数据库", NewDatabase, "plus", "primary").MarginOf(10);
        var search = Search("筛选数据表", v => { filterText = v; DrawNames(); }, "", double.NaN);
        var head = Pair(H(Glyph("database", 18, Green).MarginOf(0, 0, 8), Txt("数据库", 13, Ink, true).MarginOf(0, 0, 12), pick), H(backup, create));
        var panel = Box(Rows("36 a *", Pair(label, addTable).MarginOf(13,0,6), search.MarginOf(9,0,9,7), Scroll(tables).MarginOf(5,0,3)), Pale,0,"");
        hint.TextAlignment = TextAlignment.Right;
        var pane = Rows("36 1 *", Cols("a *",tabs, hint.MarginOf(10,0,13)), Rule(), right);
        var splitter = new GridSplitter
        {
            HorizontalAlignment = HorizontalAlignment.Stretch, Background=B(Line), ResizeDirection=GridResizeDirection.Columns,
            ResizeBehavior=GridResizeBehavior.PreviousAndNext, ShowsPreview=true
        };
        var browser = Cols("204 3 *", panel, splitter, pane);
        browser.ColumnDefinitions[0].MinWidth=168;
        browser.ColumnDefinitions[0].MaxWidth=320;
        Body.Content = Rows("42 1 *", head.MarginOf(13,0,13), Rule(), browser);
        async void LoadTables()
        {
            int request = ++refresh; tabRequest++;
            string current = selected;
            if (current == "") return;
            bool system = new[] { "sys", "performance_schema", "mysql", "information_schema" }.Contains(current);
            addTable.IsEnabled = !system; backup.IsEnabled = !system;
            chosenDb[x.Id] = current;
            right.Content = Loading("正在读取数据表…"); tables.Children.Clear();
            sqlResult.Content = Loading("运行查询后会在这里显示结果。");
            try
            {
                var data = await db.Tables(current);
                if (!Current() || request != refresh) return;
                names = data.Rows.Select(r => r[0]).ToArray();
                if (!names.Contains(table)) table = names.FirstOrDefault() ?? "";
                label.Text = "数据表  " + names.Length;
                if (table == "") mode = "sql";
                DrawNames(); ReadRight();
            }
            catch (Exception e) { if (request == refresh) Error(e); }
        }
        pick.SelectionChanged += (_, _) => { if (!binding && pick.SelectedItem is string value) { selected = value; table = ""; mode = "data"; LoadTables(); } };
        async void Load()
        {
            backup.IsEnabled = addTable.IsEnabled = create.IsEnabled = false;
            right.Content = Loading();
            try
            {
                var databases = await db.Databases();
                if (!Current()) return;
                binding = true; pick.ItemsSource = databases;
                int index = Array.IndexOf(databases, chosenDb.GetValueOrDefault(x.Id) ?? "app");
                pick.SelectedIndex = databases.Length == 0 ? -1 : Math.Max(index, 0);
                selected = pick.SelectedItem as string ?? ""; binding = false; create.IsEnabled = true;
                if (selected == "") right.Content = Loading("请先创建数据库。"); else LoadTables();
            }
            catch (Exception e) { Error(e); }
        }
        Load();
    }
    private readonly Dictionary<string, string> brokerTabs = new();
    private void BrokerPage(LocalAdmin local)
    {
        int epoch = toolEpoch;
        var x = local.Instance;
        var api = new BrokerAdmin(local);
        var tabs = H();
        string section = brokerTabs.GetValueOrDefault(x.Id) ?? "queues";
        var stats = new UniformGrid { Rows = 1, Columns = 4 };
        var data = new ContentControl { HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch, Content = Loading() };
        var controls = H();
        var note = Txt(x.Name + "  ·  127.0.0.1:" + x.ConsolePort, 12, Hint);
        var web = Btn("打开官方控制台", async () =>
        {
            try { await local.Verify(); Runner.Open($"http://127.0.0.1:{x.ConsolePort}/"); } catch (Exception e) { Toast(e.Message, true); }
        }, "open", "link", 28);
        var banner = Pair(H(Glyph("queue", 16, Green).MarginOf(0, 0, 8), note), H(Btn("复制用户名", () => Copy("admin"), "copy", "link", 30),
            Btn("复制密码", () => Copy(local.Secret()), "copy", "link", 30).MarginOf(5), web.MarginOf(6)));
        var listing = Rows("36 1 *", Pair(tabs, controls).MarginOf(4, 0, 12), Rule(), data);
        Body.Content = Rows("35 1 * 1 35", Box(stats, Pale, 0, ""), Rule(), listing, Rule(), banner.MarginOf(13,0,10));
        int request = 0;
        void Metric(string label, string value, string iconName, string color)
        {
            stats.Put(H(Glyph(iconName, 15, color), Txt(label,12,BodyInk).MarginOf(7,0,9), Mono(value,14,Ink,true)).MarginOf(14));
        }
        void Metrics(BrokerView? state)
        {
            stats.Children.Clear();
            Metric("队列", state?.Queues.ToString("N0") ?? "—", "queue", "#4778CD");
            Metric("就绪消息", state?.Ready.ToString("N0") ?? "—", "layers", Green);
            Metric("未确认消息", state?.Pending.ToString("N0") ?? "—", "clock", "#CE8C30");
            Metric("消费者", state?.Consumers.ToString("N0") ?? "—", "pulse", "#785DB8");
        }
        void Create()
        {
            string type = section;
            string title = type == "queues" ? "新建队列" : type == "exchanges" ? "新建交换机" : "新增绑定";
            var host = Input("/", 150); var name = Input("", 160); var target = Input("", 160); var key = Input("", 160);
            var picker = new ComboBox { ItemsSource = new[] { "direct", "topic", "fanout", "headers" }, SelectedIndex = 0 };
            var body = V(Field("虚拟主机", host), Field(type == "queues" ? "队列名称" : "交换机名称", name).MarginOf(0, 14));
            if (type == "exchanges") body.Put(Field("交换机类型", picker).MarginOf(0, 14));
            if (type == "bindings") body.Put(Field("目标队列", target).MarginOf(0, 14), Field("路由键", key).MarginOf(0, 14));
            body.Put(HintBar(type == "bindings" ? "将所选交换机绑定到已有队列。" : "将在 " + x.Name + " 创建持久化资源，不自动删除。").MarginOf(0, 15));
            async void Save()
            {
                await Perform(title, async p => { p("正在提交到 " + x.Name + "…"); await api.Create(type, host.Text.Trim(), name.Text.Trim(), (string)picker.SelectedItem, target.Text.Trim(), key.Text); }, Load);
            }
            Pop(title, body, [Btn("取消", Dismiss), Btn(title, Save, "plus", "primary")], 480);
        }
        async void Load()
        {
            int id = ++request;
            tabs.Children.Clear(); controls.Children.Clear();
            foreach (var pair in new[] { ("queues", "队列"), ("exchanges", "交换机"), ("bindings", "绑定"), ("connections", "连接"), ("vhosts", "虚拟主机") })
            {
                tabs.Put(StripTab(pair.Item2, () => { section = pair.Item1; brokerTabs[x.Id] = section; Load(); }, section == pair.Item1));
            }
            if (section is "queues" or "exchanges" or "bindings") controls.Put(Btn(section == "queues" ? "新建队列" : section == "exchanges" ? "新建交换机" : "新增绑定", Create, "plus", "primary", 28));
            data.Content = Loading("正在读取 RabbitMQ 管理接口…");
            try
            {
                var view = await api.Fetch(section);
                if (epoch != toolEpoch || id != request) return;
                Metrics(view);
                data.Content = GridViewOf(view.Details);
                note.Text = "RabbitMQ " + view.Version + "  ·  " + view.Connections + " 个连接";
            }
            catch (Exception e) { if (epoch == toolEpoch && id == request) data.Content = HintBar(e.Message, true).MarginOf(15, 13, 15).Centered(); }
        }
        Metrics(null); Load();
    }
}

