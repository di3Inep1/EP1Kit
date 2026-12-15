using System.Runtime.InteropServices;
using System.Windows.Interop;

namespace EP1Kit;

// Owned by the main HWND. The window stays alive when hidden, including its current dialog.
internal sealed class SystemTray : IDisposable
{
    internal const int Callback = 0x8000 + 0x157;
    private const uint Add = 0, Modify = 1, Delete = 2, SetVersion = 4;
    private const int Select = 0x400, KeySelect = 0x401, ContextMenu = 0x7B,
        LeftUp = 0x202, LeftDoubleClick = 0x203, RightUp = 0x205;
    private readonly int explorerReady = RegisterWindowMessage("TaskbarCreated");
    private readonly HwndSource source;
    private readonly Action restore, exit;
    private readonly Func<bool> busy;
    private readonly IntPtr handle;
    private bool v4, menuOpen, disposed;
    public bool Registered { get; private set; }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NotifyData
    {
        public uint Size;
        public IntPtr Window;
        public uint Id, Flags, Message;
        public IntPtr Icon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Tip;
        public uint State, StateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string Info;
        public uint Version;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string InfoTitle;
        public uint InfoFlags;
        public Guid Guid;
        public IntPtr BalloonIcon;
    }
    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint { public int X, Y; }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, EntryPoint = "Shell_NotifyIconW", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool Notify(uint operation, ref NotifyData data);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int RegisterWindowMessage(string name);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr SendMessage(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool PostMessage(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")] private static extern bool GetCursorPos(out NativePoint pt);
    [DllImport("user32.dll")] private static extern IntPtr CreatePopupMenu();
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool AppendMenu(IntPtr menu, uint flags, UIntPtr id, string? label);
    [DllImport("user32.dll")] private static extern bool SetMenuDefaultItem(IntPtr menu, uint item, uint byPosition);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr window);
    [DllImport("user32.dll")] private static extern uint TrackPopupMenuEx(IntPtr menu, uint flags, int x, int y, IntPtr owner, IntPtr options);
    [DllImport("user32.dll")] private static extern bool DestroyMenu(IntPtr menu);

    internal SystemTray(Window window, Action onRestore, Action onExit, Func<bool> isBusy)
    {
        handle = new WindowInteropHelper(window).Handle;
        source = HwndSource.FromHwnd(handle) ?? throw new InvalidOperationException("窗口尚未就绪。");
        restore = onRestore; exit = onExit; busy = isBusy;
        source.AddHook(Hook);
    }
    private NotifyData Identity() => new()
    {
        Size = (uint)Marshal.SizeOf<NotifyData>(), Window = handle, Id = 1,
        Tip = "EP1Kit · 单击打开，右键查看菜单", Info = "", InfoTitle = ""
    };
    internal bool Register()
    {
        if (disposed) return false;
        var icon = Identity();
        // Borrow the small HICON owned by WPF. Do not destroy that handle here.
        icon.Icon = SendMessage(handle, 0x007F, IntPtr.Zero, IntPtr.Zero);
        if (icon.Icon == IntPtr.Zero) icon.Icon = SendMessage(handle, 0x007F, new IntPtr(1), IntPtr.Zero);
        if (icon.Icon == IntPtr.Zero) return false;
        icon.Flags = 0x01 | 0x02 | 0x04 | 0x80; // callback, icon, tip, standard v4 tooltip
        icon.Message = Callback;
        if (!Notify(Add, ref icon) && !Notify(Modify, ref icon)) return false;
        icon.Version = 4;
        v4 = Notify(SetVersion, ref icon);
        Registered = true;
        return true;
    }
    internal void Remove()
    {
        if (!Registered) return;
        Registered = false;
        var icon = Identity();
        Notify(Delete, ref icon);
    }
    private IntPtr Hook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (disposed || !Registered) return IntPtr.Zero;
        if (msg == explorerReady && explorerReady != 0)
        {
            // Explorer was recreated, so its copy of the icon has gone away.
            source.Dispatcher.InvokeAsync(() => { if (Registered && !Register()) restore(); });
        }
        else if (msg == Callback)
        {
            handled = true;
            int action = (int)(lParam.ToInt64() & 0xFFFF);
            if (action is Select or KeySelect or LeftUp or LeftDoubleClick)
                source.Dispatcher.InvokeAsync(() => { if (Registered) restore(); });
            else if (action == ContextMenu || (!v4 && action == RightUp))
            {
                var pos = new NativePoint { X = unchecked((short)wParam.ToInt64()), Y = unchecked((short)(wParam.ToInt64() >> 16)) };
                if (!v4 || (pos.X == -1 && pos.Y == -1)) GetCursorPos(out pos);
                source.Dispatcher.InvokeAsync(() => OpenMenu(pos));
            }
        }
        return IntPtr.Zero;
    }
    private void OpenMenu(NativePoint pos)
    {
        if (!Registered || menuOpen || disposed) return;
        var menu = CreatePopupMenu();
        if (menu == IntPtr.Zero) { restore(); return; }
        menuOpen = true;
        uint selected;
        try
        {
            AppendMenu(menu, 0, 1, "打开 EP1Kit");
            SetMenuDefaultItem(menu, 1, 0);
            AppendMenu(menu, 0x0800, 0, null);
            bool locked = busy();
            AppendMenu(menu, locked ? 1u : 0u, 2, locked ? "操作进行中，暂不能退出" : "退出程序");
            SetForegroundWindow(handle);
            selected = TrackPopupMenuEx(menu, 0x100 | 0x02 | 0x20, pos.X, pos.Y, handle, IntPtr.Zero);
            PostMessage(handle, 0, IntPtr.Zero, IntPtr.Zero);
        }
        finally { DestroyMenu(menu); menuOpen = false; }
        if (!Registered) return;
        if (selected == 1) restore();
        if (selected == 2 && !busy()) exit();
    }
    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        Remove();
        if (!source.IsDisposed) source.RemoveHook(Hook);
    }
}

public partial class MainWindow
{
    private SystemTray? tray;
    private bool fromTrayExit;
    private void HideToTray()
    {
        if (closed || exitApproved || !IsVisible) return;
        try
        {
            tray ??= new SystemTray(this, RestoreFromTray, ExitFromTray, () => working);
            if (!tray.Register()) throw new InvalidOperationException("系统托盘暂时不可用，请稍后重试。");
            Hide();
        }
        catch (Exception e)
        {
            tray?.Remove();
            if (!IsVisible && !closed) Show();
            Toast("未能收起到系统托盘。" + App.ErrorMessage(e), true);
        }
    }
    internal void RestoreFromTray()
    {
        if (closed || exitApproved) return;
        if (WindowState == WindowState.Minimized) WindowState = restoreState;
        if (!IsVisible) Show();
        tray?.Remove();
        if (ShowActivated) Activate();
        if (OnTerminalPage) FocusTerminal();
    }
    private void ExitFromTray()
    {
        if (closed || exitApproved || working) return;
        if (LiveTerminalCount>0)
        {
            RestoreFromTray();
            fromTrayExit=true;
            try { Close(); }
            finally { fromTrayExit=false; }
            return;
        }
        if (dirtyConfig)
        {
            RestoreFromTray();
            if (!ConfirmLeave()) return;
        }
        exitApproved = true;
        Close();
    }
}

