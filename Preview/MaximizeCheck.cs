using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Threading;
using EP1Kit;
using Microsoft.Web.WebView2.Wpf;

internal static partial class TerminalCheck
{
    [StructLayout(LayoutKind.Sequential)]
    private struct Bounds { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)]
    private struct Display { public int Size; public Bounds Screen, Work; public int Flags; }
    [DllImport("user32.dll")] private static extern IntPtr MonitorFromWindow(IntPtr hwnd, int flags);
    [DllImport("user32.dll", EntryPoint="GetMonitorInfoW")] private static extern bool GetMonitorInfo(IntPtr monitor, ref Display info);
    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

    private static async Task CheckMaximize(MainWindow w,Storage store)
    {
        // Keep this test window off the desktop even when Windows repositions it.
        var hwnd=new WindowInteropHelper(w).Handle;
        int cloak=1;
        Marshal.ThrowExceptionForHR(DwmSetWindowAttribute(hwnd,13,ref cloak,sizeof(int)));
        void Call(string name,params object[] args) => typeof(MainWindow).GetMethod(name,Members)!.Invoke(w,args);
        FrameworkElement Element(string name) => (FrameworkElement)Get(w,name)!;
        Button Caption(int index) => (Button)((StackPanel)Element("FrameCommands")).Children[index];
        var original=w.RenderSize;
        async Task Check(string stage)
        {
            await Task.Delay(250);
            await w.Dispatcher.InvokeAsync(w.UpdateLayout,DispatcherPriority.ApplicationIdle);
            var info=new Display { Size=Marshal.SizeOf<Display>() };
            if(!GetMonitorInfo(MonitorFromWindow(hwnd,2),ref info))throw new Exception("No monitor found");
            var work=info.Work;
            var shell=Element("Shell");
            var start=shell.PointToScreen(new Point());
            var end=shell.PointToScreen(new Point(shell.ActualWidth,shell.ActualHeight));
            double Bottom(string name)
            {
                var el=Element(name);
                if(!el.IsVisible || el.ActualHeight<=0)throw new Exception(name+" hidden");
                return el.PointToScreen(new Point(0,el.ActualHeight)).Y;
            }
            var footer=Bottom("Footer");
            var tools=Bottom("terminalBar");
            Console.WriteLine($"{stage} work={work.Left},{work.Top}..{work.Right},{work.Bottom} shell={start}..{end} toolbar={tools} footer={footer}");
            if(w.WindowState!=WindowState.Maximized ||
               start.X<work.Left || start.Y<work.Top || end.X>work.Right || end.Y>work.Bottom ||
               start.X-work.Left>3 || start.Y-work.Top>3 || work.Right-end.X>3 || work.Bottom-end.Y>3 ||
               tools>=footer || footer>work.Bottom || Bottom("NavBottom")>work.Bottom)
                throw new Exception("Maximized controls must fit and fill the current working area");
        }

        Call("OpenLocal","cmd",store.Root,Array.Empty<DevInstall>(),"node");
        object tab=Get(w,"activeTerminal")!;
        try
        {
            await Until(()=>Field(tab,"State")=="已连接","local terminal connected");
            var connection=(ITerminalConnection)Get(tab,"Connection")!;
            await connection.WriteAsync("prompt $G$S\rcls\rver\r"u8.ToArray(),CancellationToken.None);
            await Press(Caption(1));
            await Check("caption");
            await Save(w,(WebView2CompositionControl)Get(w,"terminalWeb")!,"maximized");
            await Press(Caption(1));
            await Until(()=>w.WindowState==WindowState.Normal && Math.Abs(w.ActualWidth-original.Width)<2 &&
                Math.Abs(w.ActualHeight-original.Height)<2,"restore original dimensions");
            SystemCommands.MaximizeWindow(w);
            await Check("system maximize");
            Call("HideToTray");
            await Until(()=>!w.IsVisible && TrayProbe.Registered(w),"maximized to tray");
            // WPF requires ShowActivated for showing a maximized window. It is
            // already hidden by DWM, so use the same setting as the real app.
            w.ShowActivated=true;
            Call("RestoreFromTray");
            await Check("tray restore");
            if(Get(tab,"Connection")!=connection || Field(tab,"State")!="已连接")throw new Exception("Shell restarted");
            Console.WriteLine("PASS MAXIMIZED TERMINAL");
        }
        finally { Call("DisposeTerminals"); }
    }
}
