namespace EP1Kit;

public partial class MainWindow
{
    private bool historyExpanded=true;
    private void Home()
    {
        scanButton=Btn("刷新",async()=>await RefreshAll(true),"refresh","flat").Tip("刷新服务状态  F5");
        scanButton.IsEnabled=!scanning;
        Actions.Put(scanButton,Btn("批量操作",Batch,"layers","flat").MarginOf(6),
            Btn("安装服务",()=>Navigate("store"),"plus","primary").MarginOf(10));
        homeTable=new ContentControl{HorizontalContentAlignment=HorizontalAlignment.Stretch,VerticalContentAlignment=VerticalAlignment.Stretch};
        homeTabs=H();
        var search=Search("搜索名称、版本或端口",s=>{query=s;UpdateTable();},query,212);
        var toolbar=Pair(homeTabs,search).MarginOf(6,0,14);
        tableHeading=TableLine(Txt("服务名称",12,Hint),Txt("版本",12,Hint).MarginOf(7),Txt("状态",12,Hint),Txt("端口",12,Hint),Txt("来源",12,Hint),Txt("操作",12,Hint).MarginOf(8));
        var head=Box(tableHeading,Pale,0,Line);head.BorderThickness=new Thickness(0,1,0,1);
        homeHistory=new ContentControl{HorizontalContentAlignment=HorizontalAlignment.Stretch,VerticalContentAlignment=VerticalAlignment.Stretch};
        Body.Content=Rows("40 30 * a",toolbar,head,homeTable,homeHistory);
        UpdateHome();
    }
    private void UpdateHome()
    {
        if(homeTabs==null)return;
        int count=services.Count,run=services.Count(t=>t.Running);
        homeTabs.Children.Clear();
        foreach(var (key,title,n) in new[]{("","全部服务",count),("on","运行中",run),("off","未运行",count-run)})
        {
            var tab=StripTab(title,()=>{ filter=key;UpdateHome();},key==filter);
            ((StackPanel)tab.Content).Put(Txt(n.ToString(),11.5,key==filter?Green:Hint,true).MarginOf(7));
            homeTabs.Put(tab.MarginOf(0,3,7));
        }
        UpdateTable(); DrawRecentActivity();
    }
    private ContextMenu ServiceCommands(Instance service)
    {
        var menu=new ContextMenu { Tag=service.Key };
        void Add(string label,string icon,Action run,bool enabled=true)
        {
            var entry=new MenuItem { Header=label, Icon=Glyph(icon,15,BodyInk), IsEnabled=enabled };
            entry.Click+=(_,_)=>{
                if(working || closed || Modal || page!="home")return;
                // An automatic scan may have replaced this row while the menu was open.
                if(!services.Contains(service)){Toast("服务状态已变化，请重新选择。");return;}
                run();
            };
            menu.Items.Add(entry);
        }
        if(service.Running) Add("停止","stop",()=>ControlRequest(service,"stop"));
        else Add("启动","start",()=>ControlRequest(service,"start"));
        Add("重启","restart",()=>ControlRequest(service,"restart"),service.Running);
        if(!service.Owned || service.Origin!=Origin.Docker)return menu;
        menu.Items.Add(new Separator());
        if(service.HasTools) Add("打开管理面板","settings",()=>OpenTool(service));
        if(service.CanSwitch) Add("切换版本","swap",()=>SwitchDialog(service));
        if(service.Port>0) Add("复制连接地址","copy",()=>Copy(service.Endpoint));
        Add("服务详情","info",()=>Details(service));
        return menu;
    }
    private void DrawRecentActivity()
    {
        if(homeHistory==null || page!="home")return;
        var toggle=Btn("最近操作",()=>{historyExpanded=!historyExpanded;DrawRecentActivity();},
            historyExpanded?"down":"right","flat",28);
        toggle.Tag="activity-toggle";toggle.Tip(historyExpanded?"收起最近操作":"展开最近操作");
        var all=Btn("全部日志",()=>Navigate("logs"),"log","flat",26);
        var head=Box(Pair(toggle.Left(),all).MarginOf(7,0,9),Pale,0,Line);
        head.BorderThickness=new Thickness(0,1,0,historyExpanded?1:0);
        head.Height=32;
        if(!historyExpanded){homeHistory.Content=head;return;}
        var entries=V();
        try
        {
            foreach(var line in store.ReadLog().Take(5))
            {
                var fields=line.Split('\t',3);
                if(fields.Length!=3)continue;
                string level=fields[1];
                string color=level=="错误"?Danger:level=="成功"?Green:Hint;
                string time=fields[0].Length>=19?fields[0][11..19]:fields[0];
                var message=Txt(fields[2],12,BodyInk).Tip(fields[2]);
                var row=Cols("76 51 *",Mono(time,12,Hint).Tip(fields[0]),Txt(level,11.5,color),message);
                row.Height=24;entries.Put(row);
            }
        }
        catch(IOException) {entries.Put(Txt("暂时无法读取操作日志。",12,Hint));}
        catch(UnauthorizedAccessException) {entries.Put(Txt("没有读取操作日志的权限。",12,Hint));}
        if(entries.Children.Count==0)
            entries.Put(Txt("暂无记录。安装、启停和版本切换结果会显示在这里。",12,Hint).MarginOf(0,5,0,5));
        var scroller=Scroll(entries);scroller.MaxHeight=compact?96:120;
        homeHistory.Content=V(head,scroller.MarginOf(16,6,12,6));
    }
}
