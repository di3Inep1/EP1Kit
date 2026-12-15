namespace EP1Kit;

public partial class MainWindow
{
    private readonly Dictionary<string,(DateTime At,List<ToolRelease> List)> releaseCache = new();
    private readonly SemaphoreSlim releaseSlots = new(4);
    private CancellationTokenSource? toolLookup;

    private void EndToolLookup()
    {
        var old = toolLookup; toolLookup = null;
        old?.Cancel(); old?.Dispose();
    }
    private CancellationToken NewToolLookup()
    {
        EndToolLookup();
        toolLookup = new CancellationTokenSource();
        return toolLookup.Token;
    }
    private async Task<List<ToolRelease>> GetReleases(string key, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (releaseCache.TryGetValue(key,out var cached) && DateTime.UtcNow-cached.At < TimeSpan.FromMinutes(10)) return cached.List;
        await releaseSlots.WaitAsync(ct);
        try
        {
            var list = await Task.Run(() => ToolCatalog.Releases(key,ct),ct);
            ct.ThrowIfCancellationRequested();
            releaseCache[key] = (DateTime.UtcNow,list);
            return list;
        }
        finally { releaseSlots.Release(); }
    }
    private async void DownloadCenter(bool refresh = false)
    {
        if (devInstalls == null || working) return;
        if (refresh) releaseCache.Clear();
        var local = devInstalls; var selected = DevSelection;
        Grid LineUp(params UIElement[] fields) => Cols("1.45* 1.05* 1.1* 103 90",fields).MarginOf(13,0,10);
        var heading = LineUp(Txt("开发工具",12,Hint),Txt("终端版本",12,Hint),Txt("在线版本",12,Hint),Txt("状态",12,Hint),Txt("操作",12,Hint).MarginOf(10));
        heading.Height = 36;
        var rows = V();
        var cells = new Dictionary<DevKind,ContentControl>();
        var summary = Txt("正在检查各工具的发布版本…",12.5,BodyInk);
        var body = V(Pair(summary,Btn("重新检查",()=>DownloadCenter(true),"refresh","link",30)).MarginOf(0,0,0,9));
        foreach (var kind in DevTools.Kinds)
        {
            if (cells.Count>0) rows.Put(Rule().MarginOf(13,0,13));
            var cell = new ContentControl { Height=53, HorizontalContentAlignment=HorizontalAlignment.Stretch, VerticalContentAlignment=VerticalAlignment.Stretch };
            rows.Put(cell); cells[kind] = cell;
        }
        var viewer = Scroll(rows);
        viewer.MaxHeight = Math.Clamp(ActualHeight - 310, 205, 520);
        viewer.ScrollChanged += (_,_)=>heading.MarginOf(13,0,10+Math.Max(0,viewer.ActualWidth-viewer.ViewportWidth));
        body.Put(Box(V(Box(heading,Pale,8,""),Rule(),viewer),White,9),
            Txt("安装后保留已有版本。可在「管理」中切换，Windows 默认版本保持不变。",12,Hint,false,true).MarginOf(1,12));
        Pop("下载与更新",body,[Btn("完成",Dismiss,"","primary")],765);
        var ct = NewToolLookup();
        int count=0, updates=0, failed=0;
        async Task Fill(DevKind kind)
        {
            var current = selected.FirstOrDefault(t=>t.Kind==kind);
            void Show(FrameworkElement version,FrameworkElement status,FrameworkElement action)
            {
                cells[kind].Content = LineUp(Cols("46 *",DevMark(kind),Txt(kind.Title,13.5,Ink,true)),
                    Mono(current?.Display ?? "—",13.5,current==null ? Muted : BodyInk).Tip(current?.FilePath ?? "本机未检测到此工具"),
                    version,status,action.Left().Centered());
            }
            Show(Txt("检查中…",12,Hint),new Border(),new Border());
            try
            {
                var choices = await GetReleases(kind.Key,ct);
                if (ct.IsCancellationRequested) return;
                var best = choices.FirstOrDefault(x=>ToolInstaller.PhpRuntimeIssue(x)==null) ?? choices[0];
                bool present = local.Any(t=>t.Kind==kind && ToolCatalog.Numeric(t.Version)==ToolCatalog.Numeric(best.Version));
                bool update = !present && current!=null && ToolCatalog.Numeric(current.Version).Major>0 &&
                    ToolCatalog.Numeric(best.Version)>ToolCatalog.Numeric(current.Version);
                if (update) updates++;
                string status = present ? "已安装" : current==null ? "未安装" : update ? "可更新" : "可选版本";
                var badge = Badge(status,update);
                var btn = Btn(current==null ? "安装" : update ? "更新" : "选版本",()=>ToolPicker(kind),"",update ? "soft" : "link",30);
                btn.Width = 72;
                Show(Mono(best.Version,14,update ? Green : Ink,true).Tip(best.Flavor+"  ·  "+choices.Count+" 个可选版本"),badge,btn);
            }
            catch (Exception ex)
            {
                if (ct.IsCancellationRequested) return;
                failed++;
                Show(Txt("—",13,Muted),Badge("检查失败",false,true).Tip(App.ErrorMessage(ex)),
                    Btn("重试",()=>ToolPicker(kind,true),"refresh","link",30));
            }
            summary.Text = $"已检查 {++count} / {cells.Count} 种工具   ·   {updates} 种可更新" + (failed==0 ? "" : $"   ·   {failed} 种检查失败");
        }
        await Task.WhenAll(DevTools.Kinds.Select(Fill));
    }

