namespace EP1Kit;

public partial class MainWindow
{
    private sealed record ProjectPlan(List<ProjectPlanItem> Checks, DevInstall[] Selected, List<DevKind> Downloads)
    {
        public bool Blocked => Checks.Any(c=>c.Blocked);
    }

    private async Task<ProjectPlan> PlanProject(ProjectProfile project)
    {
        project.Validate();
        List<ProjectPlanItem> checks=[];
        List<DevKind> missing=[];
        bool exists=Directory.Exists(project.Directory);
        checks.Add(new("项目目录",exists?project.Directory:"找不到 "+project.Directory,!exists));
        var lookup=ScanTerminalTools();
        var servicesCheck=projectServices.Inspect(project);
        var inventory=await lookup;
        var choices=new Dictionary<string,string>(Opt.DevChoices);
        var pinned=new List<DevInstall>();
        void Need(DevKind kind,string text)
        {
            checks.Add(new(kind.Title,text,true));
            if(!missing.Contains(kind))missing.Add(kind);
        }
        foreach(var binding in project.Tools)
        {
            var kind=DevTools.Kinds.Single(k=>k.Key==binding.Key);
            var match=inventory.FirstOrDefault(i=>i.Kind==kind && DevTools.Paths.Equals(i.FilePath,binding.FilePath));
            if(match==null || match.Version!=binding.Version)
            {
                string reason=match==null?"未检测到已绑定的安装":"当前版本为 "+match.Display;
                Need(kind,$"{reason}，请安装或重新绑定 {binding.Version}。\n{binding.FilePath}");
            }
            else pinned.Add(match);
        }
        foreach(var item in pinned.OrderBy(i=>i.Dependency!=null))
        {
            try { DevTools.Choose(item,inventory,choices); }
            catch(InvalidOperationException ex) when(item.Dependency!=null)
            {
                Need(DevTools.Kinds.Single(k=>k.Key==item.Dependency),ex.Message);
            }
        }
        var selected=DevTools.Resolve(inventory,choices);
        if(missing.Count==0)
        {
            foreach(var item in pinned)
            {
                if(!selected.Contains(item))
                    checks.Add(new(item.Kind.Title,"固定版本与关联工具不匹配，请编辑项目并重新选择。",true));
                if(item.Dependency is string key)
                {
                    var dep=selected.FirstOrDefault(i=>i.Kind.Key==key);
                    var kind=DevTools.Kinds.Single(k=>k.Key==key);
                    if(dep==null || !ToolInstaller.Compatible(dep.Version,item.Requirement))
                        Need(kind,item.Kind.Title+" 需要 "+kind.Title+" "+item.Requirement+"，请安装并绑定兼容版本。");
                }
            }
        }
        var explicitTools=selected.Where(t=>pinned.Contains(t) || pinned.Any(i=>i.Dependency==t.Kind.Key) ||
            t.Kind.Key=="npm" && pinned.Any(i=>i.Kind.Key=="node")).ToArray();
        if(explicitTools.Length>0 || project.Tools.Count==0)
            checks.Add(new("终端环境",explicitTools.Length==0?"跟随「开发环境」中的终端版本":
                string.Join("    ·    ",explicitTools.Select(i=>i.Kind.Title+" "+i.Display))));
        checks.AddRange(await servicesCheck);
        int index=0;
        foreach(var s in project.Shells)
        {
            string dir=project.ShellDirectory(s);
            bool available=File.Exists(DevTools.ShellBinary(s.Shell));
            string label=$"标签 {++index}   {LocalShellName(s.Shell)}";
            if(!available)checks.Add(new(label,"本机未安装此终端，请编辑项目选择可用的 Shell。",true));
            else if(!Directory.Exists(dir))checks.Add(new(label,"找不到起始目录 "+dir,true));
            else checks.Add(new(label,(s.Title.Length>0?s.Title+"   ·   ":"")+
                (Storage.Equal(dir,project.Directory)?"项目根目录":s.RelativePath)));
        }
        return new(checks,[..selected],missing);
    }
    private async void ReviewProject(ProjectProfile project)
    {
        if(working || page!="projects")return;
        var title="启动检查  ·  "+project.Name;
        Pop(title,Loading("正在检查工具、服务、端口和起始目录…"),[Btn("取消",Dismiss)],470);
        var owner=Dialog.Child;
        try
        {
            bool resume=projectServices.ActiveIds.Contains(project.Id);
            var plan=await PlanProject(project);
            if(closed || Dialog.Child!=owner || page!="projects")return;
            var issues=plan.Checks.Count(x=>x.Blocked);
            var summary=Txt(issues>0?$"有 {issues} 项需要处理，尚未更改服务。":
                resume?"依赖可用，将恢复终端布局。":$"检查通过。服务就绪后将打开 {project.Shells.Count} 个终端标签。",13,issues>0?Danger:Green,true);
            var rows=V();
            foreach(var c in plan.Checks.OrderByDescending(x=>x.Blocked))
            {
                var detail=Txt(c.Title=="项目目录" && !c.Blocked?ShortProjectPath(c.Detail,48):c.Detail,12,c.Blocked?Danger:BodyInk,false,true).Tip(c.Detail);
                var row=Cols("24 188 *",Glyph(c.Blocked?"info":"ok",15,c.Blocked?Danger:Green).Left(),
                    Txt(c.Title,12,Ink,true,true).MarginOf(0,0,9),detail);
                rows.Put(row.MarginOf(2,9,0,9),Rule());
            }
            foreach(var kind in plan.Downloads)
            {
                var install=Btn("下载 "+kind.Title+"…",()=>ProjectDownload(kind),"install","link",28);
                install.Tag="project-download-"+kind.Key;
                rows.Put(install.Left().MarginOf(20,5));
            }
            var scroll=Scroll(rows);scroll.MaxHeight=Math.Clamp(ActualHeight-265,180,454);
            var start=Btn(resume?"恢复标签":"确认启动",()=>LaunchProject(project,plan,resume),"start","primary");
            start.Tag="project-launch";start.IsEnabled=!plan.Blocked;
            var actions=new List<Button>{Btn("取消",Dismiss)};
            if(plan.Blocked && !resume)actions.Add(Btn("编辑项目",()=>OpenProjectEditor(project),"settings"));
            if(plan.Blocked)actions.Add(Btn("重新检查",()=>ReviewProject(project),"refresh"));
            actions.Add(start);
            Pop(title,V(summary,Rule().MarginOf(0,12),scroll,
                Txt("只打开交互式终端，不执行项目脚本，也不会更改 Windows 默认版本。",11.5,Hint,false,true).MarginOf(0,11)),
                actions,626,dense:true);
        }
        catch(Exception ex){if(!closed && owner==Dialog.Child)ReportError("启动检查未完成",App.ErrorMessage(ex));}
    }
    private async void ProjectDownload(DevKind kind)
    {
        Dismiss();
        Navigate("dev");
        if(page!="dev")return;
        int epoch=toolEpoch;
        while(!closed && epoch==toolEpoch && devRefresh?.IsEnabled==false)await Task.Delay(50);
        if(!closed && epoch==toolEpoch && !Modal && devInstalls!=null)ToolPicker(kind);
    }

