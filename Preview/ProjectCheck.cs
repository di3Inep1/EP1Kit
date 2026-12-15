using System.Collections;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows.Controls;
using System.Windows.Threading;
using EP1Kit;
using Microsoft.Web.WebView2.Wpf;

internal static class ProjectCheck
{
    public static Task Run(MainWindow w, Storage store) => TerminalCheck.RunProjects(w,store);
}

// Share TerminalCheck's WPF helpers and the same WebView2 capture path.
internal static partial class TerminalCheck
{
    internal static async Task RunProjects(MainWindow w, Storage store)
    {
        var args=Environment.GetCommandLineArgs();
        if (args.Contains("real") || store.Settings.Installs.Count!=0 ||
            !Storage.Equal(Path.GetDirectoryName(store.Root)!,Environment.CurrentDirectory) ||
            !Regex.IsMatch(Path.GetFileName(store.Root),@"^preview-[a-f0-9]{8}$"))
            throw new InvalidOperationException("Project tests require a fresh isolated Preview workspace.");

        // Use a trusted --unified fixture. Never fall back to a user's PATH for Node or npm.
        var cacheArg=args.SingleOrDefault(a=>a.StartsWith("--cache=",StringComparison.Ordinal))?[8..];
        if(string.IsNullOrWhiteSpace(cacheArg))throw new ArgumentException("Pass --cache=<verified Preview --unified workspace>");
        var cache=Path.GetFullPath(cacheArg);
        if(!Directory.Exists(Path.Combine(cache,"tools","node")))throw new DirectoryNotFoundException("No Node test cache");
        store.Settings.ToolRoots.Add(cache);
        store.Settings.ScanWindows=false;
        store.Settings.Refresh=0;
        store.Save();
        var choices=JsonSerializer.Serialize(store.Settings.DevChoices);
        var userPath=Environment.GetEnvironmentVariable("Path",EnvironmentVariableTarget.User);
        var inventory=await Task.Run(()=>DevTools.Scan([],[cache,store.Root]));
        DevInstall[] Pair(string major)
        {
            var node=inventory.First(x=>x.Managed && x.Kind.Key=="node" && x.Version.StartsWith(major+".",StringComparison.Ordinal)
                && Storage.Equal(x.Bin,Path.Combine(cache,"tools","node",x.Version)));
            var npm=inventory.Single(x=>x.Managed && x.Kind.Key=="npm" && Storage.Equal(x.Bin,node.Bin));
            return [node,npm];
        }
        var toolsA=Pair("22");
        var toolsB=Pair("24");
        var prefix="sp-project-"+Guid.NewGuid().ToString("N")[..10]+"-";
        var redis=new InstallRecord { Product="redis",Tag="7.4-alpine",Name=prefix+"redis",Port=NetCheck.Suggest(36550,[]) };
        var mysql=new InstallRecord { Product="mysql",Tag="8.4",Name=prefix+"mysql",Port=NetCheck.Suggest(33250,[redis.Port]) };
        var nginx=new InstallRecord { Product="nginx",Tag="stable-alpine",Name=prefix+"nginx",Port=NetCheck.Suggest(38080,[redis.Port,mysql.Port]) };
        InstallRecord[] fixtures=[redis,mysql,nginx];
        foreach(var record in fixtures)
        {
            string image=Catalog.ByKey(record.Product).ImageFor(record.Tag);
            if((await Docker.Run(["image","inspect","--format","{{.Id}}",image])).Code!=0)
                throw new InvalidOperationException("Local image required: "+image);
        }
        async Task<Instance> Current(InstallRecord record) =>
            (await Docker.Scan(store.Settings)).Single(x=>x.Id==record.Name && x.Owned && x.Port==record.Port);
        ProjectService Binding(InstallRecord rec) => new(rec.Token,rec.Name,rec.Tag);

        object? Main(string name)=>Get(w,name);
        void Call(string name,params object[] values)=>typeof(MainWindow).GetMethod(name,Members)!.Invoke(w,values);
        var dialog=(Border)Main("Dialog")!;
        Button? Action(string key)=>Children<Button>(dialog).FirstOrDefault(b=>b.IsVisible && b.Tag as string==key);
        object[] Tabs(ProjectProfile project)=>((IEnumerable)Main("terminalTabs")!).Cast<object>()
            .Where(tab=>Field(tab,"ProjectId")==project.Id).ToArray();
        void Check(bool ok,string label)
        {
            if(!ok)throw new InvalidOperationException(label);
            Console.WriteLine("PASS "+label);
        }
        async Task Projects()
        {
            if(Main("page") is not "projects")Call("Navigate","projects");
            await Until(()=>Main("page") is "projects" && Main("working") is false,"projects page");
            await w.Dispatcher.InvokeAsync(w.UpdateLayout,DispatcherPriority.ApplicationIdle);
        }
        async Task OpenEditor(ProjectProfile? project)
        {
            Call("OpenProjectEditor",project!);
            await Until(()=>Action("project-save")!=null && Children<ComboBox>(dialog)
                .Any(c=>c.Tag as string=="project-tool-node"),"project editor");
        }
        async Task Select(ProjectProfile p)
        {
            await Projects();
            await Press(Children<Button>((ContentControl)Main("Body")!).Single(b=>b.Tag as string=="project-"+p.Id));
        }
        async Task<ProjectProfile> CreateProject(string name,string folder,DevInstall[] pair)
        {
            string path=Directory.CreateDirectory(Path.Combine(store.Root,"Projects",folder)).FullName;
            File.WriteAllText(Path.Combine(path,"package.json"),
                """{"private":true,"scripts":{"start":"echo unexpected > auto.txt","dev":"echo unexpected > auto.txt","postinstall":"echo unexpected > auto.txt"}}""");
            T Control<T>(string key) where T:System.Windows.FrameworkElement =>
                Children<T>(dialog).Single(c=>c.Tag as string=="project-"+key);
            await OpenEditor(null);
            Control<TextBox>("name").Text=name;
            Control<TextBox>("directory").Text=path;
            var node=Control<ComboBox>("tool-node");
            node.SelectedItem=node.Items.OfType<ComboBoxItem>().Single(x=>x.Tag is DevInstall t && t.FilePath==pair[0].FilePath);
            await w.Dispatcher.InvokeAsync(w.UpdateLayout,DispatcherPriority.ApplicationIdle);
            Check(Control<ComboBox>("tool-npm").SelectedItem is ComboBoxItem { Tag:DevInstall npm } &&
                npm.FilePath==pair[1].FilePath,"auto-paired npm");
            if(folder=="app-a")await SaveFrame(w,"project-editor");
            await Press(Control<Button>("tab-services"));
            Control<CheckBox>("service-"+redis.Name).IsChecked=true;
            if(folder=="app-a")await SaveFrame(w,"project-services");
            await Press(Control<Button>("tab-shells"));
            Control<TextBox>("title-0").Text=name;
            if(folder=="app-a")
            {
                Directory.CreateDirectory(Path.Combine(path,"src"));
                await Press(Control<Button>("add-shell"));
                Control<TextBox>("title-1").Text="API";
                Control<TextBox>("folder-1").Text="src";
                await SaveFrame(w,"project-layout");
            }
            await Press(Control<Button>("save"));
            var p=store.ReadProjects().Single(p=>p.Name==name);
            Check(!dialog.IsVisible && p.Services.SequenceEqual([Binding(redis)]) && p.Shells[0].Title==name &&
                p.Shells.Count==(folder=="app-a"?2:1) &&
                pair.All(tool=>p.Tools.Any(t=>t.FilePath==tool.FilePath)),"saved "+p.Name);
            return p;
        }
        async Task<Button> Review(ProjectProfile p)
        {
            await Select(p);
            Call("ReviewProject",p);
            await Until(()=>Action("project-launch")!=null,"preflight "+p.Name);
            return Action("project-launch")!;
        }
        async Task<object> Launch(ProjectProfile p,DevInstall[] pair)
        {
            var launch=await Review(p);
            if(p.Name=="项目 A")await SaveFrame(w,"project-start");
            await Press(launch);
            await Until(()=>Main("working") is false && Main("page") is "terminal" &&
                Tabs(p).Length==p.Shells.Count && Tabs(p).All(t=>Field(t,"State")=="已连接"),"project terminal "+p.Name,120);
            Check(Tabs(p).Select(t=>Field(t,"Title")).SequenceEqual(p.Shells.Select(s=>s.Title)) &&
                Tabs(p).Select(t=>Field(t,"Directory")).SequenceEqual(p.Shells.Select(p.ShellDirectory)),
                "ordered shell layout and relative directories");
            var tab=Tabs(p)[0];
            var selected=(DevInstall[])Get(tab,"Tools")!;
            Check(pair.All(t=>selected.Any(i=>i.Managed && i.Kind.Key==t.Kind.Key &&
                Storage.Equal(i.FilePath,t.FilePath) && i.Version==t.Version)) &&
                Storage.Equal(Field(tab,"Directory"),p.Directory),"bound tools and working directory");
            var web=(WebView2CompositionControl)Main("terminalWeb")!;
            async Task<string> Script(string code)
            {
                if(Main("activeTerminal")!=tab || Field(tab,"State")!="已连接")throw new Exception("Project tab not active");
                var js="(()=>{const t=window.sessions?.get("+JsonSerializer.Serialize(Field(tab,"Id"))+")?.term;if(!t)return '';"+code+"})()";
                return JsonSerializer.Deserialize<string>(await web.CoreWebView2.ExecuteScriptAsync(js)) ?? "";
            }
            async Task Command(string input,string expected,string label)
            {
                if(await Script("t.input("+JsonSerializer.Serialize(input+"\r")+",true);return 'ok';")!="ok")
                    throw new Exception("No xterm input target");
                const string output="const b=t.buffer.active,a=[];for(let i=Math.max(0,b.length-40);i<b.length;i++)a.push(b.getLine(i).translateToString(true));return a.join('\\n');";
                for(int n=0;n<160;n++)
                {
                    if((await Script(output)).Split('\n').Any(line=>line.Trim()==expected))
                    {
                        Console.WriteLine("PASS "+label);
                        return;
                    }
                    await Task.Delay(100);
                }
                throw new TimeoutException(label);
            }
            await Command("prompt $G$S\rcls\rnode --version","v"+pair[0].Version,"real Node "+pair[0].Version);
            await Command("npm --version",pair[1].Version,"real npm "+pair[1].Version);
            if(p.Name=="项目 B")await Save(w,web,"project-terminal");
            string expected=Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(p.Directory.ToLowerInvariant()))).ToLowerInvariant();
            await Command("node -p \"require('crypto').createHash('sha256').update(process.cwd().toLowerCase()).digest('hex')\"",expected,"exact process.cwd()");
            return tab;
        }
        async Task Stop(ProjectProfile p)
        {
            await Select(p);
            Call("StopProject",p);
            await Until(()=>Action("project-stop-confirm")!=null,"stop confirmation");
            await Press(Action("project-stop-confirm")!);
            await Until(()=>Main("working") is false && Tabs(p).Length==0 && !dialog.IsVisible,"stop "+p.Name,110);
        }

        try
        {
            Call("SetTimer");
            await Task.WhenAll(fixtures.Select(record=>Docker.Install(store,record,_=>{})));
            foreach(var record in fixtures)await Docker.Control(await Current(record),"stop");
            await w.RefreshAll();
            await Projects();
            await SaveFrame(w,"projects-empty");
            var a=await CreateProject("项目 A","app-a",toolsA);
            var b=await CreateProject("项目 B","app-b",toolsB);
            await OpenEditor(b);
            await Press(Action("project-tab-shells")!);
            await Press(Action("project-add-shell")!);
            await Press(Action("project-cancel")!);
            Check(b.Shells.Count==1 && store.ReadProjects().Single(x=>x.Id==b.Id).Shells.Count==1,
                "cancel preserves the saved layout and original model");
            await SaveFrame(w,"projects");
            w.Width=960; w.Height=650;
            await SaveFrame(w,"projects-small");
            w.Width=1160; w.Height=770;
            var services=new ProjectServices(store);
            var tabA=await Launch(a,toolsA);
            Check((await Current(redis)).Running && await NetCheck.Ping(redis.Port) &&
                services.Started(a.Id).SequenceEqual([redis.Name]),"A started Redis");
            var tabB=await Launch(b,toolsB);
            var bSession=Get(tabB,"Connection");
            Check(Field(tabA,"State")=="已连接" && bSession!=null,"independent project tabs");
            await Press(Children<Button>(w).Single(button=>button.Tag as string=="project-back"));
            Check(Main("page") is "projects" && Main("selectedProject") as string==b.Id,"terminal link returns to its project");
            Check(services.Started(b.Id).Count==0 && services.WillStop(a.Id).Count==0,"shared service preview");
            await Projects();
            await SaveFrame(w,"projects-running");
            await Stop(a);
            Check((await Current(redis)).Running && await NetCheck.Ping(redis.Port) && Get(tabB,"Connection")==bSession,
                "stopping A preserves B's Redis and live terminal");

            a.Services.Add(Binding(mysql));
            Call("SaveProject",a);
            await w.Dispatcher.InvokeAsync(w.UpdateLayout,DispatcherPriority.ApplicationIdle);
            Check(store.ReadProjects().Single(p=>p.Id==a.Id).Services.Count==2,"A now requires MySQL");
            using(var holder=new TcpListener(IPAddress.Loopback,mysql.Port))
            {
                holder.ExclusiveAddressUse=true;
                holder.Start();
                var blocked=await Review(a);
                await SaveFrame(w,"project-conflict");
                Check(!blocked.IsEnabled && Children<TextBlock>(dialog).Any(t=>t.Text.Contains(mysql.Port.ToString())),
                    "busy MySQL port displayed and launch disabled");
                Call("Dismiss");
                Check(!(await Current(mysql)).Running && (await Current(redis)).Running && Tabs(a).Length==0 &&
                    Get(tabB,"Connection")==bSession,"preflight did not affect existing services or terminals");
            }
            await Stop(b);
            Check(!(await Current(redis)).Running,"last project releases shared Redis");

            var site=new ProjectProfile { Name="站点验证",Directory=a.Directory,Tools=[..a.Tools],
                Shells=[new("cmd","Web")],Services=[Binding(nginx) with { Site="absent.conf" }] };
            Check((await services.Inspect(site)).Any(i=>i.Blocked && i.Detail.Contains("absent.conf")) &&
                !(await Current(nginx)).Running,"missing Nginx site prevents launch");
            site.Services=[Binding(nginx) with { Site="default.conf" }];
            string config=Path.Combine(nginx.InstanceDirectory!,"conf.d","default.conf");
            var original=File.ReadAllBytes(config);
            Call("SaveProject",site);
            await Launch(site,toolsA);
            Check((await Current(nginx)).Running && services.Started(site.Id).SequenceEqual([nginx.Name]),"Nginx config checked and site running");
            Call("DisposeTerminals");
            await Launch(site,toolsA);
            Check(services.WillStop(site.Id).SequenceEqual([nginx.Name]),"restore project tabs retains original ownership");
            await Stop(site);
            Check(!(await Current(nginx)).Running && original.SequenceEqual(File.ReadAllBytes(config)),"site stopped, config unchanged");

            var missing=store.ReadProjects().Single(x=>x.Id==b.Id);
            missing.Tools.RemoveAll(t=>t.Key=="node");
            missing.Tools.Add(new("node",Path.Combine(store.Root,"absent","node.exe"),"99.0.0"));
            Call("SaveProject",missing);
            var denied=await Review(missing);
            Check(!denied.IsEnabled && Action("project-download-node")!=null && Tabs(b).Length==0 && !(await Current(redis)).Running,
                "missing tool prevents launch without substituting a global version");
            await SaveFrame(w,"project-missing");
            Call("Dismiss");
            Call("SaveProject",b);

            bool injected=false,failed=false;
            try
            {
                await services.Start(a,message=>{
                    if(!injected && message.Contains(redis.Name) && message.Contains("已就绪"))
                    {
                        injected=true;
                        throw new IOException("Simulated failure after Redis readiness");
                    }
                });
            }
            catch(Exception) when (injected) { failed=true; }
            Check(failed && !services.Active(a.Id) && !(await Current(redis)).Running && !(await Current(mysql)).Running,
                "startup failure rolls back the newly started Redis");

            await services.Start(b,_=>{});
            await Docker.Control(await Current(redis),"restart");
            await services.Stop(b.Id,_=>{});
            Check((await Current(redis)).Running,"external restart is not stopped by project release");
            await services.Start(b,_=>{});
            var restored=new ProjectServices(new Storage(store.Root));
            Check(restored.Active(b.Id),"active service references survive reopening the workspace");
            await restored.Stop(b.Id,_=>{});
            Check((await Current(redis)).Running && await NetCheck.Ping(redis.Port),"pre-existing Redis survives project stop");
            Check(new[]{a,b}.All(p=>!File.Exists(Path.Combine(p.Directory,"auto.txt"))),"no project script was run");
            Check(choices==JsonSerializer.Serialize(store.Settings.DevChoices) &&
                userPath==Environment.GetEnvironmentVariable("Path",EnvironmentVariableTarget.User),"default tool choices and user PATH unchanged");
            var profileSnapshot=JsonSerializer.Serialize(store.ReadProjects());
            var copy=new Storage(store.Root);
            copy.ChangeRoot(store.Root+"-new");
            Check(profileSnapshot==JsonSerializer.Serialize(copy.ReadProjects()) &&
                profileSnapshot==JsonSerializer.Serialize(store.ReadProjects()) && !new ProjectServices(copy).AnyActive,
                "workspace copy retains profiles and original directories");
            Console.WriteLine("PASS PROJECT SUITE");
        }
        finally
        {
            // Only bind mounts in the disposable preview root are used here.
            // Clean each container independently, by immutable ID after rechecking its token.
            async Task Cleanup(InstallRecord rec)
            {
                if(!rec.Name.StartsWith(prefix,StringComparison.Ordinal) || !Guid.TryParseExact(rec.Token,"N",out _))return;
                var result=await Docker.Run(["container","inspect","--format","{{.Id}}|{{.Name}}|{{index .Config.Labels \"io.stackport.token\"}}",rec.Name]);
                if(result.Code!=0 && result.Output.Contains("No such",StringComparison.OrdinalIgnoreCase))return;
                result.Require();
                string[] fields=result.Output.Trim().Split('|');
                if(fields.Length!=3 || fields[1]!="/"+rec.Name || fields[2]!=rec.Token || !Regex.IsMatch(fields[0],@"^[a-f0-9]{64}$"))
                    throw new InvalidOperationException("Test container identity changed, cleanup skipped.");
                (await Docker.Run(["rm","-f",fields[0]])).Require();
                Console.WriteLine("PASS removed test container "+rec.Name);
            }
            try { Call("DisposeTerminals"); }
            finally { await Task.WhenAll(fixtures.Select(Cleanup)); }
        }
    }
}
