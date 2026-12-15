using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace TaskbarSelect
{
    internal static class WindowShelfCatalog
    {
        delegate bool WindowCallback(IntPtr window, IntPtr data);
        [DllImport("user32.dll")] static extern bool EnumWindows(WindowCallback callback, IntPtr data);
        [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr window, uint command);
        [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr window, uint flags);
        [DllImport("user32.dll", EntryPoint = "GetWindowLongW")] static extern int GetWindowLong(IntPtr window, int index);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr window, StringBuilder text, int count);
        [DllImport("user32.dll")] static extern bool IsIconic(IntPtr window);
        [DllImport("user32.dll")] static extern bool IsZoomed(IntPtr window);
        [DllImport("user32.dll")] static extern bool IsWindowEnabled(IntPtr window);
        [DllImport("user32.dll")] static extern bool GetWindowPlacement(IntPtr window, ref WindowHistory.Placement placement);
        [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr window, uint attribute, out int value, int size);
        [DllImport("kernel32.dll")] static extern IntPtr OpenProcess(uint access, bool inherit, uint process);
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr handle);
        [DllImport("kernel32.dll")] static extern uint GetCurrentProcessId();
        [DllImport("kernel32.dll")] static extern bool GetProcessTimes(IntPtr handle, out long created, out long exited, out long kernel, out long user);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr SendMessageTimeout(IntPtr window, uint message, IntPtr wparam, IntPtr lparam, uint flags, uint timeout, out IntPtr result);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr SendMessageTimeout(IntPtr window, uint message, IntPtr wparam, StringBuilder text, uint flags, uint timeout, out IntPtr result);
        [DllImport("user32.dll", EntryPoint = "GetClassLongPtrW")] static extern IntPtr GetClassLongPtr(IntPtr window, int index);
        [DllImport("user32.dll", EntryPoint = "GetClassLongW")] static extern uint GetClassLong(IntPtr window, int index);
        static readonly uint ownProcess = GetCurrentProcessId();
        // Test-only scope. No captions, app keys, paths or foreign data are retained.
        [ThreadStatic] internal static IntPtr TraceOwnedWindow;
        [ThreadStatic] internal static string OwnedWindowTrace;
        static bool TraceOwned(IntPtr hwnd, string stage, bool success)
        {
            if (hwnd != IntPtr.Zero && hwnd == TraceOwnedWindow) {
                uint process;
                if (Native.GetWindowThreadProcessId(hwnd, out process) != 0 && process == ownProcess) {
                    string entry = stage + "=" + success;
                    if (String.IsNullOrEmpty(OwnedWindowTrace)) OwnedWindowTrace = entry;
                    else if (OwnedWindowTrace.Length + entry.Length + 1 <= 2048) OwnedWindowTrace += ";" + entry;
                } else {
                    // Loss of proof stops observation without retaining foreign identity.
                    const string lost = ";trace.ownedProof=False";
                    string previous = OwnedWindowTrace ?? "";
                    OwnedWindowTrace = previous.Substring(0, Math.Min(previous.Length, 2048 - lost.Length)) + lost;
                    TraceOwnedWindow = IntPtr.Zero;
                }
            }
            return success;
        }

        static bool VisibleApp(IntPtr hwnd) { return EligibleApp(hwnd, false); }
        static bool EligibleApp(IntPtr hwnd, bool tracked)
        {
            if (!Native.IsWindow(hwnd)) return TraceOwned(hwnd, "eligible.window", false);
            if (!Native.IsWindowVisible(hwnd) && !(tracked && IsIconic(hwnd))) return TraceOwned(hwnd, "eligible.visible", false);
            if (GetAncestor(hwnd, 2) != hwnd) return TraceOwned(hwnd, "eligible.root", false);
            if (hwnd == Native.GetShellWindow()) return TraceOwned(hwnd, "eligible.notShell", false);
            uint pid;
            if (Native.GetWindowThreadProcessId(hwnd, out pid) == 0 || pid == 0) return TraceOwned(hwnd, "eligible.process", false);
            // Our full-size peek must not be mistaken for a fullscreen app that suppresses the shelf.
            if (pid == ownProcess && (GetWindowLong(hwnd, -20) & 0x08000000) != 0) return TraceOwned(hwnd, "eligible.ownNoActivate", false);
            int cloaked;
            if (DwmGetWindowAttribute(hwnd, 14, out cloaked, sizeof(int)) != 0) return TraceOwned(hwnd, "eligible.cloakRead", false);
            if (cloaked != 0) return TraceOwned(hwnd, "eligible.notCloaked", false);
            var name = new StringBuilder(256);
            Native.GetClassName(hwnd, name, name.Capacity);
            return TraceOwned(hwnd, "eligible.class", !new[] { "Shell_TrayWnd", "Shell_SecondaryTrayWnd", "Progman", "WorkerW", "MultitaskingViewFrame" }.Contains(name.ToString()));
        }
        internal static bool IsTaskbarCandidate(IntPtr hwnd)
        {
            // Resolve an app's taskbar windows without counting its shell/helper windows.
            // Titles and fullscreen policy belong to later selection/movement checks.
            return EligibleApp(hwnd, false) && WindowShelfPolicy.TaskSwitchable(true, GetWindow(hwnd, 4) != IntPtr.Zero,
                IsWindowEnabled(hwnd), GetWindowLong(hwnd, -20), false, false, true, true);
        }
        static bool Monitor(IntPtr hwnd, out Native.MonitorInfo info)
        {
            info = new Native.MonitorInfo { Size = Marshal.SizeOf(typeof(Native.MonitorInfo)) };
            return Native.GetMonitorInfo(Native.MonitorFromWindow(hwnd, 2), ref info);
        }
        internal static bool IsFullscreen(IntPtr hwnd)
        {
            if (IsIconic(hwnd)) return false;
            Native.Rect rect; Native.MonitorInfo monitor;
            if (!Monitor(hwnd, out monitor) || !Native.GetWindowRect(hwnd, out rect)) return true;
            int style = GetWindowLong(hwnd, -16);
            return WindowShelfPolicy.Fullscreen(Rectangle.FromLTRB(rect.Left, rect.Top, rect.Right, rect.Bottom),
                Rectangle.FromLTRB(monitor.Monitor.Left, monitor.Monitor.Top, monitor.Monitor.Right, monitor.Monitor.Bottom),
                false, IsZoomed(hwnd), (style & 0x00C00000) != 0, style);
        }
        // Occupancy and movement have different minimized semantics. An iconic
        // fullscreen app does not cover a monitor, but restoring it during a move
        // must still require the opt-in and use full monitor bounds.
        internal static bool IsFullscreenForMovement(IntPtr hwnd)
        {
            bool fullscreen; Native.Rect bounds;
            bool read = TryReadFullscreenMovement(hwnd, out fullscreen, out bounds);
            TraceOwned(hwnd, "fullscreen.read", read);
            return !read || fullscreen;
        }
        internal static bool TryReadFullscreenMovement(IntPtr hwnd, out bool fullscreen, out Native.Rect bounds)
        {
            fullscreen = false; bounds = new Native.Rect();
            Native.MonitorInfo monitor;
            if (!Monitor(hwnd, out monitor)) return false;
            int style = GetWindowLong(hwnd, -16); bool maximized = IsZoomed(hwnd);
            if (IsIconic(hwnd)) {
                var placement = new WindowHistory.Placement { Length = Marshal.SizeOf(typeof(WindowHistory.Placement)) };
                if (!GetWindowPlacement(hwnd, ref placement) || !FullscreenMovePolicy.TryRestoreBounds(placement.NormalPosition,
                    monitor, (GetWindowLong(hwnd, -20) & 0x80) != 0, out bounds)) return false;
                maximized = (placement.Flags & 2) != 0;
                // A maximized popup can retain a smaller floating restore rect.
                // Its fullscreen max bounds are app-defined, so that rectangle
                // cannot authorize either ordinary movement or invented Undo
                // bounds. Restore the app visibly first, then retry the move.
                // Ordinary captioned/custom-caption desktop maximization is known.
                var full = Rectangle.FromLTRB(monitor.Monitor.Left, monitor.Monitor.Top, monitor.Monitor.Right, monitor.Monitor.Bottom);
                if (maximized && WindowShelfPolicy.Fullscreen(full, full, false, true, (style & 0x00C00000) != 0, style)) return false;
            } else if (!Native.GetWindowRect(hwnd, out bounds)) return false;
            fullscreen = WindowShelfPolicy.Fullscreen(Rectangle.FromLTRB(bounds.Left, bounds.Top, bounds.Right, bounds.Bottom),
                Rectangle.FromLTRB(monitor.Monitor.Left, monitor.Monitor.Top, monitor.Monitor.Right, monitor.Monitor.Bottom),
                false, maximized, (style & 0x00C00000) != 0, style);
            return true;
        }
        internal static bool DestinationFullscreen(Display target)
        {
            bool found = false;
            bool enumerated = EnumWindows(delegate(IntPtr hwnd, IntPtr unused) {
                Native.MonitorInfo monitor;
                if (VisibleApp(hwnd) && !IsIconic(hwnd) && Monitor(hwnd, out monitor) &&
                    String.Equals(monitor.Device, target.Device, StringComparison.OrdinalIgnoreCase) && IsFullscreen(hwnd)) {
                    found = true; return false;
                }
                return true;
            }, IntPtr.Zero);
            return found || !enumerated;
        }
        static long Started(uint pid)
        {
            IntPtr process = OpenProcess(0x1000, false, pid);
            if (process == IntPtr.Zero) return 0;
            try {
                long created, exited, kernel, user;
                return GetProcessTimes(process, out created, out exited, out kernel, out user) ? DateTime.FromFileTimeUtc(created).Ticks : 0;
            } finally { CloseHandle(process); }
        }
        internal static bool TryReadWindow(IntPtr hwnd, out ShelfWindow window)
        { return ReadCandidate(hwnd, false, out window); }
        internal static bool TryReadWindow(IntPtr hwnd, bool allowFullscreen, out ShelfWindow window)
        { return ReadCandidate(hwnd, false, out window, allowFullscreen); }
        internal static bool TryReadTrackedWindow(ShelfWindow expected, out ShelfWindow window, out bool iconic)
        {
            iconic = false;
            // Session recovery authority survives a fullscreen option change;
            // the final selection and shared mover apply the current policy.
            if (!ReadCandidate(expected.Handle, true, out window, true) || !WindowShelfPolicy.SameWindow(expected, window)) return false;
            iconic = IsIconic(expected.Handle);
            return Native.IsWindowVisible(expected.Handle) || iconic;
        }
        static bool ReadCandidate(IntPtr hwnd, bool tracked, out ShelfWindow window, bool allowFullscreen = false)
        {
            window = null;
            if (!EligibleApp(hwnd, tracked)) return TraceOwned(hwnd, "candidate.eligible", false);
            // Preserve the original left-to-right native argument evaluations.
            bool owned = GetWindow(hwnd, 4) != IntPtr.Zero;
            bool enabled = IsWindowEnabled(hwnd);
            int extendedStyle = GetWindowLong(hwnd, -20);
            bool fullscreen = IsFullscreenForMovement(hwnd);
            bool switchable = WindowShelfPolicy.TaskSwitchable(true, owned, enabled, extendedStyle, false, fullscreen, true, allowFullscreen);
            TraceOwned(hwnd, "switch.ownerAbsent", !owned);
            TraceOwned(hwnd, "switch.enabled", enabled);
            TraceOwned(hwnd, "switch.style", (extendedStyle & (0x80 | 0x08000000)) == 0);
            TraceOwned(hwnd, "switch.fullscreenAllowed", !fullscreen || allowFullscreen);
            if (!switchable) return TraceOwned(hwnd, "candidate.switchable", false);
            var placement = new WindowHistory.Placement { Length = Marshal.SizeOf(typeof(WindowHistory.Placement)) };
            if (!GetWindowPlacement(hwnd, ref placement)) return TraceOwned(hwnd, "placement.read", false);
            if (placement.NormalPosition.Right <= placement.NormalPosition.Left || placement.NormalPosition.Bottom <= placement.NormalPosition.Top)
                return TraceOwned(hwnd, "placement.positive", false);
            uint pid, after;
            if (Native.GetWindowThreadProcessId(hwnd, out pid) == 0) return TraceOwned(hwnd, "candidate.process", false);
            var title = new StringBuilder(4096);
            if (pid == ownProcess) {
                IntPtr length;
                if (SendMessageTimeout(hwnd, 0x000D, new IntPtr(title.Capacity), title, 0x0002 | 0x0020, 80, out length) == IntPtr.Zero)
                    return TraceOwned(hwnd, "title.owned80ms", false);
            } else if (GetWindowText(hwnd, title, title.Capacity) == 0) return TraceOwned(hwnd, "title.foreignRead", false);
            if (String.IsNullOrWhiteSpace(title.ToString())) return TraceOwned(hwnd, "title.nonempty", false);
            long started = Started(pid);
            var app = AppCatalog.ForWindow(hwnd);
            if (started == 0) return TraceOwned(hwnd, "identity.started", false);
            if (app == null) return TraceOwned(hwnd, "identity.app", false);
            if (String.IsNullOrWhiteSpace(app.Key)) return TraceOwned(hwnd, "identity.keyNonempty", false);
            if (Native.GetWindowThreadProcessId(hwnd, out after) == 0 || pid != after) return TraceOwned(hwnd, "final.process", false);
            if (!EligibleApp(hwnd, tracked)) return TraceOwned(hwnd, "final.eligible", false);
            if (Started(pid) != started) return TraceOwned(hwnd, "final.started", false);
            window = new ShelfWindow { Handle = hwnd, Process = pid, ProcessStarted = started, AppKey = app.Key,
                AppName = String.IsNullOrWhiteSpace(app.Name) ? "Application" : app.Name, Path = app.Path, Title = title.ToString() };
            return TraceOwned(hwnd, "candidate.selected", true);
        }
        internal static bool CanListOnTarget(IntPtr hwnd, Display target)
        {
            Native.MonitorInfo monitor, destination;
            return target != null && Native.IsWindow(hwnd) && Monitor(hwnd, out monitor) &&
                Native.TryMonitor(target.Device, out destination) && WindowShelfPolicy.CanListOnTarget(monitor.Device, destination.Device);
        }
        internal static bool TryReadSelection(ShelfWindow expected, Display target, List<AppRule> exclusions, out ShelfWindow current)
        { return TryReadSelection(expected, target, exclusions, null, out current); }
        internal static bool TryReadSelection(ShelfWindow expected, Display target, List<AppRule> exclusions, ShelfMinimizeRegistry minimized, out ShelfWindow current, bool allowFullscreen = false)
        {
            current = null;
            if (minimized != null) minimized.RemoveExcluded(exclusions);
            return expected != null && ((minimized != null && minimized.TryRead(expected, exclusions, out current)) ||
                TryReadWindow(expected.Handle, allowFullscreen, out current)) && WindowShelfPolicy.SameWindow(expected, current) &&
                !AppCatalog.Matches(exclusions ?? new List<AppRule>(), current.AppKey) &&
                (allowFullscreen || !IsFullscreenForMovement(current.Handle)) && CanListOnTarget(current.Handle, target);
        }
        internal static List<ShelfWindow> Read(Display target, List<AppRule> exclusions)
        { return Read(target, exclusions, delegate { return false; }); }
        internal static List<ShelfWindow> Read(Display target, List<AppRule> exclusions, Func<bool> cancelled)
        { return Read(target, exclusions, cancelled, null); }
        internal static List<ShelfWindow> Read(Display target, List<AppRule> exclusions, Func<bool> cancelled, ShelfMinimizeRegistry minimized,
            bool allowFullscreen = false, bool includeLifetimes = false)
        {
            var windows = new List<ShelfWindow>(); var elapsed = Stopwatch.StartNew(); bool stopped = false;
            var processStarts = new Dictionary<uint, long>();
            bool success = EnumWindows(delegate(IntPtr hwnd, IntPtr unused) {
                if (cancelled() || elapsed.ElapsedMilliseconds > 5000) { stopped = true; return false; }
                if (includeLifetimes) {
                    // Search's explicit new-window action must also exclude old
                    // hidden/cloaked/unreadable windows, not just eligible apps.
                    // These records carry no titles, paths or movement authority.
                    uint pid; Native.GetWindowThreadProcessId(hwnd, out pid);
                    long started = 0;
                    if (pid != 0 && !processStarts.TryGetValue(pid, out started)) {
                        started = Started(pid); processStarts[pid] = started;
                    }
                    windows.Add(new ShelfWindow { Handle = hwnd, Process = pid, ProcessStarted = started });
                }
                ShelfWindow window;
                if (CanListOnTarget(hwnd, target) && TryReadWindow(hwnd, allowFullscreen, out window) &&
                    !AppCatalog.Matches(exclusions ?? new List<AppRule>(), window.AppKey) && CanListOnTarget(hwnd, target)) windows.Add(window);
                return true;
            }, IntPtr.Zero);
            // Never present a silently truncated catalog; the next deliberate hover can retry.
            if (stopped || !success) throw new OperationCanceledException();
            if (minimized != null) {
                minimized.RemoveExcluded(exclusions);
                foreach (var expected in minimized.Snapshot()) {
                    if (cancelled() || elapsed.ElapsedMilliseconds > 5000) throw new OperationCanceledException();
                    ShelfWindow current;
                    if (minimized.TryRead(expected, exclusions, out current) && (allowFullscreen || !IsFullscreenForMovement(current.Handle)) && CanListOnTarget(current.Handle, target) &&
                        !windows.Any(w => w.Handle == current.Handle && !String.IsNullOrWhiteSpace(w.AppKey))) windows.Add(current);
                }
            }
            return windows;
        }
        internal static bool PreferCleanAppIcon(string path)
        {
            try {
                return !String.IsNullOrWhiteSpace(path) && System.IO.Path.IsPathRooted(path) &&
                    !path.StartsWith(@"\\", StringComparison.Ordinal) &&
                    String.Equals(System.IO.Path.GetFileName(path), "chrome.exe", StringComparison.OrdinalIgnoreCase);
            } catch (ArgumentException) { return false; }
        }
        internal static Bitmap ReadCleanAppIcon(string path, int pixels)
        {
            return PreferCleanAppIcon(path) ? ReadExecutableIcon(path, pixels) : null;
        }
        internal static Bitmap ReadExecutableIcon(string path, int pixels)
        {
            try {
                if (pixels < 1 || String.IsNullOrWhiteSpace(path) || !System.IO.Path.IsPathRooted(path) ||
                    path.StartsWith(@"\\", StringComparison.Ordinal) ||
                    !String.Equals(System.IO.Path.GetExtension(path), ".exe", StringComparison.OrdinalIgnoreCase)) return null;
                if (new System.IO.DriveInfo(System.IO.Path.GetPathRoot(path)).DriveType == System.IO.DriveType.Network) return null;
                using (var icon = Icon.ExtractAssociatedIcon(path)) {
                    if (icon == null) return null;
                    using (var bitmap = icon.ToBitmap()) return new Bitmap(bitmap, pixels, pixels);
                }
            } catch (ArgumentException) { return null; }
            catch (System.IO.IOException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
            catch (System.Security.SecurityException) { return null; }
            catch (System.ComponentModel.Win32Exception) { return null; }
            catch (ExternalException) { return null; }
        }
        internal static Bitmap ReadIcon(ShelfWindow window, int pixels)
        {
            uint pid; IntPtr icon = IntPtr.Zero;
            if (Native.GetWindowThreadProcessId(window.Handle, out pid) == 0 || pid != window.Process || Started(pid) != window.ProcessStarted) return null;
            // Chrome's group represents all its windows, not one profile's badged icon.
            var clean = ReadCleanAppIcon(window.Path, pixels);
            if (clean != null) return clean;
            foreach (int size in new[] { 1, 2, 0 }) {
                if (SendMessageTimeout(window.Handle, 0x007F, new IntPtr(size), IntPtr.Zero, 0x0002 | 0x0020, 35, out icon) == IntPtr.Zero) break;
                if (icon != IntPtr.Zero) break;
            }
            if (icon == IntPtr.Zero) icon = IntPtr.Size == 8 ? GetClassLongPtr(window.Handle, -14) : new IntPtr(unchecked((int)GetClassLong(window.Handle, -14)));
            if (icon == IntPtr.Zero) return null;
            try {
                using (var borrowed = Icon.FromHandle(icon))
                using (var copy = (Icon)borrowed.Clone())
                using (var bitmap = copy.ToBitmap()) return new Bitmap(bitmap, pixels, pixels);
            } catch (ArgumentException) { return null; }
            catch (System.Runtime.InteropServices.ExternalException) { return null; }
        }
    }

    // A request owns its images until the UI takes them. Cancellation also disposes late results.
    internal sealed class ShelfRequest : IDisposable
    {
        internal sealed class Result : IDisposable
        {
            internal List<List<ShelfWindow>> Groups;
            internal readonly Dictionary<string, Bitmap> Icons = new Dictionary<string, Bitmap>(StringComparer.OrdinalIgnoreCase);
            internal bool Failed;
            public void Dispose() { foreach (var icon in Icons.Values) icon.Dispose(); Icons.Clear(); }
        }
        readonly object gate = new object();
        internal readonly int Generation;
        internal volatile bool Cancelled;
        readonly WindowsFormsSynchronizationContext ui;
        readonly Action<ShelfRequest> ready;
        Result result;
        internal ShelfRequest(int generation, Action<ShelfRequest> ready = null)
        {
            Generation = generation;
            this.ready = ready;
            if (ready != null) ui = System.Threading.SynchronizationContext.Current as WindowsFormsSynchronizationContext;
        }
        internal void Complete(Result value)
        {
            lock (gate) {
                if (Cancelled) { value.Dispose(); return; }
                if (result != null) result.Dispose();
                result = value;
            }
            // Don't hold the result lock while posting. The periodic pointer
            // poll can still take the same result if the UI queue is unavailable.
            if (ui == null) return;
            try { ui.Post(delegate { if (!Cancelled) ready(this); }, null); }
            catch (System.ComponentModel.InvalidAsynchronousStateException) { }
            catch (InvalidOperationException) { }
        }
        internal Result Take() { lock (gate) { var value = result; result = null; return value; } }
        public void Dispose() { lock (gate) { Cancelled = true; if (result != null) result.Dispose(); result = null; } }
    }
}