    private void RemoveProjectTabs(IEnumerable<TerminalTab> source)
    {
        foreach(var t in source.ToArray())
        {
            if(!terminalTabs.Remove(t))continue;
            t.Disconnect();TerminalPost(t,"drop");
            if(t==activeTerminal)activeTerminal=terminalTabs.LastOrDefault();
        }
        if(terminalTabs.Count==0){ ReleaseTerminalWeb(); webFailure=null; }
        RedrawTerminalDeck();
    }
    private async Task OpenProjectTabs(ProjectProfile p, DevInstall[] tools, Action<string> report)
    {
        var previous=activeTerminal;
        var added=new List<TerminalTab>();
        try
        {
            // Prepare the viewport behind the progress dialog. The user cannot
            // switch tabs during acquisition, but WebView2 can lay out xterm.
            page="terminal";DrawPage();
            foreach(var shell in p.Shells)
            {
                var name=shell.Title.Length>0?shell.Title:p.Name+(p.Shells.Count>1?" · "+LocalShellName(shell.Shell):"");
                string title=name;
                for(int n=2;terminalTabs.Any(t=>t.Title==title);n++)title=name+" ("+n+")";
                report("正在打开 "+title+"…");
                var tab=new TerminalTab(null,shell.Shell,title)
                {
                    ProjectId=p.Id,ProjectName=p.Name,Directory=p.ShellDirectory(shell),Tools=[..tools],Renamed=true,
                    PrimaryTool=p.Tools.FirstOrDefault(t=>t.Key=="node")?.Key??p.Tools.FirstOrDefault()?.Key??"node"
                };
                terminalTabs.Add(tab);added.Add(tab);activeTerminal=tab;
                _=ConnectTerminal(tab);
                var timer=Stopwatch.StartNew();
                while(tab.State=="连接中" && timer.Elapsed<TimeSpan.FromSeconds(45))await Task.Delay(70);
                if(tab.State!="已连接" || tab.Connection==null)
                    throw new IOException(title+" 未连接。"+(tab.Error.Length==0?"请检查终端及 WebView2 运行时。":tab.Error));
            }
            if(added.Any(t=>!t.Live))throw new IOException("有终端提前退出，已取消本次启动。");
            RemoveProjectTabs(ProjectTabs(p).Except(added));
            ActivateTerminal(added[0]);
        }
        catch
        {
            RemoveProjectTabs(added);
            if(previous!=null && terminalTabs.Contains(previous))ActivateTerminal(previous);
            throw;
        }
    }
    private async void LaunchProject(ProjectProfile project,ProjectPlan preview,bool resume)
    {
        if(working || page!="projects")return;
        await Perform((resume?"恢复项目终端 ":"启动项目 ")+project.Name,async report=>
        {
            report("正在复核启动配置…");
            var saved=store.ReadProjects().SingleOrDefault(x=>x.Id==project.Id);
            if(saved==null || JsonSerializer.Serialize(saved)!=JsonSerializer.Serialize(project) ||
               resume!=projectServices.ActiveIds.Contains(project.Id) || ProjectTabs(project).Any(t=>t.Live))
                throw new InvalidOperationException("项目或运行状态已变化，请刷新后再试。");
            var plan=await PlanProject(project);
            if(plan.Blocked)throw new IOException(string.Join("\n",plan.Checks.Where(c=>c.Blocked).Select(c=>c.Title+" · "+c.Detail)));
            if(!plan.Checks.SequenceEqual(preview.Checks) || !plan.Selected.SequenceEqual(preview.Selected))
                throw new InvalidOperationException("工具或服务状态已变化，请重新检查后确认。");
            if(!resume)await projectServices.Start(project,report);
            else await projectServices.Resume(project,report);
            try { await OpenProjectTabs(project,plan.Selected,report); }
            catch(Exception trouble)
            {
                if(!resume)
                {
                    report("正在撤回本次启动的服务…");
                    try { await projectServices.Stop(project.Id,report); }
                    catch(Exception ex){throw new IOException(trouble.Message+"\n回退未完成，请重试停止项目。"+ex.Message);}
                }
                throw;
            }
        },after:()=>{RedrawTerminalDeck();FocusTerminal();},onError:ex=>{
            Navigate("projects");
            ReportError("项目未能打开",App.ErrorMessage(ex));
        });
    }
    private void StopProject(ProjectProfile p)
    {
        if(working || page!="projects")return;
        try
        {
            var stop=projectServices.WillStop(p.Id);
            int count=ProjectTabs(p).Count();
            var note=V(Txt(count>0?$"将关闭此项目的 {count} 个标签，终端中运行的任务可能中断。":"当前没有此项目的终端标签。",13,BodyInk,false,true),
                Txt(stop.Count>0?"预计停止  "+string.Join("、",stop):"无需停止服务。",13,Ink,true,true).MarginOf(0,12),
                Txt("保留项目启动前已运行、外部重启或仍在共享的实例。其他标签不会关闭。",12,Hint,false,true).MarginOf(0,9));
            async void Release()
            {
                await Perform("停止项目 "+p.Name,async report=>{
                    RemoveProjectTabs(ProjectTabs(p));
                    await projectServices.Stop(p.Id,report);
                },after:ProjectsPage,onError:ex=>{ProjectsPage();ReportError("停止项目未完成",App.ErrorMessage(ex));});
            }
            var confirm=Btn("确认停止",Release,"stop","danger");
            confirm.Tag="project-stop-confirm";
            Pop("停止项目  ·  "+p.Name,note,[Btn("取消",Dismiss),confirm],486);
        }
        catch(Exception ex){ReportError("无法读取运行记录",App.ErrorMessage(ex));}
    }
}
