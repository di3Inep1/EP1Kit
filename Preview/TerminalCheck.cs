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

internal static class TerminalCheck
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
    // Render the WPF frame and the live composition surface at the same positions.
    // A RenderTargetBitmap alone does not include WebView2's DirectComposition pixels.
    private static async Task Save(MainWindow window,WebView2CompositionControl web,string key)
    {
        await window.Dispatcher.InvokeAsync(window.UpdateLayout,DispatcherPriority.ApplicationIdle);
        await Task.Delay(380);
        var visual=(FrameworkElement)window.Content;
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
                "--network","none","--read-only","--cap-drop","ALL","--security-opt","no-new-privileges",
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
            if ((string?)Main("dockerTab")!="terminal" || ((Border)Main("Shade")!).IsVisible) throw new Exception("Terminal should be in the page");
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
            if ((string?)Main("dockerTab")!="terminal")
            {
                var tabButton=ButtonFor(button=>button.Tag as string=="terminal") ?? throw new Exception("Missing terminal tab");
                await Press(tabButton);
            }
            await Until(()=>Tabs().Length==3 && ReferenceEquals(b,Active()) && Web().IsVisible,"navigation restores tabs and selected session");
            await Input(b,"printf '%s:%s\\n' \"$CHECK\" \"$PWD\"\r");
            await Expect(b,"^worker:/tmp$","working directory and variables survive navigation");
            Call("HideToTray");
            await Until(()=>!w.IsVisible && TrayProbe.Registered(w),"background tray with three tabs");
            Call("ExitFromTray");
            var closeCard=(Border)Main("CloseCard")!;
            await Until(()=>w.IsVisible && closeCard.IsVisible && Children<TextBlock>(closeCard).Any(t=>t.Text.Contains("3 个容器终端")),"confirm before disconnecting live sessions");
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
