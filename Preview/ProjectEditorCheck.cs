using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows.Controls;
using System.Windows.Threading;
using EP1Kit;

internal static class ProjectEditorCheck
{
    public static Task Run(MainWindow w, Storage store, Func<string,Task> save) =>
        TerminalCheck.RunProjectEditor(w,store,save);
}

internal static partial class TerminalCheck
{
    internal static async Task RunProjectEditor(MainWindow w, Storage store, Func<string,Task> save)
    {
        if (Environment.GetCommandLineArgs().Contains("real") || store.Settings.Installs.Count != 0 ||
            !Storage.Equal(Path.GetDirectoryName(store.Root)!,Environment.CurrentDirectory) ||
            !Regex.IsMatch(Path.GetFileName(store.Root),@"^preview-[a-f0-9]{8}$") || store.ReadProjects().Count!=0)
            throw new InvalidOperationException("Use a new isolated Preview workspace.");
        var initial = File.ReadAllBytes(store.ConfigFile);
        var dialog = (Border)Get(w,"Dialog")!;
        void Call(string name, params object?[] args) => typeof(MainWindow).GetMethod(name,Members)!.Invoke(w,args);
        Task Idle() => w.Dispatcher.InvokeAsync(w.UpdateLayout,DispatcherPriority.ApplicationIdle).Task;
        void Check(bool ok, string label)
        {
            if (!ok) throw new InvalidOperationException(label);
            Console.WriteLine("PASS "+label);
        }
        T Control<T>(string key) where T:System.Windows.FrameworkElement =>
            Children<T>(dialog).Single(c=>c.Tag as string==key && c.IsVisible);
        Task Click(string tag) => Press(Control<Button>("project-"+tag));
        TextBox Text(string tag) => Control<TextBox>("project-"+tag);
        ComboBox Combo(string tag) => Control<ComboBox>("project-"+tag);
        async Task Edit(ProjectProfile? project = null)
        {
            Call("OpenProjectEditor",project);
            await Until(()=>dialog.IsVisible && Children<TextBox>(dialog).Any(c=>c.Tag as string=="project-directory"),"project editor opened");
            await Idle();
        }
        async Task Persist()
        {
            await Click("save");
            Check(!dialog.IsVisible,"editor saved and closed");
            await Idle();
        }

        // Metadata only. No fixture tools or project scripts may be run.
        string NodeFixture(string version,string npm)
        {
            string path = Directory.CreateDirectory(Path.Combine(store.Root,"tools","node",version)).FullName;
            File.WriteAllText(Path.Combine(path,"node.exe"),"");
            File.WriteAllText(Path.Combine(path,"npm.cmd"),"");
            File.WriteAllText(Path.Combine(path,".ep1kit-tool.json"),
                JsonSerializer.Serialize(new KitTool("node",version,"Preview",new string('a',64),"node.exe")));
            var npmRoot = Directory.CreateDirectory(Path.Combine(path,"node_modules","npm")).FullName;
            File.WriteAllText(Path.Combine(npmRoot,"package.json"),JsonSerializer.Serialize(new {version=npm}));
            return path;
        }
        string Folder(string name)
        {
            var dir = Directory.CreateDirectory(Path.Combine(store.Root,"Projects",name)).FullName;
            Directory.CreateDirectory(Path.Combine(dir,"src"));
            File.WriteAllText(Path.Combine(dir,"package.json"),
                """{"private":true,"scripts":{"start":"echo unexpected > auto.txt","postinstall":"echo unexpected > auto.txt"}}""");
            File.WriteAllText(Path.Combine(dir,"start.cmd"),"@echo unexpected > auto.txt");
            return dir;
        }
        var dirA=Folder("商店前台");
        var dirB=Folder("订单后台");
        var nodeA=NodeFixture("22.20.0","10.9.3");
        var nodeB=NodeFixture("24.12.0","11.6.2");
        async Task SelectNode(string folder)
        {
            var choices = Combo("tool-node");
            choices.SelectedItem=choices.Items.OfType<ComboBoxItem>()
                .Single(c=>c.Tag is DevInstall tool && Storage.Equal(tool.Bin,folder));
            await Idle();
            Check(Combo("tool-npm").SelectedItem is ComboBoxItem { Tag:DevInstall npm } &&
                Storage.Equal(npm.Bin,folder),"paired npm selected");
        }
        Call("Navigate","projects");
        await save("project-empty");
        await Edit();
        Check(Get(w,"projectTools") is List<DevInstall> tools &&
            tools.Any(i=>i.Kind.Key=="node" && Storage.Equal(i.Bin,nodeB)),"project tools scanned");
        Text("name").Text="商店前台";
        Text("directory").Text=dirA;
        await SelectNode(nodeA);
        await save("project-editor");

        // In-memory service rows only. Never invoke service actions or launch a project.
        void AddService(string key,int port)
        {
            var pkg=Catalog.ByKey(key);
            var record=new InstallRecord { Product=key, Name="sp-demo-"+key, Port=port, Tag=pkg.Tag,
                Token=Guid.NewGuid().ToString("N"), Home=store.Root };
            if(key=="nginx")
            {
                record.PrepareDirectory(false);
                Nginx.PrepareSite(store,record,[],false);
                File.WriteAllText(Path.Combine(record.InstanceDirectory!,"conf.d","shop.conf"),"# preview");
            }
            store.Settings.Installs.Add(record);
            var current=(List<Instance>)Get(w,"services")!;
            current.Add(new Instance(pkg,Origin.Docker,record.Name,record.Name,pkg.Tag,port,0,
                key=="redis",Owned:true,ContainerId:new string('f',64)));
        }
        AddService("redis",6379);
        AddService("mysql",3306);
        AddService("nginx",8080);
        await Click("tab-services");
        foreach (string key in new[]{"redis","nginx"})
            Control<CheckBox>("project-service-sp-demo-"+key).IsChecked=true;
        var site=Combo("site-sp-demo-nginx");
        Check(site.IsEnabled && site.Items.Contains("shop.conf"),"site appears on selected instance");
        site.SelectedItem="shop.conf";
        await save("project-services");

        w.Width=960; w.Height=650;
        await Click("tab-shells");
        Combo("shell-0").SelectedIndex=0;
        Text("title-0").Text="命令行";
        await Click("add-shell");
        Combo("shell-1").SelectedIndex=1;
        Text("title-1").Text="前端";
        Text("folder-1").Text="src";
        await Click("up-1");
        Check(Text("folder-0").Text=="src" && Combo("shell-0").SelectedIndex==1,"shell order and directory");
        await save("project-tabs-small");
        for(int i=2;i<6;i++) await Click("add-shell");
        Check(!Control<Button>("project-add-shell").IsEnabled,"six tab limit");
        for(int i=5;i>=2;i--) await Click("remove-"+i);
        await Persist();
        var first = store.ReadProjects().Single();
        Check(first.Shells.SequenceEqual(new[]{new ProjectShell("powershell","前端","src"),new ProjectShell("cmd","命令行")}) &&
              Storage.Equal(first.ShellDirectory(first.Shells[0]),Path.Combine(dirA,"src")),"saved ordered terminal layout");
        Check(first.Services.Count==2 && first.Services.Single(s=>s.Name=="sp-demo-nginx").Site=="shop.conf","saved service selection");
        Check(first.Tools.Count==2 && first.Tools.All(t=>Storage.Equal(Path.GetDirectoryName(t.FilePath)!,nodeA)),"saved tool pins only");

        var records=store.Settings.Installs.ToArray();
        var instances=((List<Instance>)Get(w,"services")!).Where(i=>i.Owned).ToArray();
        store.Settings.Installs.Clear();
        var serialized=JsonSerializer.Serialize(first);
        await Edit(first);
        Combo("tool-node").SelectedIndex=0;
        await Idle();
        Check(Combo("tool-npm").SelectedIndex==0,"release matching pair");
        await Click("tab-shells");
        await Click("remove-1");
        await Click("cancel");
        Check(JsonSerializer.Serialize(first)==serialized && JsonSerializer.Serialize(store.ReadProjects().Single())==serialized,
            "cancel leaves source and stored profile unchanged");
        await Edit(first);
        Text("name").Text="商店前台 · 开发";
        await Persist();
        var revised=store.ReadProjects().Single();
        Check(revised.Id==first.Id && revised.Name=="商店前台 · 开发" && revised.Services.SequenceEqual(first.Services),
            "update preserves project identity and missing service bindings");
        await Edit();
        Text("name").Text="订单后台";
        Text("directory").Text=dirB;
        await SelectNode(nodeB);
        await save("project-editor-small");
        await Persist();
        var second=store.ReadProjects().Single(p=>p.Name=="订单后台");
        Check(second.Tools.Count==2 && second.Tools.All(t=>Storage.Equal(Path.GetDirectoryName(t.FilePath)!,nodeB)) &&
            second.Services.Count==0 && second.Shells.Count==1,"second independent profile");
        store.Settings.Installs.AddRange(records);
        ((List<Instance>)Get(w,"services")!).AddRange(instances);
        await Press(Children<Button>(w).Single(b=>b.Tag as string=="project-"+first.Id));
        await Until(()=>!((Border)Get(w,"Notice")!).IsVisible,"saved notice dismissed");
        await save("project-details");
        w.Width=1160; w.Height=770;
        await save("project-list");
        Check(new[]{dirA,dirB}.All(dir=>Directory.EnumerateFiles(dir,"*",SearchOption.AllDirectories).Count()==2 &&
            !File.Exists(Path.Combine(dir,"auto.txt"))),"no scripts run or project files added");
        Check(initial.SequenceEqual(File.ReadAllBytes(store.ConfigFile)),"workspace settings unchanged");
        var local=new ProjectProfile { Name="仅终端",Directory=dirB };
        store.StoreProject(local);
        var runs=new ProjectServices(store);
        await runs.Start(local,_=>{});
        Check(runs.Active(local.Id) && runs.WillStop(local.Id).Count==0,"local-only project has no service dependencies");
        bool blocked=false;
        try { store.ChangeRoot(store.Root+"-blocked"); }
        catch(InvalidOperationException) { blocked=true; }
        Check(blocked,"active project prevents workspace move");
        await runs.Stop(local.Id,_=>{});
        local.Shells=[new("cmd","",Path.Combine("..","sibling"))];
        bool invalid=false;
        try {store.StoreProject(local);}
        catch(ArgumentException){invalid=true;}
        Check(invalid,"reject escaping relative tab directory");
        store.ForgetProject(local.Id);
        Check(store.ReadProjects().Count==2 && Directory.Exists(dirB),"remove only project profile");
        Console.WriteLine("PASS PROJECT EDITOR");
    }
}
