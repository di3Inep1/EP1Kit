namespace EP1Kit;

public sealed record ProjectTool(string Key, string FilePath, string Version);
public sealed record ProjectService(string Token, string Name, string Tag, string Site = "");
public sealed record ProjectShell(string Shell, string Title = "", string RelativePath = "");
public sealed record ProjectPlanItem(string Title, string Detail, bool Blocked = false);

public sealed class ProjectProfile
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "";
    public string Directory { get; set; } = "";
    public List<ProjectTool> Tools { get; set; } = [];
    public List<ProjectService> Services { get; set; } = [];
    public List<ProjectShell> Shells { get; set; } = [new("cmd")];

    internal void Validate()
    {
        if (!Guid.TryParseExact(Id,"N",out _) || string.IsNullOrWhiteSpace(Name) || Name.Length>40 || Name.Any(char.IsControl))
            throw new InvalidDataException("请填写 1 到 40 个字符的项目名。");
        if (string.IsNullOrEmpty(Directory) || !Regex.IsMatch(Directory, @"^[A-Za-z]:[\\/]") ||
            Directory.Any(char.IsControl) || Directory[2..].IndexOfAny([':', '"','*','?','<','>','|'])>=0)
            throw new InvalidDataException("请选择本机磁盘上的项目文件夹。");
        if (Tools==null || Services==null || Shells==null || Shells.Count is <1 or >6)
            throw new InvalidDataException("每个项目可设置 1 到 6 个终端标签。");
        if (Tools.Any(t=>t==null || !DevTools.Kinds.Any(k=>k.Key==t.Key) || t.Version==null ||
                !DevTools.Allowed(t.FilePath)) || Tools.DistinctBy(t=>t.Key).Count()!=Tools.Count)
            throw new InvalidDataException("项目工具记录无效，请重新选择版本。");
        if (Services.Any(s=>s==null || !Guid.TryParseExact(s.Token,"N",out _) || string.IsNullOrWhiteSpace(s.Name) ||
            string.IsNullOrWhiteSpace(s.Tag) || s.Site==null || s.Site.Length>0 &&
            (s.Site.IndexOfAny(Path.GetInvalidFileNameChars())>=0 || !s.Site.EndsWith(".conf",StringComparison.Ordinal))) ||
            Services.DistinctBy(s=>s.Token).Count()!=Services.Count)
            throw new InvalidDataException("服务或站点记录无效，请重新选择实例。");
        foreach (var shell in Shells)
        {
            if (shell==null || !Storage.ShellKinds.Contains(shell.Shell) || shell.Title==null || shell.Title.Length>40 ||
                shell.Title.Any(char.IsControl) || shell.RelativePath==null)
                throw new InvalidDataException("请选择终端，标签名不超过 40 个字符。");
            ShellDirectory(shell);
        }
    }

    public string ShellDirectory(ProjectShell shell)
    {
        var relative=shell.RelativePath.Trim();
        var root=Path.TrimEndingDirectorySeparator(Path.GetFullPath(Directory));
        if(relative.Length==0 || relative==".")return root;
        if (Path.IsPathRooted(relative) || relative.Split('\\','/').Any(p=>p.TrimEnd()=="..") ||
            relative.Any(char.IsControl) || relative.IndexOfAny([':', '"','*','?','<','>','|'])>=0)
            throw new ArgumentException("终端起始目录应是项目内的相对路径，例如 src。");
        string full=Path.GetFullPath(relative,root);
        if(Path.GetRelativePath(root,full).Split('\\','/')[0]=="..")
            throw new ArgumentException("终端起始目录不能超出项目。");
        return full;
    }
}

// Project directories are passive inputs. Only the app-owned workspace holds
// profiles. A project checkout cannot supply commands, tools or service IDs.
public sealed partial class Storage
{
    private string ProjectsFile => Path.Combine(Root,"config","projects.json");
    partial void ValidateProjectMove(string target)
    {
        if(ProjectServices.HasActive(Root,Settings.WorkspaceId))
            throw new InvalidOperationException("请先到「项目管理」停止已启动的项目，再切换工作目录。");
        if(ProjectServices.HasActive(target,Settings.WorkspaceId))
            throw new InvalidOperationException("目标工作区还有项目正在运行，无法覆盖其配置。");
        _=ReadProjects();
    }
    public List<ProjectProfile> ReadProjects()
    {
        lock(gate)
        {
            if(!File.Exists(ProjectsFile))return [];
            if(File.GetAttributes(ProjectsFile).HasFlag(FileAttributes.ReparsePoint))
                throw new IOException("项目配置不能是链接。");
            var list=JsonSerializer.Deserialize<List<ProjectProfile>>(File.ReadAllText(ProjectsFile))
                ?? throw new InvalidDataException("项目配置为空。");
            if(list.Any(p=>p==null) || list.DistinctBy(p=>p.Id).Count()!=list.Count)
                throw new InvalidDataException("项目配置损坏或标识重复，已保留源文件。");
            foreach(var p in list)p.Validate();
            return list;
        }
    }
    public void StoreProject(ProjectProfile project)
    {
        lock(gate)
        {
            if(new ProjectServices(this).ActiveIds.Contains(project.Id))
                throw new InvalidOperationException("请先停止项目，再修改启动配置。");
            project.Name=project.Name.Trim();
            project.Directory=project.Directory.Trim();
            project.Validate();
            project.Directory=Path.TrimEndingDirectorySeparator(Path.GetFullPath(project.Directory));
            if(!Directory.Exists(project.Directory))throw new DirectoryNotFoundException("找不到项目目录，请检查路径。");
            var list=ReadProjects();
            if(list.Any(x=>x.Id!=project.Id && x.Name.Equals(project.Name,StringComparison.OrdinalIgnoreCase)))
                throw new InvalidOperationException("已有同名项目，请换一个名称。");
            int index=list.FindIndex(x=>x.Id==project.Id);
            if(index<0)list.Add(project);else list[index]=project;
            WriteAtomic(ProjectsFile,JsonSerializer.Serialize(list,JsonOptions));
        }
    }
    public void ForgetProject(string id)
    {
        lock(gate)
        {
            if(new ProjectServices(this).ActiveIds.Contains(id))
                throw new InvalidOperationException("请先停止项目，再移除配置。");
            var list=ReadProjects();
            if(list.RemoveAll(p=>p.Id==id)>0)WriteAtomic(ProjectsFile,JsonSerializer.Serialize(list,JsonOptions));
        }
    }
}
