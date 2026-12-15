namespace EP1Kit;

public partial class MainWindow
{
    private readonly ProjectServices projectServices;
    private List<DevInstall> projectTools=[];
    private string? selectedProject;
    private string projectFilter="";
    private IEnumerable<TerminalTab> ProjectTabs(ProjectProfile p) => terminalTabs.Where(t=>t.ProjectId==p.Id);
    private static string ShortProjectPath(string path,int length)
    {
        if(path.Length<=length)return path;
        int slash=path.IndexOf('\\',path.Length-length+4);
        return path[..3]+"…"+(slash>=0?path[slash..]:path[^(length-4)..]);
    }

    private async void OpenProjectEditor(ProjectProfile? original)
    {
        if(working || page!="projects")return;
        Pop("项目设置",Loading("正在查找本机工具和已安装实例…"),[Btn("取消",Dismiss)],436);
        var owner=Dialog.Child;
        try
        {
            var scan=ScanTerminalTools();
            if(!scanning)await RefreshAll();
            while(scanning && owner==Dialog.Child && !closed)await Task.Delay(60);
            var found=await scan;
            if(closed || page!="projects" || owner!=Dialog.Child)return;
            if(original!=null && projectServices.ActiveIds.Contains(original.Id))
                throw new InvalidOperationException("请先停止项目，再编辑启动配置。");
            projectTools=found;
            EditProject(original);
        }
        catch(Exception ex){if(!closed && owner==Dialog.Child)ReportError("无法编辑项目",App.ErrorMessage(ex));}
    }
    private void SaveProject(ProjectProfile draft)
    {
        try
        {
            if(working)return;
            store.StoreProject(draft);
            selectedProject=draft.Id;
            projectFilter="";
            Dismiss();
            ProjectsPage();
            Toast("已保存项目 "+draft.Name);
        }
        catch(Exception ex){Toast(App.ErrorMessage(ex),true);}
    }
    private void RemoveProject(ProjectProfile p)
    {
        Ask("移除项目 "+p.Name,"仅从 EP1Kit 移除这份启动配置。项目目录、工具和服务实例都会保留。","移除项目",()=>{
            try
            {
                store.ForgetProject(p.Id);
                Dismiss(); ProjectsPage();
            }
            catch(Exception ex){Toast(App.ErrorMessage(ex),true);}
        },true);
    }
    private void ProjectsPage()
    {
        Actions.Children.Clear();
        var add=Btn("新建项目",()=>OpenProjectEditor(null),"plus","primary");
        add.Tag="project-create";
        Actions.Put(Btn("刷新",async()=>await RefreshAll(),"refresh","flat").Tip("刷新服务状态  F5"),add.MarginOf(8));
        List<ProjectProfile> projects;
        IReadOnlySet<string> active;
        try { projects=store.ReadProjects();active=projectServices.ActiveIds; }
        catch(Exception ex)
        {
            add.IsEnabled=false;
            Body.Content=V(HintBar("无法读取项目记录。"+App.ErrorMessage(ex),true),
                Btn("查看配置目录",()=>OpenPath(Path.Combine(store.Root,"config")),"folder").Left().MarginOf(0,14)).MarginOf(18,18,18);
            return;
        }
        if(projects.Count==0)
        {
            var center=V(H(Glyph("folder",23,Green),Txt("打开本机项目",17,Ink,true).MarginOf(10)),Rule().MarginOf(0,14,0,8));
            center.Width=428;
            center.VerticalAlignment=VerticalAlignment.Center;
            center.HorizontalAlignment=HorizontalAlignment.Center;
            void Step(string icon,string title,string description) =>
                center.Put(Cols("30 104 *",Glyph(icon,16,Hint).Left(),Txt(title,13,Ink,true),Txt(description,12,Hint)).MarginOf(0,10,0,10));
            Step("layers","选择版本","为项目指定 Node.js、JDK、PHP 等工具");
            Step("services","绑定服务","复用已安装的实例和 Nginx 站点");
            Step("terminal","排列标签","在项目和子目录中按顺序打开终端");
            center.Put(Rule().MarginOf(0,8,0,12),Btn("添加第一个项目",()=>OpenProjectEditor(null),"plus","soft").Left(),
                Txt("配置保存在工作区。选择文件夹时不会执行项目脚本。",12,Hint).MarginOf(0,12));
            Body.Content=center;
            return;
        }
        var list=V();
        var right=new ContentControl { HorizontalContentAlignment=HorizontalAlignment.Stretch,VerticalContentAlignment=VerticalAlignment.Stretch };
        void Draw()
        {
            list.Children.Clear();
            var visible=projects.Where(p=>(p.Name+" "+p.Directory).Contains(projectFilter.Trim(),StringComparison.OrdinalIgnoreCase)).ToArray();
            var current=visible.FirstOrDefault(p=>p.Id==selectedProject)??visible.FirstOrDefault();
            if(current==null)
            {
                list.Put(Txt("未找到匹配的项目",12,Hint).MarginOf(14,12));
                right.Content=null;return;
            }
            selectedProject=current.Id;
            foreach(var p in visible)
            {
                bool running=active.Contains(p.Id);
                var b=Btn("",()=>{selectedProject=p.Id;Draw();},"","flat",56);
                b.Tag="project-"+p.Id;
                b.Width=double.NaN;b.HorizontalContentAlignment=HorizontalAlignment.Stretch;
                b.Padding=new Thickness(10,0,10,0);
                b.Background=B(p==current?"#DCEEEB":"Transparent");
                var status=running?"已启动":"未启动";
                var label=V(Txt(p.Name,13,p==current?Green:Ink,true),
                    Txt($"{status}   ·   {p.Services.Count} 项服务   ·   {p.Shells.Count} 个标签",11.5,Hint).MarginOf(0,3)).Centered();
                b.Content=Cols("25 *",Glyph("folder",17,running?Green:Hint).Left(),label);
                list.Put(b.Tip(p.Name+"\n"+p.Directory).MarginOf(6,0,6,2));
            }
            right.Content=ProjectDetails(current,active.Contains(current.Id));
        }
        var filterBox=Search("搜索项目或目录",s=>{projectFilter=s;Draw();},projectFilter,205);
        var counts=Txt($"{projects.Count} 个项目  ·  {projects.Count(p=>active.Contains(p.Id))} 个已启动",12,Hint).MarginOf(14);
        var rail=Box(Rows("46 * 1 34",filterBox.Centered(),Scroll(list),Rule(),counts),Pale,0,Line);
        rail.BorderThickness=new Thickness(0,0,1,0);
        Body.Content=Cols("230 *",rail,right);
        Draw();
    }

