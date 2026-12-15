using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;
using EP1Kit;
internal static class DevCheck
{
    private sealed class MemoryVariables : IUserVariables
    {
        public Dictionary<string,UserVariable> Values = new(StringComparer.OrdinalIgnoreCase);
        public int Broadcasts;
        public bool ThrowOnce;
        public UserVariable Read(string key) => Values.GetValueOrDefault(key, new UserVariable(null));
        public void Write(string key, UserVariable value)
        {
            if (key == "Path" && ThrowOnce) { ThrowOnce = false; throw new IOException("Injected failure"); }
            if (value.Text == null) Values.Remove(key); else Values[key] = value;
        }
        public void Broadcast() => Broadcasts++;
    }
    private static void Check(bool ok, string result)
    {
        if (!ok) throw new InvalidOperationException(result);
        Console.WriteLine("PASS " + result);
    }
    private static IEnumerable<T> Find<T>(DependencyObject o) where T:DependencyObject
    {
        if (o is T t) yield return t;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(o); i++)
            foreach (var item in Find<T>(VisualTreeHelper.GetChild(o, i))) yield return item;
    }
    public static async Task Run(MainWindow w, Storage store, bool production, Func<string,Task> save)
    {
        var flags = BindingFlags.Instance | BindingFlags.NonPublic;
        object? Get(string name) => typeof(MainWindow).GetField(name, flags)!.GetValue(w);
        void Call(string name, params object[] args) => typeof(MainWindow).GetMethod(name, flags)!.Invoke(w, args);
        async Task Press(DependencyObject root, string text)
        {
            var button = Find<Button>(root).First(b => Find<TextBlock>(b).Any(t => t.Text == text));
            Check(button.IsEnabled && button.IsVisible, "enabled " + text);
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); await Task.Delay(120); w.UpdateLayout();
        }
        var dialog = (Border)Get("Dialog")!;
        await Press(w, "开发环境");
        for (int i = 0; i < 150 && Get("devInstalls") == null; i++) await Task.Delay(100);
        var tools = (List<DevInstall>?)Get("devInstalls") ?? throw new Exception("Scan failed");
        foreach (var t in tools.OrderBy(t => t.Kind.Key)) Console.WriteLine($"{t.Kind.Key} {t.Display} {t.Vendor} {(t.InPath ? "PATH" : "-")} {t.FilePath}");
        Check(!tools.Any(t => t.FilePath.Contains("phpstudy", StringComparison.OrdinalIgnoreCase)), "independent tools only");
        if (Environment.GetCommandLineArgs().Contains("--downloads"))
        {
            bool Has(string label) => Find<TextBlock>(dialog).Any(t=>t.Text.Contains(label));
            async Task Until(Func<bool> condition,string label,int seconds=120)
            {
                for(int i=0; i<seconds*5 && !condition(); i++) { await Task.Delay(200); w.UpdateLayout(); }
                if (!condition()) Console.WriteLine(string.Join("|",Find<TextBlock>(dialog).Select(t=>t.Text)));
                Check(condition(),label);
            }
            var configBefore=File.ReadAllText(store.ConfigFile);
            await Press(w,"下载与更新");
            Call("Dismiss");
            await Task.Delay(250);
            Check(dialog.Child==null,"dismiss cancels unfinished checks");
            await Press(w,"下载与更新");
            await Until(()=>Has("已检查 13 / 13"),"catalog finished",180);
            Console.WriteLine(Find<TextBlock>(dialog).First(t=>t.Text.StartsWith("已检查")).Text);
            await save("downloads");
            async Task Picker(string key)
            {
                Call("ToolPicker", DevTools.Kinds.First(t=>t.Key==key),false,null!);
                await Until(()=>Has("选择版本") || Has("重试"),key+" choices");
                Check(Has("选择版本"),key+" release");
                await Task.Delay(250);
            }
            await Picker("jdk"); await save("download-jdk");
            Check(Find<ComboBox>(dialog).Single().Items.Count>1,"multiple JDK releases");
            await Picker("php"); await save("download-php");
            var versions=Find<ComboBox>(dialog).Single();
            Check(versions.Items.Count>1,"multiple PHP builds");
            versions.SelectedIndex=versions.Items.Cast<string>().ToList().FindIndex(t=>t.StartsWith("8.3."));
            w.UpdateLayout();
            Check(Find<Button>(dialog).Any(b=>b.IsEnabled&&Find<TextBlock>(b).Any(t=>t.Text=="下载并安装")),"compatible PHP enabled");
            await Picker("npm"); await Until(()=>!Has("正在查找可用版本"),"resolve npm engine"); await save("download-npm");
            await Picker("node"); await save("download-node");
            Check(File.ReadAllText(store.ConfigFile)==configBefore,"no user changes on check");
            if (production) { Call("Dismiss"); return; }
            var field=typeof(MainWindow).GetField("devInstalls",flags)!;
            field.SetValue(w,tools.Where(t=>t.Kind.Key!="node").ToList());
            await Picker("npm"); await Until(()=>Has("将先安装 Node.js"),"automatic Node dependency plan");
            field.SetValue(w,tools);
            await Picker("composer");
            await Press(dialog,"仅下载"); await Until(()=>Has("下载完成")||Has("未完成"),"save package");
            Check(Has("下载完成") && !Directory.Exists(Path.Combine(store.Root,"tools","composer")),"download only does not install");
            await Press(dialog,"继续安装"); await Until(()=>Has("选择版本"),"return to selected release");
            await Press(dialog,"下载并安装"); await Until(()=>Has("安装完成")||Has("未完成"),"install tool");
            if (!Has("安装完成")) Console.WriteLine(string.Join("|",Find<TextBlock>(dialog).Select(t=>t.Text)));
            Check(Has("安装完成"),"install verified package");
            Check(File.ReadAllText(store.ConfigFile)==configBefore,"install never rewrites choices");
            var after=(List<DevInstall>)Get("devInstalls")!;
            var fresh=after.Single(t=>t.Managed && t.Kind.Key=="composer");
            Check(DevTools.Resolve(after,store.Settings.DevChoices).First(t=>t.Kind.Key=="composer").FilePath==tools.First(t=>t.Kind.Key=="composer").FilePath,"parallel install preserves original");
            await Press(dialog,"用于终端");
            Check(new Storage(store.Root).Settings.DevChoices["composer"]==fresh.FilePath,"explicitly select new tool");
            string next=store.Root+"-move";
            store.ChangeRoot(next); store.EditPreferences(p=>p.Refresh=45);
            var reopened=new Storage(next);
            var scan=DevTools.Scan([], [next,..reopened.Settings.ToolRoots]);
            Check(scan.Any(t=>t.FilePath==fresh.FilePath && t.Managed),"managed tool survives workspace switch and preference edit");
            Console.WriteLine("PASS DOWNLOAD UI SUITE");
            return;
        }
        await save("dev");
        w.Width=960; w.Height=650; await save("dev-small");
        w.Width=1160; w.Height=770; await Task.Delay(120);
        var node = tools.FirstOrDefault(t => t.Kind.Key == "node");
        var jdk = tools.FirstOrDefault(t => t.Kind.Key == "jdk");
        if (jdk != null)
        {
            Call("DevVersions",jdk.Kind); await save("dev-jdk"); Call("Dismiss");
        }
        if (node != null)
        {
            Call("DevVersions",node.Kind); await save("dev-versions");
            var options = Find<RadioButton>(dialog).ToList();
            var other = tools.FirstOrDefault(t => t.Kind == node.Kind && t != node);
            if (other != null) options[1].IsChecked = true;
            await Press(dialog,"设为用户默认…"); await save("dev-confirm");
            Check(Find<TextBlock>(dialog).Any(t => t.Text.Contains("用户默认版本")), "user default preview");
            await Press(dialog, "返回");
            if (!production && other != null)
            {
                Check(Find<RadioButton>(dialog).Skip(1).First().IsChecked == true, "preserves choice on preview return");
                await Press(dialog,"用于终端");
                Check(new Storage(store.Root).Settings.DevChoices["node"] == other.FilePath, "EP1Kit choice saved in isolated workspace");
                var selected = DevTools.Resolve(tools,store.Settings.DevChoices);
                var paired = tools.FirstOrDefault(t => t.Kind.Key == "npm" && DevTools.Paths.Equals(t.Bin,other.Bin));
                if (paired != null) Check(selected.Contains(paired), "npm paired with Node");
                var shell = DevTools.Terminal(store.Root, selected);
                foreach (var t in selected)
                {
                    string? actual = DevTools.First(t.Kind, DevTools.Split(shell.Environment["PATH"]));
                    Check(DevTools.Paths.Equals(actual,t.FilePath), "terminal lookup " + t.Kind.Key);
                }
                Check(!shell.Environment["PATH"]!.Contains("phpstudy", StringComparison.OrdinalIgnoreCase), "no legacy entry in child PATH");
                Check(shell.ArgumentList.SequenceEqual(new[] { "/D", "/K" }), "terminal command line does not evaluate paths");
            }
            else Call("Dismiss");
        }
        if (production) return;
        var image = jdk ?? node ?? throw new Exception("Requires JDK or Node for fake HKCU test");
        var variables = new MemoryVariables();
        var env = new UserEnvironment(store.Root,variables);
        var original = new UserVariable(@"%SystemRoot%\Tools;D:\Example;;"+image.Bin+@";C:\Example Two;", RegistryValueKind.ExpandString);
        variables.Values["Path"] = original;
        var before = env.Plan([image]);
        var path = before.Changes.First(c => c.Key == "Path").After;
        Check(path.Type == original.Type && path.Text == image.Bin+@";%SystemRoot%\Tools;D:\Example;;C:\Example Two;", "preserve raw PATH, empty entries, value type and unrelated directories");
        Check(!Directory.Exists(env.BackupDir),"planning is read only");
        var file = env.Apply(before);
        Check(variables.Broadcasts == 1 && variables.Read("Path") == path && !File.ReadAllText(file).Contains("Example"),"backed up privately and applied to memory store");
        var history = env.History(out int skipped);
        Check(history.Count == 1 && skipped == 0, "backup readable by current user");
        var undo = UserEnvironment.Undo(history[0].Data);
        variables.Values["Path"] = new UserVariable("added later");
        try { env.Apply(undo); throw new Exception("Stale restore was allowed"); } catch (InvalidOperationException) {}
        Check(variables.Read("Path").Text == "added later", "stale restore blocked");
        variables.Values["Path"] = path;
        env.Apply(undo);
        Check(variables.Read("Path") == original && variables.Values.Count == 1 && variables.Broadcasts == 2 && env.History(out _).Count == 2, "restore and backup before restore");
        variables.ThrowOnce = true;
        try { env.Apply(before); throw new Exception("Expected failure"); } catch (IOException) {}
        Check(variables.Values.Count == 1 && variables.Read("Path") == original && variables.Broadcasts == 2,"rollback partial failure");
        var blocked = new UserEnvironment(Path.Combine(store.Root,"blocked"),variables);
        Directory.CreateDirectory(Path.Combine(store.Root,"blocked"));
        File.WriteAllText(Path.Combine(store.Root,"blocked","backups"),"block backup creation");
        try { blocked.Apply(before); throw new Exception("Expected backup error"); } catch (IOException) {}
        Check(variables.Values.Count == 1 && variables.Read("Path") == original && variables.Broadcasts == 2,"failed backup prevents changes");
        await Press(w, "环境备份"); await save("dev-backups"); Call("Dismiss");
        Console.WriteLine("PASS DEV SUITE");
    }
}

