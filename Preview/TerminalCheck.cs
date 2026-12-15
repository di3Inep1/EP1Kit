using System.Collections;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using EP1Kit;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

internal static partial class TerminalCheck
{
    private const BindingFlags Members = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    private const string Label = "io.ep1kit.preview.terminal";

    private static object? Get(object instance, string name) =>
        instance.GetType().GetField(name,Members)?.GetValue(instance) ??
        instance.GetType().GetProperty(name,Members)?.GetValue(instance);
    private static string Field(object tab,string name) => Get(tab,name)?.ToString() ?? "";
    private static IEnumerable<T> Children<T>(DependencyObject root) where T:DependencyObject
    {
        if (root is T found) yield return found;
        for (int i=0; i<VisualTreeHelper.GetChildrenCount(root); i++)
            foreach (var child in Children<T>(VisualTreeHelper.GetChild(root,i))) yield return child;
    }
    private static async Task Until(Func<bool> match,string label,int seconds=30)
    {
        var timer=Stopwatch.StartNew();
        while (!match())
        {
            if (Environment.ExitCode!=0 || timer.Elapsed.TotalSeconds>seconds) throw new TimeoutException(label);
            await Task.Delay(85);
        }
        Console.WriteLine("PASS "+label);
    }
    private static async Task Press(Button button)
    {
        if (!button.IsVisible || !button.IsEnabled) throw new Exception("Button unavailable");
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await Task.Delay(130);
    }
    private static async Task SaveFrame(MainWindow w,string name)
    {
        await w.Dispatcher.InvokeAsync(w.UpdateLayout,DispatcherPriority.ApplicationIdle);
        var body=(FrameworkElement)w.Content;
        var bmp=new RenderTargetBitmap((int)body.ActualWidth,(int)body.ActualHeight,96,96,PixelFormats.Pbgra32);
        bmp.Render(body);
        var encoder=new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bmp));
        using var file=File.Create("preview-"+name+".png");encoder.Save(file);
    }
    // Render the WPF frame and the live composition surface at the same positions.
    // A RenderTargetBitmap alone does not include WebView2's DirectComposition pixels.
    private static async Task Save(MainWindow window,WebView2CompositionControl web,string key)
    {
        await window.Dispatcher.InvokeAsync(window.UpdateLayout,DispatcherPriority.ApplicationIdle);
        await Task.Delay(380);
        // Render inside the invisible resize frame of a maximized window.
        var visual=window.WindowState==WindowState.Maximized ?
            (FrameworkElement)window.FindName("Surface") : (FrameworkElement)window.Content;
        var shot = new RenderTargetBitmap((int)visual.ActualWidth,(int)visual.ActualHeight,96,96,PixelFormats.Pbgra32);
        shot.Render(visual);
        using var stream = new MemoryStream();
        await web.CoreWebView2.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png,stream);
        stream.Position=0;
        var image=BitmapFrame.Create(stream,BitmapCreateOptions.None,BitmapCacheOption.OnLoad);
        var rect=web.TransformToAncestor(visual).TransformBounds(new Rect(web.RenderSize));
        if (rect.Width<200 || rect.Height<80 || image.Width<100) throw new Exception("Terminal viewport not visible");
        var surface=new DrawingVisual();
        using (var dc=surface.RenderOpen()) dc.DrawImage(image,rect);
        shot.Render(surface);
        var png=new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(shot));
        using var file=File.Create("preview-"+key+".png");
        png.Save(file);
        Console.WriteLine("PASS render "+key+" "+shot.PixelWidth+"x"+shot.PixelHeight);
    }
    public static async Task Run(MainWindow w,Storage store)
    {
        if (Environment.GetCommandLineArgs().Contains("real") || store.Settings.Installs.Count!=0 ||
            !Storage.Equal(Path.GetDirectoryName(store.Root)!,Environment.CurrentDirectory) ||
            !Regex.IsMatch(Path.GetFileName(store.Root),@"^preview-[a-f0-9]{8}$"))
            throw new InvalidOperationException("Use an isolated Preview workspace.");
        if(Environment.GetCommandLineArgs().Contains("--maximize"))
        {
            await CheckMaximize(w,store);
            return;
        }
        bool unified=Environment.GetCommandLineArgs().Contains("--unified");
        var versions=new List<DevInstall>();
        if(unified)
        {
            var available=await ToolCatalog.Releases("node",default);
            foreach(string major in new[]{"22.","24."})
            {
                var release=available.First(x=>x.Version.StartsWith(major,StringComparison.Ordinal));
                var cache=Environment.GetCommandLineArgs().FirstOrDefault(s=>s.StartsWith("--cache="))?[8..];
                if(cache!=null && File.Exists(ToolInstaller.Package(cache,release)))
                {
                    var dest=ToolInstaller.Package(store.Root,release);
                    Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                    File.Copy(ToolInstaller.Package(cache,release),dest);
                }
                Console.WriteLine("Preparing verified "+release.Title);
                var file=await Task.Run(()=>ToolInstaller.Install(store.Root,release,_=>{},default));
                versions.Add(DevTools.Scan([],[store.Root]).Single(x=>x.Managed && x.FilePath==file));
            }
        }
        var marker=Guid.NewGuid().ToString("N");
        var created=new Dictionary<string,string>();
        var image=(await Docker.Run(["image","inspect","--format","{{.Id}}","nginx:alpine"])).Require().Trim();
        if (!Regex.IsMatch(image,@"^sha256:[a-f0-9]{64}\z")) throw new Exception("A local nginx:alpine image is required.");
        async Task<bool> Owned(string id,string name)
        {
            if (!Regex.IsMatch(id,@"^[a-f0-9]{64}\z") || !name.EndsWith(marker[..5])) return false;
            var data=await Docker.Run(["container","inspect","--format",
                "{{.Id}}|{{.Name}}|{{.Image}}|{{index .Config.Labels \""+Label+"\"}}",id]);
            return data.Code==0 && data.Output.Trim()==$"{id}|/{name}|{image}|{marker}";
        }
        async Task<ContainerRow> Create(string role)
        {
            var name=role+"-"+marker[..5];
            // Do not pull, publish a port, mount a host directory, or join a user network.
            var result=(await Docker.Run(["run","--detach","--rm","--pull=never","--name",name,"--hostname",role,
                "--network","none","--read-only","--tmpfs","/opt:rw,nosuid,nodev,size=1m","--cap-drop","ALL","--security-opt","no-new-privileges",
                "--label",Label+"="+marker,"--entrypoint","/bin/sh",image,"-c","exec sleep 240"])).Require();
            var id=result.Split('\n',StringSplitOptions.TrimEntries).Single(s=>Regex.IsMatch(s,@"^[a-f0-9]{64}\z"));
            created.Add(id,name);
            if (!await Owned(id,name)) throw new Exception("Unexpected preview container identity");
            return (await DockerManager.Containers(store.Settings)).Single(r=>r.Id==id && r.Name==name && r.ImageId==image && r.Running);
        }
        try
        {
            var api=await Create("demo-api");
            var worker=await Create("demo-worker");
            object? Main(string name) => Get(w,name);
            void Call(string method,params object[] args) => typeof(MainWindow).GetMethod(method,Members)!.Invoke(w,args);
            object[] Tabs() => ((IEnumerable)Main("terminalTabs")!).Cast<object>().ToArray();
            object? Active() => Main("activeTerminal");
            WebView2CompositionControl Web() => (WebView2CompositionControl)Main("terminalWeb")!;
            bool Owns(object tab,ContainerRow row) => (Get(tab,"Row") as ContainerRow)?.Id==row.Id;
            Button? ButtonFor(Func<Button,bool> test) => Children<Button>(w).FirstOrDefault(b=>b.IsVisible && b.IsEnabled && test(b));
            Button? Launch() => ButtonFor(b=>b.Tag is ContainerRow row && row.Id==api.Id);
            async Task<object> Connected(int count,ContainerRow row)
            {
                await Until(()=>Tabs().Length==count && Active() is object t && Owns(t,row) &&
                    Field(t,"State") is "已连接" or "已结束" or "连接失败","open "+row.Name+" in tab "+count,50);
                var tab=Active()!;
                if (Field(tab,"State")!="已连接") throw new Exception("Unexpected state "+Field(tab,"State")+" "+Field(tab,"Error"));
                await Until(()=>Web().IsVisible && Web().CoreWebView2!=null,"live terminal surface");
                return tab;
            }
            async Task Switch(object tab)
            {
                await w.Dispatcher.InvokeAsync(w.UpdateLayout,DispatcherPriority.ApplicationIdle);
                var btn=ButtonFor(b=>ReferenceEquals(b.Tag,tab)) ?? throw new Exception("No tab header");
                await Press(btn);
                await Until(()=>ReferenceEquals(Active(),tab),"switch via tab header");
            }
            async Task<string> Script(object tab,string code)
            {
                var script="(()=>{const t=window.sessions?.get("+JsonSerializer.Serialize(Field(tab,"Id"))+")?.term; if (!t) return ''; "+code+"})()";
                var result=await Web().CoreWebView2.ExecuteScriptAsync(script);
                return JsonSerializer.Deserialize<string>(result) ?? "";
            }
            async Task Input(object tab,string text)
            {
                if (!ReferenceEquals(Active(),tab) || Field(tab,"State")!="已连接") throw new Exception("Wrong active tab");
                if (await Script(tab,"t.input("+JsonSerializer.Serialize(text)+",true);return 'sent';")!="sent")
                    throw new Exception("No active xterm instance.");
            }
            async Task<string> Screen(object tab) => await Script(tab,"const b=t.buffer.active,a=[];for(let i=Math.max(0,b.length-120);i<b.length;i++)a.push(b.getLine(i).translateToString(true));return a.join('\\n');");
            async Task Expect(object tab,string pattern,string label,int seconds=10)
            {
                var timer=Stopwatch.StartNew();
                string text="";
                while (!Regex.IsMatch(text=await Screen(tab),pattern,RegexOptions.Multiline))
                {
                    if (timer.Elapsed.TotalSeconds>seconds)
                        throw new Exception("Expected "+label+" in "+Field(tab,"State")+"\n"+text.TrimEnd());
                    await Task.Delay(95);
                }
                Console.WriteLine("PASS "+label);
            }
            string Size(object tab) => Field(tab,"Rows")+" "+Field(tab,"Cols");
            async Task VerifySize(object tab)
            {
                await Task.Delay(540);
                var size=Size(tab);
                await Input(tab,"stty size\r");
                await Expect(tab,"^"+Regex.Escape(size)+"$","container TTY dimensions "+size);
            }
            Call("Navigate","engine");
            await Until(()=>Launch()!=null,"test container row");
            await Press(Launch()!);
            var a=await Connected(1,api);
            if ((string?)Main("page")!="terminal" || ((Border)Main("Shade")!).IsVisible) throw new Exception("Terminal should be in the page");
            await Input(a,"cd /etc/nginx && export CHECK=api && tty\r");
            await Expect(a,@"^/dev/pts/\d+$","real PTY device");
            await Input(a,"printf 'UTF8_%s\\n' '中文'\r");
            await Expect(a,"^UTF8_中文$","Chinese text round trip");
            await Input(a,"printf '\\033[?1049h\\033[H\\033[2J'; printf 'FULL_%s\\n' SCREEN\r");
            await Expect(a,"^FULL_SCREEN$","alternate screen entered");
            await Input(a,"printf '\\033[?1049l'\r");
            await Expect(a,"^UTF8_中文$","normal screen restored");
            await Input(a,"printf 'RUN_%s\\n' \"$$\"; sleep 20\r");
            await Expect(a,@"^RUN_\d+$","long-running foreground process");
            await Input(a,"\u0003");
            await Task.Delay(240);
            await Input(a,"printf 'RESUME_%s\\n' \"$CHECK\"\r");
            await Expect(a,"^RESUME_api$","Ctrl+C interrupts foreground process",6);
            var create=ButtonFor(button=>Children<TextBlock>(button).Any(text=>text.Text=="新建终端")) ?? throw new Exception("No new terminal action");
            await Press(create);
            var dialog=(Border)Main("Dialog")!;
            Button? PickWorker()=>Children<Button>(dialog).FirstOrDefault(btn=>btn.Tag is ContainerRow r && r.Id==worker.Id);
            await Until(()=>PickWorker()!=null,"picker lists running containers");
            await Press(PickWorker()!);
            var b=await Connected(2,worker);
            await Input(b,"cd /tmp && export CHECK=worker && printf 'WORKER_%s\\n' \"$PWD\"\r");
            await Expect(b,"^WORKER_/tmp$","second container independent shell");
            Call("TerminalDialog",api);
            var c=await Connected(3,api);
            await Input(c,"printf 'COPY_%s\\n' \"${CHECK:-independent}\"\r");
            await Expect(c,"^COPY_independent$","another shell in same container");
            await Script(c,"t.textarea.dispatchEvent(new KeyboardEvent('keydown',{key:'Tab',code:'Tab',ctrlKey:true,bubbles:true,cancelable:true})); return 'done';");
            await Until(()=>ReferenceEquals(Active(),a),"Ctrl+Tab wraps around");
            await Switch(a);
            await Input(a,"printf '%s:%s\\n' \"$CHECK\" \"$PWD\"\r");
            await Expect(a,"^api:/etc/nginx$","original session state after tab switch");
            await Switch(b);
            Call("Navigate","home");
            await Task.Delay(300);
            Call("Navigate","engine");
            Button? TerminalButton()=>ButtonFor(button=>button.Tag as string=="terminal");
            await Until(()=>TerminalButton()!=null,"Docker shortcut to shared terminal page");
            await Press(TerminalButton()!);
            await Until(()=>Tabs().Length==3 && ReferenceEquals(b,Active()) && Web().IsVisible,"navigation restores tabs and selected session");
            await Input(b,"printf '%s:%s\\n' \"$CHECK\" \"$PWD\"\r");
            await Expect(b,"^worker:/tmp$","working directory and variables survive navigation");
            Call("HideToTray");
            await Until(()=>!w.IsVisible && TrayProbe.Registered(w),"background tray with three tabs");
            Call("ExitFromTray");
            var closeCard=(Border)Main("CloseCard")!;
            await Until(()=>w.IsVisible && closeCard.IsVisible && Children<TextBlock>(closeCard).Any(t=>t.Text.Contains("3 个终端会话")),"confirm before disconnecting live sessions");
            Call("HideClosePrompt");
            await Task.Delay(320);
            await Input(b,"printf 'TRAY_%s\\n' \"$CHECK\"\r");
            await Expect(b,"^TRAY_worker$","tray preserves running session");
            await Switch(a);
            await Input(a,"clear\r");
            await Task.Delay(250);
            await Input(a,"pwd\rls -F --color=always\rnginx -v\rtty\r");
            await Expect(a,@"^nginx version: nginx/","commands rendered in live xterm");
            await Expect(a,@"^/dev/pts/\d+$","tty after navigation");
            await VerifySize(a);
            await Save(w,Web(),"terminal");
            var originalSize=Size(a);
            w.Width=960; w.Height=650;
            await Until(()=>Size(a)!=originalSize,"resize signal");
            await VerifySize(a);
            await Save(w,Web(),"terminal-small");
            await Switch(c);
            await Input(c,"exit\r");
            await Until(()=>Field(c,"State")=="已结束","exit ends one shell");
            Call("ReconnectTerminal",c);
            var reopened=await Connected(3,api);
            await Input(reopened,"printf 'REOPEN_%s\\n' \"$$\"\r");
            await Expect(reopened,@"^REOPEN_\d+$","reconnected tab receives commands");
            await Input(reopened,"exit\r");
            await Until(()=>Field(reopened,"State")=="已结束","reconnected shell ended");
            Call("CloseTerminal",reopened);
            await Until(()=>Tabs().Length==2 && Field(a,"State")=="已连接" && Field(b,"State")=="已连接","close one tab only");
            foreach (object tab in new[] {b,a})
            {
                await Switch(tab);
                await Input(tab,"exit\r");
                await Until(()=>Field(tab,"State")=="已结束","exit remaining shell");
                Call("CloseTerminal",tab);
            }
            await Until(()=>Tabs().Length==0,"all terminal tabs closed");
            if(unified)
            {
                var before=JsonSerializer.Serialize(store.Settings.DevChoices);
                var parent=Environment.GetEnvironmentVariable("PATH",EnvironmentVariableTarget.User);
                Button? Action(string title)=>ButtonFor(btn=>Children<TextBlock>(btn).Any(b=>b.Text==title));
                ComboBox? Combo(string name)=>Children<ComboBox>(dialog).SingleOrDefault(b=>b.Tag as string=="env-"+name);
                static void CheckBounds(FrameworkElement parent,FrameworkElement? item,string label)
                {
                    if (item==null || !item.IsVisible || !item.IsEnabled || item.ActualWidth<=0 || item.ActualHeight<=0)
                        throw new Exception(label+" unavailable");
                    var bounds=item.TransformToAncestor(parent).TransformBounds(new Rect(item.RenderSize));
                    var area=new Rect(parent.RenderSize);
                    area.Inflate(1,1); // Allow for WPF layout rounding.
                    if (!area.Contains(bounds)) throw new Exception(label+" clipped at "+bounds+" in "+area);
                }
                async Task OpenVersionStrip(object tab,int oldCols,int oldRows,int maxBadges)
                {
                    int cols=(int)Get(tab,"Cols")!, rows=(int)Get(tab,"Rows")!;
                    var actual=await Script(tab,"return t.cols+'x'+t.rows;");
                    if (actual!=$"{cols}x{rows}" || cols<=oldCols || rows<=oldRows)
                        throw new Exception($"Unexpected terminal grid {actual}, host {cols}x{rows}, baseline {oldCols}x{oldRows}");
                    var strip=(FrameworkElement)Main("environmentStrip")!;
                    if (strip.ActualHeight is <30 or >34) throw new Exception("Environment strip height "+strip.ActualHeight);
                    var buttons=Children<Button>(strip).Where(b=>b.IsVisible).ToArray();
                    var badges=buttons.Where(b=>b.Tag as string=="env-badge").ToArray();
                    var more=buttons.SingleOrDefault(b=>b.Tag as string=="env-more");
                    int total=((DevInstall[])Get(tab,"Tools")!).Length;
                    int hidden=total-badges.Length;
                    if (badges.Length<1 || badges.Length>maxBadges || hidden<0 || (hidden>0)!=(more!=null))
                        throw new Exception($"Unexpected badge count {badges.Length}/{total}, overflow {more!=null}");
                    foreach(var badge in badges) CheckBounds(strip,badge,"tool badge");
                    if(more!=null)
                    {
                        CheckBounds(strip,more,"overflow button");
                        if(!Children<TextBlock>(more).Any(x=>x.Text=="+"+hidden)) throw new Exception("Incorrect overflow count");
                    }
                    Console.WriteLine($"PASS {w.ActualWidth}x{w.ActualHeight} grid {actual} (was {oldCols}x{oldRows}), strip {strip.ActualHeight}, tools {badges.Length}+{hidden}");
                    await Press(more??Action("环境版本")!);
                    await Until(()=>Combo("node")!=null,"active tab version editor");
                    if (!ReferenceEquals(tab,Active()) || Combo("node")?.SelectedItem is not ComboBoxItem {Tag:DevInstall node} ||
                        node.FilePath!=versions[0].FilePath) throw new Exception("Editor opened for wrong tab");
                }
                void CheckVersionDialog()
                {
                    CheckBounds(w,dialog,"version dialog");
                    if (dialog.ActualWidth is <620 or >650 || dialog.ActualHeight>585)
                        throw new Exception($"Unexpected version dialog {dialog.ActualWidth}x{dialog.ActualHeight}");
                    var picker=Combo("node")!;
                    CheckBounds(dialog,picker,"Node.js selector");
                    if (picker.ActualHeight is <26 or >30) throw new Exception("Version selector height "+picker.ActualHeight);
                    foreach(var label in new[]{"取消","新建标签","应用并重启"}) CheckBounds(dialog,Action(label),label);
                    Console.WriteLine($"PASS version dialog {dialog.ActualWidth}x{dialog.ActualHeight}, selector {picker.ActualHeight}");
                }
                async Task ChooseNode(DevInstall node)
                {
                    await Until(()=>Combo("node")!=null,"Node.js picker available");
                    var combo=Combo("node")!;
                    combo.SelectedItem=combo.Items.OfType<ComboBoxItem>().Single(x=>x.Tag is DevInstall install && install.FilePath==node.FilePath);
                    await Until(()=>Combo("npm")?.SelectedItem is ComboBoxItem { Tag:DevInstall npm } && npm.Bin==node.Bin,"paired npm");
                }
                async Task<object> NewLocal(string shell,DevInstall node,int count)
                {
                    await Press(Action("新建终端")!);
                    await Press(Action("自选版本和目录")!);
                    await ChooseNode(node);
                    var shellSelector=Children<ComboBox>(dialog).First(x=>x.Tag==null);
                    shellSelector.SelectedItem=shell;
                    var path=Directory.CreateDirectory(Path.Combine(store.Root,"示例项目 "+count)).FullName;
                    Children<TextBox>(dialog).Single(b=>b.Tag as string=="start-directory").Text=path;
                    await Press(Action("新建标签")!);
                    await Until(()=>Tabs().Length==count && Field(Active()!,"State")=="已连接","local tab "+shell,20);
                    var tab=Active()!;
                    if (Field(tab,"Directory")!=path)throw new Exception("Wrong start directory");
                    return tab;
                }
                async Task VerifyLocal(object tab,DevInstall node)
                {
                    var tools=(DevInstall[])Get(tab,"Tools")!;
                    var npm=tools.Single(t=>t.Kind.Key=="npm");
                    if(npm.Bin!=node.Bin || !npm.Managed || !tools.Contains(node)) throw new Exception("Refusing unverified Node or npm");
                    await Input(tab,"node --version\r");
                    await Expect(tab,@"^\s*v"+Regex.Escape(node.Version)+@"\s*$","real Node "+node.Version);
                    await Input(tab,"npm --version\r");
                    await Expect(tab,@"^\s*"+Regex.Escape(npm.Version)+@"\s*$","real npm "+npm.Version,20);
                }
                w.Width=1160; w.Height=770;
                var cmd=await NewLocal("CMD",versions[0],1);
                await Input(cmd,"prompt $G$S\rcls\recho CMD_READY\r");
                await Expect(cmd,"^CMD_READY$","CMD prompt");
                await VerifyLocal(cmd,versions[0]);
                var ps=await NewLocal("PowerShell",versions[1],2);
                await Task.Delay(900);
                await Input(ps,"function prompt { 'PS > ' }\r");
                await Task.Delay(350);
                await Input(ps,"Clear-Host\r");
                await Task.Delay(300);
                await Input(ps,"Get-Location | Select-Object -ExpandProperty Drive | Select-Object -ExpandProperty Name\r");
                await VerifyLocal(ps,versions[1]);
                await Input(ps,"Write-Output ('PS_' + '中文')\r");
                await Expect(ps,"^PS_中文$","PowerShell UTF-8");
                await Input(ps,"Start-Sleep -Seconds 35\r");
                await Task.Delay(480);await Input(ps,"\u0003");await Task.Delay(350);
                await Input(ps,"Write-Output ('AFTER_' + 'CANCEL')\r");
                await Expect(ps,"^AFTER_CANCEL$","Ctrl+C in local PowerShell");
                Call("TerminalDialog",api);
                var dockerTab=await Connected(3,api);
                await Input(dockerTab,"mkdir -p /opt/node-22/bin /opt/node-24/bin && ln -s /bin/true /opt/node-22/bin/node && ln -s /bin/true /opt/node-24/bin/node && echo READY_$(echo FIXTURE)\r");
                await Expect(dockerTab,"^READY_FIXTURE$","isolated container mock tools");
                await Press(Action("环境版本")!);
                await Until(()=>Combo("node")!=null,"container tool paths");
                var linux=Combo("node")!;
                linux.SelectedItem=linux.Items.OfType<ComboBoxItem>().Single(x=>x.Tag is ContainerTool tool && tool.Bin=="/opt/node-22/bin");
                await Press(Action("新建标签")!);
                var second=await Connected(4,api);
                await Input(second,"command -v node\r");
                await Expect(second,"^/opt/node-22/bin/node$","Docker PATH per tab");
                await Switch(dockerTab);
                await Input(dockerTab,"command -v node || echo BASE_$(echo ENV)\r");
                await Expect(dockerTab,"^BASE_ENV$","same container keeps original PATH");
                await Switch(second);await Input(second,"exit\r");
                await Until(()=>Field(second,"State")=="已结束","custom Docker tab ended");
                Call("CloseTerminal",second);
                await Switch(cmd);
                await Input(cmd,"node -p \"process.platform + ' / ' + process.arch\"\r");
                await Expect(cmd,"^win32 / x64$","host architecture");
                await Save(w,Web(),"unified");
                await OpenVersionStrip(cmd,97,22,3);
                await SaveFrame(w,"tab-versions");
                CheckVersionDialog();
                Call("Dismiss");
                var initialTabs=Tabs();
                var connections=initialTabs.Select(t=>Get(t,"Connection")).ToArray();
                void CheckTerminalPrefs(int font,bool compact)
                {
                    using var config=JsonDocument.Parse(File.ReadAllText(store.ConfigFile));
                    if(config.RootElement.GetProperty("TerminalFontSize").GetInt32()!=font ||
                       config.RootElement.GetProperty("CompactNavigation").GetBoolean()!=compact)
                        throw new Exception("Terminal preferences not saved in the preview workspace");
                    if(!ReferenceEquals(Active(),cmd) || !Tabs().SequenceEqual(initialTabs) ||
                       initialTabs.Where((t,i)=>Field(t,"State")!="已连接" || !ReferenceEquals(Get(t,"Connection"),connections[i])).Any())
                        throw new Exception("View change interrupted a live session");
                    Console.WriteLine($"PASS saved font {font}, compact sidebar {compact}, connections unchanged");
                }
                async Task VerifyFont(int expected)
                {
                    await Until(()=>store.Settings.TerminalFontSize==expected,"terminal font "+expected);
                    var timer=Stopwatch.StartNew();
                    foreach(var tab in initialTabs)
                        while(await Script(tab,"return String(t.options.fontSize);")!=expected.ToString())
                        {
                            if(timer.Elapsed.TotalSeconds>5) throw new Exception("Incorrect xterm font in "+Field(tab,"Title"));
                            await Task.Delay(60);
                        }
                    CheckTerminalPrefs(expected,false);
                }
                Call("SetTerminalFont",15);
                await VerifyFont(15);
                await Script(cmd,"t.textarea.dispatchEvent(new KeyboardEvent('keydown',{key:'0',code:'Digit0',ctrlKey:true,bubbles:true,cancelable:true})); return 'done';");
                await VerifyFont(13);
                var sidebar=(ColumnDefinition)Main("NavigationWidth")!;
                var expanded=sidebar.ActualWidth;
                var viewport=Web().ActualWidth;
                Call("ToggleSidebar");
                await Until(()=>sidebar.ActualWidth is >0 and <=60 && Web().ActualWidth>viewport+75,"collapsed sidebar gives space to terminal");
                CheckTerminalPrefs(13,true);
                await Save(w,Web(),"terminal-slim");
                Call("ToggleSidebar");
                await Until(()=>Math.Abs(sidebar.ActualWidth-expanded)<1 && Math.Abs(Web().ActualWidth-viewport)<1,"expanded sidebar restored");
                CheckTerminalPrefs(13,false);
                w.Width=960; w.Height=650;
                await Task.Delay(600);
                await Save(w,Web(),"unified-small");
                await OpenVersionStrip(cmd,74,16,2);
                await ChooseNode(versions[1]);
                await SaveFrame(w,"tab-versions-small");
                CheckVersionDialog();
                await Press(Action("应用并重启")!);
                await Press(Action("取消")!);
                if(Field(cmd,"Generation")!="1")throw new Exception("Cancel restarted tab");
                await Press(Action("环境版本")!);
                await ChooseNode(versions[1]);
                await Press(Action("应用并重启")!);
                await Press(Action("确认重启")!);
                await Until(()=>Field(cmd,"Generation")=="2" && Field(cmd,"State")=="已连接","restart only one tab");
                await VerifyLocal(cmd,versions[1]);
                if(Field(ps,"Generation")!="1" || Field(dockerTab,"Generation")!="1" ||
                    before!=JsonSerializer.Serialize(store.Settings.DevChoices) || parent!=Environment.GetEnvironmentVariable("PATH",EnvironmentVariableTarget.User))
                    throw new Exception("Unexpected side effects");
                Call("HideToTray"); await Until(()=>!w.IsVisible,"mixed tabs in tray");
                Call("RestoreFromTray"); await Until(()=>w.IsVisible,"mixed tabs restored");
                await Switch(ps);
                await Input(ps,"Write-Output ('SURVIVED_' + 'RESTART')\r");
                await Expect(ps,"^SURVIVED_RESTART$","PowerShell remains live after CMD restart");
                foreach(var tab in new[]{cmd,ps,dockerTab})
                {
                    await Switch(tab);await Input(tab,"exit\r");
                    await Until(()=>Field(tab,"State")=="已结束","shell cleanup");Call("CloseTerminal",tab);
                }
                w.Width=1160;w.Height=770;
                await SaveFrame(w,"terminal-welcome");
                var savedEngine=Main("engine");
                var engine=typeof(MainWindow).GetField("engine",Members)!;
                engine.SetValue(w,new EngineState(false,"","测试离线"));
                Call("ChooseTerminal");
                await Until(()=>Children<TextBlock>(dialog).Any(x=>x.Text.Contains("本机终端可正常使用")),"offline Docker fallback");
                await Press(Action("CMD")!);
                await Until(()=>Tabs().Length==1 && Field(Active()!,"State")=="已连接","CMD without Docker");
                var original=Active()!;
                await Input(original,"set EP1KIT_TAB_TEST=original\r");
                await Press(Action("复制标签")!);
                await Until(()=>Tabs().Length==2 && Field(Active()!,"State")=="已连接","duplicate profile");
                var clone=Active()!;
                await Input(clone,"if not defined EP1KIT_TAB_TEST echo COPY_ISOLATED\r");
                await Expect(clone,"^COPY_ISOLATED$","duplicate without shell state");
                Call("Rename",clone);
                await Until(()=>Children<TextBox>(dialog).Any(),"rename editor");
                Children<TextBox>(dialog).Single().Text="示例项目";
                await Press(Action("保存")!);
                if(Field(clone,"Title")!="示例项目") throw new Exception("Rename failed");
                foreach(var tab in new[]{clone,original})
                {
                    await Switch(tab);Call("CloseTerminal",tab);
                    await Until(()=>Action("关闭标签")!=null,"active local close confirmation");
                    await Press(Action("关闭标签")!);
                }
                engine.SetValue(w,savedEngine);
                if(Tabs().Length!=0)throw new Exception("Offline sessions not released");
                Console.WriteLine("PASS UNIFIED TERMINALS");
            }
            var rows=await DockerManager.Containers(store.Settings);
            if (!created.Keys.All(id=>rows.Any(r=>r.Id==id && r.Running))) throw new Exception("Terminal closed its container");
            Console.WriteLine("PASS TERMINAL UI SUITE");
        }
        finally
        {
            var errors=new List<string>();
            foreach (var (id,name) in created)
            {
                try
                {
                    if (!await Owned(id,name)) { errors.Add("Identity changed, cleanup skipped for "+name); continue; }
                    (await Docker.Run(["rm","-f",id])).Require();
                    Console.WriteLine("PASS removed temporary container "+name);
                }
                catch (Exception e) { errors.Add(e.Message); }
            }
            if (errors.Count>0) throw new Exception(string.Join("\n",errors));
        }
    }
}
