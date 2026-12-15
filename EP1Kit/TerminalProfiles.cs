namespace EP1Kit;

public partial class MainWindow
{
    private string DefaultDirectory => Opt.ShellFolder.Length==0 ? store.Root : Opt.ShellFolder;
    private static string LocalShellName(string key) => key switch
    { "cmd"=>"CMD","powershell"=>"PowerShell","pwsh"=>"PowerShell 7",_=>key };
    private static string[] AvailableShells() => Storage.ShellKinds.Where(k=>File.Exists(DevTools.ShellBinary(k))).ToArray();
    private static List<(DevKind Kind,string Display)> TabVersions(TerminalTab t)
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
        return items;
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
    private void EditEnvironment(TerminalTab t,string? tool=null)
    {
        if(t.Row==null) LocalEditor(t,tool);
        else ContainerEditor(t,tool);
    }
    // Lay out complete labels within the space left by the directory and tab command.
    private FrameworkElement VersionStrip(TerminalTab t)
    {
        var items=TabVersions(t);
        var holder=H();
        var host=new Grid{ClipToBounds=true}.Put(holder);
        if(items.Count==0)
        {
            var defaults=Btn("",()=>EditEnvironment(t),"","flat",24);
            defaults.Width=double.NaN;defaults.Padding=new Thickness(6,0,6,0);
            defaults.Content=Txt(t.Row==null?"Windows 默认环境":"容器默认环境",11.5,ConsoleMuted);
            holder.Put(defaults.Tip("打开环境版本"));
            return host;
        }
        var buttons=new List<Button>();
        foreach(var item in items.Take(3))
        {
            var kind=item.Kind;
            string label=kind.Key=="jdk"?"JDK":kind.Title;
            var button=Btn("",()=>EditEnvironment(t,kind.Key),"","flat",24);
            button.Tag="env-badge";
            button.Width=double.NaN;button.BorderThickness=new Thickness(0);
            button.Padding=new Thickness(7,0,7,0);
            button.Content=H(Txt(label,11.5,"#B4C7D6"),Mono(item.Display,12,"#E2EDF5").MarginOf(6));
            buttons.Add(button.Tip(kind.Title+" "+item.Display+"\n点击选择版本"));
            holder.Put(button);
        }
        var more=Btn("",()=>EditEnvironment(t),"","flat",21);
        more.Tag="env-more";more.Width=36;more.MarginOf(5);
        more.Background=B("#274058");more.BorderThickness=new Thickness(0);
        var number=Txt("",11.5,"#D3E6F6",true);more.Content=number;
        holder.Put(more);
        void Fit()
        {
            int limit=TerminalDeck.ActualWidth<860?2:3;
            double free=host.ActualWidth-3;
            int shown=0;
            foreach(var button in buttons)
            {
                button.Visibility=Visibility.Visible;
                button.Measure(new Size(double.PositiveInfinity,24));
                double width=button.DesiredSize.Width;
                if(shown>=limit || width+(shown+1<items.Count?42:0)>free)break;
                shown++;free-=width;
            }
            for(int i=0;i<buttons.Count;i++)buttons[i].Visibility=i<shown?Visibility.Visible:Visibility.Collapsed;
            more.Visibility=shown<items.Count?Visibility.Visible:Visibility.Collapsed;
            number.Text="+"+(items.Count-shown);
            more.Tip(string.Join("\n",items.Skip(shown).Select(i=>i.Kind.Title+"  "+i.Display))+"\n点击查看全部版本");
        }
        host.SizeChanged+=(_,_)=>Fit();
        host.Loaded+=(_,_)=>Fit();
        return host;
    }
    private void DrawEnvironmentStrip(TerminalTab t)
    {
        var version=VersionStrip(t);
        string location=t.Row?.Image??t.Directory;
        if(location.Length>29) location=t.Row==null ? "…\\"+Path.GetFileName(Path.TrimEndingDirectorySeparator(location)) : "…"+location[^27..];
        var path=Txt(location,11.5,ConsoleMuted);
        path.MaxWidth=190;
        path.Tip(t.Row==null ? "起始目录  "+t.Directory : "容器镜像  "+t.Row.Image);
        var badge=Box(Txt(t.Row==null?"本机":"Docker",11,ConsoleGreen,true),"#1B4147",3,"");
        badge.Padding=new Thickness(6,1,6,1);badge.VerticalAlignment=VerticalAlignment.Center;
        if(t.ProjectId is string id && t.ProjectName is string projectName)
        {
            var link=DarkButton("folder","返回项目  "+projectName,()=>{
                selectedProject=id;projectFilter="";Navigate("projects");
            });
            link.Tag="project-back";link.Height=22;link.Width=double.NaN;
            var name=Txt(projectName,11.5,ConsoleGreen,true);
            name.MaxWidth=112;
            link.Content=H(Glyph("folder",13,ConsoleGreen),name.MarginOf(5));
            badge.Child=link;
        }
        var copy=DarkButton("copy","使用相同的启动设置新建标签，不会重放命令",()=>Duplicate(t),"复制标签");
        var info=H(Glyph(t.Row==null?"folder":"layers",14,ConsoleMuted),path.MarginOf(6),copy.MarginOf(14));
        environmentStrip!.Child=Cols("a * a",badge,version.MarginOf(4,0,10),info).MarginOf(12,0,7);
    }
    private FrameworkElement TerminalWelcome()
    {
        var group=V(Pair(Txt("启动终端",16,Ink,true),Mono("Ctrl+Shift+T",12,Hint)).MarginOf(8,0,10,11),Rule());
        group.Width=422;
        group.VerticalAlignment=VerticalAlignment.Center;
        group.HorizontalAlignment=HorizontalAlignment.Center;
        void Launcher(string name,string detail,FrameworkElement icon,Action action)
        {
            var button=Btn("",action,"","flat",46);
            button.Width=double.NaN;
            button.HorizontalContentAlignment=HorizontalAlignment.Stretch;
            button.Padding=new Thickness(9,0,8,0);
            button.Content=Cols("38 128 * 18",icon.Left(),Txt(name,13,Ink,true),Txt(detail,12,Hint),Glyph("right",14,Hint));
            group.Put(button.Tip("打开 "+name),Rule());
        }
        foreach(string key in AvailableShells())
        {
            FrameworkElement icon=key switch {
                "cmd"=>Box(Glyph("terminal",16,White),ConsoleRail,3,"",4).Centered(),
                "pwsh"=>Box(Mono(">_",13,White,true),"#253D56",4,"",5).Centered(),
                _=>ProductIcon("powershell",24)
            };
            Launcher(LocalShellName(key),key=="cmd"?"命令提示符":key=="pwsh"?"PowerShell Core":"Windows 自带",icon,()=>QuickLocal(key));
        }
        Launcher("Docker","选择运行中的容器",ProductIcon("docker",24),ChooseTerminal);
        var configure=Btn("自选版本和起始目录",()=>LocalEditor(null),"swap","link").Left();
        group.Put(configure.MarginOf(1,8),Txt("每个标签可单独选择环境。切换页面或收起到托盘后，会话继续运行。",11.5,Hint,false,true).MarginOf(8,4));
        return group;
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
    private static Grid VersionRow(DevKind kind,ComboBox versions,string path,string? highlight)
    {
        string display=path;
        if(path.Length>39)
        {
            int slash=path.IndexOfAny(['/','\\'],path.Length-32);
            if(slash>3)display=path[..(path.StartsWith('/')?1:3)]+"…"+path[slash..];
        }
        var dir=Txt(display,11.5,Hint).Tip(path);
        versions.Height=versions.MinHeight=28;versions.FontSize=12;versions.Tag="env-"+kind.Key;
        var row=Cols("34 87 151 *",DevMark(kind,23),Txt(kind.Title,12,Ink,true),versions,dir.MarginOf(12,0,4)).MarginOf(4,3,0,3);
        if(kind.Key==highlight)
        {
            row.Background=B("#EFF8F6");
            row.Loaded+=(_,_)=>row.BringIntoView();
        }
        return row;
    }
    private static ComboBoxItem VersionOption(string label,string path,object? tag) =>
        new ComboBoxItem { Content=label,ToolTip=path,Tag=tag };
    private async void LocalEditor(TerminalTab? t,string? highlight=null)
    {
        string[] shells=AvailableShells();
        string selected=t?.Shell??Opt.ShellKind;
        if(!shells.Contains(selected)) selected=shells.FirstOrDefault()??"cmd";
        var shellPicker=Selector(shells,shells.Select(LocalShellName).ToArray(),selected,s=>selected=s,137);
        shellPicker.Height=30;shellPicker.FontSize=12;shellPicker.Left();
        var directory=Input(t?.Directory??DefaultDirectory,1024);directory.Tag="start-directory";
        directory.Height=30;directory.FontSize=12;
        directory.Loaded+=(_,_)=>{directory.CaretIndex=directory.Text.Length;directory.ScrollToHorizontalOffset(double.MaxValue);};
        directory.ToolTipOpening+=(_,_)=>directory.ToolTip=directory.Text;
        directory.ToolTip=directory.Text;
        void Browse()
        {
            var pick=new Microsoft.Win32.OpenFolderDialog {Title="选择终端起始目录",InitialDirectory=Directory.Exists(directory.Text)?directory.Text:store.Root};
            if(pick.ShowDialog(this)==true) directory.Text=pick.FolderName;
        }
        var grid=Cols("147 * 36",Field("本机终端",shellPicker),Field("起始目录",directory),Btn("",Browse,"folder").MarginOf(6,23).Tip("选择起始目录"));
        var rows=V(Loading("正在扫描已安装的版本…"));
        var viewer=Scroll(rows); viewer.MaxHeight=Math.Clamp(ActualHeight-365,130,314);
        var hint=Txt("仅作用于当前标签，不更改 Windows 和开发环境的默认版本。",11.5,Hint,false,true);
        List<DevInstall> all=[];
        Dictionary<string,string> choices=[];
        var primary=t?.PrimaryTool??"node";
        var system=Check("仅使用系统环境",t!=null && t.Tools.Length==0);
        system.Tag="system-env";
        system.FontSize=12;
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
                rows.Put(VersionRow(current.Kind,combo,current.Bin,highlight));
            }
            highlight=null;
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
        Pop(title,V(grid,Pair(system,reset).MarginOf(1,6,0,4),Box(viewer,White,4,Line,4),hint.MarginOf(0,8)),
            t==null?[Btn("取消",Dismiss),open]:[Btn("取消",Dismiss),open,apply],636,dense:true);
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
