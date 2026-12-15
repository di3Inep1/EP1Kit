namespace EP1Kit;

public partial class MainWindow
{
    private string DefaultDirectory => Opt.ShellFolder.Length==0 ? store.Root : Opt.ShellFolder;
    private static string LocalShellName(string key) => key switch
    { "cmd"=>"CMD","powershell"=>"PowerShell","pwsh"=>"PowerShell 7",_=>key };
    private static string[] AvailableShells() => Storage.ShellKinds.Where(k=>File.Exists(DevTools.ShellBinary(k))).ToArray();
    private static string ToolSummary(TerminalTab t)
    {
        var versions=t.Row==null
            ? t.Tools.Select(x=>(x.Kind,x.Display))
            : (t.ContainerEnv?.Tools ?? []).Select(x=>(x.Kind,x.Display));
        var items=versions.ToList();
        if(t.Row==null)
        {
            items=items.OrderByDescending(x=>x.Kind.Key==t.PrimaryTool)
                .ThenByDescending(x=>x.Kind.Key=="node").ThenByDescending(x=>x.Kind.Key=="npm").ToList();
        }
        string result=string.Join("   ·   ",items.Select(x=>x.Kind.Title+" "+x.Display));
        return result.Length>0 ? result : t.Row==null ? "Windows 默认环境" : "容器默认环境";
    }
    private void SetTabTitle(TerminalTab tab)
    {
        if(tab.Renamed) return;
        var basis=tab.Source;
        var tool=tab.Tools.FirstOrDefault(x=>x.Kind.Key==tab.PrimaryTool);
        if(tool?.Version is {Length:>0} version)
        {
            string toolName=tool.Kind.Key switch { "node"=>"Node","jdk"=>"JDK",_=>tool.Kind.Title };
            string shortVersion=tool.Kind.Key is "node" or "jdk" or "npm" ? version.Split('.')[0] : string.Join('.',version.Split('.').Take(2));
            basis+="  ·  "+toolName+" "+shortVersion;
        }
        string name=basis;
        for(int n=2;terminalTabs.Any(x=>x!=tab && x.Title==name);n++) name=basis+"  ("+n+")";
        tab.Title=name;
    }
    private void OpenTab(TerminalTab tab)
    {
        if(working || closed) return;
        Dismiss();
        if(!OnTerminalPage) Navigate("terminal");
        if(!OnTerminalPage) return;
        SetTabTitle(tab);
        terminalTabs.Add(tab); activeTerminal=tab;
        _=ConnectTerminal(tab);
    }
    private void OpenLocal(string shell,string folder,DevInstall[] tools,string primary="node") =>
        OpenTab(new TerminalTab(null,shell,""){Directory=folder,Tools=[..tools],PrimaryTool=primary});
    private Task<List<DevInstall>> ScanTerminalTools()
    {
        var folders=Opt.DevFolders.ToArray();
        string[] roots=[store.Root,..Opt.ToolRoots];
        return Task.Run(()=>DevTools.Scan(folders,roots));
    }
    private async void QuickLocal(string shell)
    {
        Pop("打开 "+LocalShellName(shell),Loading("正在读取本机开发环境…"),[Btn("取消",Dismiss)],420);
        var owner=Dialog.Child;
        try
        {
            var all=await ScanTerminalTools();
            if(!closed && Dialog.Child==owner)
                OpenLocal(shell,DefaultDirectory,DevTools.Resolve(all,Opt.DevChoices).ToArray());
        }
        catch(Exception e) { if(!closed && Dialog.Child==owner) ReportError("读取开发环境失败",App.ErrorMessage(e)); }
    }
    private void Duplicate(TerminalTab t)
    {
        if(!terminalTabs.Contains(t)) return;
        OpenTab(new TerminalTab(t.Row,t.Shell,"")
        { Directory=t.Directory,Tools=[..t.Tools],PrimaryTool=t.PrimaryTool,ContainerEnv=t.ContainerEnv,ExtraBins=t.ExtraBins });
    }
    private void Rename(TerminalTab t)
    {
        var value=Input(t.Title,40);
        void Save()
        {
            var name=value.Text.Trim();
            if(name.Any(char.IsControl) || terminalTabs.Any(x=>x!=t && x.Title==name))
            {Toast("请使用不同的标签名，并移除控制字符。",true); return;}
            t.Renamed=name.Length>0; t.Title=name; SetTabTitle(t);
            Dismiss(); RedrawTerminalDeck(); FocusTerminal();
        }
        value.KeyDown+=(_,e)=>{if(e.Key==Key.Enter) { e.Handled=true; Save(); }};
        Pop("重命名标签",Field("标签名 · 清空后恢复自动命名",value),[Btn("取消",Dismiss),Btn("保存",Save,"","primary")],440);
        value.Focus();value.SelectAll();
    }
    private void TabMenu(TerminalTab t)
    {
        var menu=new ContextMenu();
        void Add(string name,Action action)
        {
            var item=new MenuItem{Header=name};
            item.Click+=(_,_)=>{if(terminalTabs.Contains(t) && TerminalInputAllowed) action();};
            menu.Items.Add(item);
        }
        Add("环境版本",()=>{ActivateTerminal(t);EditEnvironment(t);});
        Add("复制标签设置",()=>Duplicate(t));
        Add("重命名",()=>Rename(t));
        menu.Items.Add(new Separator());
        Add("重新连接",()=>ReconnectTerminal(t));
        Add("关闭标签",()=>CloseTerminal(t));
        menu.IsOpen=true;
    }
    private void EditEnvironment(TerminalTab t)
    {
        if(t.Row==null) LocalEditor(t);
        else ContainerEditor(t);
    }
    private void DrawEnvironmentStrip(TerminalTab t)
    {
        string details=ToolSummary(t);
        var version=Txt(details,12,"#C9DEEE").Tip(details+"\n点击选择本标签的环境版本");
        version.Cursor=Cursors.Hand;
        version.MouseLeftButtonUp+=(_,_)=>EditEnvironment(t);
        string location=t.Row?.Image??t.Directory;
        if(location.Length>29) location=t.Row==null ? "…\\"+Path.GetFileName(Path.TrimEndingDirectorySeparator(location)) : "…"+location[^27..];
        var path=Txt(location,12,ConsoleMuted);
        path.MaxWidth=213;
        path.Tip(t.Row==null ? "起始目录  "+t.Directory : "容器镜像  "+t.Row.Image);
        var badge=Box(Txt(t.Row==null?"本机":"Docker",11.5,ConsoleGreen,true),"#1B4147",5,"");
        badge.Padding=new Thickness(8,2,8,2);badge.VerticalAlignment=VerticalAlignment.Center;
        var copy=DarkButton("copy","使用相同的启动设置新建标签，不会重放命令",()=>Duplicate(t),"复制标签");
        var info=H(Glyph(t.Row==null?"folder":"layers",14,ConsoleMuted),path.MarginOf(6),copy.MarginOf(14));
        environmentStrip!.Child=Cols("a * a",badge,version.MarginOf(11,0,16),info).MarginOf(15,0,10);
    }
    private FrameworkElement TerminalWelcome()
    {
        var group=H();
        void Card(string name,string detail,string icon,Action action)
        {
            var button=Btn("",action,"","normal",104);
            button.Width=149;
            var content=V(Glyph(icon,22,Green),Txt(name,13.5,Ink,true).MarginOf(0,8),Txt(detail,11.5,Hint).MarginOf(0,4));
            foreach(FrameworkElement e in content.Children) e.HorizontalAlignment=HorizontalAlignment.Center;
            button.Content=content;button.Tip("打开 "+name);
            group.Put(button.MarginOf(5,0,5));
        }
        foreach(string key in AvailableShells())
            Card(LocalShellName(key),key=="cmd"?"命令提示符":key=="pwsh"?"PowerShell Core":"Windows 自带","terminal",()=>QuickLocal(key));
        Card("Docker","选择运行中的容器","box",ChooseTerminal);
        var center=V(Txt("选择一个终端",20,Ink,true),Txt("每个标签独立使用一套开发环境，切换页面或收起到托盘后保持运行。",13,Hint).MarginOf(0,10,0,26),
            group,Btn("自选版本和起始目录",()=>LocalEditor(null),"swap","soft").MarginOf(0,24)).Centered();
        foreach(FrameworkElement e in center.Children) e.HorizontalAlignment=HorizontalAlignment.Center;
        return Box(center,White,12);
    }
    private void ApplyToTab(TerminalTab t,Action change)
    {
        void Restart()
        {
            if(!terminalTabs.Contains(t)) {Dismiss();return;}
            Dismiss(); change(); SetTabTitle(t); _=ConnectTerminal(t);
        }
        if(!t.Live) Restart();
        else Ask("重启当前标签",$"将结束「{t.Title}」的当前会话并使用新环境启动。运行中的任务可能中断，其他标签保持不变。","确认重启",Restart);
    }
    private static Grid VersionRow(DevKind kind,ComboBox versions,string path)
    {
        var dir=Txt(path,11.5,Hint).Tip(path);
        versions.Height=34;versions.Tag="env-"+kind.Key;
        return Cols("46 105 192 *",DevMark(kind),Txt(kind.Title,13,Ink,true),versions,dir.MarginOf(13,0,4)).MarginOf(4,6,0,6);
    }
    private static ComboBoxItem VersionOption(string label,string path,object? tag) =>
        new ComboBoxItem { Content=label,ToolTip=path,Tag=tag };
    private async void LocalEditor(TerminalTab? t)
    {
        string[] shells=AvailableShells();
        string selected=t?.Shell??Opt.ShellKind;
        if(!shells.Contains(selected)) selected=shells.FirstOrDefault()??"cmd";
        var shellPicker=Selector(shells,shells.Select(LocalShellName).ToArray(),selected,s=>selected=s,157);
        var directory=Input(t?.Directory??DefaultDirectory,1024);directory.Tag="start-directory";
        directory.Loaded+=(_,_)=>directory.ScrollToEnd();
        void Browse()
        {
            var pick=new Microsoft.Win32.OpenFolderDialog {Title="选择终端起始目录",InitialDirectory=Directory.Exists(directory.Text)?directory.Text:store.Root};
            if(pick.ShowDialog(this)==true) directory.Text=pick.FolderName;
        }
        var grid=Cols("170 * 43",Field("本机终端",shellPicker),Field("起始目录",directory),Btn("",Browse,"folder").MarginOf(7,23));
        var rows=V(Loading("正在扫描已安装的版本…"));
        var viewer=Scroll(rows); viewer.Height=Math.Clamp(ActualHeight-425,145,354);
        var hint=Txt("当前标签的选择不会写入 Windows 或「开发环境」的默认设置。",12,Hint,false,true);
        List<DevInstall> all=[];
        Dictionary<string,string> choices=[];
        var primary=t?.PrimaryTool??"node";
        var system=Check("仅使用系统环境",t!=null && t.Tools.Length==0);
        system.Tag="system-env";
        void Draw()
        {
            rows.Children.Clear();
            if(system.IsChecked==true || all.Count==0)
            {rows.Put(Txt("使用 Windows 进程环境，不指定开发工具的版本。",13,Hint).MarginOf(12,18)); return;}
            var resolved=DevTools.Resolve(all,choices);
            foreach(var current in resolved.OrderByDescending(x=>all.Count(y=>y.Kind==x.Kind)>1))
            {
                var matches=all.Where(x=>x.Kind==current.Kind).ToArray();
                var combo=new ComboBox();
                foreach(var item in matches)
                {
                    var same=matches.Where(x=>x.Display==item.Display).ToList();
                    string label=item.Display+(same.Count>1?"  ·  "+(same.IndexOf(item)+1):"");
                    combo.Items.Add(VersionOption(label,item.FilePath,item));
                }
                combo.SelectedIndex=Array.IndexOf(matches,current);
                combo.SelectionChanged+=(_,_)=>{
                    if(combo.SelectedItem is not ComboBoxItem {Tag:DevInstall tool}) return;
                    var next=new Dictionary<string,string>(choices);
                    try
                    {
                        DevTools.Choose(tool,all,next);choices=next;primary=tool.Kind.Key;
                        hint.Text=tool.Kind.Title+" 已选 "+tool.Display+(tool.Kind.Key is "node" or "npm"?"，已同步匹配 Node.js 与 npm。":"。");
                        hint.Foreground=B(Green);
                    }
                    catch(Exception ex){hint.Text=App.ErrorMessage(ex);hint.Foreground=B(Danger);}
                    Draw();
                };
                if(rows.Children.Count>0)rows.Put(Rule());
                rows.Put(VersionRow(current.Kind,combo,current.Bin));
            }
        }
        void Apply(bool newTab)
        {
            var tools=system.IsChecked==true?Array.Empty<DevInstall>():DevTools.Resolve(all,choices).ToArray();
            var folder=directory.Text.Trim().Trim('"');
            try
            {
                // Validate before asking to interrupt a working session.
                var start=DevTools.Terminal(folder,tools,selected,store.Root);
                folder=start.WorkingDirectory;
            }
            catch(Exception ex){hint.Text=App.ErrorMessage(ex);hint.Foreground=B(Danger);return;}
            if(t==null || newTab) OpenLocal(selected,folder,tools,primary);
            else ApplyToTab(t,()=>{t.Directory=folder;t.Tools=tools;t.Shell=selected;t.PrimaryTool=primary;});
        }
        var open=Btn("新建标签",()=>Apply(true),"plus",t==null?"primary":"normal");
        var apply=Btn("应用并重启",()=>Apply(false),"refresh","primary");
        var reset=Btn("恢复开发环境选择",()=>{choices=new(Opt.DevChoices);primary="node";system.IsChecked=false; Draw();hint.Text="已载入「开发环境」的版本选择。";hint.Foreground=B(Green);},"","link",30);
        system.Click+=(_,_)=>Draw();
        open.IsEnabled=apply.IsEnabled=reset.IsEnabled=system.IsEnabled=false;
        var title=t==null?"新建本机终端":"环境版本  ·  "+t.Title;
        Pop(title,V(grid,Pair(system,reset).MarginOf(1,13,0,7),Box(viewer,White,8,Line,7),hint.MarginOf(0,12)),
            t==null?[Btn("取消",Dismiss),open]:[Btn("取消",Dismiss),open,apply],700);
        var owner=Dialog.Child;
        try
        {
            all=await ScanTerminalTools();
            if(closed || owner!=Dialog.Child) return;
            choices=t==null ? new(Opt.DevChoices) : t.Tools.ToDictionary(i=>i.Kind.Key,i=>i.FilePath);
            if(t!=null && t.Tools.Any(old=>!all.Any(x=>DevTools.Paths.Equals(x.FilePath,old.FilePath))))
            {hint.Text="部分安装已不可用，请核对新的版本选择。";hint.Foreground=B(Danger);}
            Draw();
            open.IsEnabled=apply.IsEnabled=system.IsEnabled=reset.IsEnabled=true;
        }
        catch(Exception ex)
        {
            if(closed || owner!=Dialog.Child)return;
            system.IsChecked=true; Draw(); open.IsEnabled=apply.IsEnabled=true;
            hint.Text=App.ErrorMessage(ex);hint.Foreground=B(Danger);
        }
    }
}