    private FrameworkElement ProjectDetails(ProjectProfile p,bool active)
    {
        var tabs=ProjectTabs(p).ToArray();
        var controls=H();
        if(active)
        {
            var first=tabs.FirstOrDefault(t=>t.Live);
            var view=Btn(first==null?"恢复标签":"进入终端",()=>{
                if(first==null)ReviewProject(p);
                else {Navigate("terminal");ActivateTerminal(first);}
            },"terminal","soft");
            controls.Put(view,Btn("停止项目",()=>StopProject(p),"stop").MarginOf(6));
        }
        else
        {
            controls.Put(Btn("编辑",()=>OpenProjectEditor(p),"settings"),
                Btn("启动项目",()=>ReviewProject(p),"start","primary").Tip("先检查依赖和端口，再确认启动").MarginOf(7));
        }
        var title=Pair(Cols("* a",Txt(p.Name,16,Ink,true).Tip(p.Name),Badge(active?"已启动":"未启动",active).MarginOf(8,0,12)),controls);
        var path=Pair(Txt(ShortProjectPath(p.Directory,59),12,Hint).Tip(p.Directory),Btn("打开目录",()=>{
            if(Directory.Exists(p.Directory))OpenPath(p.Directory);
            else Toast("项目目录已移动或不存在，请编辑项目。",true);
        },"folder","link",26));
        var detail=V();
        if(active)
        {
            var started=projectServices.Started(p.Id);
            var status=started.Count>0?"本次启动了 "+string.Join("、",started):p.Services.Count>0?"沿用已运行的服务":"仅打开本机终端";
            detail.Put(Txt(status,12,Green,false,true).MarginOf(0,9));
        }
        void Group(string title) => detail.Put(Cols("a *",Txt(title,12,Green,true),Rule().MarginOf(10)),new Border{Height=4});
        void Heading(string title){detail.Put(new Border{Height=17});Group(title);}
        void Row(Grid row){row.Height=37;detail.Put(row,Rule());}
        Heading("开发环境");
        if(p.Tools.Count==0)detail.Put(Txt("跟随「开发环境」中的终端版本",12,Hint).MarginOf(0,7));
        foreach(var tool in p.Tools)
        {
            var kind=DevTools.Kinds.First(k=>k.Key==tool.Key);
            Row(Cols("32 100 106 *",DevMark(kind,23),Txt(kind.Title,12.5,Ink,true),
                Mono(tool.Version.Length>0?tool.Version:"版本未知",12.5,Green,true).Tip(tool.Version),
                Txt(ShortProjectPath(Path.GetDirectoryName(tool.FilePath)??"",32),12,Hint).Tip(tool.FilePath)));
        }
        Heading("服务与站点");
        if(p.Services.Count==0)detail.Put(Txt("无需启动服务，可离线打开终端。",12,Hint).MarginOf(0,7));
        foreach(var s in p.Services)
        {
            var rec=Opt.Installs.FirstOrDefault(i=>i.Token==s.Token && i.Active && i.Name==s.Name && i.Tag==s.Tag);
            var item=services.FirstOrDefault(i=>i.Owned && i.Origin==Origin.Docker && i.Id==rec?.Name && i.Version==s.Tag);
            FrameworkElement icon=rec==null?Glyph("services",17,Hint):Logo(Catalog.ByKey(rec.Product),21);
            FrameworkElement site=Txt(s.Site,12,Hint);
            if(s.Site!="" && item?.HasTools==true)
            {
                var link=Btn("",()=>{configSelection[item.Id]=s.Site;OpenTool(item);},"","link",27);
                link.Width=double.NaN;link.HorizontalContentAlignment=HorizontalAlignment.Left;
                link.Content=Txt(s.Site,12,Green);site=link.Tip("打开 Nginx 配置  "+s.Site);
            }
            var status=rec==null?"需重新绑定":item?.Status??"待检查";
            Row(Cols("32 1.25* 90 58 * 92",icon.Left().Centered(),Txt(s.Name,12.5,Ink,true).Tip(s.Name),
                Mono(item?.DisplayVersion??s.Tag,12,BodyInk).Tip(s.Tag),Mono(rec?.Port.ToString()??"—",12,Hint),site,
                Badge(status,item?.Running==true,rec==null).Right()));
        }
        Heading("终端标签");
        int n=0;
        foreach(var tab in p.Shells)
        {
            Row(Cols("32 115 * *",Mono((++n).ToString("00"),12,Hint),H(Glyph("terminal",15,Hint),Txt(LocalShellName(tab.Shell),12,Ink,true).MarginOf(6)),
                Txt(tab.Title.Length>0?tab.Title:p.Name,12,BodyInk).Tip(tab.Title),
                Txt(string.IsNullOrEmpty(tab.RelativePath)?"项目根目录":tab.RelativePath,12,Hint).Tip(p.ShellDirectory(tab))));
        }
        if(!active)detail.Put(Btn("移除项目",()=>RemoveProject(p),"","flat",27).Left().MarginOf(0,12,0,4).Tip("保留项目文件和已安装环境"));
        else detail.Put(Txt("退出程序后服务继续运行。下次可恢复终端标签或停止项目。",12,Hint,false,true).MarginOf(0,15));
        return Rows("a a *",title,path.MarginOf(0,3),Scroll(detail)).MarginOf(18,15,16,10);
    }
}
