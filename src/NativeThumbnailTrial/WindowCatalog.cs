using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using ProcessFileTime = TaskbarSelect.NativeProcessIdentity.FileTime;

internal static class WindowCatalog
{
    const int MaxCaption = 1024;
    const uint QueryProcess = 0x1000;
    static readonly Guid DesktopManagerClass = new Guid("AA509086-5CA9-4C25-8F95-589D3C07B48A");
    static readonly object Gate = new object();
    static readonly Dictionary<IntPtr, Candidate> Observed = new Dictionary<IntPtr, Candidate>();
    static readonly long ObservationLifetime = Stopwatch.Frequency * 5;

    internal sealed class Candidate
    {
        internal IntPtr Window;
        internal uint Process, Thread;
        internal long Started, Captured;
        internal string Caption, ClassName;
        internal bool IdentityReadable;
    }

    internal static Candidate ResolveCandidate(string caption)
    {
        var candidate = Find(caption);
        if (candidate == null) return null;
        lock (Gate)
        {
            Candidate previous;
            if (Observed.TryGetValue(candidate.Window, out previous) &&
                Fresh(previous, candidate.Captured) && !SameLifetime(previous, candidate))
                return null;
            if (Observed.Count >= 64)
            {
                var expired = new List<IntPtr>();
                foreach (var item in Observed)
                    if (!Fresh(item.Value, candidate.Captured)) expired.Add(item.Key);
                foreach (var window in expired) Observed.Remove(window);
                if (Observed.Count >= 64 && !Observed.ContainsKey(candidate.Window)) return null;
            }
            Observed[candidate.Window] = candidate;
        }
        return candidate;
    }

    internal static bool IsSame(IntPtr window, string caption)
    {
        Candidate observed;
        lock (Gate)
        {
            if (!Observed.TryGetValue(window, out observed)) return false;
        }
        if (!Fresh(observed, Stopwatch.GetTimestamp()) ||
            !String.Equals(observed.Caption, caption, StringComparison.Ordinal)) return false;
        var current = Find(caption);
        return current != null && Fresh(observed, Stopwatch.GetTimestamp()) &&
            SameLifetime(observed, current);
    }

    static bool Fresh(Candidate observed, long now)
    {
        return now - observed.Captured < ObservationLifetime;
    }

    internal static bool SameLifetime(Candidate first, Candidate second)
    {
        return first.Window == second.Window && first.Process == second.Process && first.Thread == second.Thread &&
            first.Started > 0 && first.Started == second.Started &&
            String.Equals(first.ClassName, second.ClassName, StringComparison.Ordinal);
    }

    internal static string AppLabel(IntPtr window)
    {
        uint pid;
        if (GetWindowThreadProcessId(window, out pid) == 0) return "unknown";
        IntPtr process = OpenProcess(QueryProcess, false, pid);
        if (process == IntPtr.Zero) return "unknown";
        try { return SanitizeLabel(ExecutableName(ReadProcessPath(process))); }
        finally { CloseHandle(process); }
    }

    internal static string SanitizeLabel(string name)
    {
        var label = new StringBuilder(32);
        foreach (char ch in name)
        {
            if (label.Length == 32) break;
            if ((ch >= 'a' && ch <= 'z') || (ch >= 'A' && ch <= 'Z') ||
                (ch >= '0' && ch <= '9') || ch == '-' || ch == '_') label.Append(ch);
        }
        return label.Length > 0 ? label.ToString() : "unknown";
    }

    static string ExecutableName(string path)
    {
        return Path.GetFileNameWithoutExtension(path) ?? "";
    }

    internal static bool ValidCaption(string caption)
    {
        if (String.IsNullOrWhiteSpace(caption) || caption.Length >= MaxCaption) return false;
        foreach (char ch in caption)
            if (Char.IsControl(ch)) return false;
        return true;
    }

    // The caller supplies the caption of a verified native thumbnail card.
    internal static Candidate Choose(IEnumerable<Candidate> candidates, string caption)
    {
        if (!ValidCaption(caption)) return null;
        Candidate match = null;
        foreach (var candidate in candidates)
        {
            if (!String.Equals(candidate.Caption, caption, StringComparison.Ordinal)) continue;
            if (!candidate.IdentityReadable || match != null) return null;
            match = candidate;
        }
        return match;
    }

