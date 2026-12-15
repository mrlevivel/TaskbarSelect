using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace TaskbarSelect
{
    internal sealed class ShelfWindow
    {
        internal IntPtr Handle;
        internal uint Process;
        internal string AppKey, AppName, Title, Path;
        internal long ProcessStarted;
        internal IntPtr SelectionForeground;
        internal long SelectionTimestamp;
        internal ShelfSelectionOrigin SelectionOrigin;
        public override string ToString() { return String.IsNullOrWhiteSpace(Title) ? (AppName ?? "Application") : Title; }
    }

    internal enum ShelfLocalAction { Focus, Minimize, Restore }
    internal enum ShelfSelectionOrigin { DirectIcon, Chooser, ChooserFocusInPlace }

    // Session-only authority for a successful explicit local shelf minimize. No titles or history.
    internal sealed class ShelfMinimizeRegistry : IDisposable
    {
        internal const int Capacity = 64, GraceSeconds = 3;
        sealed class Entry
        {
            internal ShelfWindow Identity;
            internal long Requested;
            internal bool ObservedIconic, RestoreMaximized, RestoreRequested;
        }
        readonly object gate = new object();
        readonly List<Entry> entries = new List<Entry>();
        readonly Func<long> timestamp;
        bool disposed;
        internal ShelfMinimizeRegistry() : this(Stopwatch.GetTimestamp) { }
        internal ShelfMinimizeRegistry(Func<long> timestamp) { this.timestamp = timestamp; }
        static ShelfWindow Identity(ShelfWindow window)
        { return new ShelfWindow { Handle = window.Handle, Process = window.Process, ProcessStarted = window.ProcessStarted, AppKey = window.AppKey }; }
        internal void RecordSuccessfulMinimize(ShelfWindow window, bool restoreMaximized = false)
        {
            if (!WindowShelfPolicy.SameWindow(window, window)) return;
            lock (gate) {
                if (disposed) return;
                entries.RemoveAll(e => e.Identity.Handle == window.Handle);
                if (entries.Count == Capacity) entries.RemoveAt(0);
                entries.Add(new Entry { Identity = Identity(window), Requested = timestamp(), RestoreMaximized = restoreMaximized });
            }
        }
        internal void RemoveExcluded(List<AppRule> exclusions)
        {
            if (exclusions == null) return;
            lock (gate) entries.RemoveAll(e => AppCatalog.Matches(exclusions, e.Identity.AppKey));
        }
        internal ShelfWindow[] Snapshot()
        { lock (gate) return entries.Select(e => Identity(e.Identity)).ToArray(); }
        internal bool TryRead(ShelfWindow expected, List<AppRule> exclusions, out ShelfWindow current)
        {
            current = null;
            if (expected == null) return false;
            Entry entry;
            lock (gate) entry = entries.FirstOrDefault(e => WindowShelfPolicy.SameWindow(e.Identity, expected));
            if (entry == null) return false;
            ShelfWindow fresh; bool iconic;
            // Native calls run outside the lock; a concurrent clear/replacement wins below.
            bool valid = WindowShelfCatalog.TryReadTrackedWindow(entry.Identity, out fresh, out iconic) &&
                !AppCatalog.Matches(exclusions ?? new List<AppRule>(), entry.Identity.AppKey);
            lock (gate) {
                if (disposed || !entries.Contains(entry)) return false;
                long elapsed = timestamp() - entry.Requested;
                if (!valid || (!iconic && (entry.ObservedIconic || elapsed < 0 || elapsed > GraceSeconds * Stopwatch.Frequency))) {
                    entries.Remove(entry); return false;
                }
                if (iconic) entry.ObservedIconic = true;
                current = fresh; return true;
            }
        }
        internal bool RestoreMaximized(ShelfWindow expected, List<AppRule> exclusions)
        {
            ShelfWindow current;
            if (!TryRead(expected, exclusions, out current)) return false;
            lock (gate) return entries.Any(e => WindowShelfPolicy.SameWindow(e.Identity, current) && e.RestoreMaximized);
        }
        internal void RequestedRestore(ShelfWindow expected)
        {
            lock (gate) {
                var entry = entries.FirstOrDefault(e => WindowShelfPolicy.SameWindow(e.Identity, expected));
                if (entry != null) entry.RestoreRequested = true;
            }
        }
        internal void ObserveRestore(IntPtr window, List<AppRule> exclusions)
        {
            Entry entry;
            lock (gate) entry = entries.FirstOrDefault(e => e.Identity.Handle == window && e.RestoreRequested);
            if (entry == null) return;
            ShelfWindow current; bool iconic;
            bool restored = WindowShelfCatalog.TryReadTrackedWindow(entry.Identity, out current, out iconic) && !iconic &&
                !AppCatalog.Matches(exclusions ?? new List<AppRule>(), entry.Identity.AppKey);
            // EVENT_SYSTEM_MINIMIZEEND proves the queued native transition occurred,
            // including when no catalog read observed its intermediate iconic state.
            if (restored) lock (gate) entries.Remove(entry);
        }
        public void Dispose() { lock (gate) { disposed = true; entries.Clear(); } }
    }

    // Hidden sources can yield an empty DWM surface despite successful registration.
    // Keep their existing selectable icon fallback instead of displaying a blank preview.
    internal sealed class ShelfRecoveryThumbnailApi : IShelfThumbnailApi
    {
        readonly IShelfThumbnailApi native = new ShelfDwmApi();
        readonly Dictionary<IntPtr, IntPtr> sources = new Dictionary<IntPtr, IntPtr>();
        public int Register(IntPtr destination, IntPtr source, out IntPtr thumbnail)
        {
            thumbnail = IntPtr.Zero;
            if (!Native.IsWindowVisible(source)) return -1;
            int result = native.Register(destination, source, out thumbnail);
            if (result == 0 && thumbnail != IntPtr.Zero) sources[thumbnail] = source;
            return result;
        }
        bool Visible(IntPtr thumbnail)
        { IntPtr source; return sources.TryGetValue(thumbnail, out source) && Native.IsWindowVisible(source); }
        public int Query(IntPtr thumbnail, out Size size)
        { size = Size.Empty; return Visible(thumbnail) ? native.Query(thumbnail, out size) : -1; }
        public int Update(IntPtr thumbnail, Rectangle bounds, byte opacity)
        { return Visible(thumbnail) ? native.Update(thumbnail, bounds, opacity) : -1; }
        public void Unregister(IntPtr thumbnail) { sources.Remove(thumbnail); native.Unregister(thumbnail); }
    }

    internal static class WindowShelfPolicy
    {
        internal const int DefaultActivationWidth = 480, MinActivationWidth = 80, MaxActivationWidth = 960;
        internal const int DefaultActivationHeight = 6, MinActivationHeight = 1, MaxActivationHeight = 96;
        internal const int DefaultHoverDelayMs = 100, MinHoverDelayMs = 100, MaxHoverDelayMs = 1500;
        internal const int ActivationDepth = DefaultActivationHeight, ActivationPollIntervalMs = 50;
        internal static int ClampActivationWidth(int value) { return Math.Max(MinActivationWidth, Math.Min(MaxActivationWidth, value)); }
        internal static int ClampActivationHeight(int value) { return Math.Max(MinActivationHeight, Math.Min(MaxActivationHeight, value)); }
        internal static int ClampHoverDelayMs(int value) { return Math.Max(MinHoverDelayMs, Math.Min(MaxHoverDelayMs, value)); }
        internal static Rectangle Bounds(Display d) { return new Rectangle(d.X, d.Y, d.Width, d.Height); }
        internal static Rectangle Trigger(Display d)
        { return Trigger(d, DefaultActivationWidth); }
        internal static Rectangle Trigger(Display d, int activationWidth)
        { return Trigger(d, activationWidth, DefaultActivationHeight); }
        internal static Rectangle Trigger(Display d, int activationWidth, int activationHeight)
        {
            int width = Math.Min(ClampActivationWidth(activationWidth), d.Width);
            // A shared desktop seam does not stop the pointer like an outer
            // edge. Keep a reachable hover band entirely inside this monitor.
            int height = Math.Min(ClampActivationHeight(activationHeight), d.Height);
            return new Rectangle(d.X + (d.Width - width) / 2, d.Y + d.Height - height, width, height);
        }
        internal static bool SameTarget(Display a, Display b)
        {
            return a != null && b != null && !a.Primary && !b.Primary && !String.IsNullOrEmpty(a.Identity) &&
                String.Equals(a.Identity, b.Identity, StringComparison.OrdinalIgnoreCase) &&
                String.Equals(a.Device, b.Device, StringComparison.OrdinalIgnoreCase) && Bounds(a) == Bounds(b);
        }
        internal static bool SameWindow(ShelfWindow a, ShelfWindow b)
        {
            return a != null && b != null && a.Handle != IntPtr.Zero && a.Handle == b.Handle &&
                a.Process != 0 && a.Process == b.Process && a.ProcessStarted > 0 && a.ProcessStarted == b.ProcessStarted &&
                !String.IsNullOrEmpty(a.AppKey) && String.Equals(a.AppKey, b.AppKey, StringComparison.OrdinalIgnoreCase);
        }
        internal static bool CanListOnTarget(string source, string target)
        { return !String.IsNullOrWhiteSpace(source) && !String.IsNullOrWhiteSpace(target); }
        internal static ShelfLocalAction LocalAction(bool minimized, bool foreground, ShelfSelectionOrigin origin)
        { return minimized ? ShelfLocalAction.Restore : foreground && origin == ShelfSelectionOrigin.DirectIcon ? ShelfLocalAction.Minimize : ShelfLocalAction.Focus; }
        internal static bool FreshSelection(long captured, long now)
        { return captured > 0 && now >= captured && (now - captured) / (double)Stopwatch.Frequency <= 1; }
        internal static int Scale(int pixels, int dpi) { return (int)Math.Round(pixels * Math.Max(96, dpi) / 96.0); }
        internal static int Capacity(int width) { return Capacity(width, 96); }
        internal static int Capacity(int width, int dpi) { return Math.Max(1, Math.Min(10, (width - Scale(116, dpi)) / Scale(44, dpi))); }
        internal static Rectangle Fit(Display d, int width, int height, int bottom)
        {
            width = Math.Max(1, Math.Min(width, d.Width)); height = Math.Max(1, Math.Min(height, d.Height));
            return new Rectangle(d.X + (d.Width - width) / 2, Math.Max(d.Y, Math.Min(bottom - height, d.Y + d.Height - height)), width, height);
        }
        internal static List<List<ShelfWindow>> Group(IEnumerable<ShelfWindow> windows)
        {
            return windows.GroupBy(w => w.AppKey, StringComparer.OrdinalIgnoreCase)
                .OrderBy(g => g.First().AppName, StringComparer.CurrentCultureIgnoreCase)
                .Select(g => g.OrderBy(w => w.Title, StringComparer.CurrentCultureIgnoreCase).ToList()).ToList();
        }
        internal static bool AcceptResult(int expected, int current, bool disposed, bool eligible)
        { return expected == current && !disposed && eligible; }
        internal static bool DwellReady(long entered, long now, bool quiet, bool inside)
        { return DwellReady(entered, now, quiet, inside, DefaultHoverDelayMs); }
        internal static bool DwellReady(long entered, long now, bool quiet, bool inside, int hoverDelayMs)
        { return quiet && inside && now >= entered && now - entered >= ClampHoverDelayMs(hoverDelayMs); }
        internal static bool HideReady(long outside, long now)
        { return outside >= 0 && now >= outside && now - outside >= 400; }
        internal static bool Fullscreen(Rectangle window, Rectangle monitor, bool minimized, bool maximized, bool caption)
        {
            return !minimized && (!maximized || !caption) && window.Left <= monitor.Left + 2 && window.Top <= monitor.Top + 2 &&
                window.Right >= monitor.Right - 2 && window.Bottom >= monitor.Bottom - 2;
        }
        internal static bool Fullscreen(Rectangle window, Rectangle monitor, bool minimized, bool maximized, bool caption, int style)
        {
            // Custom-caption desktop apps still have native resize/maximize
            // controls. Their maximized work area can equal the whole monitor
            // when its taskbar is hidden; moving them must use the destination's
            // reserved work area. Popup/borderless fullscreen keeps its opt-in.
            if (maximized && (style & unchecked((int)0x80000000)) == 0 && (style & 0x00050000) == 0x00050000) return false;
            return Fullscreen(window, monitor, minimized, maximized, caption);
        }
        internal static bool TaskSwitchable(bool visible, bool owned, bool enabled, int extendedStyle, bool cloaked, bool fullscreen, bool titled, bool allowFullscreen = false)
        { return visible && !owned && enabled && (extendedStyle & (0x80 | 0x08000000)) == 0 && !cloaked && (!fullscreen || allowFullscreen) && titled; }
        internal static bool Dragged(Point origin, Point current, Size threshold)
        { return TaskbarInput.IsDirectDrag(new TaskbarMover.Point { X = origin.X, Y = origin.Y }, new TaskbarMover.Point { X = current.X, Y = current.Y }, threshold); }
    }

    // Shared by the manager and deterministic hover tests; changing sensitivity starts a fresh dwell.
    internal sealed class ShelfActivationDwell
    {
        internal int Width { get; private set; }
        internal int Height { get; private set; }
        internal int DelayMs { get; private set; }
        long entered = -1, observed = -1;
        internal ShelfActivationDwell()
        { Width = WindowShelfPolicy.DefaultActivationWidth; Height = WindowShelfPolicy.DefaultActivationHeight; DelayMs = WindowShelfPolicy.DefaultHoverDelayMs; }
        internal bool Configure(int width, int delayMs)
        { return Configure(width, WindowShelfPolicy.DefaultActivationHeight, delayMs); }
        internal bool Configure(int width, int height, int delayMs)
        {
            width = WindowShelfPolicy.ClampActivationWidth(width); height = WindowShelfPolicy.ClampActivationHeight(height);
            delayMs = WindowShelfPolicy.ClampHoverDelayMs(delayMs);
            if (Width == width && Height == height && DelayMs == delayMs) return false;
            Width = width; Height = height; DelayMs = delayMs; Reset(); return true;
        }
        internal bool Update(long now, bool quiet, bool inside)
        {
            if (!quiet || !inside) { Reset(); return false; }
            if (entered < 0 || now < observed) entered = now;
            observed = now;
            return WindowShelfPolicy.DwellReady(entered, now, quiet, inside, DelayMs);
        }
        internal void Reset() { entered = observed = -1; }
    }

    internal sealed class ShelfChooserHover
    {
        internal const int LeaveMilliseconds = 250;
        long outside = -1;
        internal void Reset() { outside = -1; }
        internal bool ShouldDismiss(bool inside, bool captured, long now)
        {
            if (inside || captured) { Reset(); return false; }
            if (outside < 0 || now < outside) { outside = now; return false; }
            return now - outside >= LeaveMilliseconds;
        }
        internal static bool Contains(Point point, Rectangle icon, Rectangle previews, int margin)
        {
            var target = icon; target.Inflate(margin, margin);
            if (target.Contains(point) || previews.Contains(point)) return true;
            // Only the narrow path from this icon to its chooser bridges the gap.
            // Other shelf icons must not keep this app's previews open.
            return target.Width > 0 && previews.Bottom <= target.Top &&
                Rectangle.FromLTRB(target.Left, previews.Bottom, target.Right, target.Top + 1).Contains(point);
        }
    }

    internal static class KeyboardSearchDestination
    {
        internal static bool Eligible(Display display)
        { return display != null && display.Width >= 160 && display.Height >= 160 && !String.IsNullOrWhiteSpace(display.Device) && !String.IsNullOrWhiteSpace(display.Identity); }
        internal static bool Same(Display first, Display second)
        {
            return Eligible(first) && Eligible(second) && first.Primary == second.Primary &&
                String.Equals(first.Identity, second.Identity, StringComparison.OrdinalIgnoreCase) &&
                String.Equals(first.Device, second.Device, StringComparison.OrdinalIgnoreCase) &&
                first.X == second.X && first.Y == second.Y && first.Width == second.Width && first.Height == second.Height;
        }
        internal static Display Copy(Display display)
        { return new Display { Device = display.Device, Identity = display.Identity, Name = display.Name, Primary = display.Primary,
            X = display.X, Y = display.Y, Width = display.Width, Height = display.Height, WorkHeight = display.WorkHeight }; }
        internal static bool NativeMatches(Display display, Rectangle expectedWork, int expectedDpi, Native.MonitorInfo? monitor, int actualDpi)
        {
            if (!Eligible(display) || !monitor.HasValue || expectedDpi != actualDpi) return false;
            var info = monitor.Value;
            var bounds = Rectangle.FromLTRB(info.Monitor.Left, info.Monitor.Top, info.Monitor.Right, info.Monitor.Bottom);
            var work = Rectangle.FromLTRB(info.Work.Left, info.Work.Top, info.Work.Right, info.Work.Bottom);
            return String.Equals(info.Device, display.Device, StringComparison.OrdinalIgnoreCase) && bounds == WindowShelfPolicy.Bounds(display) &&
                ((info.Flags & 1) != 0) == display.Primary && work.Width > 0 && work.Height > 0 && (expectedWork.IsEmpty || work == expectedWork);
        }
    }

    internal sealed class WindowShelfManager : IDisposable
    {
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);
        [DllImport("user32.dll")] static extern IntPtr MonitorFromPoint(Point point, uint flags);
        [DllImport("shcore.dll")] static extern int GetDpiForMonitor(IntPtr monitor, int type, out uint x, out uint y);
        readonly Func<List<Display>> targets;
        readonly Func<List<AppRule>> exclusions;
        readonly Func<ShelfWindow, Display, bool> move;
        readonly ShelfMinimizeRegistry minimized;
        readonly Func<Settings> sensitivity;
        readonly Action cancelSearchMovement;
        readonly Func<List<Display>> manualSearchTargets;
        readonly Func<ShelfWindow, Display, bool> manualMove;
        readonly Func<IntPtr, bool> focusedFrameReady;
        readonly ShelfActivationDwell activation = new ShelfActivationDwell();
        readonly Timer timer = new Timer { Interval = WindowShelfPolicy.ActivationPollIntervalMs };
        readonly Stopwatch clock = Stopwatch.StartNew();
        readonly ToolTip tips = new ToolTip { ShowAlways = true, InitialDelay = 450, ReshowDelay = 100 };
        readonly Dictionary<string, Bitmap> icons = new Dictionary<string, Bitmap>(StringComparer.OrdinalIgnoreCase);
        List<Display> enabled = new List<Display>();
        List<AppRule> rules = new List<AppRule>();
        List<List<ShelfWindow>> groups;
        Display target;
        ShelfPopup shelf;
        ShelfPreviewChooser chooser;
        List<ShelfWindow> chooserGroup;
        readonly ShelfGroupDwell groupDwell = new ShelfGroupDwell();
        readonly ShelfChooserHover chooserHover = new ShelfChooserHover();
        Rectangle chooserOrigin;
        readonly Dictionary<ShelfButton, List<ShelfWindow>> previewButtons = new Dictionary<ShelfButton, List<ShelfWindow>>();
        ShelfRequest pending;
        Bitmap fallback;
        int generation, page, dpi = 96;
        long outside = -1;
        bool disposed, latched, activationPreview;
        ShelfPreviewChooser focusHandoff;
        bool fullscreenEnabled;
        GhostSearchPopup search;
        GhostSearchSession searchSession;
        GhostLaunchCoordinator searchLaunch;
        bool searchMoving, manualSearch;
        Rectangle searchWorkArea;
        string searchSettingsVersion, searchCatalogError;
        internal Func<Func<bool>, List<GhostApp>> SearchCatalogReader = GhostAppCatalog.Read;
        internal Func<GhostApp, GhostLaunchResult> SearchAppLauncher = GhostAppCatalog.Launch;
        internal Func<GhostApp, GhostLaunchResult> SearchNewWindowLauncher = GhostAppCatalog.LaunchNewWindow;
        internal Func<Display, List<AppRule>, Func<bool>, List<ShelfWindow>> SearchWindowReader = null;
        internal Func<Display, int> SearchDpiReader = ReadDpi;
        internal Func<Display, Native.MonitorInfo?> SearchMonitorReader = ReadSearchMonitor;
        internal Func<Display, string> SearchIdentityReader = ReadSearchIdentity;
        internal Action<GhostSearchPopup> SearchPresenter = delegate(GhostSearchPopup popup) { popup.Show(); };
        static Native.MonitorInfo? ReadSearchMonitor(Display display)
        { Native.MonitorInfo monitor; return Native.TryMonitor(display.Device, out monitor) ? (Native.MonitorInfo?)monitor : null; }
        static string ReadSearchIdentity(Display display)
        { return ReadSearchIdentity(display, DisplayConfigMonitors.Read); }
        internal static string ReadSearchIdentity(Display display, Func<Dictionary<string, DisplayConfigMonitors.Target>> readActiveTargets)
        {
            if (display == null || String.IsNullOrWhiteSpace(display.Device)) return "";
            // Use the same active target authority as display discovery. A legacy
            // device entry can still identify an old or disconnected monitor.
            DisplayConfigMonitors.Target active;
            return readActiveTargets().TryGetValue(display.Device, out active) ? active.Identity : "";
        }

        internal void SetActivationPreview(bool visible)
        {
            if (disposed || activationPreview == visible) return;
            activationPreview = visible; Dismiss(); latched = false;
            if (visible) timer.Stop(); else Refresh();
        }

        internal WindowShelfManager(Func<List<Display>> targets, Func<List<AppRule>> exclusions, Func<ShelfWindow, Display, bool> move)
            : this(targets, exclusions, move, null) { }
        internal WindowShelfManager(Func<List<Display>> targets, Func<List<AppRule>> exclusions, Func<ShelfWindow, Display, bool> move, ShelfMinimizeRegistry minimized)
            : this(targets, exclusions, move, minimized, null) { }
        internal WindowShelfManager(Func<List<Display>> targets, Func<List<AppRule>> exclusions, Func<ShelfWindow, Display, bool> move,
            ShelfMinimizeRegistry minimized, Func<Settings> sensitivity)
            : this(targets, exclusions, move, minimized, sensitivity, null) { }
        internal WindowShelfManager(Func<List<Display>> targets, Func<List<AppRule>> exclusions, Func<ShelfWindow, Display, bool> move,
            ShelfMinimizeRegistry minimized, Func<Settings> sensitivity, Action cancelSearchMovement,
            Func<List<Display>> manualSearchTargets = null, Func<ShelfWindow, Display, bool> manualMove = null,
            Func<IntPtr, bool> focusedFrameReady = null)
        {
            if (targets == null || exclusions == null || move == null) throw new ArgumentNullException();
            this.targets = targets; this.exclusions = exclusions; this.move = move;
            this.minimized = minimized;
            this.sensitivity = sensitivity;
            this.cancelSearchMovement = cancelSearchMovement;
            this.manualSearchTargets = manualSearchTargets; this.manualMove = manualMove;
            this.focusedFrameReady = focusedFrameReady;
            timer.Tick += delegate { Tick(); };
        }
        internal void Refresh()
        {
            if (disposed) return;
            if (activationPreview) { timer.Stop(); return; }
            RefreshSensitivity();
            var next = (targets() ?? new List<Display>()).Where(d => d != null && !d.Primary && d.Width >= 160 && d.Height >= 160 &&
                !String.IsNullOrWhiteSpace(d.Identity)).Select(d => new Display { Device = d.Device, Identity = d.Identity,
                    X = d.X, Y = d.Y, Width = d.Width, Height = d.Height }).ToList();
            var nextRules = (exclusions() ?? new List<AppRule>()).Where(r => r != null).Select(r => new AppRule { Key = r.Key }).ToList();
            if (next.Count != enabled.Count || next.Any(d => !enabled.Any(e => WindowShelfPolicy.SameTarget(d, e))) ||
                !new HashSet<string>(rules.Select(r => r.Key), StringComparer.OrdinalIgnoreCase).SetEquals(nextRules.Select(r => r.Key))) Dismiss();
            enabled = next; rules = nextRules;
            if (minimized != null) minimized.RemoveExcluded(rules);
            // Refresh runs synchronously when settings are saved. Fence workers
            // here, before a queued shell launch can observe the old session.
            if (search != null) {
                List<Display> checkedTargets;
                if (!ValidSearchTarget(target, out checkedTargets) ||
                    !String.Equals(searchSettingsVersion, SearchSettingsVersion(), StringComparison.Ordinal)) Dismiss();
                else PublishSearchContext(checkedTargets, searchSettingsVersion);
            }
            if (enabled.Count == 0 && search == null) { timer.Stop(); Dismiss(); } else timer.Start();
        }
        internal bool RefreshSensitivity()
        {
            if (disposed) return false;
            var settings = sensitivity == null ? null : sensitivity();
            if (chooser != null) chooser.SetPeekFrameSettings(settings);
            bool include = settings != null && settings.AllowMovingFullscreenApps;
            bool changed = activation.Configure(settings == null ? WindowShelfPolicy.DefaultActivationWidth : settings.WindowShelfActivationWidth,
                settings == null ? WindowShelfPolicy.DefaultActivationHeight : settings.WindowShelfActivationHeight,
                settings == null ? WindowShelfPolicy.DefaultHoverDelayMs : settings.WindowShelfHoverDelayMs);
            changed |= include != fullscreenEnabled; fullscreenEnabled = include;
            if (!changed) return false;
            Dismiss(); latched = false; return true;
        }
        bool SensitivityMatches()
        {
            var settings = sensitivity == null ? null : sensitivity();
            return activation.Width == WindowShelfPolicy.ClampActivationWidth(settings == null ? WindowShelfPolicy.DefaultActivationWidth : settings.WindowShelfActivationWidth) &&
                activation.Height == WindowShelfPolicy.ClampActivationHeight(settings == null ? WindowShelfPolicy.DefaultActivationHeight : settings.WindowShelfActivationHeight) &&
                activation.DelayMs == WindowShelfPolicy.ClampHoverDelayMs(settings == null ? WindowShelfPolicy.DefaultHoverDelayMs : settings.WindowShelfHoverDelayMs) &&
                fullscreenEnabled == (settings != null && settings.AllowMovingFullscreenApps);
        }
        static bool QuietInput()
        {
            foreach (int key in new[] { 1, 2, 4, 5, 6, 16, 17, 18, 91, 92 }) if ((GetAsyncKeyState(key) & 0x8000) != 0) return false;
            return true;
        }
        internal static int ReadDpi(Display display)
        {
            uint x = 96, y;
            try { if (GetDpiForMonitor(MonitorFromPoint(new Point(display.X, display.Y), 2), 0, out x, out y) != 0) x = 96; }
            catch (DllNotFoundException) { }
            catch (EntryPointNotFoundException) { }
            return Math.Max(96, Math.Min((int)x, Math.Min(display.Width, display.Height) * 96 / 160));
        }
        int Px(int pixels) { return WindowShelfPolicy.Scale(pixels, dpi); }
        int Capacity { get { return GhostBarSearchLayout.Capacity(target.Width, dpi); } }
        int Slot { get { return GhostBarSearchLayout.Slot(target.Width, dpi); } }
        bool ValidTarget(Display value)
        {
            Native.MonitorInfo monitor;
            return !activationPreview && SensitivityMatches() && value != null && ReadDpi(value) == dpi && (targets() ?? new List<Display>()).Any(d => WindowShelfPolicy.SameTarget(d, value)) &&
                Native.TryMonitor(value.Device, out monitor) && (monitor.Flags & 1) == 0 &&
                monitor.Monitor.Left == value.X && monitor.Monitor.Top == value.Y &&
                monitor.Monitor.Right == value.X + value.Width && monitor.Monitor.Bottom == value.Y + value.Height &&
                !WindowShelfCatalog.DestinationFullscreen(value);
        }
        List<Display> ManualTargets()
        { return (manualSearchTargets == null ? new List<Display>() : manualSearchTargets() ?? new List<Display>()).Where(KeyboardSearchDestination.Eligible).Select(KeyboardSearchDestination.Copy).ToList(); }
        bool ValidSearchTarget(Display value)
        {
            List<Display> ignored;
            return ValidSearchTarget(value, out ignored);
        }
        bool ValidSearchTarget(Display value, out List<Display> checkedTargets)
        {
            checkedTargets = enabled;
            try {
                if (value == null || String.IsNullOrWhiteSpace(value.Identity) ||
                    !String.Equals(value.Identity, SearchIdentityReader(value), StringComparison.OrdinalIgnoreCase)) return false;
                if (!manualSearch) return ValidTarget(value);
                if (disposed || activationPreview || !SensitivityMatches() || !KeyboardSearchDestination.Eligible(value) || SearchDpiReader(value) != dpi) return false;
                checkedTargets = ManualTargets();
                if (checkedTargets.Count(d => KeyboardSearchDestination.Same(d, value)) != 1) return false;
                return KeyboardSearchDestination.NativeMatches(value, search == null ? Rectangle.Empty : searchWorkArea, dpi, SearchMonitorReader(value), SearchDpiReader(value));
            } catch (Exception) { return false; }
        }
        bool Inside(Point point)
        {
            return target != null && (WindowShelfPolicy.Trigger(target, activation.Width, activation.Height).Contains(point) ||
                (shelf != null && shelf.Bounds.Contains(point)) || InsideChooser(point));
        }
        bool InsideChooser(Point point)
        { return chooser != null && ShelfChooserHover.Contains(point, chooserOrigin, chooser.LayoutInfo.Bounds, Px(4)); }
        void KeepChooserOpen(List<ShelfWindow> windows)
        {
            if (chooser == null || !Object.ReferenceEquals(chooserGroup, windows)) return;
            chooserHover.Reset(); chooser.CancelDismiss();
        }
        Display TriggeredDisplay(Point point)
        {
            foreach (Display display in enabled)
                if (WindowShelfPolicy.Trigger(display, activation.Width, activation.Height).Contains(point)) return display;
            return null;
        }
        void Tick()
        {
            try { PollPointer(Cursor.Position); }
            catch (Exception) { Dismiss(); }
        }
        void CatalogReady(ShelfRequest request)
        {
            // Recheck the current pointer, target, rules and cancellation just
            // like a timer tick. A finished scan alone cannot reveal the bar.
            if (Object.ReferenceEquals(pending, request) && request.Generation == generation && !disposed) Tick();
        }
        internal IFocusIndicatorHandoff FocusFrameHandoff
        { get { return focusHandoff == null ? null : focusHandoff.FocusFrameHandoff; } }
        internal bool HasPreviewChooser { get { return chooser != null || focusHandoff != null; } }

        internal void PollPointer(Point point)
        {
            if (disposed || activationPreview) return;
            if (focusHandoff != null) {
                var held = focusHandoff;
                IntPtr foreground = GetForegroundWindow();
                if (!QuietInput() || (GetAsyncKeyState(27) & 0x8001) != 0 || !ValidTarget(target)) {
                    Dismiss();
                    latched = true;
                } else if (!held.KeepFocusHandoff(foreground, clock.ElapsedMilliseconds)) {
                    if (held.FocusHandoffReady && focusedFrameReady != null && !focusedFrameReady(foreground)) return;
                    if (!Object.ReferenceEquals(focusHandoff, held)) return;
                    Dismiss();
                    latched = true;
                }
                return;
            }
            // The shared mover pumps messages while it verifies the move. Its
            // own cancellation checks remain active; another shelf tick must
            // not reject the newly arriving fullscreen window or restart search.
            if (searchMoving) {
                if ((GetAsyncKeyState(27) & 0x8001) != 0) { Dismiss(); latched = true; }
                return;
            }
            // The controller already refreshes the available displays and rules.
            // Idle pointer polls only need the saved trigger geometry. Recheck the
            // live taskbar as soon as the pointer reaches it, before any reveal.
            if (!latched && target == null && search == null && TriggeredDisplay(point) == null) return;
            Refresh(); if (disposed || activationPreview || (enabled.Count == 0 && search == null)) return;
            long now = clock.ElapsedMilliseconds;
            // Refresh already verified an open Search. Hover-on-trigger still
            // needs its own live check before it can choose or move a window.
            if (target != null && search == null && !ValidTarget(target)) { Dismiss(); return; }
            if (target != null && (GetAsyncKeyState(27) & 0x8001) != 0) {
                if (search != null) CloseSearchAnimated(); else Dismiss();
                latched = true; return;
            }
            if (search != null) { PollSearch(); return; }
            if (shelf != null) {
                if (Inside(point)) { outside = -1; shelf.CancelDismiss(); }
                else if (outside < 0) outside = now;
                else if (WindowShelfPolicy.HideReady(outside, now)) {
                    var leaving = shelf;
                    leaving.DismissAnimated(delegate { if (shelf == leaving) Dismiss(); }, delegate {
                        if (!Inside(Cursor.Position)) return false;
                        outside = -1; return true;
                    });
                    return;
                }
                CompleteRequest();
                if (shelf != null) CheckPreviewHover(point, now);
                return;
            }
            var hovered = TriggeredDisplay(point);
            if (hovered == null || !QuietInput()) { Dismiss(); latched = false; return; }
            if (latched) return;
            if (!WindowShelfPolicy.SameTarget(target, hovered)) { Dismiss(); target = hovered; dpi = ReadDpi(target); GetAsyncKeyState(27); }
            if (pending != null) { CompleteRequest(); return; }
            if (activation.Update(now, QuietInput(), true) && ValidTarget(target)) StartCatalog();
        }
        void StartCatalog()
        {
            if (RefreshSensitivity() || disposed || activationPreview || target == null) return;
            var request = new ShelfRequest(++generation, CatalogReady); pending = request;
            var destination = target; var excluded = rules.ToList(); bool includeFullscreen = fullscreenEnabled; int capacity = Capacity, pixels = Px(24);
            Task.Run(delegate {
                var result = new ShelfRequest.Result();
                try {
                    result.Groups = WindowShelfPolicy.Group(WindowShelfCatalog.Read(destination, excluded, delegate { return request.Cancelled; }, minimized, includeFullscreen));
                    LoadIcons(result, result.Groups.Take(capacity).Select(g => g[0]), request, pixels);
                } catch (Exception) { result.Failed = true; }
                request.Complete(result);
            });
        }
        static void LoadIcons(ShelfRequest.Result result, IEnumerable<ShelfWindow> windows, ShelfRequest request, int pixels)
        {
            foreach (var window in windows) {
                if (request.Cancelled) break;
                var icon = WindowShelfCatalog.ReadIcon(window, pixels);
                if (icon != null) result.Icons.Add(window.AppKey, icon);
            }
        }
        void CompleteRequest()
        {
            if (RefreshSensitivity() || disposed || activationPreview) return;
            if (pending == null) return;
            var result = pending.Take(); if (result == null) return;
            int expected = pending.Generation; pending.Dispose(); pending = null;
            using (result) {
                if (!WindowShelfPolicy.AcceptResult(expected, generation, disposed, ValidTarget(target)) ||
                    (shelf == null && (!WindowShelfPolicy.Trigger(target, activation.Width, activation.Height).Contains(Cursor.Position) || !QuietInput()))) { Dismiss(); return; }
                foreach (var item in result.Icons) { Bitmap previous; if (icons.TryGetValue(item.Key, out previous)) previous.Dispose(); icons[item.Key] = item.Value; }
                result.Icons.Clear();
                if (shelf == null) {
                    groups = result.Groups ?? new List<List<ShelfWindow>>();
                    using (var application = SystemIcons.Application.ToBitmap()) fallback = new Bitmap(application, Px(24), Px(24));
                    shelf = new ShelfPopup("Ghost Bar");
                    BuildShelf(result.Failed ? "Windows unavailable" : "No available windows"); shelf.Show();
                } else UpdateIcons();
            }
        }
        ShelfButton Button(string name, Bitmap icon, EventHandler click)
        {
            var button = new ShelfButton(dpi) { AccessibleName = name, Image = icon };
            button.Click += click; return button;
        }
        void BuildShelf(string empty)
        {
            CloseChooser(); groupDwell.Reset(); previewButtons.Clear();
            foreach (Control control in shelf.Controls.Cast<Control>().ToArray()) control.Dispose();
            int capacity = Capacity, count = Math.Min(capacity, groups.Count);
            bool paged = groups.Count > capacity; int slot = Slot;
            int width = groups.Count == 0 ? Math.Min(target.Width, Px(220) + slot) : GhostBarSearchLayout.Width(target.Width, dpi, count, paged);
            shelf.Bounds = WindowShelfPolicy.Fit(target, width, Px(56), target.Y + target.Height);
            shelf.EmptyText = groups.Count == 0 ? empty : ""; shelf.AccessibleDescription = shelf.EmptyText;
            shelf.EmptyTextInsetRight = groups.Count == 0 ? slot + Px(8) : 0;
            AddSearchButton(shelf.Width - slot - Px(8));
            if (groups.Count == 0) { shelf.Invalidate(); return; }
            int x = Px(8);
            if (paged) { AddPageButton(x, -1); x += slot; }
            foreach (var group in groups.Skip(page * capacity).Take(capacity)) {
                var captured = group;
                string name = group.Count == 1 ? group[0].Title : group[0].AppName + " (" + group.Count + ")";
                var button = Button(name, fallback, delegate { if (captured.Count == 1) Select(captured[0], ShelfSelectionOrigin.DirectIcon); else OpenChooser(captured); });
                button.Count = group.Count; button.Tag = group[0].AppKey; PlaceButton(button, x); shelf.Controls.Add(button); x += slot;
                previewButtons.Add(button, captured);
                button.MouseEnter += delegate { KeepChooserOpen(captured); groupDwell.Update(captured, clock.ElapsedMilliseconds, QuietInput()); };
                button.MouseLeave += delegate { groupDwell.Update(null, clock.ElapsedMilliseconds, true); };
                button.MouseDown += delegate { groupDwell.Suppress(captured); };
            }
            if (paged) AddPageButton(shelf.Width - slot * 2 - Px(8), 1);
            UpdateIcons();
        }
        void AddPageButton(int x, int direction)
        {
            var bitmap = Ui.LoadToolbarIcon("play", Px(18));
            if (bitmap != null && direction < 0) bitmap.RotateFlip(RotateFlipType.RotateNoneFlipX);
            var button = Button(direction < 0 ? "Previous apps" : "More apps", bitmap, delegate {
                if (RefreshSensitivity() || disposed || shelf == null || groups == null) return;
                int pages = (groups.Count + Capacity - 1) / Capacity;
                page = (page + direction + pages) % pages; BuildShelf(""); RequestPageIcons();
            });
            tips.SetToolTip(button, button.AccessibleName);
            if (bitmap == null) button.Text = direction < 0 ? "<" : ">";
            button.Disposed += delegate { if (bitmap != null) bitmap.Dispose(); };
            PlaceButton(button, x); shelf.Controls.Add(button);
        }
        void PlaceButton(ShelfButton button, int x)
        {
            int size = Math.Max(1, Math.Min(Px(40), Slot - Px(4)));
            button.Size = new Size(size, size); button.Location = new Point(x, Math.Max(0, (shelf.Height - size) / 2));
        }
        void AddSearchButton(int x)
        {
            var icon = GhostBarSearchLayout.Icon(dpi);
            var button = Button("Search apps", icon, delegate { OpenSearch(); });
            button.AccessibleDescription = "Search installed apps to open or bring to this display.";
            tips.SetToolTip(button, "Search apps on this display");
            button.Disposed += delegate { icon.Dispose(); };
            PlaceButton(button, x); shelf.Controls.Add(button);
        }
        string SearchSettingsVersion()
        {
            var settings = sensitivity == null ? null : sensitivity();
            return fullscreenEnabled + ":" + (settings == null || settings.ScaleWindowSizeToMonitor) + ":" + (settings == null ? "" :
                    settings.KeyboardShortcutsEnabled + ":" + settings.CloseWindowShortcut + ":" + settings.SearchAppsShortcut + ":" + settings.UndoMoveShortcut + ":" +
                    String.Join(",", (settings.MonitorMoveShortcuts ?? new int[0]).Select(key => key.ToString()).ToArray()) + ":" +
                    String.Join(",", (settings.AdditionalMonitorMoveShortcuts ?? new Dictionary<string, int>())
                        .OrderBy(entry => entry.Key, StringComparer.Ordinal).Select(entry => entry.Key + "=" + entry.Value).ToArray()));
        }
        void UpdateSearchContext()
        {
            if (searchSession != null) PublishSearchContext(manualSearch ? ManualTargets() : enabled, SearchSettingsVersion());
        }
        void PublishSearchContext(List<Display> currentTargets, string settingsVersion)
        {
            if (searchSession != null) searchSession.Update(currentTargets, rules, generation.ToString() + ":" + manualSearch + ":" + settingsVersion);
        }
        internal bool IsSearchWindow(IntPtr window)
        { return search != null && search.OwnsWindow(window); }
        internal bool DismissSearch()
        {
            if (search == null) return false;
            CloseSearchAnimated(); return true;
        }
        internal bool ObservePointerDown(Point screenPoint)
        {
            var popup = search;
            if (disposed || popup == null || popup.IsDisposed) return false;
            if (popup.ContainsScreenPoint(screenPoint)) return false;
            // Observe the original mouse-down without consuming it. Desktop and
            // blank-monitor clicks can leave the foreground HWND unchanged, so
            // deactivation alone is not a reliable outside-click signal.
            CloseSearchAnimated(); return true;
        }
        internal bool OpenSearchOnDisplay(Display destination)
        {
            if (disposed || activationPreview || searchMoving || manualSearchTargets == null || !KeyboardSearchDestination.Eligible(destination)) return false;
            try {
                Refresh();
                var matches = ManualTargets().Where(d => KeyboardSearchDestination.Same(d, destination)).ToList();
                if (matches.Count != 1) return false;
                if (manualSearch && search != null && !search.IsDismissing && KeyboardSearchDestination.Same(target, destination) && ValidSearchTarget(target)) {
                    if (search.Visible) search.RequestInputFocus();
                    return true;
                }
                Dismiss(); manualSearch = true; target = KeyboardSearchDestination.Copy(matches[0]); dpi = SearchDpiReader(target);
                if (!ValidSearchTarget(target)) { Dismiss(); return false; }
                var monitor = SearchMonitorReader(target);
                if (!monitor.HasValue) { Dismiss(); return false; }
                var work = Rectangle.FromLTRB(monitor.Value.Work.Left, monitor.Value.Work.Top, monitor.Value.Work.Right, monitor.Value.Work.Bottom);
                StartSearch(target, work, work.Bottom - Px(8), Rectangle.Empty);
                return true;
            } catch (Exception) { Dismiss(); if (enabled.Count == 0) timer.Stop(); return false; }
        }
        void OpenSearch()
        {
            if (RefreshSensitivity() || disposed || activationPreview || search != null || shelf == null || !ValidTarget(target)) return;
            Native.MonitorInfo monitor;
            if (!Native.TryMonitor(target.Device, out monitor)) return;
            manualSearch = false;
            var button = shelf.Controls.OfType<ShelfButton>().FirstOrDefault(b => b.AccessibleName == "Search apps");
            var origin = button == null ? Rectangle.Empty : button.RectangleToScreen(button.ClientRectangle);
            StartSearch(target, Rectangle.FromLTRB(monitor.Work.Left, monitor.Work.Top, monitor.Work.Right, monitor.Work.Bottom), shelf.Top - Px(6), origin);
        }
        void StartSearch(Display requestedDestination, Rectangle work, int popupBottom, Rectangle origin)
        {
            CloseChooser(); groupDwell.Reset();
            if (pending != null) { pending.Dispose(); pending = null; }
            var destination = KeyboardSearchDestination.Copy(requestedDestination);
            var requestedMove = manualSearch && manualMove != null ? manualMove : move;
            searchWorkArea = work; searchSettingsVersion = SearchSettingsVersion(); searchCatalogError = null;
            int capturedDpi = dpi;
            // These readers call native monitor APIs only in production. The STA
            // launcher must not read Controller state or access any UI control.
            var nativeMonitorReader = SearchMonitorReader; var nativeDpiReader = SearchDpiReader;
            var nativeIdentityReader = SearchIdentityReader; var launcher = SearchAppLauncher;
            var newWindowLauncher = SearchNewWindowLauncher;
            var session = new GhostSearchSession(); searchSession = session;
            PublishSearchContext(manualSearch ? ManualTargets() : enabled, searchSettingsVersion);
            Func<GhostApp, Func<GhostApp, GhostLaunchResult>, GhostLaunchResult> launchOnDestination = delegate(GhostApp app, Func<GhostApp, GhostLaunchResult> requestedLauncher) {
                try {
                    if (!session.Active || !String.Equals(destination.Identity, nativeIdentityReader(destination), StringComparison.OrdinalIgnoreCase) ||
                        !KeyboardSearchDestination.NativeMatches(destination, work, capturedDpi,
                        nativeMonitorReader(destination), nativeDpiReader(destination)))
                        return new GhostLaunchResult { Error = "The destination display changed. App opening was cancelled." };
                } catch (Exception) { return new GhostLaunchResult { Error = "Could not recheck the destination display. App opening was cancelled." }; }
                if (!session.Active) return new GhostLaunchResult { Error = "Search closed. App opening was cancelled." };
                return requestedLauncher == null ? new GhostLaunchResult { Error = "This app cannot open a new window from search." } : requestedLauncher(app);
            };
            searchLaunch = new GhostLaunchCoordinator(delegate { return session.Targets; }, delegate { return session.Rules; },
                delegate { return session.Active; }, delegate {
                    var reader = SearchWindowReader;
                    return reader != null ? reader(destination, session.Rules, delegate { return !session.Active; }) :
                        WindowShelfCatalog.Read(destination, session.Rules, delegate { return !session.Active; }, minimized, true, true);
                }, delegate(ShelfWindow window, Display display) {
                    if (!session.Active || disposed || !SensitivityMatches() || !ValidSearchTarget(display)) return false;
                    searchMoving = true;
                    try {
                        bool fullscreen = WindowShelfCatalog.IsFullscreenForMovement(window.Handle);
                        if (!requestedMove(window, display)) return false;
                        var observation = Stopwatch.StartNew();
                        do {
                            if (!session.Active || disposed || !SensitivityMatches()) return false;
                            bool arrived = GhostSearchPlacement.Observe(window, display, fullscreen);
                            if (arrived && (!fullscreen || observation.ElapsedMilliseconds >= 950)) return true;
                            Application.DoEvents(); System.Threading.Thread.Sleep(10);
                        } while (observation.ElapsedMilliseconds < 1000);
                        return session.Active && GhostSearchPlacement.Observe(window, display, fullscreen);
                    }
                    finally { searchMoving = false; }
                }, delegate(GhostApp app) {
                    return launchOnDestination(app, launcher);
                }, delegate { return session.Version; }, null, delegate(GhostApp app) {
                    return launchOnDestination(app, newWindowLauncher);
                });
            search = new GhostSearchPopup(destination, work, dpi, popupBottom, delegate(GhostApp app) {
                    if (searchLaunch == null || searchSession != session || !session.Active || !ValidSearchTarget(destination)) { Dismiss(); return; }
                    UpdateSearchContext(); searchLaunch.Begin(app, destination); UpdateSearchStatus();
                }, delegate { CloseSearchAnimated(); }, delegate(GhostApp app) {
                    if (searchLaunch == null || searchSession != session || !session.Active || !ValidSearchTarget(destination)) { Dismiss(); return; }
                    UpdateSearchContext(); searchLaunch.Begin(app, destination, true); UpdateSearchStatus();
                });
            if (!origin.IsEmpty) search.SetRevealOrigin(origin);
            if (shelf != null) shelf.Hide(); outside = -1; GetAsyncKeyState(27);
            UpdateSearchStatus(); session.Read(SearchCatalogReader); timer.Start(); SearchPresenter(search);
        }
        void UpdateSearchStatus()
        {
            if (search == null || searchLaunch == null || search.IsDismissing) return;
            string status = !String.IsNullOrWhiteSpace(searchLaunch.Status) ? searchLaunch.Status : GhostLaunchCoordinator.NativeLaunchPending ?
                "A previous app request is still opening. Wait for it to finish." : searchCatalogError;
            search.SetStatus(status, searchLaunch.Busy);
            if (searchLaunch.Succeeded) CloseSearchAnimated();
        }
        void PollSearch()
        {
            if (search == null || search.IsDismissing) return;
            // PollPointer has just validated and published this tick's snapshot
            // in Refresh. The launch callbacks still recheck their own inputs.
            List<GhostApp> apps; bool failed;
            if (searchSession.Take(out apps, out failed)) {
                search.SetCatalog(apps.Where(app => app != null && !GhostAppCatalog.Excluded(rules, app)).ToList());
                searchCatalogError = failed ? "Could not load installed apps. Close search and try again." : null;
            }
            searchLaunch.Poll();
            UpdateSearchStatus();
        }
        void CloseSearchAnimated()
        {
            var closing = search;
            if (closing == null || closing.IsDismissing) return;
            // Cancellation is immediate even while the short dismiss animation runs.
            if (searchMoving && cancelSearchMovement != null) cancelSearchMovement();
            if (searchSession != null) searchSession.Dispose();
            if (searchLaunch != null) searchLaunch.Cancel();
            closing.BeginDismiss(delegate { if (search == closing) { Dismiss(); latched = true; } });
        }
        void UpdateIcons()
        {
            foreach (var button in shelf.Controls.OfType<ShelfButton>()) {
                Bitmap icon; var key = button.Tag as string;
                if (key != null) button.Image = icons.TryGetValue(key, out icon) ? icon : fallback;
            }
        }
        void RequestPageIcons()
        {
            if (RefreshSensitivity() || disposed || activationPreview || target == null || groups == null) return;
            if (pending != null) pending.Dispose();
            var request = new ShelfRequest(++generation, CatalogReady); pending = request;
            int capacity = Capacity, pixels = Px(24);
            var windows = groups.Skip(page * capacity).Take(capacity).Select(g => g[0]).Where(w => !icons.ContainsKey(w.AppKey)).ToList();
            Task.Run(delegate {
                var result = new ShelfRequest.Result();
                try { LoadIcons(result, windows, request, pixels); } catch (Exception) { result.Failed = true; }
                request.Complete(result);
            });
        }
        void CheckPreviewHover(Point point, long now)
        {
            if (chooser != null) {
                if (InsideChooser(point) || chooser.Capture) KeepChooserOpen(chooserGroup);
                if (chooserHover.ShouldDismiss(InsideChooser(point), chooser.Capture, now) && !chooser.IsDismissing) {
                    var leaving = chooser;
                    leaving.BeginDismiss(delegate { if (chooser == leaving) CloseChooser(); });
                }
            }
            List<ShelfWindow> hovered = null;
            foreach (var pair in previewButtons) {
                if (!pair.Key.IsDisposed && pair.Key.RectangleToScreen(pair.Key.ClientRectangle).Contains(point)) { hovered = pair.Value; break; }
            }
            if (groupDwell.Update(hovered, now, QuietInput()) && !Object.ReferenceEquals(chooserGroup, hovered)) OpenChooser(hovered);
        }
        void OpenChooser(List<ShelfWindow> windows)
        {
            if (RefreshSensitivity() || disposed || activationPreview) return;
            if (!ValidTarget(target) || !QuietInput()) { Dismiss(); return; }
            if (windows == null || windows.Count == 0) return;
            if (Object.ReferenceEquals(chooserGroup, windows)) { KeepChooserOpen(windows); return; }
            CloseChooser();
            Bitmap icon; if (!icons.TryGetValue(windows[0].AppKey, out icon)) icon = fallback;
            var destination = target;
            chooser = new ShelfPreviewChooser(windows, destination, dpi, shelf.Top - Px(6), icon,
                delegate(ShelfWindow expected) {
                    ShelfWindow current;
                    return SensitivityMatches() && WindowShelfCatalog.TryReadSelection(expected, destination, exclusions(), minimized, out current, fullscreenEnabled);
                }, delegate(ShelfWindow selected) { Select(selected, ShelfSelectionOrigin.Chooser); }, new ShelfRecoveryThumbnailApi(), true);
            chooser.FocusInPlace = delegate(ShelfWindow selected) { Select(selected, ShelfSelectionOrigin.ChooserFocusInPlace); };
            chooser.PeekAnchor = shelf.Handle;
            chooser.SetPeekFrameSettings(sensitivity == null ? null : sensitivity());
            var originButton = previewButtons.FirstOrDefault(pair => Object.ReferenceEquals(pair.Value, windows)).Key;
            chooserOrigin = originButton != null && !originButton.IsDisposed ? originButton.RectangleToScreen(originButton.ClientRectangle) :
                new Rectangle(shelf.Left + (shelf.Width - Px(32)) / 2, shelf.Top + Px(7), Px(32), Px(32));
            chooser.SetRevealOrigin(chooserOrigin);
            chooserGroup = windows; chooserHover.Reset(); chooser.Show(); outside = -1;
        }
        void Select(ShelfWindow expected, ShelfSelectionOrigin origin)
        {
            if (RefreshSensitivity() || disposed || activationPreview) return;
            ShelfWindow current; Display destination = target;
            // Capture identity again immediately before delegating; the mover repeats this check.
            if (!QuietInput() || !ValidTarget(destination) ||
                !WindowShelfCatalog.TryReadSelection(expected, destination, exclusions(), minimized, out current, fullscreenEnabled)) {
                Dismiss(); latched = true; return;
            }
            // Only this click's foreground decides the local toggle; disposing the popup
            // must not turn an inactive selection into a minimize action.
            current.SelectionForeground = GetForegroundWindow(); current.SelectionTimestamp = Stopwatch.GetTimestamp();
            current.SelectionOrigin = origin;
            ShelfPreviewChooser heldChooser = null;
            bool accepted = false;
            try {
                var selectedChooser = chooser;
                if (origin == ShelfSelectionOrigin.ChooserFocusInPlace && selectedChooser != null &&
                    selectedChooser.BeginFocusHandoff(current, current.SelectionForeground, clock.ElapsedMilliseconds) &&
                    Object.ReferenceEquals(chooser, selectedChooser)) heldChooser = selectedChooser;
                if (heldChooser == null) Dismiss(); else focusHandoff = heldChooser;
                latched = true;
                accepted = move(current, destination);
            } finally {
                if (!accepted && heldChooser != null && Object.ReferenceEquals(focusHandoff, heldChooser)) Dismiss();
                current.SelectionForeground = IntPtr.Zero; current.SelectionTimestamp = 0; current.SelectionOrigin = ShelfSelectionOrigin.DirectIcon;
            }
        }
        void CloseChooser()
        {
            var closing = chooser; chooser = null; chooserGroup = null; focusHandoff = null;
            chooserOrigin = Rectangle.Empty; chooserHover.Reset();
            if (closing != null) closing.Dispose();
        }
        void Dismiss()
        {
            generation++; if (pending != null) { pending.Dispose(); pending = null; }
            if (searchMoving && cancelSearchMovement != null) cancelSearchMovement();
            if (searchSession != null) { searchSession.Dispose(); searchSession = null; }
            if (searchLaunch != null) { searchLaunch.Dispose(); searchLaunch = null; }
            var closingSearch = search; search = null; if (closingSearch != null) closingSearch.Dispose();
            CloseChooser(); groupDwell.Reset(); previewButtons.Clear(); if (shelf != null) { shelf.Dispose(); shelf = null; }
            tips.RemoveAll(); foreach (var icon in icons.Values) icon.Dispose(); icons.Clear();
            if (fallback != null) { fallback.Dispose(); fallback = null; }
            groups = null; target = null; page = 0; outside = -1; activation.Reset();
            manualSearch = false; searchWorkArea = Rectangle.Empty; searchSettingsVersion = null; searchCatalogError = null;
        }
        public void Dispose()
        {
            if (disposed) return;
            disposed = true; timer.Stop(); timer.Dispose(); Dismiss(); tips.Dispose(); clock.Stop();
        }
    }
}
