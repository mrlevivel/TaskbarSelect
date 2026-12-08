using System;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;

internal static class NativeTaskbar
{
    [StructLayout(LayoutKind.Sequential)] internal struct Pixel { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] struct Box { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] internal struct MousePacket
    { public Pixel Position; public uint Data, Flags, Time; public UIntPtr Extra; }
    [StructLayout(LayoutKind.Sequential)] struct Gui
    { public int Size, Flags; public IntPtr Active, Focus, Capture, Menu, Move, Caret; public Box CaretRect; }
    internal delegate IntPtr MouseProc(int code,IntPtr message,IntPtr data);
    internal delegate void WinEvent(IntPtr hook,uint evt,IntPtr window,int obj,int child,uint thread,uint time);
    [DllImport("user32")] internal static extern bool SetProcessDpiAwarenessContext(IntPtr mode);
    [DllImport("user32")] internal static extern IntPtr SetWindowsHookEx(int id,MouseProc proc,IntPtr module,uint thread);
    [DllImport("user32")] internal static extern bool UnhookWindowsHookEx(IntPtr hook);
    [DllImport("user32")] internal static extern IntPtr CallNextHookEx(IntPtr hook,int code,IntPtr message,IntPtr data);
    [DllImport("user32")] internal static extern IntPtr SetWinEventHook(uint first,uint last,IntPtr mod,WinEvent callback,uint pid,uint tid,uint flags);
    [DllImport("user32")] internal static extern bool UnhookWinEvent(IntPtr hook);
    [DllImport("kernel32",CharSet=CharSet.Unicode)] internal static extern IntPtr GetModuleHandle(string name);
    [DllImport("user32")] internal static extern IntPtr GetForegroundWindow();
    [DllImport("user32")] internal static extern bool GetCursorPos(out Pixel point);
    [DllImport("user32",CharSet=CharSet.Unicode)] internal static extern IntPtr FindWindow(string cls,string title);
    [DllImport("user32",CharSet=CharSet.Unicode)] static extern IntPtr FindWindowEx(IntPtr parent,IntPtr after,string cls,string title);
    [DllImport("user32",CharSet=CharSet.Unicode)] static extern int GetClassName(IntPtr window,StringBuilder name,int length);
    [DllImport("user32")] internal static extern uint GetWindowThreadProcessId(IntPtr window,out uint pid);
    [DllImport("user32")] static extern IntPtr WindowFromPoint(Pixel point);
    [DllImport("user32")] internal static extern bool IsChild(IntPtr parent,IntPtr child);
    [DllImport("user32")] static extern bool GetWindowRect(IntPtr window,out Box box);
    [DllImport("user32")] internal static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32")] static extern IntPtr MonitorFromWindow(IntPtr window,uint flags);
    [DllImport("user32")] static extern short GetAsyncKeyState(int key);
    [DllImport("user32")] static extern bool GetGUIThreadInfo(uint thread,ref Gui state);
    [StructLayout(LayoutKind.Sequential)] struct LastInput { public uint Size,Time; }
    [DllImport("user32")] static extern bool GetLastInputInfo(ref LastInput state);
    internal static uint InputTime() { var last=new LastInput{Size=8}; return GetLastInputInfo(ref last)?last.Time:0; }
    internal static uint Owner(IntPtr h) { uint pid; GetWindowThreadProcessId(h,out pid); return pid; }
    internal static Rect Bounds(IntPtr h)
    {
        Box b;
        return GetWindowRect(h,out b) && b.Right>b.Left && b.Bottom>b.Top ?
            new Rect(b.Left,b.Top,b.Right-b.Left,b.Bottom-b.Top) : Rect.Empty;
    }
    internal static bool Inside(Rect r,Pixel p)
    { return !r.IsEmpty && p.X>=r.Left && p.X<r.Right && p.Y>=r.Top && p.Y<r.Bottom; }
    internal static bool Near(Rect a,Rect b)
    { return !a.IsEmpty && !b.IsEmpty && Math.Abs(a.Left-b.Left)<=2 && Math.Abs(a.Top-b.Top)<=2 &&
        Math.Abs(a.Right-b.Right)<=2 && Math.Abs(a.Bottom-b.Bottom)<=2; }
    internal static bool OnWindow(IntPtr h,Pixel p)
    { var hit=WindowFromPoint(p); return h!=IntPtr.Zero && (hit==h || IsChild(h,hit)); }
    internal static bool PopupClass(IntPtr h)
    {
        var name=new StringBuilder(96);
        return GetClassName(h,name,name.Capacity)>0 && name.ToString()=="XamlExplorerHostIslandWindow";
    }
    internal static IntPtr Popup(IntPtr bar,uint shell,Pixel p)
    {
        var monitor=MonitorFromWindow(bar,0);
        IntPtr found=IntPtr.Zero; bool ambiguous=false;
        foreach(var parent in new[]{IntPtr.Zero,bar})
        {
            IntPtr h=IntPtr.Zero;
            for(int i=0;i<32;i++)
            {
                h=FindWindowEx(parent,h,"XamlExplorerHostIslandWindow",null);
                if(h==IntPtr.Zero) break;
                if(!IsWindowVisible(h) || Owner(h)!=shell || MonitorFromWindow(h,0)!=monitor || Bounds(h).IsEmpty) continue;
                if(OnWindow(h,p)) return h;
                if(found!=IntPtr.Zero && h!=found) ambiguous=true;
                found=h;
            }
        }
        return ambiguous?IntPtr.Zero:found;
    }
    internal static bool ClearGesture()
    {
        foreach(int key in new[]{1,4,5,6,16,17,18,91,92}) if(GetAsyncKeyState(key)<0) return false;
        var gui=new Gui{Size=Marshal.SizeOf(typeof(Gui))};
        return GetGUIThreadInfo(0,ref gui) && gui.Capture==IntPtr.Zero && (gui.Flags&0x1c)==0;
    }
}
