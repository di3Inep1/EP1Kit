namespace EP1Kit;

public partial class MainWindow
{
    private MenuItem? sidebarCommand;
    private TextBlock? navTabCount;
    private void BuildDesktopMenu()
    {
        MenuItem Group(string label)
        {
            var item=new MenuItem {Header=label,Padding=new Thickness(9,4,9,4)};
            DesktopMenu.Items.Add(item);return item;
        }
        MenuItem Add(MenuItem group,string label,string icon,Action action)
        {
            var item=new MenuItem{Header=label,Icon=Glyph(icon,15,BodyInk)};
            item.Click+=(_,_)=>{if(!working && !Modal)action();};
            group.Items.Add(item);return item;
        }
        var file=Group("文件");
        Add(file,"新建项目","folder",()=>{
            if(page!="projects")Navigate("projects");
            if(page=="projects")OpenProjectEditor(null);
        });
        Add(file,"新建终端","terminal",()=>{
            if(!OnTerminalPage)Navigate("terminal");
            if(OnTerminalPage)ChooseTerminal();
        });
        Add(file,"打开工作目录","folder",()=>OpenPath(store.Root));
        file.Items.Add(new Separator());
        Add(file,"收起到系统托盘","tray",HideToTray);
        Add(file,"退出 EP1Kit","close",ExitFromTray);
        var view=Group("视图");
        sidebarCommand=Add(view,"收起侧栏","sidebar",ToggleSidebar);
        Add(view,"终端字号","terminal",()=>{
            if(!OnTerminalPage)Navigate("terminal");
            if(OnTerminalPage)TerminalFontMenu();
        });
        view.Items.Add(new Separator());
        foreach(var key in new[]{"home","projects","engine","dev","terminal","store","logs","settings"})
        {
            int i=Array.IndexOf(pages,key);
            Add(view,titles[i],navIcons[i],()=>Navigate(key));
        }
        var tools=Group("工具");
        Add(tools,"快速搭建","bolt",()=>{
            if(page!="store")Navigate("store");
            if(page=="store")Quick();
        });
        Add(tools,"服务商店","shop",()=>Navigate("store"));
        tools.Items.Add(new Separator());
        foreach(var key in new[]{"nginx","mysql","rabbitmq"})
        {
            int i=Array.IndexOf(pages,key);
            Add(tools,titles[i],navIcons[i],()=>Navigate(key));
        }
        var help=Group("帮助");
        Add(help,"使用说明","log",()=>Runner.Open("https://github.com/di3Inep1/EP1Kit/blob/main/%E4%BD%BF%E7%94%A8%E8%AF%B4%E6%98%8E.md"));
        Add(help,"关于 EP1Kit","info",AboutDialog);
    }
    private void ToggleSidebar()
    {
        try {store.EditPreferences(p=>p.CompactNavigation=!p.CompactNavigation);}
        catch(Exception ex){Toast(App.ErrorMessage(ex),true);return;}
        BuildNavigation();
        if(OnTerminalPage) FocusTerminal();
    }
    private void BuildNavigation()
    {
        bool slim=Opt.CompactNavigation;
        NavigationWidth.Width=new GridLength(slim?48:166);
        string toggleTitle=slim?"展开侧栏":"收起侧栏";
        if(sidebarCommand!=null)sidebarCommand.Header=toggleTitle;
        PaneHeading.Children.Clear();Nav.Children.Clear();NavBottom.Children.Clear();
        var toggle=Symbol("sidebar",toggleTitle,ToggleSidebar,30);
        toggle.Tag="navigation-width";
        if(slim)PaneHeading.Put(toggle);
        else PaneHeading.Put(Pair(Txt("工作区",12,Hint,true),toggle).MarginOf(16,0,8));
        void Entry(StackPanel panel,string key)
        {
            int index=Array.IndexOf(pages,key);
            bool selected=page==key;
            string color=selected?Green:BodyInk;
            var button=Btn("",()=>Navigate(key),"","flat",33);
            button.Width=double.NaN;
            button.HorizontalContentAlignment=HorizontalAlignment.Stretch;
            button.Margin=new Thickness(slim?4:6,0,slim?4:6,2);
            button.Tag="nav-"+key;
            button.Tip(titles[index]);
            button.Background=selected?B("#D9ECE9"):Brushes.Transparent;
            var marker=Box(new Border(),selected?Accent:"Transparent",2,"");
            marker.Height=17;marker.Width=3;
            var icon=Glyph(navIcons[index],16,selected?Green:"#506273");
            if(slim)button.Content=Cols("3 * 3",marker,icon,new Border());
            else
            {
                var label=Txt(titles[index],12.5,color,selected);
                var end=Txt("",11.5,Hint).MarginOf(0,0,9);
                if(key=="terminal")
                {
                    navTabCount=end;
                    ShowTabCount();
                }
                button.Content=Cols("3 34 * a",marker,icon,label,end);
            }
            panel.Put(button);
        }
        navTabCount=null;
        foreach(var key in new[]{"home","store","engine","dev","projects","terminal"})Entry(Nav,key);
        Nav.Put(Rule().MarginOf(11,10,11,slim?10:0));
        if(!slim)Nav.Put(Txt("服务工具",11.5,Hint,true).MarginOf(16,14,0,7));
        foreach(var key in new[]{"nginx","mysql","rabbitmq"})Entry(Nav,key);
        NavBottom.Put(Rule().MarginOf(11,4,11,7));
        Entry(NavBottom,"logs");Entry(NavBottom,"settings");
    }
    private void ShowTabCount()
    {
        if(navTabCount!=null) navTabCount.Text=terminalTabs.Count==0?"":terminalTabs.Count.ToString();
    }
    private void DrawSide()
    {
        SideFooter.Children.Clear();WorkspaceStatus.Children.Clear();
        var engineLink=Btn("",()=>Navigate("engine"),"","flat",24);
        engineLink.Width=165;
        engineLink.HorizontalContentAlignment=HorizontalAlignment.Left;
        engineLink.Padding=new Thickness(13,0,5,0);
        var engineLabel=Txt("Docker  "+(engine.Ready?engine.Version:engine.Message),11.5,BodyInk);
        engineLink.Content=Cols("15 *",Dot(engine.Ready?"#0DA175":"#D48B2F",7).Left(),engineLabel);
        engineLink.Tip((engine.Ready?"本机引擎运行中  ·  Linux "+engine.Version:engine.Message)+"\n打开 Docker 管理");
        SideFooter.Put(engineLink);
        var link=Btn("",()=>OpenPath(store.Root),"","flat",24);
        link.Width=double.NaN;link.Padding=new Thickness(6,0,6,0);
        var shortName=store.Root.Length>24?"…\\"+Path.GetFileName(store.Root):store.Root;
        var label=Txt(shortName,11.5,BodyInk);label.MaxWidth=156;
        link.Content=H(Glyph("folder",14,Hint),label.MarginOf(6));
        WorkspaceStatus.Put(link.Tip("打开工作目录  "+store.Root));
    }
}