    static Candidate Find(string caption)
    {
        if (!ValidCaption(caption)) return null;
        IVirtualDesktopManager desktops = null;
        try
        {
            desktops = (IVirtualDesktopManager)Activator.CreateInstance(Type.GetTypeFromCLSID(DesktopManagerClass));
            var candidates = new List<Candidate>();
            var buffer = new StringBuilder(caption.Length + 2);
            if (!EnumWindows(delegate(IntPtr window, IntPtr data)
            {
                if (GetWindowText(window, buffer, buffer.Capacity) == caption.Length &&
                    String.Equals(buffer.ToString(), caption, StringComparison.Ordinal) &&
                    IsTaskWindow(window))
                {
                    bool current;
                    int cloaked;
                    int cloakResult = DwmGetWindowAttribute(window, 14, out cloaked, sizeof(int));
                    if (cloakResult != 0)
                    {
                        candidates.Add(new Candidate { Caption = caption });
                    }
                    else if (cloaked == 0)
                    {
                        int desktopResult = desktops.IsWindowOnCurrentVirtualDesktop(window, out current);
                        if (desktopResult != 0)
                            candidates.Add(new Candidate { Caption = caption });
                        else if (current)
                            candidates.Add(ReadIdentity(window, caption, desktops));
                    }
                }
                return true;
            }, IntPtr.Zero)) return null;
            var selected = Choose(candidates, caption);
            if (selected == null) return null;
            selected.Captured = Stopwatch.GetTimestamp();
            return selected;
        }
        catch (COMException) { return null; }
        catch (InvalidCastException) { return null; }
        finally { if (desktops != null) Marshal.ReleaseComObject(desktops); }
    }

    static bool IsTaskWindow(IntPtr window)
    {
        if (!IsWindowVisible(window) || !IsWindowEnabled(window) || window == GetShellWindow() ||
            GetAncestor(window, 2) != window || GetWindow(window, 4) != IntPtr.Zero) return false;
        return (GetWindowLongPtr(window, -20).ToInt64() & (0x80L | 0x08000000L)) == 0;
    }

    static Candidate ReadIdentity(IntPtr window, string caption, IVirtualDesktopManager desktops)
    {
        var result = new Candidate { Window = window, Caption = caption };
        result.Thread = GetWindowThreadProcessId(window, out result.Process);
        if (result.Thread == 0 || result.Process == 0) return result;
        var className = new StringBuilder(256);
        if (GetClassName(window, className, className.Capacity) == 0) return result;
        result.ClassName = className.ToString();
        if (result.ClassName == "Shell_TrayWnd" || result.ClassName == "Shell_SecondaryTrayWnd" ||
            result.ClassName == "Progman" || result.ClassName == "WorkerW" ||
            result.ClassName == "MultitaskingViewFrame" || result.ClassName == "XamlExplorerHostIslandWindow")
        {
            result.Caption = null;
            return result;
        }

        IntPtr process = OpenProcess(QueryProcess, false, result.Process);
        if (process == IntPtr.Zero) return result;
        try
        {
            ProcessFileTime created, exited, kernel, user;
            if (!GetProcessTimes(process, out created, out exited, out kernel, out user)) return result;
            result.Started = TaskbarSelect.NativeProcessIdentity.CreationTicks(created);
            uint currentPid;
            int cloaked;
            bool current;
            var title = new StringBuilder(caption.Length + 2);
            result.IdentityReadable = result.Started > 0 &&
                GetWindowThreadProcessId(window, out currentPid) == result.Thread &&
                currentPid == result.Process && IsTaskWindow(window) &&
                DwmGetWindowAttribute(window, 14, out cloaked, sizeof(int)) == 0 && cloaked == 0 &&
                desktops.IsWindowOnCurrentVirtualDesktop(window, out current) == 0 && current &&
                GetWindowText(window, title, title.Capacity) == caption.Length &&
                String.Equals(title.ToString(), caption, StringComparison.Ordinal);
            return result;
        }
        finally { CloseHandle(process); }
    }

    static string ReadProcessPath(IntPtr process)
    {
        var path = new StringBuilder(1024);
        uint length = (uint)path.Capacity;
        return QueryFullProcessImageName(process, 0, path, ref length) ? path.ToString() : "";
    }

    [ComImport, Guid("A5CD92FF-29BE-454C-8D04-D82879FB3F1B"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IVirtualDesktopManager
    {
        [PreserveSig] int IsWindowOnCurrentVirtualDesktop(IntPtr window, [MarshalAs(UnmanagedType.Bool)] out bool current);
    }

    delegate bool WindowVisitor(IntPtr window, IntPtr data);
    [DllImport("user32.dll")] static extern bool EnumWindows(WindowVisitor visitor, IntPtr data);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32.dll")] static extern bool IsWindowEnabled(IntPtr window);
    [DllImport("user32.dll")] static extern IntPtr GetShellWindow();
    [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr window, uint flags);
    [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr window, uint command);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] static extern IntPtr GetWindowLongPtr(IntPtr window, int index);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr window, out uint process);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr window, StringBuilder text, int size);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr window, StringBuilder text, int size);
    [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr window, uint attr, out int value, int size);
    [DllImport("kernel32.dll")] static extern IntPtr OpenProcess(uint rights, bool inherit, uint process);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr handle);
    [DllImport("kernel32.dll")] static extern bool GetProcessTimes(IntPtr handle, out ProcessFileTime created, out ProcessFileTime exited, out ProcessFileTime kernel, out ProcessFileTime user);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool QueryFullProcessImageName(IntPtr process, uint flags, StringBuilder path, ref uint size);
}
