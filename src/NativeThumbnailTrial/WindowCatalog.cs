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

    static Candidate Remember(Candidate candidate)
    {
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

    internal static bool IsSame(IntPtr window, string caption, WindowScan scan = null)
    {
        Candidate observed;
        lock (Gate)
        {
            if (!Observed.TryGetValue(window, out observed)) return false;
        }
        if (!Fresh(observed, Stopwatch.GetTimestamp()) ||
            !String.Equals(observed.Caption, caption, StringComparison.Ordinal)) return false;
        // Click-time validation must use a new enumeration and must not refresh
        // the observed lifetime it is validating.
        var query = new CaptionBatch();
        query.Request(caption);
        if (!query.Scan(scan ?? ScanWindows, null)) return false;
        var current = query.Unique(caption);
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

    internal delegate bool WindowScan(CaptionBatch query, Func<bool> current);

    // One short-lived query per uncached popup. Never retain unrelated window
    // titles. Rejection is sticky, including when an unreadable match came first.
    internal sealed class CaptionBatch
    {
        static readonly Candidate Ambiguous = new Candidate();
        readonly Dictionary<string, Candidate> matches = new Dictionary<string, Candidate>(StringComparer.Ordinal);
        readonly HashSet<int> lengths = new HashSet<int>();
        Dictionary<IntPtr, string> windowTitles;
        int requested;
        long captured;
        internal int BufferSize { get; private set; }

        internal void Request(string caption)
        {
            if (!ValidCaption(caption)) return;
            Candidate previous;
            if (matches.TryGetValue(caption, out previous))
            {
                if (previous != Ambiguous) requested--;
                matches[caption] = Ambiguous;
                return;
            }
            matches.Add(caption, null);
            requested++;
            lengths.Add(caption.Length);
            // One spare character distinguishes a truncated prefix from an exact match.
            BufferSize = Math.Max(BufferSize, caption.Length + 2);
        }

        internal bool WantsLength(int length) { return lengths.Contains(length); }

        internal bool Wants(string caption)
        {
            Candidate previous;
            return caption != null && matches.TryGetValue(caption, out previous) && previous != Ambiguous;
        }

        internal void Record(Candidate candidate)
        {
            Candidate previous;
            if (candidate.Caption == null || !matches.TryGetValue(candidate.Caption, out previous)) return;
            if (previous != null || !candidate.IdentityReadable)
            {
                matches[candidate.Caption] = Ambiguous;
                return;
            }

            // Reject both titles before either can update lifetime observations.
            // Cached frames can then only copy already unique HWNDs or drop them.
            if (windowTitles != null)
            {
                string other;
                if (windowTitles.TryGetValue(candidate.Window, out other))
                {
                    matches[other] = matches[candidate.Caption] = Ambiguous;
                    return;
                }
                windowTitles.Add(candidate.Window, candidate.Caption);
            }
            matches[candidate.Caption] = candidate;
        }

        internal bool Scan(WindowScan enumerate, Func<bool> current)
        {
            if (requested == 0) return true;
            if (requested > 1) windowTitles = new Dictionary<IntPtr, string>(requested);
            if ((current != null && !current()) || !enumerate(this, current) || (current != null && !current()))
                return false;
            captured = Stopwatch.GetTimestamp();
            return true;
        }

        internal Candidate Unique(string caption)
        {
            Candidate candidate;
            if (captured == 0 || caption == null || !matches.TryGetValue(caption, out candidate) ||
                candidate == null || candidate == Ambiguous) return null;
            candidate.Captured = captured;
            return candidate;
        }

        internal Candidate Resolve(string caption) { return Remember(Unique(caption)); }
    }

    internal static bool ScanWindows(CaptionBatch query, Func<bool> current)
    {
        IVirtualDesktopManager desktops = null;
        try
        {
            desktops = (IVirtualDesktopManager)Activator.CreateInstance(Type.GetTypeFromCLSID(DesktopManagerClass));
            var buffer = new StringBuilder(query.BufferSize);
            return EnumWindows(delegate(IntPtr window, IntPtr data)
            {
                if (current != null && !current()) return false;
                int length = GetWindowText(window, buffer, buffer.Capacity);
                if (!query.WantsLength(length)) return true;
                string caption = buffer.ToString();
                if (!query.Wants(caption) || !IsTaskWindow(window)) return true;
                int cloaked;
                if (DwmGetWindowAttribute(window, 14, out cloaked, sizeof(int)) != 0)
                    query.Record(new Candidate { Caption = caption });
                else if (cloaked == 0)
                {
                    bool onDesktop;
                    if (desktops.IsWindowOnCurrentVirtualDesktop(window, out onDesktop) != 0)
                        query.Record(new Candidate { Caption = caption });
                    else if (onDesktop)
                        query.Record(ReadIdentity(window, caption, desktops));
                }
                return true;
            }, IntPtr.Zero);
        }
        catch (COMException) { return false; }
        catch (InvalidCastException) { return false; }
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
