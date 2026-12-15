namespace EP1Kit;

public partial class MainWindow
{
    private void ContainerEditor(TerminalTab t,string? highlight=null)
    {
        if(t.Row is not ContainerRow row) return;
        var extra=Input(t.ExtraBins,12000);extra.Tag="container-dirs";
        extra.Height=30;extra.FontSize=12;
        var list=V();
        var view=Scroll(list);view.MaxHeight=Math.Clamp(ActualHeight-405,140,339);
        var hint=Txt("选择版本只影响新开的容器 Shell，不会安装工具或修改镜像。",12,Hint,false,true);
        var choices=(t.ContainerEnv?.Tools??[]).ToDictionary(tool=>tool.Kind.Key);
        ContainerEnvironment? found=null;
        CancellationTokenSource? current=null;
        var previous=extra.Text;
        void UpdateHint(string message,bool error=false)
        {
            hint.Text=message;hint.Foreground=B(error?Danger:Hint);
        }
        void Apply(bool newTab)
        {
            if(found==null)return;
            try
            {
                ContainerEnvironment? selection=choices.Count==0?null:ContainerTools.Select(found,choices.Values);
                if(newTab) OpenTab(new TerminalTab(row,t.Shell,row.Name){ContainerEnv=selection,ExtraBins=previous});
                else ApplyToTab(t,()=>{t.ContainerEnv=selection;t.ExtraBins=previous;});
            }
            catch(Exception ex){UpdateHint(App.ErrorMessage(ex),true);}
        }
        var reset=Btn("使用容器默认版本",()=>{choices.Clear();Draw();},"","link",30);
        var open=Btn("新建标签",()=>Apply(true),"plus");
        var apply=Btn("应用并重启",()=>Apply(false),"refresh","primary");
        void Draw()
        {
            if(found==null)return;
            list.Children.Clear();
            foreach(var group in found.Tools.GroupBy(x=>x.Kind).OrderByDescending(g=>g.Count()))
            {
                var items=group.ToList();
                var combo=new ComboBox();
                combo.Items.Add(VersionOption("跟随容器","沿用容器 PATH 及本标签选择的其他工具目录",null));
                foreach(var tool in items)
                {
                    string name=tool.Display;
                    var same=items.Where(x=>x.Display==tool.Display).ToList();
                    if(same.Count>1)name+="  ·  "+(same.IndexOf(tool)+1);
                    combo.Items.Add(VersionOption(name,tool.Bin,tool));
                }
                var picked=choices.GetValueOrDefault(group.Key.Key);
                combo.SelectedIndex=picked==null?0:items.IndexOf(picked)+1;
                combo.SelectionChanged+=(_,_)=>{
                    if(combo.SelectedItem is not ComboBoxItem item)return;
                    if(item.Tag is ContainerTool tool) choices[tool.Kind.Key]=tool;
                    else choices.Remove(group.Key.Key);
                    Draw();
                };
                if(list.Children.Count>0) list.Put(Rule());
                list.Put(VersionRow(group.Key,combo,picked?.Bin??$"检测到 {items.Count} 个安装目录",highlight));
            }
            highlight=null;
            if(list.Children.Count==0) list.Put(Txt("未找到开发工具。可以补充容器内的安装目录后重新扫描。",13,Hint,true,true).MarginOf(10,21,10,21));
            UpdateHint("只调整本标签的进程环境。目录由多个工具共用时，未指定的命令也可能从该目录加载。");
        }
        void Ready(bool ready)=>reset.IsEnabled=open.IsEnabled=apply.IsEnabled=ready;
        async void Scan()
        {
            current?.Cancel();
            using var request=new CancellationTokenSource();
            current=request;
            Ready(false); extra.IsEnabled=false;
            found=null;previous=extra.Text;
            list.Children.Clear();list.Put(Loading("正在读取容器内的工具目录…"));
            try
            {
                var scan=await ContainerTools.Scan(Opt,row,previous,request.Token);
                if(current!=request || request.IsCancellationRequested || !list.IsLoaded)return;
                found=scan;
                bool missing=choices.Values.Any(x=>!scan.Tools.Contains(x));
                choices=choices.Values.Where(scan.Tools.Contains).ToDictionary(x=>x.Kind.Key);
                Draw();Ready(true);
                if(missing)UpdateHint("部分目录或工具版本已变化，请重新核对。",true);
            }
            catch(Exception ex)
            {
                if(current!=request || request.IsCancellationRequested)return;
                list.Children.Clear();list.Put(HintBar(App.ErrorMessage(ex),true));
            }
            finally {if(current==request){current=null;extra.IsEnabled=true;}}
        }
        extra.TextChanged+=(_,_)=>{Ready(found!=null && previous==extra.Text); if(previous!=extra.Text) UpdateHint("目录已更改，请重新扫描。");};
        list.Unloaded+=(_,_)=>current?.Cancel();
        var button=Btn("扫描",Scan,"refresh");
        Pop("环境版本  ·  "+t.Title,V(HintBar("仅使用当前 Linux 容器内的工具。版本来自元数据或目录名，未识别时请按路径核对。"),
            Field("补充容器内目录（可选）  ·  多个目录用冒号分隔",Pair(extra,button.MarginOf(9))).MarginOf(0,15),
            Box(view,White,4,Line,4).MarginOf(0,10),hint.MarginOf(0,9)),
            [reset,Btn("取消",Dismiss),open,apply],636,dense:true);
        Scan();
    }
}
