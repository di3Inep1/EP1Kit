using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

internal static class TrayProbe
{
    [StructLayout(LayoutKind.Sequential)]
    private struct Identifier { public uint Size; public IntPtr Hwnd; public uint Id; public Guid Guid; }
    [StructLayout(LayoutKind.Sequential)]
    private struct IconRect { public int Left, Top, Right, Bottom; }
    [DllImport("shell32.dll")] private static extern int Shell_NotifyIconGetRect(ref Identifier identifier, out IconRect rect);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool PostMessage(IntPtr hwnd, int msg, IntPtr wp, IntPtr lp);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int RegisterWindowMessage(string name);
    public static bool Registered(Window w)
    {
        var id = new Identifier { Size = (uint)Marshal.SizeOf<Identifier>(), Hwnd = new WindowInteropHelper(w).Handle, Id = 1 };
        var hr = Shell_NotifyIconGetRect(ref id, out var rect);
        Console.WriteLine($"tray rect query 0x{hr:X}, {rect.Right - rect.Left}x{rect.Bottom - rect.Top}");
        return hr >= 0;
    }
    public static void Click(Window w) => PostMessage(new WindowInteropHelper(w).Handle,0x8000+0x157, IntPtr.Zero, new IntPtr(0x10400));
    public static void ExplorerCreated(Window w) => PostMessage(new WindowInteropHelper(w).Handle,RegisterWindowMessage("TaskbarCreated"),IntPtr.Zero,IntPtr.Zero);
}