    private void RuntimeHelp() => Runner.Open("https://learn.microsoft.com/zh-cn/cpp/windows/latest-supported-vc-redist#latest-supported-redistributable-version");
    private async void ToolPicker(DevKind kind, bool refresh = false, ToolRelease? resume = null)
    {
        if (devInstalls == null || working) return;
        var local = devInstalls;
        var selected = DevSelection;
        var current = selected.FirstOrDefault(i=>i.Kind==kind);
        var status = current==null ? "本机未安装" : "终端当前使用 " + current.Display;
        var back = Btn("返回列表",()=>DownloadCenter());
        if (refresh) releaseCache.Remove(kind.Key);
        string title = kind.Title+" 下载与安装";
        Pop(title,V(Loading("正在读取可用版本…")),[back],630);
        var ct = NewToolLookup();
        List<ToolRelease> choices;
        try { choices=await GetReleases(kind.Key,ct); }
        catch (Exception ex)
        {
            if (!ct.IsCancellationRequested) Pop(title,HintBar(App.ErrorMessage(ex),true),
                [Btn("返回列表",()=>DownloadCenter()),Btn("重试",()=>ToolPicker(kind,true),"refresh","primary")],585);
            return;
        }
        if (ct.IsCancellationRequested) return;
        int initial = choices.FindIndex(i=>i==resume);
        if (initial<0) initial=choices.FindIndex(i=>ToolInstaller.PhpRuntimeIssue(i)==null);
        var pick = new ComboBox { ItemsSource=choices.Select(i=>i.Description+(ToolInstaller.PhpRuntimeIssue(i)==null ? "" : "  ·  需更新运行库")).ToList(),
            SelectedIndex=Math.Max(0,initial),Height=38 };
        var details = V(); var checks = V();
        var intro = Pair(Cols("47 *",DevMark(kind),V(Txt(kind.Title,15,Ink,true),Txt(status,12,Hint).MarginOf(0,3)).Centered()),
            Btn("刷新版本",()=>ToolPicker(kind,true),"refresh","link",30));
        var body = V(intro,Field("选择版本",pick).MarginOf(0,18),details.MarginOf(0,15),checks.MarginOf(0,12));
        ToolRelease? dependency = null; DevInstall? existing = null;
        ToolRelease Item() => choices[pick.SelectedIndex];
        var download = Btn("仅下载",()=>RunToolInstall(Item(),false,null,null),"install");
        var install = Btn("下载并安装",()=>RunToolInstall(Item(),true,dependency,existing),"install","primary");
        Pop(title,body,[Btn("返回列表",()=>DownloadCenter()),download,install],635);
        void Row(string label, string text, string? tip=null)
        {
            var value=Txt(text,12.5,BodyInk,false,true).Tip(tip ?? text);
            details.Put(Cols("81 *",Txt(label,12,Hint),value).MarginOf(1,0,1,8));
        }
        async void Describe()
        {
            if (pick.SelectedIndex<0) return;
            var token=NewToolLookup();
            var item=Item(); dependency=null; existing=null;
            install.IsEnabled=false; details.Children.Clear(); checks.Children.Clear();
            Row("发布来源",new Uri(item.Url).Host+"   ·   "+item.ChecksumName+" 校验",item.Url+"\n"+item.Digest);
            Row("下载文件",ToolInstaller.Package(store.Root,item));
            Row("安装目录",ToolInstaller.Folder(store.Root,item));
            string? issue=ToolInstaller.PhpRuntimeIssue(item);
            if (issue!=null)
            {
                checks.Put(HintBar(issue,true),Btn("查看微软运行库下载页",RuntimeHelp,"open","link",30).Left().MarginOf(0,4));
                return;
            }
            var known = ToolInstaller.ReadEntry(ToolInstaller.Folder(store.Root,item),item);
            string note=known!=null ? "此版本已由 EP1Kit 安装，将复用原目录。" : "新版本会独立安装，原有工具和 Windows 环境变量保持不变。";
            if (ToolInstaller.Dependency(item) is string key)
            {
                var needs=DevTools.Kinds.First(k=>k.Key==key);
                bool Satisfies(DevInstall i) => i.Kind==needs && ToolInstaller.Compatible(i.Version,item.Requirement);
                existing=selected.FirstOrDefault(Satisfies) ?? local.FirstOrDefault(Satisfies);
                if (existing!=null)
                    note=$"可配合本机的 {needs.Title} {existing.Display} 使用。安装后可选择是否一起用于新终端。";
                else
                {
                    checks.Put(HintBar($"需要 {needs.Title} {item.Requirement}，正在查找可用版本…"));
                    try
                    {
                        var versions=await GetReleases(key,token);
                        if (token.IsCancellationRequested) return;
                        dependency=versions.FirstOrDefault(i=>ToolInstaller.Compatible(i.Version,item.Requirement) && ToolInstaller.PhpRuntimeIssue(i)==null)
                            ?? throw new IOException("未找到符合要求的 "+needs.Title+" 版本，请先安装合适的依赖。");
                        note=$"需要 {needs.Title} {item.Requirement}。选择「下载并安装」将先安装 {dependency.Title}，选择「仅下载」只保存 {kind.Title}。";
                        Row("配套工具",dependency.Title+"  ·  "+new Uri(dependency.Url).Host,ToolInstaller.Folder(store.Root,dependency));
                    }
                    catch (Exception ex)
                    {
                        if (token.IsCancellationRequested) return;
                        checks.Children.Clear();
                        checks.Put(HintBar(App.ErrorMessage(ex),true),Btn("重试",()=>{ releaseCache.Remove(key); Describe(); },"refresh","link",30).Left());
                        return;
                    }
                }
            }
            checks.Children.Clear(); checks.Put(HintBar(note));
            install.IsEnabled=true;
        }
        pick.SelectionChanged+=(_,_)=>Describe();
        Describe();
    }
    private async void RunToolInstall(ToolRelease item, bool install, ToolRelease? dependency, DevInstall? existing)
    {
        if (working || page!="dev") return;
        using var cancel = new CancellationTokenSource();
        var root=store.Root;
        string path="", companion=existing?.FilePath ?? "";
        var task=(install ? "安装 " : "下载 ")+item.Title;
        bool changed=false;
        await Perform(task,async report=>
        {
            try
            {
                await Task.Run(async ()=>
                {
                    if (dependency!=null)
                    {
                        companion=await ToolInstaller.Install(root,dependency,report,cancel.Token);
                        changed=true;
                    }
                    path=install ? await ToolInstaller.Install(root,item,report,cancel.Token) : await ToolInstaller.Download(root,item,report,cancel.Token);
                    changed=install;
                });
            }
            finally
            {
                if (changed)
                {
                    report("正在刷新已安装的版本…");
                    devFilter=0; devSearch?.Clear();
                    await ScanDev(false);
                }
            }
        },after:()=>
        {
            var buttons=new List<Button> { Btn("关闭",Dismiss), Btn("打开目录",()=>OpenPath(install ? ToolInstaller.Folder(root,item) : Path.GetDirectoryName(path)!),"folder") };
            var found=devInstalls?.FirstOrDefault(t=>DevTools.Paths.Equals(t.FilePath,path));
            var paired=devInstalls?.FirstOrDefault(t=>DevTools.Paths.Equals(t.FilePath,companion));
            string message=install ? "已保留原有版本，未修改 Windows 默认设置。" : "已通过 "+item.ChecksumName+" 校验，安装包已保存。";
            if (install && found!=null && (companion=="" || paired!=null))
            {
                if (paired!=null) message+=$" 选择「用于终端」会同时选用 {paired.Kind.Title} {paired.Display}。";
                buttons.Add(Btn("用于终端",()=>
                {
                    var choices=new Dictionary<string,string>(Opt.DevChoices);
                    try
                    {
                        if (paired!=null && found.Requirement=="" && !DevSelection.Contains(paired))
                            DevTools.Choose(paired,devInstalls!,choices);
                        DevTools.Choose(found,devInstalls!,choices,paired);
                    }
                    catch (InvalidOperationException e) { Toast(e.Message,true); return; }
                    var resolved=DevTools.Resolve(devInstalls!,choices);
                    if (!resolved.Contains(found) || paired!=null && !resolved.Contains(paired)) { Toast("请重新选择配套的版本。",true); return; }
                    SaveDevSettings(choices,Opt.DevFolders); Dismiss(); DrawDev();
                    Toast("新开的 EP1Kit 终端将使用 "+item.Title);
                },"terminal","primary"));
            }
            else if (install) message+=" 未能自动识别新版本，请重新扫描。";
            else buttons.Add(Btn("继续安装",()=>ToolPicker(item.Kind,false,item),"install","primary"));
            Pop(install ? "安装完成" : "下载完成",V(Cols("46 *",DevMark(item.Kind),Txt(item.Title,15,Ink,true)),
                Txt(path,12.5,BodyInk,false,true).MarginOf(0,13),HintBar(message).MarginOf(0,15)),buttons,570);
        },onError:ex=>
        {
            if (ex is OperationCanceledException && !changed) { Toast("已取消下载"); return; }
            string reason=ex is OperationCanceledException ? "已取消下载。" : App.ErrorMessage(ex);
            if (changed && dependency!=null) reason+="\n"+dependency.Title+" 已独立安装并保留。";
            Pop(task+"未完成",HintBar(reason,true),[Btn("关闭",Dismiss),Btn("重新选择版本",()=>ToolPicker(item.Kind,true),"refresh","primary")],550);
        },download:cancel);
    }
}
