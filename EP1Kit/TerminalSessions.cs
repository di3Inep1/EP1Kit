using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using System.Threading.Channels;
using System.Windows.Threading;
namespace EP1Kit;

public interface ITerminalConnection : IDisposable
{
    Task<int> ReadAsync(Memory<byte> data, CancellationToken ct);
    Task WriteAsync(ReadOnlyMemory<byte> data, CancellationToken ct);
    Task ResizeAsync(int cols, int rows, CancellationToken ct);
}

public partial class MainWindow
{
    private sealed class TerminalTab(ContainerRow? row, string shell, string title)
    {
        public string Id { get; } = Guid.NewGuid().ToString("N");
        public string Title { get; set; } = title;
        public bool Renamed { get; set; }
        public ContainerRow? Row { get; } = row;
        public string Directory { get; set; } = "";
        public string? ProjectId { get; init; }
        public string? ProjectName { get; init; }
        public DevInstall[] Tools { get; set; } = [];
        public string PrimaryTool { get; set; } = "node";
        public ContainerEnvironment? ContainerEnv { get; set; }
        public string ExtraBins { get; set; } = "";
        public string Source => Row?.Name ?? LocalShellName(Shell);
        public string Shell { get; set; } = shell;
        public string State { get; set; } = "连接中";
        public string Error { get; set; } = "";
        public int Cols { get; set; } = 90;
        public int Rows { get; set; } = 24;
        public int Generation { get; set; }
        public bool Live => State is "已连接" or "连接中";
        public CancellationTokenSource? Stop;
        public ITerminalConnection? Connection;
        public Channel<byte[]>? Input;
        public TaskCompletionSource? Opened, Ack;
        public int ResizeSerial;
        public void Disconnect()
        {
            Connection?.Dispose(); Connection=null;
            Stop?.Cancel();
            Input?.Writer.TryComplete(); Input=null;
            Stop?.Dispose(); Stop=null;
            Opened=null; Ack=null;
        }
    }
    private const string TerminalOrigin="https://ep1kit.invalid/";
    private const string TerminalUrl=TerminalOrigin+"terminal.html";
    private readonly List<TerminalTab> terminalTabs=[];
    private TerminalTab? activeTerminal;
    private WebView2CompositionControl? terminalWeb;
    private Task? webReady;
    private string? webFailure;
    private bool OnTerminalPage => page=="terminal";
    private bool TerminalInputAllowed => OnTerminalPage && IsVisible && !Modal && !closed && !working;
    private static Stream Resource(string file) => typeof(MainWindow).Assembly.GetManifestResourceStream("TerminalAssets."+file)
        ?? throw new FileNotFoundException("未找到内嵌终端组件 "+file);
    private async Task InitTerminalWeb()
    {
        string cache=Path.Combine(store.Root,"cache","terminal");
        foreach (string dir in new[]{Path.GetDirectoryName(cache)!,cache})
            if (Directory.CreateDirectory(dir).Attributes.HasFlag(FileAttributes.ReparsePoint))
                throw new IOException("WebView2 缓存目录不能是链接。");
        var web = new WebView2CompositionControl
        {
            DefaultBackgroundColor=System.Drawing.Color.FromArgb(17,32,51),
            CreationProperties = new CoreWebView2CreationProperties { UserDataFolder = cache, IsInPrivateModeEnabled=true }
        };
        terminalWeb=web;
        terminalViewport!.Children.Insert(0,web);
        await web.EnsureCoreWebView2Async();
        if (web!=terminalWeb || closed) throw new OperationCanceledException();
        web.AllowExternalDrop=false;
        var core=web.CoreWebView2;
        var settings=core.Settings;
        settings.AreDefaultContextMenusEnabled=false;
        settings.AreBrowserAcceleratorKeysEnabled=false;
        settings.AreDevToolsEnabled=false;
        settings.AreHostObjectsAllowed=false;
        settings.AreDefaultScriptDialogsEnabled=false;
        settings.IsPasswordAutosaveEnabled=false;
        settings.IsGeneralAutofillEnabled=false;
        settings.IsStatusBarEnabled=false;
        settings.IsZoomControlEnabled=false;
        settings.IsWebMessageEnabled=true;
        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        core.AddWebResourceRequestedFilter("*",CoreWebView2WebResourceContext.All);
        core.WebResourceRequested+=(_, e)=>
        {
            var file=e.Request.Uri.StartsWith(TerminalOrigin,StringComparison.Ordinal) ? e.Request.Uri[TerminalOrigin.Length..] : "";
            string? mime=file switch { "terminal.html"=>"text/html", "terminal.js" or "xterm.js" or "addon-fit.js"=>"application/javascript", "xterm.css"=>"text/css", _=>null };
            if(mime==null || e.Request.Method!="GET")
            {
                e.Response=core.Environment.CreateWebResourceResponse(Stream.Null,403,"Forbidden","");
                return;
            }
            const string csp="default-src 'none'; script-src 'self'; style-src 'self' 'unsafe-inline'; connect-src 'none'; frame-src 'none'; object-src 'none'; base-uri 'none'; form-action 'none'; frame-ancestors 'none'";
            e.Response=core.Environment.CreateWebResourceResponse(Resource(file),200,"OK",
                "Content-Type: "+mime+"; charset=utf-8\r\nCache-Control: no-store\r\nContent-Security-Policy: "+csp+"\r\nX-Content-Type-Options: nosniff");
        };
        bool first=true;
        core.NavigationStarting+=(_,e)=>{ e.Cancel=!first || e.Uri!=TerminalUrl; if(!e.Cancel) first=false; };
        core.FrameNavigationStarting+=(_,e)=>e.Cancel=true;
        core.NewWindowRequested+=(_,e)=>e.Handled=true;
        core.PermissionRequested+=(_,e)=>e.State=CoreWebView2PermissionState.Deny;
        core.DownloadStarting+=(_,e)=>e.Cancel=true;
        core.NavigationCompleted+=(_,e)=>{ if(!e.IsSuccess) ready.TrySetException(new IOException("无法打开内嵌终端。"+e.WebErrorStatus)); };
        core.ProcessFailed+=(_,e)=>
        {
            if (web!=terminalWeb || closed || e.ProcessFailedKind is not (CoreWebView2ProcessFailedKind.BrowserProcessExited or CoreWebView2ProcessFailedKind.RenderProcessExited)) return;
            ready.TrySetException(new IOException("WebView2 已退出。"));
            Dispatcher.InvokeAsync(()=>{ if(web==terminalWeb && !closed) TerminalWebFailed("终端显示进程已退出，请重新连接。"); });
        };
        core.WebMessageReceived+=(_,e)=>
        {
            if (closed || web!=terminalWeb || e.Source!=TerminalUrl || core.Source!=TerminalUrl) return;
            try
            {
                string message=e.WebMessageAsJson;
                if(message.Length>2_000_000) return;
                using var doc=JsonDocument.Parse(message);
                var m=doc.RootElement;
                string type=m.GetProperty("type").GetString() ?? "";
                if (type=="ready") {ready.TrySetResult();return;}
                var id=m.GetProperty("id").GetString();
                var t=terminalTabs.FirstOrDefault(x=>x.Id==id);
                if(t==null || m.GetProperty("generation").GetInt32()!=t.Generation) return;
                WebTerminalEvent(t,type,m);
            }
            catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException or FormatException) { }
        };
        core.Navigate(TerminalUrl);
        await ready.Task.WaitAsync(TimeSpan.FromSeconds(15));
    }
    private void TerminalWebFailed(string reason)
    {
        webFailure=reason;
        foreach(var t in terminalTabs)
        {
            t.Disconnect(); t.State="连接失败"; t.Error=reason;
        }
        ReleaseTerminalWeb();
        RedrawTerminalDeck();
    }
    private void ReleaseTerminalWeb()
    {
        var web=terminalWeb;
        terminalWeb=null; webReady=null;
        if(web==null) return;
        terminalViewport?.Children.Remove(web);
        web.Dispose();
    }
    private void DisposeTerminals()
    {
        foreach(var t in terminalTabs) t.Disconnect();
        terminalTabs.Clear(); activeTerminal=null;
        ReleaseTerminalWeb();
        ContainerTerminal.WaitForPendingCloses();
        LocalTerminal.WaitForPendingCloses();
    }
    private void TerminalPost(TerminalTab t,string type,string? text=null)
    {
        var web=terminalWeb;
        if(web==null || webReady?.IsCompletedSuccessfully!=true || closed) return;
        try
        {
            var core=web.CoreWebView2;
            if(core?.Source==TerminalUrl)
                core.PostWebMessageAsJson(JsonSerializer.Serialize(new {type,id=t.Id,generation=t.Generation,text,active=activeTerminal==t,fontSize=Opt.TerminalFontSize}));
        }
        catch (Exception ex) when(ex is InvalidOperationException or System.Runtime.InteropServices.COMException)
        {
            Dispatcher.InvokeAsync(()=>{if (web==terminalWeb && !closed) TerminalWebFailed("终端暂时不可用，请重新连接。");});
        }
    }
    private void WebTerminalEvent(TerminalTab t,string type,JsonElement m)
    {
        string Text()=>m.GetProperty("text").GetString() ?? "";
        if(type=="ack") { t.Ack?.TrySetResult(); return; }
        if(type=="error") { t.Opened?.TrySetException(new IOException("初始化终端失败。"+Text())); return; }
        if(type is "opened" or "size")
        {
            t.Cols=Math.Clamp(m.GetProperty("cols").GetInt32(),2,4096);
            t.Rows=Math.Clamp(m.GetProperty("rows").GetInt32(),1,4096);
            if(type=="opened") t.Opened?.TrySetResult();
            if (t==activeTerminal) ShowTerminalSize(t);
            if (t.Connection!=null) _=ResizeTerminal(t);
            return;
        }
        if(type is "data" or "binary")
        {
            if(t.Connection==null || t.Input==null) return;
            var bytes=type=="data" ? Encoding.UTF8.GetBytes(Text()) : Convert.FromBase64String(Text());
            if(bytes.Length>0 && !t.Input.Writer.TryWrite(bytes))
                EndTerminal(t,"输入过快，已断开以免丢失按键。请重新连接。");
            return;
        }
        if(t!=activeTerminal || !TerminalInputAllowed) return;
        switch(type)
        {
            case "next": CycleTerminal(1);break;
            case "prev": CycleTerminal(-1);break;
            case "close": CloseTerminal(t);break;
            case "new": ChooseTerminal();break;
            case "larger": SetTerminalFont(Opt.TerminalFontSize+1);break;
            case "smaller": SetTerminalFont(Opt.TerminalFontSize-1);break;
            case "resetSize": SetTerminalFont(Preferences.DefaultTerminalFont);break;
            case "copy":
                if (Text().Length>0) Copy(Text()); else Toast("请先选中要复制的终端文字。");
                break;
            case "menu": TerminalContext(t,Text()); break;
            case "paste": PasteTerminal(t);break;
        }
    }
    private async Task ResizeTerminal(TerminalTab t)
    {
        var session=t.Connection;
        if(session==null || t.Stop==null) return;
        int ticket=++t.ResizeSerial;
        var ct=t.Stop.Token;
        try
        {
            await Task.Delay(65,ct);
            if(ticket==t.ResizeSerial && t.Connection==session) await session.ResizeAsync(t.Cols,t.Rows,ct);
        }
        catch (Exception) when (ct.IsCancellationRequested || ticket!=t.ResizeSerial) { }
        catch (Exception e) { if (TerminalInputAllowed && activeTerminal==t) Toast("调整终端大小失败，"+App.ErrorMessage(e),true); }
    }
    private void EndTerminal(TerminalTab t,string text,bool failed=false)
    {
        t.Disconnect();
        t.State=failed ? "连接失败" : "已结束";
        t.Error=text;
        TerminalPost(t,"end",Regex.Replace(text,@"[\p{Cc}]"," "));
        RedrawTerminalDeck();
    }
    private async Task ConnectTerminal(TerminalTab t)
    {
        t.Disconnect();
        t.Generation++;
        t.State="连接中";
        t.Error="";
        t.Stop=new CancellationTokenSource();
        var ct=t.Stop.Token;
        t.Opened=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        webFailure=null;
        RedrawTerminalDeck();
        try
        {
            webReady ??= InitTerminalWeb();
            await webReady.WaitAsync(TimeSpan.FromSeconds(25),ct);
            ct.ThrowIfCancellationRequested();
            TerminalPost(t,"open");
            await t.Opened!.Task.WaitAsync(TimeSpan.FromSeconds(10),ct);
            ct.ThrowIfCancellationRequested();
            int cols=t.Cols,rows=t.Rows;
            ITerminalConnection session;
            if (t.Row is ContainerRow row)
            {
                var verified=await DockerManager.Current(Opt,row).WaitAsync(ct);
                ct.ThrowIfCancellationRequested();
                session=await ContainerTerminal.ConnectAsync(verified,t.Shell,cols,rows,ct,t.ContainerEnv);
            }
            else
            {
                var start=DevTools.Terminal(t.Directory,t.Tools,t.Shell,store.Root);
                session=await LocalTerminal.ConnectAsync(start,cols,rows,ct);
            }
            if(ct.IsCancellationRequested) {session.Dispose(); return;}
            t.Connection=session;
            t.Input=Channel.CreateBounded<byte[]>(new BoundedChannelOptions(512){SingleReader=true,SingleWriter=true});
            TerminalPost(t,"enable");
            if(cols!=t.Cols || rows!=t.Rows) _=ResizeTerminal(t);
            _=PumpInput(t,session,t.Input.Reader,ct);
            // Let xterm answer the shell's initial cursor-position query before enabling user input.
            void Interactive()
            {
                if(ct.IsCancellationRequested || t.State!="连接中") return;
                t.State="已连接";
                RedrawTerminalDeck();
                if (activeTerminal==t) FocusTerminal();
            }
            var waiting=Stopwatch.StartNew();
            byte[] bytes=new byte[32768];
            while(!ct.IsCancellationRequested)
            {
                var read=session.ReadAsync(bytes,CancellationToken.None);
                if(t.State=="连接中" && !read.IsCompleted)
                {
                    var settle=Task.Delay(t.Ack!=null ? 100 : 650,ct);
                    if(await Task.WhenAny(read,settle)==settle) Interactive();
                }
                int n=await read;
                if(ct.IsCancellationRequested) return;
                if(n==0) break;
                if(waiting.ElapsedMilliseconds>=650) Interactive();
                // Wait for xterm's render queue before consuming another bounded chunk.
                t.Ack=new(TaskCreationOptions.RunContinuationsAsynchronously);
                TerminalPost(t,"output",Convert.ToBase64String(bytes,0,n));
                await t.Ack.Task.WaitAsync(ct);
            }
            if(!ct.IsCancellationRequested) EndTerminal(t,"会话已结束。点击「重新连接」可启动新的 Shell。");
        }
        catch(Exception e)
        {
            if(ct.IsCancellationRequested || closed) return;
            string reason=App.ErrorMessage(e);
            if(webReady?.IsCompletedSuccessfully!=true || t.Opened?.Task.IsCompletedSuccessfully!=true)
                TerminalWebFailed("无法启动内嵌终端，请检查 Microsoft Edge WebView2 运行时。\n"+reason);
            else EndTerminal(t,reason+(t.Row==null ? "  ·  请检查起始目录和工具版本，或选择其他终端。" :
                "  ·  请检查容器是否运行，或选择其他 Shell。"),t.Connection==null);
        }
    }
    private async Task PumpInput(TerminalTab t,ITerminalConnection session,ChannelReader<byte[]> input,CancellationToken ct)
    {
        try
        {
            await foreach(var bytes in input.ReadAllAsync(ct))
                await session.WriteAsync(bytes,ct);
        }
        catch(Exception e)
        {
            if(!ct.IsCancellationRequested && t.Connection==session) EndTerminal(t,"输入已断开。"+App.ErrorMessage(e));
        }
    }
}
