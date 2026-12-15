using System.Windows.Threading;
namespace EP1Kit;

public partial class MainWindow
{
    private const string ConsoleBg="#112033", ConsoleRail="#1B3047", ConsoleMuted="#A5BAD0", ConsoleGreen="#68E3C0";
    private TextBlock? terminalCount, terminalSize;
    private Button? externalTerminal, versionButton;
    private Border? environmentStrip;
    private Grid? terminalViewport;
    private Border? terminalCover, terminalRail, terminalBar;
    private ScrollViewer? terminalScroll;

    private void ShowTerminalDeck()
    {
        externalTerminal=Btn("独立终端",OpenExternalTerminal,"open","normal",32);
        versionButton=Btn("环境版本",()=>{ if(activeTerminal!=null) EditEnvironment(activeTerminal); },"swap","soft",32);
        Actions.Put(externalTerminal,versionButton.MarginOf(8),Btn("新建终端",ChooseTerminal,"plus","primary",32).MarginOf(8).Tip("新建终端  Ctrl+Shift+T"));
        if(terminalViewport==null)
        {
            terminalScroll=new ScrollViewer
            {
                HorizontalScrollBarVisibility=ScrollBarVisibility.Hidden, VerticalScrollBarVisibility=ScrollBarVisibility.Disabled,
                Focusable=false
            };
            terminalScroll.PreviewMouseWheel+=(_,e)=>
            {
                terminalScroll.ScrollToHorizontalOffset(terminalScroll.HorizontalOffset-Math.Sign(e.Delta)*170);
                e.Handled=true;
            };
            var more=DarkButton("down","全部标签",TerminalMenu);
            var plus=DarkButton("plus","新建终端  Ctrl+Shift+T",ChooseTerminal);
            terminalRail=Box(Pair(terminalScroll,H(plus,more.MarginOf(4)).MarginOf(10,0,10)),ConsoleRail,0,"");
            terminalCover=Box(new Border(),ConsoleBg,0,"");
            terminalViewport=new Grid { Background=B(ConsoleBg),ClipToBounds=true };
            terminalViewport.Put(terminalCover);
            terminalBar=Box(new Border(),"#182C42",0,"");
            terminalBar.BorderThickness=new Thickness(0,1,0,0);terminalBar.BorderBrush=B("#263E56");
            environmentStrip=Box(new Border(),"#14283D",0,"");
            var surface=Box(terminalViewport,ConsoleBg,0,"");
            surface.Padding=new Thickness(12,8,8,6);
            TerminalDeck.Put(Rows("38 32 * 35",terminalRail,environmentStrip,surface,terminalBar));
        }
        RedrawTerminalDeck();
        foreach(var tab in terminalTabs) TerminalPost(tab,"font");
        if(activeTerminal!=null) FocusTerminal();
    }
    private static Button DarkButton(string icon,string tip,Action action,string? label=null)
    {
        var b=Btn("",action,"","flat",26).Tip(tip);
        b.Content=label==null ? Glyph(icon,14,"#B7CBE0") : H(Glyph(icon,13,ConsoleMuted),Txt(label,11.5,"#C0D2E5").MarginOf(5));
        if(label!=null) { b.Width=double.NaN; b.Padding=new Thickness(7,0,7,0); }
        b.MouseEnter+=(_,_)=>b.Background=B("#2D4963");
        b.MouseLeave+=(_,_)=>b.Background=Brushes.Transparent;
        return b;
    }
    private static string StateColor(TerminalTab t) => t.State switch
    { "已连接"=>ConsoleGreen, "连接中"=>"#F8CB72", "连接失败"=>"#FF999A", _=>"#91A8BE" };
    private void RedrawTerminalDeck()
    {
        if(closed) return;
        ShowTabCount();
        if(page=="engine") UpdateDockerCounts();
        if(!OnTerminalPage || terminalScroll==null || terminalCover==null || terminalRail==null || terminalBar==null) return;
        var active=activeTerminal;
        if(externalTerminal!=null) externalTerminal.Visibility=active==null?Visibility.Collapsed:Visibility.Visible;
        if(versionButton!=null) versionButton.Visibility=active==null?Visibility.Collapsed:Visibility.Visible;
        var host=(Grid)TerminalDeck.Children[0];
        host.Visibility=active==null ? Visibility.Collapsed : Visibility.Visible;
        while(TerminalDeck.Children.Count>1) TerminalDeck.Children.RemoveAt(1);
        DrawFooter();
        if(active==null)
        {
            terminalFontAnchor=null;
            TerminalDeck.Put(TerminalWelcome());
            return;
        }
        DrawEnvironmentStrip(active);
        var tabs=H();
        foreach(var t in terminalTabs)
        {
            bool selected=t==active;
            var name=Txt(t.Title,12,selected ? White : "#B2C6DC",selected);
            name.MaxWidth=165;
            var focus=Btn("",()=>ActivateTerminal(t),"","flat",32).Tip(t.Source+"  ·  "+t.Shell+"  ·  "+t.State+"\n"+(t.Row?.Image??t.Directory)+"\n右键管理标签");
            focus.Width=double.NaN; focus.Tag=t;
            focus.Content=H(Glyph(t.Row==null?"terminal":"box",14,t.State!="已连接"?StateColor(t):selected?ConsoleGreen:ConsoleMuted).MarginOf(11,0,6),name.MarginOf(0,0,5));
            var close=DarkButton("close","关闭 "+t.Title+"  Ctrl+Shift+W",()=>CloseTerminal(t));
            var tab=Box(H(focus,close.MarginOf(0,0,6)),selected ? ConsoleBg : ConsoleRail,0,"");
            tab.BorderThickness=new Thickness(0,2,0,0);
            tab.BorderBrush=selected ? B(ConsoleGreen) : Brushes.Transparent;
            tab.Height=38;
            tab.MouseDown+=(_,e)=>{ if(e.ChangedButton==MouseButton.Middle) {e.Handled=true;CloseTerminal(t);} };
            tab.MouseRightButtonUp+=(_,e)=>{e.Handled=true; TabMenu(t);};
            tabs.Put(tab);
            if(selected) tab.Loaded+=(_,_)=>{if(activeTerminal==t) tab.BringIntoView();};
        }
        terminalScroll.Content=tabs;
        terminalSize=Mono("",12,ConsoleMuted);
        ShowTerminalSize(active);
        var shell=DarkButton("down","选择 Shell",()=>ChangeTerminalShell(active));
        shell.Width=double.NaN;
        shell.Content=H(Mono(active.Row==null?active.Source:active.Shell,13,"#E0EAF6").MarginOf(7,0,4),Glyph("down",12,ConsoleMuted).MarginOf(0,0,6));
        var left=H(Dot(StateColor(active),7),Txt(active.State,12,StateColor(active)).MarginOf(7,0,11),shell,terminalSize.MarginOf(10));
        var font=DarkButton("down","终端字号  Ctrl + / − 调整，Ctrl+0 恢复默认",TerminalFontMenu);
        terminalFontAnchor=font;
        font.Tag="terminal-font"; font.Width=double.NaN;
        font.Content=H(Txt("Aa",12,"#C0D2E5",true).MarginOf(6),Mono(Opt.TerminalFontSize.ToString(),12,ConsoleMuted).MarginOf(5,0,5),Glyph("down",11,ConsoleMuted).MarginOf(0,0,5));
        var right=H(font.MarginOf(0,0,7),DarkButton("copy","复制选中内容  Ctrl+Shift+C",()=>TerminalPost(active,"copy")),
            DarkButton("paste","粘贴  Ctrl+Shift+V",()=>PasteTerminal(active)).MarginOf(3),
            DarkButton("clear","清除滚动历史",()=>{ TerminalPost(active,"clear"); FocusTerminal(); },"清屏").MarginOf(6),
            DarkButton("refresh","启动新会话",()=>ReconnectTerminal(active),"重新连接").MarginOf(3));
        terminalBar.Child=Pair(left,right).MarginOf(13,0,7);
        terminalCover.Visibility=Visibility.Collapsed;
        if(webFailure!=null)
        {
            terminalCover.Child=V(Txt(webFailure,13,"#E0EAF5",false,true).MarginOf(0,0,0,16),
                H(Btn("重试",()=>ReconnectTerminal(active),"refresh","primary"),
                Btn("获取 WebView2",()=>Runner.Open("https://developer.microsoft.com/microsoft-edge/webview2/"),"open").MarginOf(9))).Centered().MarginOf(20,0,20);
            terminalCover.Visibility=Visibility.Visible;
        }
        else if(active.State=="连接中")
        {
            var label=H(Dot(ConsoleGreen),Txt("正在连接 "+active.Source+"…",13,ConsoleMuted).MarginOf(10));
            label.HorizontalAlignment=HorizontalAlignment.Center;
            terminalCover.Child=label;
            terminalCover.Visibility=Visibility.Visible;
        }
    }
    private void ShowTerminalSize(TerminalTab t)
    {
        if(terminalSize!=null) terminalSize.Text=$"{t.Cols} × {t.Rows}";
    }
    private void TerminalFontMenu()
    {
        var menu=new ContextMenu {Placement=terminalFontAnchor==null?PlacementMode.MousePoint:PlacementMode.Top,PlacementTarget=terminalFontAnchor};
        for(int n=Preferences.SmallestTerminalFont;n<=Preferences.LargestTerminalFont;n++)
        {
            int size=n;
            var entry=new MenuItem{Header=size+" px"+(size==Preferences.DefaultTerminalFont?"  ·  默认":""),IsChecked=size==Opt.TerminalFontSize};
            entry.Click+=(_,_)=>SetTerminalFont(size);
            menu.Items.Add(entry);
        }
        menu.IsOpen=true;
    }
    private Button? terminalFontAnchor;
    private void SetTerminalFont(int size)
    {
        if(!TerminalInputAllowed) return;
        size=Math.Clamp(size,Preferences.SmallestTerminalFont,Preferences.LargestTerminalFont);
        if(size!=Opt.TerminalFontSize)
        {
            try { store.EditPreferences(p=>p.TerminalFontSize=size); }
            catch(Exception e) {Toast("未能保存终端字号。"+App.ErrorMessage(e),true);return;}
            foreach(var tab in terminalTabs) TerminalPost(tab,"font");
            RedrawTerminalDeck();
        }
        FocusTerminal();
    }
    private void TerminalDialog(ContainerRow row) => NewTerminal(row,"/bin/sh");
    private void NewTerminal(ContainerRow row,string shell)
    {
        if(!row.Running || working || closed) { Toast("请先启动容器。",true); return; }
        OpenTab(new TerminalTab(row,shell,row.Name));
    }
    private void FocusTerminal()
    {
        var t=activeTerminal;
        if(t==null || !TerminalInputAllowed) return;
        Dispatcher.InvokeAsync(()=>
        {
            if(activeTerminal!=t || !TerminalInputAllowed || terminalWeb==null || t.State=="连接中") return;
            terminalWeb.Focus();
            TerminalPost(t,"focus");
        },DispatcherPriority.Input);
    }
    private void ActivateTerminal(TerminalTab t)
    {
        if(!terminalTabs.Contains(t)) return;
        activeTerminal=t;
        RedrawTerminalDeck();
        FocusTerminal();
    }
    private void CycleTerminal(int delta)
    {
        if(activeTerminal==null || terminalTabs.Count<2) return;
        ActivateTerminal(terminalTabs[(terminalTabs.IndexOf(activeTerminal)+terminalTabs.Count+delta)%terminalTabs.Count]);
    }
    private bool TerminalShortcut(KeyEventArgs e)
    {
        var modifiers=Keyboard.Modifiers;
        if(modifiers==ModifierKeys.Control && e.Key==Key.Tab) { CycleTerminal(1);return true; }
        if(activeTerminal!=null && (modifiers==ModifierKeys.Control || modifiers==(ModifierKeys.Control|ModifierKeys.Shift)))
        {
            switch(e.Key)
            {
                case Key.OemPlus: case Key.Add: SetTerminalFont(Opt.TerminalFontSize+1); return true;
                case Key.OemMinus: case Key.Subtract: SetTerminalFont(Opt.TerminalFontSize-1); return true;
                case Key.D0: case Key.NumPad0: SetTerminalFont(Preferences.DefaultTerminalFont); return true;
            }
        }
        if(modifiers!=(ModifierKeys.Control|ModifierKeys.Shift)) return false;
        switch(e.Key)
        {
            case Key.Tab: CycleTerminal(-1);return true;
            case Key.T: ChooseTerminal();return true;
            case Key.W when activeTerminal!=null: CloseTerminal(activeTerminal);return true;
            case Key.C when activeTerminal!=null: TerminalPost(activeTerminal,"copy");return true;
            case Key.V when activeTerminal!=null: PasteTerminal(activeTerminal);return true;
            default:return false;
        }
    }
    private void TerminalMenu()
    {
        var menu=new ContextMenu();
        foreach(var t in terminalTabs)
        {
            var entry=new MenuItem {Header=t.Title+"   ·   "+t.Shell+"   ·   "+t.State,IsChecked=t==activeTerminal};
            entry.Click+=(_,_)=>ActivateTerminal(t);menu.Items.Add(entry);
        }
        menu.IsOpen=true;
    }
    private void TerminalContext(TerminalTab t,string selection)
    {
        var menu=new ContextMenu();
        void Item(string title,string key,Action action,bool enabled=true)
        {
            var entry=new MenuItem {Header=title,InputGestureText=key,IsEnabled=enabled};
            entry.Click+=(_,_)=>{if(activeTerminal==t && TerminalInputAllowed) action();};
            menu.Items.Add(entry);
        }
        Item("复制","Ctrl+Shift+C",()=>Copy(selection),selection.Length>0);
        Item("粘贴","Ctrl+Shift+V",()=>PasteTerminal(t),t.Connection!=null);
        menu.Items.Add(new Separator());
        Item("新建终端","Ctrl+Shift+T",ChooseTerminal);
        Item("复制标签设置","",()=>Duplicate(t));
        Item("环境版本","",()=>EditEnvironment(t));
        Item("重命名","",()=>Rename(t));
        Item("关闭当前标签","Ctrl+Shift+W",()=>CloseTerminal(t));
        menu.IsOpen=true;
    }
    private void PasteTerminal(TerminalTab t)
    {
        if(!TerminalInputAllowed || activeTerminal!=t || t.Connection==null) return;
        string text;
        try { text=Clipboard.GetText(); } catch { Toast("暂时无法读取剪贴板。",true);return; }
        if(text.Length==0) return;
        if(text.Length>131072) {Toast("单次粘贴请控制在 128K 字符以内。",true);return;}
        var connection=t.Connection;
        void Paste()
        {
            Dismiss();
            if(activeTerminal!=t || t.Connection!=connection || !TerminalInputAllowed) return;
            TerminalPost(t,"paste",text); FocusTerminal();
        }
        if(text.Any(char.IsControl))
            Pop("确认粘贴到 "+t.Title,V(HintBar("内容含换行或控制字符，粘贴后可能立即执行命令。",true),
                LogBox(text,135).MarginOf(0,13)),[Btn("取消",Dismiss),Btn("确认粘贴",Paste,"","primary")],560);
        else Paste();
    }
    private void CloseTerminal(TerminalTab t)
    {
        void Remove()
        {
            Dismiss();
            int index=terminalTabs.IndexOf(t);
            if(index<0) return;
            t.Disconnect(); TerminalPost(t,"drop");
            terminalTabs.RemoveAt(index);
            if(activeTerminal==t) activeTerminal=terminalTabs.Count==0 ? null : terminalTabs[Math.Min(index,terminalTabs.Count-1)];
            if(terminalTabs.Count==0) { ReleaseTerminalWeb(); webFailure=null; }
            RedrawTerminalDeck(); FocusTerminal();
        }
        if(t.Live) Ask("关闭终端标签",$"确定关闭 {t.Title} 的会话吗？"+(t.Row==null?"当前 Shell 将结束，前台任务可能中断。":"前台任务可能中断，容器会继续运行。"),"关闭标签",Remove,true);
        else Remove();
    }
    private void ReconnectTerminal(TerminalTab t) => RestartTerminal(t,t.Shell);
    private void RestartTerminal(TerminalTab t,string shell)
    {
        void Restart()
        {
            Dismiss();
            if(!terminalTabs.Contains(t)) return;
            t.Shell=shell;
            SetTabTitle(t);
            _=ConnectTerminal(t);
        }
        if(t.Live) Ask("重新连接终端",$"将断开 {t.Title} 当前的会话，并启动新的 {shell}。前台任务可能中断。","重新连接",Restart);
        else Restart();
    }
    private void ChangeTerminalShell(TerminalTab t)
    {
        var menu=new ContextMenu();
        foreach(string name in t.Row==null ? AvailableShells() : new[]{"/bin/sh","/bin/bash"})
        {
            var entry=new MenuItem {Header=t.Row==null?LocalShellName(name):name,IsChecked=t.Shell==name};
            entry.Click+=(_,_)=>{if(t.Shell!=name) RestartTerminal(t,name);};
            menu.Items.Add(entry);
        }
        menu.IsOpen=true;
    }
    private async void OpenExternalTerminal()
    {
        if(activeTerminal is not TerminalTab t) return;
        try
        {
            if (t.Row==null)
            {
                using var process=Process.Start(DevTools.Terminal(t.Directory,t.Tools,t.Shell,store.Root));
                if(process==null) throw new IOException("无法启动独立终端。");
                return;
            }
            var row=await DockerManager.Current(Opt,t.Row);
            if(activeTerminal==t && TerminalInputAllowed) await ContainerTerminal.ExternalAsync(row,t.Shell,t.ContainerEnv);
        }
        catch(Exception e){if(!closed)Toast(App.ErrorMessage(e),true);}
    }
    private async void ChooseTerminal()
    {
        if(!TerminalInputAllowed) return;
        var shells=new ComboBox { ItemsSource=new[]{"/bin/sh","/bin/bash"},SelectedIndex=0,Height=30,Width=130 };
        var list=V(Loading("正在读取本机容器…"));
        var viewer=Scroll(list);
        var search="";
        List<ContainerRow> running=[];
        void Draw()
        {
            list.Children.Clear();
            var visible=running.Where(x=>(x.Name+" "+x.Image).Contains(search,StringComparison.OrdinalIgnoreCase)).ToList();
            if(visible.Count==0) list.Put(Txt("没有匹配的运行中容器。",13,Hint).MarginOf(14,28,14,28));
            void Add(ContainerRow row,StackPanel parent)
            {
                var btn=Btn("",()=>NewTerminal(row,(string)shells.SelectedItem),"","flat",45);
                btn.Width=double.NaN;btn.HorizontalContentAlignment=HorizontalAlignment.Stretch;btn.Padding=new Thickness(12,0,12,0);
                btn.Content=Cols("32 * 76 20",Glyph("box",17,Green).Left(),
                    V(Txt(row.Name,12.5,Ink,true),Txt(row.Image,11.5,Hint)).Centered().MarginOf(0,0,12),
                    Txt(row.Source,12,Hint),Glyph("plus",15,Green));
                btn.Tag=row; btn.Tip("连接 "+row.Name); parent.Put(btn);
            }
            foreach(var row in visible.Where(x=>!x.Service)) Add(row,list);
            var service=visible.Where(x=>x.Service).ToArray();
            if(service.Length>0)
            {
                var group=V();
                foreach(var row in service) Add(row,group);
                list.Put(new Expander { Header=$"EP1Kit 服务容器  ({service.Length})",Content=group,
                    IsExpanded=search.Length>0 || !Opt.FoldServices || service.Length==visible.Count,Foreground=B(BodyInk)}.MarginOf(9,8,0,7));
            }
        }
        var toolbar=Pair(Search("搜索运行中的容器",s=>{search=s.Trim();Draw();},"",245).Left(),H(Txt("Shell",12,Hint).MarginOf(0,0,8),shells));
        viewer.MaxHeight=Math.Clamp(ActualHeight-376,135,270);
        var local=H();
        foreach(var shell in AvailableShells())
            local.Put(Btn(LocalShellName(shell),()=>QuickLocal(shell),"terminal",shell==Opt.ShellKind?"soft":"normal").MarginOf(0,0,8));
        var configure=Btn("自选版本和目录",()=>LocalEditor(null),"swap","link",30);
        Pop("新建终端",V(Pair(Txt("Windows 本机",13,Ink,true),configure),local.MarginOf(0,6),
            Txt("默认使用「开发环境」中的版本  ·  "+DefaultDirectory,12,Hint).Tip(DefaultDirectory).MarginOf(0,9),
            Rule().MarginOf(0,11,0,10),Txt("Docker 容器",13,Ink,true).MarginOf(0,0,0,7),
            toolbar,Box(viewer,White,3,Line,3).MarginOf(0,8)),[Btn("取消",Dismiss)],552,dense:true);
        if(!engine.Ready)
        {
            list.Children.Clear();list.Put(Txt("Docker 引擎尚未就绪，本机终端可正常使用。",13,Hint).MarginOf(10,12,10,12));
            return;
        }
        try
        {
            running=(await DockerManager.Containers(Opt)).Where(x=>x.Running).ToList();
            if(!closed) Draw();
        }
        catch(Exception e){if(!closed){list.Children.Clear();list.Put(HintBar(App.ErrorMessage(e),true));}}
    }
}
