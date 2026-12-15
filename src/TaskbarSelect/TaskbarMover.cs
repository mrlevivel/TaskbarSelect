using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Automation;
using System.Windows.Forms;

namespace TaskbarSelect
{
    // The worker pumps STA messages while minimize is in flight. Keep one Undo
    // request behind publication of that minimize's confirmed history entry.
    internal sealed class MinimizeActionGate
    {
        internal bool Pending { get; private set; }
        internal bool UndoQueued { get; private set; }
        internal bool TryBegin(bool blocked)
        {
            if (blocked || Pending) return false;
            Pending = true; UndoQueued = false; return true;
        }
        internal bool QueueUndo()
        { if (!Pending) return false; UndoQueued = true; return true; }
        internal bool Complete(bool recorded)
        {
            bool restore = Pending && UndoQueued && recorded;
            Pending = UndoQueued = false;
            return restore;
        }
    }

    internal sealed partial class TaskbarMover : IDisposable, AdministratorSupport.IValidityDiagnostic
    {
        const int WhMouseLowLevel = 14, MouseMove = 0x0200, LeftButtonDown = 0x0201, LeftButtonUp = 0x0202;
        const uint EventSystemForeground = 3, EventSystemMoveSizeStart = 10, GaRoot = 2, MonitorDefaultNearest = 2;
        const uint SwpNoActivate = 0x10, SwpNoOwnerZOrder = 0x200, SwpNoZOrder = 0x4;
        static readonly int[] ModifierKeys = { 0x10, 0x11, 0x12, 0x5B, 0x5C };
        [StructLayout(LayoutKind.Sequential)] internal struct Point { internal int X, Y; }
        [StructLayout(LayoutKind.Sequential)] struct MouseData { internal Point Position; internal uint MouseDataValue, Flags, Time; internal IntPtr ExtraInfo; }
        delegate IntPtr MouseHook(int code, IntPtr message, IntPtr data);
        delegate void WinEvent(IntPtr hook, uint eventType, IntPtr window, int objectId, int childId, uint thread, uint time);
        internal sealed class Click
        {
            internal Point Position;
            internal IntPtr TargetMonitor, PriorWindow, PriorMonitor;
            internal uint PriorProcess;
            internal uint NativeDownTime;
            internal bool NativeGesture, PriorWasMinimized;
            internal IntPtr Taskbar;
            internal DateTime Time, SelectionTime;
            internal DateTime ReleasedAt;
            internal bool Inspected, Grouped, SelectionStarted, PreviewTransition, PreviewOnly;
            internal bool RetriedGroupOrigin;
            internal bool RequireExplorerPreviewSelection;
            internal Point PreviewReleasePoint;
            internal string AppId, AppName;
            internal Native.Rect ButtonBounds;
            internal System.Drawing.Size PreviewDragThreshold;
            internal uint PreviewDpi;
            internal TaskbarTargets.Probe Verification;
            internal TaskbarTargets.Probe PendingGroupOrigin;
            internal TaskbarTargets.Target Origin;
            internal Click GroupButtonClick;
            internal IntPtr Preview;
            internal IntPtr SelectedWindow;
            internal uint SelectedProcess;
            internal NativePreviewSelection NativeSelection;
            internal NativeThumbnailLeftSelection MinimizedThumbnail;
            internal NativeTaskbarHandoff NativeHandoff;
            internal OrdinaryRestoreRelease? OrdinaryRelease;
            internal OrdinaryRestoreSelection OrdinaryRestore;
        }

        internal struct OrdinaryRestoreRelease
        {
            internal Point Position;
            internal uint Time;
        }

        internal sealed class OrdinaryRestoreSelection
        {
            internal readonly TaskbarTargets.Target Target;
            internal readonly IntPtr Source;
            internal readonly long ProcessStarted;
            readonly uint activationTime;
            bool foregroundChanged;

            internal OrdinaryRestoreSelection(TaskbarTargets.Target target, IntPtr source, long processStarted, uint activationTime)
            { Target = target; Source = source; ProcessStarted = processStarted; this.activationTime = activationTime; }

            internal void ObserveForeground(IntPtr foreground, uint time)
            {
                if (foreground != IntPtr.Zero && foreground != Target.Window && unchecked((int)(time - activationTime)) >= 0)
                    foregroundChanged = true;
            }

            internal bool ForegroundIsCurrent(IntPtr foreground)
            { return !foregroundChanged && foreground == Target.Window; }

            internal static bool Fresh(Click candidate, uint activationTime, uint nowTick, DateTime now)
            {
                var release = candidate.OrdinaryRelease;
                return release.HasValue && ClickHasSettled(candidate.ReleasedAt, now) && candidate.ReleasedAt >= candidate.Time &&
                    now - candidate.ReleasedAt <= TimeSpan.FromMilliseconds(TaskbarNativeSelection.GestureMilliseconds) &&
                    TaskbarNativeSelection.IsFreshEvent(candidate.NativeDownTime, release.Value.Time, nowTick) &&
                    TaskbarNativeSelection.IsFreshEvent(release.Value.Time, activationTime, nowTick);
            }

            internal bool Fresh(Click candidate, uint nowTick, DateTime now)
            { return Fresh(candidate, activationTime, nowTick, now); }

            internal static bool MatchesButton(Click candidate, TaskbarTargets.Target target, IntPtr window, DateTime now)
            {
                if (candidate.PreviewOnly || candidate.Grouped || candidate.SelectionStarted || !candidate.NativeGesture ||
                    candidate.Taskbar == IntPtr.Zero || candidate.TargetMonitor == IntPtr.Zero || candidate.PriorWindow == window ||
                    window == IntPtr.Zero || target == null || target.Window != window || target.Process == 0 ||
                    target.NeedsNativeSelection || target.ShellOnly || target.Taskbar != candidate.Taskbar || target.Button == null ||
                    target.Button.Grouped || !String.Equals(candidate.AppId, target.Button.AppId, StringComparison.OrdinalIgnoreCase) ||
                    !candidate.OrdinaryRelease.HasValue || !Contains(target.Button.ButtonBounds, candidate.Position) ||
                    !Contains(target.Button.ButtonBounds, candidate.OrdinaryRelease.Value.Position) ||
                    target.Captured < candidate.Time || target.Captured > now ||
                    candidate.Verification == null || !candidate.Verification.Complete || candidate.Verification.Result != target ||
                    (candidate.Origin != null && !TaskbarTargets.SameButton(candidate.Origin, target)) ||
                    target.Windows == null || target.Windows.Length != 1) return false;
                var identity = target.Windows[0];
                return identity != null && identity.Window == window && identity.Process == target.Process &&
                    !identity.NeedsNativeSelection && !identity.ShellOnly;
            }
        }

        [DllImport("user32.dll", SetLastError = true)] static extern IntPtr SetWindowsHookEx(int id, MouseHook callback, IntPtr module, uint thread);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr GetModuleHandle(string module);
        [DllImport("user32.dll", SetLastError = true)] static extern bool UnhookWindowsHookEx(IntPtr hook);
        [DllImport("user32.dll")] static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr message, IntPtr data);
        [DllImport("user32.dll")] static extern IntPtr SetWinEventHook(uint min, uint max, IntPtr module, WinEvent callback, uint process, uint thread, uint flags);
        [DllImport("user32.dll")] static extern bool UnhookWinEvent(IntPtr hook);
        [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(Point point);
        [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr window, uint flags);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr window, StringBuilder name, int count);
        [DllImport("user32.dll")] static extern IntPtr MonitorFromPoint(Point point, uint flags);
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern bool IsWindow(IntPtr window);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr window);
        [DllImport("user32.dll")] static extern bool IsIconic(IntPtr window);
        [DllImport("user32.dll")] static extern bool IsZoomed(IntPtr window);
        [DllImport("user32.dll")] static extern bool IsWindowArranged(IntPtr window);
        [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr window);
        [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);
        [DllImport("user32.dll")] static extern bool GetCursorPos(out Point point);
        [DllImport("user32.dll", SetLastError = true)] static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr window, out uint process);
        [DllImport("user32.dll")] static extern uint GetDpiForWindow(IntPtr window);
        [DllImport("kernel32.dll", SetLastError = true)] static extern IntPtr OpenProcess(uint access, bool inherit, uint process);
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr handle);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern int GetApplicationUserModelId(IntPtr process, ref uint length, StringBuilder appId);

        internal delegate bool MovePosition(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);
        internal delegate bool MovePlacement(IntPtr window, ref WindowHistory.Placement placement);
        // Per-mover operations let owned-window tests fail a native substep without
        // changing global interop or the actual placement and Undo implementation.
        internal sealed class WindowMoveApi
        {
            internal Func<IntPtr, WindowHistory.Entry> Capture = WindowHistory.Capture;
            internal MovePosition Position = SetWindowPos;
            internal MovePlacement Placement = WindowHistory.SetWindowPlacement;
            internal Func<IntPtr, int, bool> ShowAsync = Native.ShowWindowAsync;
            internal Func<IntPtr, bool> Focus;
            internal Func<int> Modifiers = ModifierMask;
        }
        internal readonly WindowMoveApi MoveApi = new WindowMoveApi();

        MouseHook mouseCallback;
        readonly WinEvent foregroundCallback;
        readonly WinEvent shelfRestoreCallback;
        readonly Timer timer;
        readonly Timer hoverTimer;
        IntPtr mouseHook, foregroundHook, shelfRestoreHook, activatedWindow;
        uint activatedNativeTime;
        DateTime activatedAt;
        Click click;
        IntPtr movingWindow;
        readonly TaskbarTargets targets;
        readonly Func<Point, Point, bool, bool> replayInput;
        readonly Func<IntPtr> foregroundWindow;
        internal sealed class ReplayObservation
        {
            internal Func<Point?> Cursor;
            internal Func<Point, IntPtr> RootAtPoint;
            internal Func<bool> LeftButtonDown;
        }
        readonly ReplayObservation replayObservation;
        TaskbarTargets.Target directPress, directRelease;
        TaskbarTargets.Probe directCheck;
        Point directOrigin, directEnd, lastHoverPoint;
        System.Drawing.Size directDragThreshold;
        TaskbarTargets.Target lastHoverTarget;
        DateTime directReleasedAt, lastHoverAt;
        static readonly string groupedQaTracePath = Environment.GetEnvironmentVariable("TASKBARSELECT_GROUPED_QA_TRACE");
        static readonly object groupedQaTraceLock = new object();
        static void TraceGroupedQa(string stage)
        {
            if (!AppProfile.IsTest || String.IsNullOrEmpty(groupedQaTracePath)) return;
            string line = DateTime.UtcNow.ToString("O") + " " + stage + Environment.NewLine;
            System.Threading.ThreadPool.QueueUserWorkItem(delegate {
                lock (groupedQaTraceLock) {
                    try { System.IO.File.AppendAllText(groupedQaTracePath, line); }
                    catch (System.IO.IOException) { }
                    catch (UnauthorizedAccessException) { }
                }
            });
        }
        bool directCancelled;
        IntPtr directMonitor;
        IntPtr directSourceMonitor;
        bool directPhysicalDown, directPhysicalUp;
        uint directNativeDownTime, directNativeUpTime;
        sealed class DeferredRequest
        {
            internal readonly IntPtr Window, Taskbar, SourceMonitor, TargetMonitor;
            internal readonly uint Process, ShellProcess, DownTime;
            internal readonly long Started, ShellStarted;
            internal readonly Native.Rect TaskbarBounds;
            internal readonly Native.MonitorInfo Source, Target;
            internal readonly Point Origin;
            internal readonly System.Drawing.Size DragThreshold;
            internal readonly DateTime DownUtc;
            internal readonly List<AppRule> Rules;
            internal readonly List<string> RuleKeys = new List<string>();
            internal readonly bool FullscreenAllowed, RelativeSize;
            internal readonly bool PhysicalDown, RequiresAdministrator, NativeSelectionRequired;
            internal readonly NativeProcessIdentity.Info Identity;
            internal readonly DeferredTaskbarClick State;
            internal Point End;
            internal uint UpTime;
            internal bool PhysicalUp;
            internal TaskbarTargets.Probe Verification;
            internal DeferredRequest(IntPtr window, uint process, long started, IntPtr taskbar, uint shellProcess,
                long shellStarted, Native.Rect taskbarBounds, IntPtr sourceMonitor, Native.MonitorInfo source,
                IntPtr targetMonitor, Native.MonitorInfo target, Point origin, System.Drawing.Size dragThreshold, uint downTime,
                List<AppRule> rules, bool fullscreenAllowed, bool relativeSize, long began, DateTime downUtc,
                bool physicalDown, bool requiresAdministrator, bool nativeSelectionRequired, NativeProcessIdentity.Info identity)
            {
                Window = window; Process = process; Started = started; Taskbar = taskbar; ShellProcess = shellProcess;
                ShellStarted = shellStarted; TaskbarBounds = taskbarBounds; SourceMonitor = sourceMonitor; Source = source;
                TargetMonitor = targetMonitor; Target = target; Origin = End = origin; DragThreshold = dragThreshold;
                DownTime = downTime; DownUtc = downUtc; Rules = rules;
                foreach (var rule in rules) RuleKeys.Add(rule == null ? null : rule.Key);
                FullscreenAllowed = fullscreenAllowed; RelativeSize = relativeSize;
                PhysicalDown = physicalDown; RequiresAdministrator = requiresAdministrator; NativeSelectionRequired = nativeSelectionRequired;
                Identity = identity.Copy();
                State = new DeferredTaskbarClick(began, Stopwatch.Frequency, physicalDown);
            }
        }
        DeferredRequest deferredClick;
        // The controller can fence all entry and commit paths during layout
        // recovery, including Undo queued before that fence began. Standalone
        // injected mover fixtures retain their existing default behavior.
        internal Func<bool> ControllerActionGate;
        internal Action ControllerActionStarting;
        void NotifyControllerActionStarting()
        { try { if (ControllerActionStarting != null) ControllerActionStarting(); } catch (Exception) { } }
        bool ActionAllowed
        { get { try { return ControllerActionGate == null || ControllerActionGate(); } catch (Exception) { return false; } } }
        bool enabled;
        internal bool Enabled
        {
            get { return enabled && ActionAllowed; }
            set {
                bool changed = enabled != value;
                enabled = value;
                if (value) return;
                settingsRestoreGesture = null;
                if (timer != null) {
                    if (changed && movement.Busy && !shelfMovement) CancelPending();
                    else StopProcessing();
                }
            }
        }
        internal List<AppRule> ExcludedApps = new List<AppRule>();
        bool allowMovingFullscreenApps;
        internal bool AllowMovingFullscreenApps
        {
            get { return allowMovingFullscreenApps; }
            set {
                if (allowMovingFullscreenApps != value && movement.Busy) CancelPending();
                allowMovingFullscreenApps = value;
            }
        }
        readonly Timer fullscreenObservation = new Timer { Interval = 100 };
        ShelfWindow observedFullscreen;
        Native.MonitorInfo observedTarget;
        long observeAfter;
        internal event EventHandler FullscreenChecked;
        internal static IntPtr ForegroundWindow() { return GetForegroundWindow(); }
        bool scaleWindowSizeToMonitor;
        internal bool ScaleWindowSizeToMonitor
        {
            get { return scaleWindowSizeToMonitor; }
            set { if (scaleWindowSizeToMonitor != value) { returns.Clear(); if (movement.Busy) CancelPending(); } scaleWindowSizeToMonitor = value; }
        }
        readonly ReturnPlacements returns = new ReturnPlacements();
        internal ReturnPlacement ReturnFor(IntPtr window) { return returns.Find(window); }
        readonly WindowHistory history = new WindowHistory();
        readonly MinimizeActionGate minimizeAction = new MinimizeActionGate();
        internal readonly ShelfMinimizeRegistry ShelfMinimizes = new ShelfMinimizeRegistry();
        internal bool CanUndo { get { return ActionAllowed && (minimizeAction.Pending || history.Available); } }
        internal bool TryBeginMinimizeAction()
        {
            if (!ActionAllowed) { LastStatus = "Window actions are paused for recovery"; return false; }
            if (!minimizeAction.TryBegin(disposed || movement.Busy)) { LastStatus = "Another window action is still pending"; return false; }
            try {
                NotifyControllerActionStarting();
                StopProcessing(); fullscreenObservation.Stop(); observedFullscreen = null;
                return true;
            } catch { minimizeAction.Complete(false); throw; }
        }
        internal void CompleteMinimizeAction(bool recorded)
        {
            bool restore = minimizeAction.Complete(recorded);
            if (restore && !disposed) Undo();
        }
        internal bool RememberMinimized(WindowHistory.Entry entry)
        {
            if (disposed || movement.Busy || !history.RememberMinimized(entry)) return false;
            // Keep-size memory is immediate only. Relative moves revalidate
            // the normal restore rectangle before continuing after minimize.
            if (!ScaleWindowSizeToMonitor) returns.Clear();
            return true;
        }
        readonly WindowMoveCoordinator movement = new WindowMoveCoordinator();
        bool disposed, shelfMovement, movementInterrupted, pendingUndo, undoMovement;
        bool movementRemembered, movementMayHaveChanged, movementKnownFailure, preserveMoveStatus;
        WindowHistory.Entry movementBefore;
        Func<bool> ownedMovementGuard;
        IntPtr movementForeground;
        bool movementForegroundEstablished;
        int movementModifiers;
        List<AppRule> movementRules;
        readonly List<string> movementRuleKeys = new List<string>();
        Native.MonitorInfo movementSource, movementDestination;
        bool movementTopology;
        sealed class MovementInterruptedException : Exception { }
        internal void CancelPending()
        {
            settingsRestoreGesture = null;
            movement.Cancel(); StopProcessing(); fullscreenObservation.Stop(); observedFullscreen = null;
        }
        internal bool MovementBusy { get { return movement.Busy || minimizeAction.Pending; } }
        internal bool Undo()
        {
            if (disposed || !ActionAllowed) { pendingUndo = false; LastStatus = "Undo is paused for window recovery"; return false; }
            if (minimizeAction.QueueUndo()) { LastStatus = "Undo queued until the minimize finishes"; return false; }
            if (movement.Busy) { pendingUndo = true; CancelPending(); return false; }
            StopProcessing();
            fullscreenObservation.Stop(); observedFullscreen = null;
            returns.Clear();
            if (!BeginMovement(false, true)) return false;
            try {
                bool result = history.Undo(BoundedPosition, BoundedPlacement, TrackMovementBefore);
                LastStatus = result ? (history.LastUndoMinimized ? "Minimized window restored" : history.LastUndoFullscreen ? "Fullscreen restore observed; the app can move itself later" : "Window returned to its previous position") :
                    history.LastUndoMinimizeUnavailable ? "That minimized window was already restored or changed; older Undo is available on the next request" :
                    "The previous window action is no longer available or the app refused the restore; Undo remains when safe";
                return result;
            } catch (MovementInterruptedException) {
                LastStatus = "Undo stopped; the saved position is available to retry";
                return false;
            } finally { EndMovement(); }
        }
        internal string LastStatus = "Ready";
        readonly bool injectedInputOnly;
        internal bool Available { get { return injectedInputOnly || (mouseHook != IntPtr.Zero && foregroundHook != IntPtr.Zero &&
            (mouseHookLifetime == null || !mouseHookLifetime.RetirementUncertain)); } }

        internal TaskbarMover() : this(new TaskbarTargets()) { }
        internal TaskbarMover(TaskbarTargets targets) : this(targets, TaskbarInput.Replay) { }
        internal TaskbarMover(TaskbarTargets targets, Func<Point, Point, bool, bool> replayInput)
            : this(targets, replayInput, GetForegroundWindow) { }
        internal TaskbarMover(TaskbarTargets targets, Func<Point, Point, bool, bool> replayInput, Func<IntPtr> foregroundWindow)
            : this(targets, replayInput, foregroundWindow, true) { }
        // Isolated fixtures supply every input dependency and never register desktop hooks.
        // Normal constructors retain the native hook-availability requirement.
        internal TaskbarMover(TaskbarTargets targets, Func<Point, Point, bool, bool> replayInput, Func<IntPtr> foregroundWindow, bool installDesktopHooks)
            : this(targets, replayInput, foregroundWindow, installDesktopHooks, null) { }
        internal TaskbarMover(TaskbarTargets targets, Func<Point, Point, bool, bool> replayInput,
            Func<IntPtr> foregroundWindow, bool installDesktopHooks, ReplayObservation replayObservation)
        {
            if (targets == null || replayInput == null || foregroundWindow == null) throw new ArgumentNullException();
            if (replayObservation != null && (installDesktopHooks || replayObservation.Cursor == null ||
                replayObservation.RootAtPoint == null || replayObservation.LeftButtonDown == null)) throw new ArgumentException("Replay observations are complete no-hook fixture dependencies only.");
            injectedInputOnly = !installDesktopHooks;
            MoveApi.Position = BoundedPosition; MoveApi.Placement = BoundedPlacement;
            this.targets = targets;
            this.replayInput = replayInput;
            this.foregroundWindow = foregroundWindow;
            this.replayObservation = replayObservation ?? new ReplayObservation {
                Cursor = delegate { Point point; return GetCursorPos(out point) ? (Point?)point : null; },
                RootAtPoint = delegate(Point point) { return GetAncestor(WindowFromPoint(point), GaRoot); },
                LeftButtonDown = delegate { return (GetAsyncKeyState(1) & 0x8000) != 0; }
            };
            fullscreenObservation.Tick += delegate { ObserveFullscreen(); };
            foregroundCallback = ForegroundEvent;
            shelfRestoreCallback = delegate(IntPtr hook, uint eventType, IntPtr window, int objectId, int childId, uint thread, uint time) {
                if (objectId == 0 && childId == 0) ShelfMinimizes.ObserveRestore(window, ExcludedApps);
            };
            if (installDesktopHooks) {
                foregroundHook = SetWinEventHook(EventSystemForeground, EventSystemMoveSizeStart, IntPtr.Zero, foregroundCallback, 0, 0, 0);
                shelfRestoreHook = SetWinEventHook(0x0017, 0x0017, IntPtr.Zero, shelfRestoreCallback, 0, 0, 0);
            }
            timer = new Timer { Interval = 25 };
            timer.Tick += delegate {
                try { ProcessClick(); }
                catch (Exception error) {
                    LastStatus = "Window move stopped safely (" + error.GetType().Name + ")";
                    StopProcessing();
                }
            };
            hoverTimer = new Timer { Interval = 150 };
            hoverTimer.Tick += delegate {
                Point point;
                if (!Enabled || !GetCursorPos(out point)) { targets.LeaveHover(); hoverTimer.Stop(); return; }
                TrackHover(point);
            };
            if (installDesktopHooks) InitializeMouseHookService();
        }

        void StopProcessing([System.Runtime.CompilerServices.CallerMemberName] string caller = null)
        {
            if (click != null && click.PreviewOnly) TraceGroupedQa("preview-stopped source=" + caller + " released=" + (click.ReleasedAt != DateTime.MinValue));
            AbortDeferredClick();
            gestureDiagnostics.Stopped();
            var oldClickProbe = click == null ? null : click.Verification;
            var oldGroupProbe = click == null ? null : click.PendingGroupOrigin;
            var oldDirectProbe = directCheck;
            click = null;
            directRelease = null;
            directCheck = null;
            directCancelled = true;
            if (!disposed) timer.Stop();
            targets.CancelVerification(oldClickProbe);
            targets.CancelVerification(oldGroupProbe);
            targets.CancelVerification(oldDirectProbe);
        }

        internal event Action<IntPtr> ForegroundChanged;
        internal Action<IntPtr> ManualMoveStarted;
        void ForegroundEvent(IntPtr hook, uint eventType, IntPtr window, int objectId, int childId, uint thread, uint time)
        {
            if (eventType == EventSystemMoveSizeStart) {
                returns.Forget(window);
                try { if (ManualMoveStarted != null) ManualMoveStarted(window); } catch (Exception) { }
                if (movement.Busy && movementBefore != null && movementBefore.Window == window) CancelPending();
                return;
            }
            if (eventType != EventSystemForeground) return;
            IntPtr root = GetAncestor(window, GaRoot);
            var observer = ForegroundChanged;
            if (root != IntPtr.Zero && observer != null) observer(root);
            if (!Enabled || root == IntPtr.Zero) return;
            if (click != null && click.OrdinaryRestore != null) click.OrdinaryRestore.ObserveForeground(root, time);
            if (click != null && click.NativeSelection != null) {
                TraceGroupedQa("preview-event popup=" + (root == click.Preview) + " up=" + (click.ReleasedAt != DateTime.MinValue) +
                    " ticks=" + unchecked((int)(time - click.NativeDownTime)));
                click.NativeSelection.Observe(root, time);
            }
            if (IsTaskbar(root)) return;
            if (click != null && click.MinimizedThumbnail != null)
                click.MinimizedThumbnail.ForegroundChanged(root, click.PriorWindow, time);
            if (!TaskbarNativeSelection.ObserveForegroundForClick(click, time, unchecked((uint)Environment.TickCount))) return;
            activatedWindow = root; activatedAt = DateTime.UtcNow; activatedNativeTime = time;
        }

        internal static bool ReadAppButton(Click candidate, IntPtr taskbar)
        {
            TaskbarTargets.NoteStage(TaskbarTargets.DiagnosticStage.ReadAppButton);
            return candidate != null && IsTaskbar(taskbar) && TaskbarButtonReader.Read(candidate, taskbar);
        }

        internal static bool IsGroupedButtonName(string name)
        {
            if (String.IsNullOrEmpty(name)) return false;
            return name.IndexOf(" running windows", StringComparison.OrdinalIgnoreCase) >= 0 ||
                (name.IndexOf(" running window and ", StringComparison.OrdinalIgnoreCase) >= 0 &&
                 name.IndexOf(" group", StringComparison.OrdinalIgnoreCase) >= 0);
        }

        internal static string ButtonAppName(string name)
        {
            if (String.IsNullOrEmpty(name)) return "";
            int running = name.IndexOf(" running window", StringComparison.OrdinalIgnoreCase);
            if (running < 0) return name;
            int separator = name.LastIndexOf(" - ", running, StringComparison.OrdinalIgnoreCase);
            return separator > 0 ? name.Substring(0, separator) : name;
        }

        static string NormalizeName(string value)
        {
            if (String.IsNullOrEmpty(value)) return "";
            var result = new StringBuilder(value.Length);
            foreach (char character in value)
                if (Char.IsLetterOrDigit(character)) result.Append(Char.ToLowerInvariant(character));
            return result.ToString();
        }

        static string ProcessAppId(uint processId)
        {
            const uint ProcessQueryLimitedInformation = 0x1000;
            IntPtr process = OpenProcess(ProcessQueryLimitedInformation, false, processId);
            if (process == IntPtr.Zero) return "";
            try {
                uint length = 0;
                GetApplicationUserModelId(process, ref length, null);
                if (length == 0) return "";
                var appId = new StringBuilder((int)length);
                return GetApplicationUserModelId(process, ref length, appId) == 0 ? appId.ToString() : "";
            } finally { CloseHandle(process); }
        }

        internal static bool MatchesApp(Click candidate, IntPtr window)
        {
            if (candidate == null || String.IsNullOrEmpty(candidate.AppId) || window == IntPtr.Zero) return false;
            uint processId; GetWindowThreadProcessId(window, out processId);
            if (processId == 0) return false;
            TaskbarTargets.NoteStage(TaskbarTargets.DiagnosticStage.WindowAppIdentity);
            string windowAppId = WindowAppIdentity.Read(window);
            TaskbarTargets.NoteStage(TaskbarTargets.DiagnosticStage.ResolveWindows);
            // Explicit HWND identity controls its taskbar grouping, even when
            // the process name belongs to a shared browser/helper host.
            if (!String.IsNullOrEmpty(windowAppId))
                return candidate.AppId.Equals(windowAppId, StringComparison.OrdinalIgnoreCase);
            // Our settings icon has an exact HWND identity. A same-process
            // helper without it must not make this single-window group ambiguous.
            if (SettingsTaskbarIdentity.IsReserved(candidate.AppId)) return false;
            try {
                using (Process process = Process.GetProcessById((int)processId)) {
                    if (candidate.AppId.IndexOf(process.ProcessName, StringComparison.OrdinalIgnoreCase) >= 0) return true;
                    string processAppId = ProcessAppId(processId);
                    if (!String.IsNullOrEmpty(processAppId) && candidate.AppId.Equals(processAppId, StringComparison.OrdinalIgnoreCase)) return true;
                    if (NormalizeName(candidate.AppName) == NormalizeName(process.ProcessName)) return true;
                    string executable = Path.GetFileNameWithoutExtension(NativeProcessIdentity.Path(processId));
                    return !String.IsNullOrEmpty(executable) && candidate.AppId.IndexOf(executable, StringComparison.OrdinalIgnoreCase) >= 0;
                }
            } catch (ArgumentException) { return false; }
            catch (InvalidOperationException) { return false; }
            catch (System.ComponentModel.Win32Exception) { return false; }
            catch (NotSupportedException) { return false; }
            catch (System.Security.SecurityException) { return false; }
        }

        internal bool IsExcluded(IntPtr window)
        {
            if (ExcludedApps.Count == 0) return false;
            var app = AppCatalog.ForWindow(window);
            return app == null || AppCatalog.Matches(ExcludedApps, app.Key);
        }

        internal bool MoveFromShelf(ShelfWindow selected, Display display)
        {
            if (disposed || !ActionAllowed || movement.Busy || selected == null || display == null) return false;
            movementInterrupted = false;
            IntPtr foreground = selected.SelectionTimestamp != 0 ? selected.SelectionForeground : foregroundWindow();
            long captured = selected.SelectionTimestamp != 0 ? selected.SelectionTimestamp : Stopwatch.GetTimestamp();
            IntPtr destination = IntPtr.Zero;
            Native.EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, delegate(IntPtr monitor, IntPtr dc, ref Native.Rect rect, IntPtr data) {
                var info = new Native.MonitorInfo { Size = Marshal.SizeOf(typeof(Native.MonitorInfo)) };
                if (Native.GetMonitorInfo(monitor, ref info) && info.Device == display.Device) { destination = monitor; return false; }
                return true;
            }, IntPtr.Zero);
            if (destination == IntPtr.Zero) return false;
            CancelPending();
            ShelfWindow current;
            if (!WindowShelfCatalog.TryReadSelection(selected, display, ExcludedApps, ShelfMinimizes, out current, AllowMovingFullscreenApps)) {
                LastStatus = "Window is no longer available for the Ghost Bar";
                return false;
            }
            bool focusInPlace = selected.SelectionOrigin == ShelfSelectionOrigin.ChooserFocusInPlace;
            IntPtr source = Native.MonitorFromWindow(current.Handle, MonitorDefaultNearest);
            if (focusInPlace || source == destination) {
                if (!ActionAllowed || (focusInPlace && source == IntPtr.Zero)) return false;
                if (!WindowShelfPolicy.FreshSelection(captured, Stopwatch.GetTimestamp())) {
                    LastStatus = "The Ghost Bar selection expired"; return false;
                }
                ShelfWindow pendingMinimize;
                // A second click can arrive before ShowWindowAsync has minimized the app.
                // Queue restore behind that accepted request, never a second minimize.
                bool restoring = IsIconic(current.Handle) || ShelfMinimizes.TryRead(current, ExcludedApps, out pendingMinimize);
                var action = WindowShelfPolicy.LocalAction(restoring, foreground == current.Handle, selected.SelectionOrigin);
                if (action == ShelfLocalAction.Focus) {
                    bool focused = GetForegroundWindow() == current.Handle || FocusFromShelf(current.Handle);
                    SetMoveStatus(focused, "Focused window from the Ghost Bar", "The selected window could not be focused");
                    return focused;
                }
                if (action == ShelfLocalAction.Minimize) {
                    bool restoreMaximized = IsZoomed(current.Handle);
                    if (!ActionAllowed) return false;
                    bool minimized = MoveApi.ShowAsync(current.Handle, 6);
                    if (minimized) ShelfMinimizes.RecordSuccessfulMinimize(current, restoreMaximized);
                    LastStatus = minimized ? "Minimized window from the Ghost Bar" : "The selected window could not be minimized";
                    return minimized;
                }
                // SW_RESTORE honors the native restore-to-maximized state without rewriting
                // restore bounds, applying cross-monitor sizing, or touching move history.
                int restoreMode = ShelfMinimizes.RestoreMaximized(current, ExcludedApps) ? 3 : 9;
                if (!ActionAllowed) return false;
                // The chooser owns the preview and outline throughout the handoff.
                // Keep the real window selectable even if Windows refuses the restore.
                if (!MoveApi.ShowAsync(current.Handle, restoreMode)) {
                    LastStatus = "The selected window could not be restored";
                    return false;
                }
                ShelfMinimizes.RequestedRestore(current);
                bool focusedAfterRestore = FocusFromShelf(current.Handle, focusInPlace ? source : IntPtr.Zero);
                bool accepted = !focusInPlace || focusedAfterRestore;
                SetMoveStatus(accepted, focusInPlace ? "Restored and focused window from the Ghost Bar" :
                    "Requested window restore from the Ghost Bar", "Restore requested, but focus could not be confirmed");
                return accepted;
            }
            bool moved = MoveToMonitor(current.Handle, destination, current);
            SetMoveStatus(moved, "Moved window from the Ghost Bar", "The selected window could not be moved");
            return moved;
        }

        internal bool MoveFocusedWindow(IntPtr foreground, Display display, int number)
        {
            if (!ActionAllowed) { LastStatus = "Window movement is paused for recovery"; return false; }
            if (disposed || movement.Busy) { LastStatus = "A window move is already pending"; return false; }
            if (foreground == IntPtr.Zero || foregroundWindow() != foreground || GetAncestor(foreground, GaRoot) != foreground) {
                LastStatus = "The focused window changed; no window moved"; return false;
            }
            if (display == null) { LastStatus = "Display " + number + " is unavailable; no window moved"; return false; }
            if (!AllowMovingFullscreenApps && WindowShelfCatalog.IsFullscreenForMovement(foreground)) {
                LastStatus = "Enable Allow moving fullscreen apps first"; return false;
            }
            ShelfWindow expected, current;
            if (!WindowShelfCatalog.TryReadWindow(foreground, AllowMovingFullscreenApps, out expected) ||
                !WindowShelfCatalog.TryReadSelection(expected, display, ExcludedApps, ShelfMinimizes, out current, AllowMovingFullscreenApps) || foregroundWindow() != foreground) {
                LastStatus = "Focused window is unavailable or excluded; no window moved"; return false;
            }
            IntPtr destination = IntPtr.Zero;
            Native.EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, delegate(IntPtr monitor, IntPtr dc, ref Native.Rect rect, IntPtr data) {
                var info = new Native.MonitorInfo { Size = Marshal.SizeOf(typeof(Native.MonitorInfo)) };
                if (Native.GetMonitorInfo(monitor, ref info) && info.Device == display.Device && info.Monitor.Left == display.X && info.Monitor.Top == display.Y &&
                    info.Monitor.Right - info.Monitor.Left == display.Width && info.Monitor.Bottom - info.Monitor.Top == display.Height) { destination = monitor; return false; }
                return true;
            }, IntPtr.Zero);
            if (destination == IntPtr.Zero) { LastStatus = "Display " + number + " changed or is unavailable; no window moved"; return false; }
            if (Native.MonitorFromWindow(foreground, MonitorDefaultNearest) == destination) { LastStatus = "Window is already on Display " + number; return true; }
            CancelPending();
            bool moved = MoveToMonitor(foreground, destination, current);
            if (LastStatus == "App excluded from window movement") return false;
            SetMoveStatus(moved, "Moved focused window to Display " + number, "Focused window could not be moved");
            return moved;
        }
        void StartFullscreenObservation(ShelfWindow window, Native.MonitorInfo target)
        {
            observedFullscreen = window; observedTarget = target;
            observeAfter = Stopwatch.GetTimestamp() + Stopwatch.Frequency;
            LastStatus = "Fullscreen move requested; checking full monitor bounds (Undo available)";
            fullscreenObservation.Start();
        }
        void ObserveFullscreen()
        {
            if (observedFullscreen == null || disposed) { fullscreenObservation.Stop(); return; }
            if (Stopwatch.GetTimestamp() < observeAfter) return;
            ShelfWindow current; Native.Rect actual; Native.MonitorInfo target;
            bool arrived = WindowShelfCatalog.TryReadWindow(observedFullscreen.Handle, true, out current) && WindowShelfPolicy.SameWindow(observedFullscreen, current) &&
                Native.TryMonitor(observedTarget.Device, out target) && AreaPolicy.Equal(target.Monitor, observedTarget.Monitor) &&
                Native.GetWindowRect(current.Handle, out actual) && FullscreenMovePolicy.Matches(actual, observedTarget.Monitor);
            LastStatus = arrived ? "Fullscreen window observed on " + observedTarget.Device.Replace(@"\\.\DISPLAY", "Display ") + "; the app can move itself later" :
                "Fullscreen app refused, moved back, or did not complete in time; try Undo";
            observedFullscreen = null; fullscreenObservation.Stop();
            if (FullscreenChecked != null) FullscreenChecked(this, EventArgs.Empty);
        }

        internal static bool ClickHasSettled(DateTime releasedAt, DateTime now)
        {
            return releasedAt != DateTime.MinValue && now >= releasedAt;
        }

        internal bool HoldFocusForTaskbarMove(IntPtr foreground)
        {
            if (foreground == IntPtr.Zero || disposed) return false;
            if (foreground == movingWindow) return true;
            if (!Enabled) return false;
            Click candidate = click;
            if (candidate == null || candidate.TargetMonitor == IntPtr.Zero || ModifiedClick()) return false;
            IntPtr source = Native.MonitorFromWindow(foreground, MonitorDefaultNearest);
            return PendingClickMayMoveForeground(candidate, foreground, source, DateTime.UtcNow,
                unchecked((uint)Environment.TickCount), activatedWindow, activatedAt);
        }

        internal static bool PendingClickMayMoveForeground(Click candidate, IntPtr foreground, IntPtr source,
            DateTime now, uint tick, IntPtr activated, DateTime activationObservedAt)
        {
            double elapsed = (now - candidate.ReleasedAt).TotalMilliseconds;
            if (foreground == IntPtr.Zero || source == IntPtr.Zero || candidate.TargetMonitor == IntPtr.Zero ||
                source == candidate.TargetMonitor || !ClickHasSettled(candidate.ReleasedAt, now) ||
                elapsed > NativeThumbnailLeftSelection.RestoreMilliseconds) return false;
            var probe = candidate.Verification;
            var resolved = probe != null && probe.Complete ? probe.Result : candidate.Origin;
            if (!candidate.PreviewOnly) {
                if (resolved != null)
                    return resolved.Button != null && !resolved.Button.Grouped && resolved.Window == foreground;
                // Give a cold button lookup one short interval to identify a
                // newly activated remote window while its exact probe is pending.
                return elapsed <= 150 && candidate.Taskbar != IntPtr.Zero && probe != null && !probe.Complete &&
                    activated == foreground && foreground != candidate.PriorWindow && activationObservedAt >= candidate.ReleasedAt;
            }

            if (candidate.MinimizedThumbnail != null)
                return candidate.MinimizedThumbnail.Card.Window == foreground;
            if (probe != null && probe.Complete) {
                if (resolved == null) return false;
                if (probe.SelectedWindow != IntPtr.Zero && !candidate.RequireExplorerPreviewSelection)
                    return probe.SelectedWindow == foreground;
            }
            if (candidate.NativeSelection == null) return false;
            var group = resolved ?? candidate.Origin;
            if (group == null && candidate.PendingGroupOrigin != null && candidate.PendingGroupOrigin.Complete)
                group = candidate.PendingGroupOrigin.Result;
            // Cover the first refresh before WinEvent arrives on a cold lookup.
            // After activation, the popup tracks the chosen window exactly.
            bool member = group != null && group.Windows != null && Array.Exists(group.Windows, item => item.Window == foreground);
            if (group != null && !member) return false;
            IntPtr observed = candidate.RequireExplorerPreviewSelection ? candidate.NativeSelection.WindowAt(tick) :
                candidate.NativeSelection.ObservedWindow;
            if (observed == foreground) return true;
            return (member || elapsed <= 100) && candidate.NativeSelection.HasPopupProof && foreground != candidate.PriorWindow &&
                activationObservedAt < candidate.ReleasedAt;
        }

        internal static bool IsPreviewReleaseCancelled(Point pressed, Point released, System.Drawing.Size threshold, bool modified)
        {
            return modified || TaskbarInput.IsDirectDrag(pressed, released, threshold);
        }

        internal static bool CanFollowExplorerPreviewRelease(bool modified, bool matchingInput, uint pressed, uint released,
            IntPtr pressedPopup, IntPtr releasedPopup, IntPtr pressMonitor, IntPtr releaseMonitor)
        {
            return !modified && matchingInput && unchecked(released - pressed) <= 250 && pressedPopup != IntPtr.Zero &&
                pressedPopup == releasedPopup && pressMonitor != IntPtr.Zero && pressMonitor == releaseMonitor;
        }

        internal static bool IsWithinExplorerPreviewReleaseRadius(Point pressed, Point released, uint dpi)
        {
            // One XAML HWND can host the whole group. Limit the distance before
            // relying on Explorer's activation to identify the chosen member.
            ulong radius = dpi == 0 ? 96u : dpi; // 96 logical pixels scaled by monitor DPI.
            ulong dx = (ulong)Math.Abs((long)released.X - pressed.X);
            ulong dy = (ulong)Math.Abs((long)released.Y - pressed.Y);
            return dx <= radius && dy <= radius && dx * dx <= radius * radius - dy * dy;
        }

        internal static bool CanUseGroupButton(Click preceding, IntPtr monitor, DateTime now)
        {
            return preceding != null && !preceding.PreviewOnly && preceding.Taskbar != IntPtr.Zero &&
                monitor != IntPtr.Zero && preceding.TargetMonitor == monitor && preceding.Verification != null &&
                ClickHasSettled(preceding.ReleasedAt, now) && now - preceding.ReleasedAt <= TimeSpan.FromSeconds(3);
        }

        internal static bool ProvedGroupButton(Click preceding, TaskbarTargets.Target origin, DateTime selectionReleased)
        {
            return preceding != null && origin != null && origin.Button != null && origin.Button.Grouped &&
                origin.Taskbar == preceding.Taskbar && Contains(origin.Button.ButtonBounds, preceding.Position) &&
                origin.Windows != null && origin.Windows.Length >= 2 && origin.Captured >= preceding.Time &&
                origin.Captured < selectionReleased &&
                (preceding.Origin == null || TaskbarTargets.SameButton(preceding.Origin, origin));
        }

        bool RetryGroupButton(Click candidate)
        {
            var now = DateTime.UtcNow;
            IntPtr foreground = GetForegroundWindow();
            if (!CanUseGroupButton(candidate, candidate.TargetMonitor, now) ||
                !IsTaskbarPreviewWindow(foreground) || Native.MonitorFromWindow(foreground, MonitorDefaultNearest) != candidate.TargetMonitor) return false;
            if (!candidate.RetriedGroupOrigin) {
                candidate.RetriedGroupOrigin = true;
                targets.CancelVerification(candidate.Verification);
                candidate.Verification = targets.Verify(candidate.Taskbar, candidate.Position);
            }
            return true;
        }

        internal bool FreshForegroundClickMatches(Click candidate, TaskbarTargets.Target resolved, DateTime now)
        {
            if (candidate == null || candidate.Origin != null || candidate.PreviewOnly || candidate.SelectionStarted ||
                candidate.Grouped || resolved == null || resolved.NeedsNativeSelection || resolved.Button == null || resolved.Button.Grouped ||
                candidate.Verification == null || !candidate.Verification.Complete || candidate.Verification.Result != resolved ||
                !String.Equals(candidate.AppId, resolved.Button.AppId, StringComparison.OrdinalIgnoreCase) ||
                resolved.Windows == null || resolved.Windows.Length != 1 ||
                resolved.Windows[0].Window != resolved.Window || resolved.Windows[0].Process != resolved.Process ||
                resolved.Window == IntPtr.Zero || resolved.Window != candidate.PriorWindow ||
                candidate.PriorProcess == 0 || resolved.Process != candidate.PriorProcess ||
                resolved.Taskbar != candidate.Taskbar || !Contains(resolved.Button.ButtonBounds, candidate.Position) ||
                candidate.PriorMonitor == IntPtr.Zero || candidate.PriorMonitor == candidate.TargetMonitor ||
                candidate.ReleasedAt == DateTime.MinValue || now < candidate.ReleasedAt.AddMilliseconds(250) ||
                now > candidate.ReleasedAt.AddSeconds(1) ||
                resolved.Captured < candidate.Time || resolved.Captured > now || now - resolved.Captured > TimeSpan.FromSeconds(1) ||
                !IsWindowVisible(resolved.Window) || IsIconic(resolved.Window) ||
                Native.MonitorFromWindow(resolved.Window, MonitorDefaultNearest) != candidate.PriorMonitor ||
                GetAncestor(foregroundWindow(), GaRoot) != resolved.Window || !MatchesApp(candidate, resolved.Window)) return false;
            Native.Rect bounds;
            return Native.GetWindowRect(resolved.Taskbar, out bounds) && AreaPolicy.Equal(bounds, resolved.TaskbarBounds) &&
                CanDirectMove(resolved, candidate.TargetMonitor);
        }

        internal static bool NativeMinimizeMatches(Click candidate, TaskbarTargets.Target resolved)
        {
            if (candidate == null || candidate.PreviewOnly || candidate.SelectionStarted || candidate.Grouped ||
                resolved == null || resolved.Button == null || resolved.Button.Grouped ||
                candidate.Verification == null || !candidate.Verification.Complete || candidate.Verification.Result != resolved ||
                (candidate.Origin != null && !TaskbarTargets.SameButton(candidate.Origin, resolved)) ||
                resolved.Window == IntPtr.Zero || resolved.Window != candidate.PriorWindow ||
                candidate.PriorProcess == 0 || resolved.Process != candidate.PriorProcess ||
                candidate.PriorMonitor == IntPtr.Zero ||
                Native.MonitorFromWindow(resolved.Window, MonitorDefaultNearest) != candidate.PriorMonitor ||
                !IsWindowVisible(resolved.Window) || !IsIconic(resolved.Window) ||
                !(resolved.NeedsNativeSelection ? TaskbarNativeSelection.HasMinimizeProof(candidate, resolved, resolved.Window, true,
                    unchecked((uint)Environment.TickCount), DateTime.UtcNow) && NativeSystemSelectionMatches(candidate, resolved, resolved.Window) : MatchesApp(candidate, resolved.Window))) return false;
            uint process;
            return GetWindowThreadProcessId(resolved.Window, out process) != 0 && process == candidate.PriorProcess;
        }

        static bool NativeSystemSelectionMatches(Click candidate, TaskbarTargets.Target target, IntPtr window)
        {
            if (!TaskbarNativeSelection.HasGestureShape(candidate, target, window,
                unchecked((uint)Environment.TickCount), DateTime.UtcNow)) return false;
            uint process; long started; Native.Rect bounds;
            return GetWindowThreadProcessId(window, out process) != 0 && process == target.Process && IsWindowVisible(window) &&
                (target.ShellOnly ? TaskbarNativeSelection.HasBoundShellSelectionProof(candidate, target, window,
                    unchecked((uint)Environment.TickCount), DateTime.UtcNow) :
                    TaskbarNativeSelection.TryIdentifyTaskManager(candidate, window, out started) && started == target.ProcessStarted) &&
                Native.GetWindowRect(target.Taskbar, out bounds) && AreaPolicy.Equal(bounds, target.TaskbarBounds);
        }

        bool NativeSystemActivationMatches(Click candidate, TaskbarTargets.Target target, IntPtr window)
        {
            return TaskbarNativeSelection.HasActivationProof(candidate, target, window, IsCurrentForeground(window), IsIconic(window),
                activatedNativeTime, unchecked((uint)Environment.TickCount), DateTime.UtcNow) &&
                NativeSystemSelectionMatches(candidate, target, window);
        }

        bool TryWaitForOrdinaryRestore(Click candidate, TaskbarTargets.Target target, IntPtr window)
        {
            var now = DateTime.UtcNow;
            if (!OrdinaryRestoreSelection.Fresh(candidate, activatedNativeTime, unchecked((uint)Environment.TickCount), now) ||
                !OrdinaryRestoreSelection.MatchesButton(candidate, target, window, now) ||
                GetAncestor(foregroundWindow(), GaRoot) != window || MoveApi.Modifiers() != 0) return false;
            var identity = NativeProcessIdentity.Read(target.Process);
            var caller = NativeProcessIdentity.Current;
            IntPtr source = Native.MonitorFromWindow(window, MonitorDefaultNearest);
            if (identity.Started <= 0 || !identity.IntegrityAvailable || !caller.IntegrityAvailable ||
                NativeProcessIdentity.RequiresAdministrator(caller, identity) ||
                source == IntPtr.Zero || source == candidate.TargetMonitor) return false;
            candidate.OrdinaryRestore = new OrdinaryRestoreSelection(target, source, identity.Started, activatedNativeTime);
            ProcessOrdinaryRestore(candidate);
            return true;
        }

        void ProcessOrdinaryRestore(Click candidate)
        {
            var restore = candidate.OrdinaryRestore;
            var target = restore.Target;
            IntPtr window = target.Window;
            var now = DateTime.UtcNow;
            if (!restore.Fresh(candidate, unchecked((uint)Environment.TickCount), now)) {
                gestureDiagnostics.Complete(TaskbarGestureRoute.TimedOut, false, false);
                StopProcessing(); LastStatus = "Timed out waiting for the app to restore"; return;
            }
            uint process; Native.Rect taskbarBounds;
            if (!restore.ForegroundIsCurrent(GetAncestor(foregroundWindow(), GaRoot)) || MoveApi.Modifiers() != 0 ||
                !OrdinaryRestoreSelection.MatchesButton(candidate, target, window, now) || !IsWindowVisible(window) ||
                GetWindowThreadProcessId(window, out process) == 0 || process != target.Process ||
                NativeProcessIdentity.Started(process) != restore.ProcessStarted || IsExcluded(window) ||
                Native.MonitorFromWindow(window, MonitorDefaultNearest) != restore.Source ||
                MonitorFromPoint(candidate.Position, MonitorDefaultNearest) != candidate.TargetMonitor ||
                MonitorFromPoint(candidate.OrdinaryRelease.Value.Position, MonitorDefaultNearest) != candidate.TargetMonitor ||
                !Native.GetWindowRect(target.Taskbar, out taskbarBounds) || !AreaPolicy.Equal(taskbarBounds, target.TaskbarBounds)) {
                gestureDiagnostics.Complete(TaskbarGestureRoute.Cancelled, false, false);
                StopProcessing(); LastStatus = "Activation changed; kept normal Windows behavior"; return;
            }
            if (IsIconic(window)) { LastStatus = "Waiting for the app to restore"; return; }
            // The original button and activation still own this restore. Consume
            // the gesture before the move can pump another foreground event.
            StopProcessing();
            if (!MatchesApp(candidate, window) || !IsCurrentForeground(window) || MoveApi.Modifiers() != 0) {
                gestureDiagnostics.Complete(TaskbarGestureRoute.Cancelled, false, false);
                LastStatus = "Activation changed; kept normal Windows behavior"; return;
            }
            bool moved = MoveFromTaskbar(window, candidate.TargetMonitor);
            gestureDiagnostics.Complete(TaskbarGestureRoute.NativeActivation, moved, false);
            SetMoveStatus(moved, "Moved the activated window", "The activated window could not be moved");
        }

        internal void ProcessClick()
        {
            if (disposed || movement.Busy) return;
            movementInterrupted = false;
            if (!Enabled) { StopProcessing(); return; }
            if (deferredClick != null) { ProcessDeferredClick(); return; }
            if (directRelease != null) {
                if (directRelease.NeedsNativeSelection && ModifiedClick()) {
                    gestureDiagnostics.Complete(TaskbarGestureRoute.Cancelled, false, false);
                    StopProcessing(); LastStatus = "Modified taskbar click; direct move cancelled"; return;
                }
                if (!IsCurrentForeground(directRelease.Window)) {
                    gestureDiagnostics.Complete(TaskbarGestureRoute.Cancelled, false, false);
                    StopProcessing(); LastStatus = "Foreground changed; direct move cancelled"; return;
                }
                if (!directCheck.Complete && DateTime.UtcNow - directReleasedAt < TimeSpan.FromMilliseconds(750)) return;
                bool verificationTimedOut = !directCheck.Complete;
                var expected = directRelease;
                var target = verificationTimedOut ? null : directCheck.Result;
                IntPtr monitor = directMonitor;
                ObserveGestureProbe(directCheck);
                StopProcessing();
                bool verified = TaskbarTargets.SameButton(expected, target) && CanDirectMove(target, monitor, directPhysicalDown);
                if (expected.NeedsNativeSelection) {
                    verified = verified && TaskbarNativeSelection.DirectGestureAllowed(true, directPhysicalDown, directPhysicalUp,
                        directNativeDownTime, directNativeUpTime, unchecked((uint)Environment.TickCount), ModifiedClick()) &&
                        TaskManagerShellIdentity.ProofsMatch(expected.ShellProof, target.ShellProof) &&
                        TaskManagerShellIdentity.ProofIsCurrent(expected.ShellProof) &&
                        Native.MonitorFromWindow(expected.Window, MonitorDefaultNearest) == directSourceMonitor &&
                        MonitorFromPoint(directOrigin, MonitorDefaultNearest) == monitor;
                }
                gestureDiagnostics.Verified(verified);
                if (!IsCurrentForeground(expected.Window)) {
                    gestureDiagnostics.Complete(TaskbarGestureRoute.Cancelled, false, false);
                    LastStatus = "Foreground changed; direct move cancelled"; return;
                }
                bool directMoved = verified && MoveFromTaskbar(target.Window, monitor);
                bool inputReplayed = false;
                if (DirectReplayAllowed(directMoved, movementInterrupted, disposed, verified, movementMayHaveChanged)) {
                    Point? observedCursor = replayObservation.Cursor();
                    if (observedCursor.HasValue && !ModifiedClick() && !replayObservation.LeftButtonDown() &&
                        !TaskbarInput.IsDrag(directEnd, observedCursor.Value, SystemInformation.DragSize) &&
                        replayObservation.RootAtPoint(observedCursor.Value) == expected.Taskbar)
                        inputReplayed = replayInput(directOrigin, directEnd, true);
                }
                gestureDiagnostics.Complete(TaskbarGestureRoute.Direct, directMoved, inputReplayed);
                SetMoveStatus(directMoved, "Moved window directly", verificationTimedOut ?
                    "Taskbar verification timed out; move skipped" : "Icon changed; kept normal Windows behavior");
                return;
            }
            Click candidate = click;
            if (candidate == null) { timer.Stop(); return; }
            if (DateTime.UtcNow - candidate.Time > TimeSpan.FromSeconds(8)) {
                if (!candidate.PreviewOnly) gestureDiagnostics.Complete(TaskbarGestureRoute.TimedOut, false, false);
                LastStatus = "Timed out waiting for the app"; StopProcessing(); return;
            }
            // Explorer applies its taskbar action on release. Moving on mouse-down can
            // otherwise be followed by Explorer minimizing the window we just moved.
            if (!ClickHasSettled(candidate.ReleasedAt, DateTime.UtcNow)) {
                if (candidate.MinimizedThumbnail != null && !TaskbarNativeSelection.IsFreshGesture(candidate.NativeDownTime,
                    unchecked((uint)Environment.TickCount))) {
                    StopProcessing();
                    LastStatus = "Timed out waiting for the preview click";
                }
                return;
            }
            if (candidate.OrdinaryRestore != null) { ProcessOrdinaryRestore(candidate); return; }
            if (candidate.MinimizedThumbnail != null) {
                var selection = candidate.MinimizedThumbnail;
                IntPtr window = selection.Card.Window;
                bool current = !ModifiedClick() && ThumbnailWindowIsCurrent(selection.Card) && !IsExcluded(window) &&
                    MonitorFromPoint(candidate.Position, MonitorDefaultNearest) == candidate.TargetMonitor;
                var result = selection.Observe(unchecked((uint)Environment.TickCount), current,
                    GetAncestor(foregroundWindow(), GaRoot), IsIconic(window), Native.MonitorFromWindow(window, MonitorDefaultNearest),
                    MainThumbnailInputVersion());
                if (result == NativeThumbnailLeftSelection.Decision.Wait) return;
                StopProcessing();
                if (result == NativeThumbnailLeftSelection.Decision.Move) {
                    bool thumbnailMoved = MoveToMonitor(window, candidate.TargetMonitor, null, true, selection.Card);
                    TraceGroupedQa(thumbnailMoved ? "preview-minimized-card-moved" : "preview-minimized-card-move-failed");
                    SetMoveStatus(thumbnailMoved, "Moved the selected preview window", "The selected preview window could not be moved");
                } else {
                    TraceGroupedQa("preview-minimized-card-selection-unverified");
                    LastStatus = "Selection changed; kept normal Windows behavior";
                }
                return;
            }
            if (candidate.PendingGroupOrigin != null) {
                if (!candidate.PendingGroupOrigin.Complete) {
                    if (DateTime.UtcNow - candidate.Time < TimeSpan.FromSeconds(1)) return;
                    StopProcessing(); return;
                }
                var origin = candidate.PendingGroupOrigin.Result;
                if (!ProvedGroupButton(candidate.GroupButtonClick, origin, candidate.ReleasedAt)) {
                    TraceGroupedQa("preview-group-proof-failed");
                    StopProcessing(); return;
                }
                candidate.PendingGroupOrigin = null;
                candidate.GroupButtonClick = null;
                candidate.Origin = origin;
                candidate.Verification = targets.VerifyPreview(origin, candidate.Preview, candidate.Position);
            }
            if (!candidate.Inspected) {
                if (candidate.Verification == null || !candidate.Verification.Complete) {
                    if (DateTime.UtcNow - candidate.Time > TimeSpan.FromSeconds(1)) {
                        if (RetryGroupButton(candidate)) return;
                        if (!candidate.PreviewOnly) gestureDiagnostics.Complete(TaskbarGestureRoute.TimedOut, false, false);
                        StopProcessing(); LastStatus = "Used normal Windows taskbar behavior";
                    }
                    return;
                }
                var resolved = candidate.Verification.Result;
                if (resolved == null && RetryGroupButton(candidate)) return;
                if (!candidate.PreviewOnly) ObserveGestureProbe(candidate.Verification);
                if (resolved == null || (candidate.Origin != null && !TaskbarTargets.SameButton(candidate.Origin, resolved))) {
                    string reason = resolved == null ? TaskbarTargets.FailureDescription(candidate.Verification) :
                        TaskbarTargets.SameButtonDifference(candidate.Origin, resolved);
                    if (!candidate.PreviewOnly) gestureDiagnostics.Complete(resolved == null ? TaskbarGestureRoute.ProbeMiss : TaskbarGestureRoute.ChangedIcon, false, false);
                    StopProcessing(); LastStatus = "Ignored a changed taskbar icon" + (AppProfile.IsTest ? " (" + reason + ")" : ""); return;
                }
                candidate.Inspected = true;
                candidate.AppId = resolved.Button.AppId; candidate.AppName = resolved.Button.AppName;
                candidate.Grouped = resolved.Button.Grouped;
                if (candidate.Grouped && !candidate.PreviewOnly) TraceGroupedQa("group-button-verified");
                candidate.SelectedWindow = candidate.Verification.SelectedWindow;
                candidate.SelectedProcess = candidate.Verification.Selection == null ? 0 : candidate.Verification.Selection.Process;
                if (candidate.PreviewOnly) TraceGroupedQa("preview-verification fallback=" + candidate.Verification.NativeFallback +
                    " explicit=" + (candidate.SelectedWindow != IntPtr.Zero) + " delay=" + (int)(DateTime.UtcNow - candidate.ReleasedAt).TotalMilliseconds);
                LastStatus = "Waiting for " + candidate.AppId;
            }
            if (candidate.PreviewOnly) {
                bool requireExplorer = candidate.RequireExplorerPreviewSelection;
                if (requireExplorer && candidate.Verification.Selection != null &&
                    !Contains(candidate.Verification.Selection.ItemBounds, candidate.PreviewReleasePoint)) {
                    TraceGroupedQa("preview-release-left-verified-thumbnail");
                    StopProcessing(); LastStatus = "Pointer left the selected preview"; return;
                }
                if ((candidate.SelectedWindow == IntPtr.Zero || requireExplorer) && candidate.NativeSelection != null) {
                    IntPtr selected = candidate.NativeSelection.WindowAt(unchecked((uint)Environment.TickCount));
                    if (selected != IntPtr.Zero) {
                        bool verified = GetAncestor(GetForegroundWindow(), GaRoot) == selected &&
                            (candidate.SelectedWindow != IntPtr.Zero ? PreviewMatches(candidate, selected) :
                                TaskbarTargets.NativePreviewMatches(candidate.Verification, selected)) && MatchesApp(candidate, selected);
                        bool nativeMove = verified && MoveFromTaskbar(selected, candidate.TargetMonitor);
                        TraceGroupedQa(nativeMove ? "preview-native-moved" : (verified ? "preview-move-failed" : "preview-native-proof-failed"));
                        StopProcessing();
                        SetMoveStatus(nativeMove, "Moved the window selected by Windows", "Selection changed; kept normal Windows behavior");
                        return;
                    }
                }
                if (!requireExplorer && activatedWindow != IntPtr.Zero && activatedAt >= candidate.Time) {
                    if (IsTaskbarPreviewWindow(activatedWindow)) {
                        if (DateTime.UtcNow - candidate.ReleasedAt < TimeSpan.FromSeconds(1)) {
                            LastStatus = "Waiting for the previewed app to activate";
                            return;
                        }
                    } else if (PreviewMatches(candidate, activatedWindow)) {
                        if (!IsCurrentForeground(activatedWindow)) {
                            StopProcessing(); LastStatus = "Selection changed; kept normal Windows behavior"; return;
                        }
                        bool previewMove = MoveFromTaskbar(activatedWindow, candidate.TargetMonitor);
                        StopProcessing();
                        SetMoveStatus(previewMove, "Moved the selected preview window", "The selected preview window could not be moved");
                        return;
                    }
                }
                if (!requireExplorer && PreviewMatches(candidate, candidate.PriorWindow) && DateTime.UtcNow - candidate.ReleasedAt > TimeSpan.FromMilliseconds(250) &&
                    GetAncestor(GetForegroundWindow(), GaRoot) == candidate.PriorWindow) {
                    bool currentMove = MoveFromTaskbar(candidate.PriorWindow, candidate.TargetMonitor);
                    StopProcessing();
                    SetMoveStatus(currentMove, "Moved the selected preview window", "The selected preview window could not be moved");
                    return;
                }
                if (DateTime.UtcNow - candidate.ReleasedAt > TimeSpan.FromSeconds(1)) {
                    TraceGroupedQa("preview-selection-unverified");
                    StopProcessing(); LastStatus = "Preview could not be verified; kept normal Windows behavior";
                }
                return;
            }
            var fallback = candidate.Verification == null ? null : candidate.Verification.Result;
            gestureDiagnostics.Waiting(TaskbarGestureRoute.NativePending);
            bool nativeSystemSelection = fallback != null && fallback.NeedsNativeSelection;
            if (nativeSystemSelection) {
                if (ModifiedClick()) {
                    gestureDiagnostics.Complete(TaskbarGestureRoute.Cancelled, false, false);
                    StopProcessing(); LastStatus = "Modified taskbar click; kept normal Windows behavior"; return;
                }
                if (!TaskbarNativeSelection.CanAwaitSelection(candidate, fallback,
                    unchecked((uint)Environment.TickCount), DateTime.UtcNow) ||
                    !NativeSystemSelectionMatches(candidate, fallback, fallback.Window) ||
                    candidate.TargetMonitor == IntPtr.Zero ||
                    MonitorFromPoint(candidate.Position, MonitorDefaultNearest) != candidate.TargetMonitor) {
                    gestureDiagnostics.Complete(TaskbarGestureRoute.ProbeMiss, false, false);
                    StopProcessing(); LastStatus = "Native taskbar selection could not be verified; kept normal Windows behavior"; return;
                }
            }
            // Clicking the foreground app normally minimizes it without producing a useful
            // foreground event. Preserve that behavior on its current monitor; restore and
            // move only the exact verified window that was foreground at mouse-down.
            if (NativeMinimizeMatches(candidate, fallback)) {
                if (IsExcluded(candidate.PriorWindow)) {
                    gestureDiagnostics.Complete(TaskbarGestureRoute.Excluded, false, false);
                    StopProcessing(); LastStatus = "App excluded from window movement"; return;
                }
                if (candidate.PriorMonitor == candidate.TargetMonitor) {
                    gestureDiagnostics.Complete(TaskbarGestureRoute.NormalMinimize, false, false);
                    StopProcessing();
                    LastStatus = "Used normal Windows minimize behavior";
                    return;
                }
                if (nativeSystemSelection) {
                    // IsIconic can become true before Explorer has installed the
                    // replacement foreground window. Starting the elevated request
                    // in that interval would correctly fail MovementCurrent when
                    // Explorer's own handoff arrives during authorization.
                    if (candidate.NativeHandoff == null) candidate.NativeHandoff = new NativeTaskbarHandoff(candidate.NativeDownTime);
                    IntPtr foreground = GetAncestor(foregroundWindow(), GaRoot);
                    if (!candidate.NativeHandoff.Observe(true, fallback.Window, foreground, IsTaskbar(foreground),
                        false, unchecked((uint)Environment.TickCount))) {
                        LastStatus = "Waiting for Windows taskbar focus to settle"; return;
                    }
                    if (ModifiedClick()) {
                        gestureDiagnostics.Complete(TaskbarGestureRoute.Cancelled, false, false);
                        StopProcessing(); LastStatus = "Modified taskbar click; kept normal Windows behavior"; return;
                    }
                    bool stillSelected = NativeMinimizeMatches(candidate, fallback) &&
                        MonitorFromPoint(candidate.Position, MonitorDefaultNearest) == candidate.TargetMonitor;
                    foreground = GetAncestor(foregroundWindow(), GaRoot);
                    if (ModifiedClick()) {
                        gestureDiagnostics.Complete(TaskbarGestureRoute.Cancelled, false, false);
                        StopProcessing(); LastStatus = "Modified taskbar click; kept normal Windows behavior"; return;
                    }
                    if (!candidate.NativeHandoff.TryConsume(stillSelected, fallback.Window, foreground, IsTaskbar(foreground),
                        false, unchecked((uint)Environment.TickCount))) {
                        LastStatus = "Waiting for Windows taskbar focus to settle"; return;
                    }
                }
                bool restoredMove = MoveFromTaskbar(candidate.PriorWindow, candidate.TargetMonitor);
                gestureDiagnostics.Complete(TaskbarGestureRoute.NativeMinimize, restoredMove, false);
                StopProcessing();
                SetMoveStatus(restoredMove, "Moved the restored window", "The restored window could not be moved");
                return;
            }
            if (candidate.NativeHandoff != null)
                candidate.NativeHandoff.Observe(false, fallback == null ? IntPtr.Zero : fallback.Window,
                    IntPtr.Zero, false, false, unchecked((uint)Environment.TickCount));
            if (candidate.SelectionStarted && candidate.PriorWindow != IntPtr.Zero &&
                DateTime.UtcNow - candidate.SelectionTime > TimeSpan.FromMilliseconds(250) &&
                GetAncestor(GetForegroundWindow(), GaRoot) == candidate.PriorWindow && MatchesApp(candidate, candidate.PriorWindow)) {
                bool selectedMove = MoveFromTaskbar(candidate.PriorWindow, candidate.TargetMonitor);
                StopProcessing();
                SetMoveStatus(selectedMove, "Moved the selected preview window", "The selected preview window could not be moved");
                return;
            }
            if (FreshForegroundClickMatches(candidate, fallback, DateTime.UtcNow)) {
                bool freshMoved = MoveFromTaskbar(fallback.Window, candidate.TargetMonitor);
                gestureDiagnostics.Complete(TaskbarGestureRoute.FreshForeground, freshMoved, false);
                StopProcessing();
                SetMoveStatus(freshMoved, "Moved the verified foreground window", "The verified foreground window could not be moved");
                return;
            }
            if (activatedWindow == IntPtr.Zero || activatedAt < candidate.Time) return;
            if (nativeSystemSelection && !TaskbarNativeSelection.IsFreshEvent(candidate.NativeDownTime,
                activatedNativeTime, unchecked((uint)Environment.TickCount))) {
                LastStatus = "Waiting for Windows taskbar selection"; return;
            }
            if (!(fallback != null && fallback.NeedsNativeSelection ? NativeSystemActivationMatches(candidate, fallback, activatedWindow) : MatchesApp(candidate, activatedWindow))) {
                if (nativeSystemSelection) {
                    // The replacement foreground event can arrive before the
                    // target's iconic transition. Keep observing, without moving,
                    // until a native outcome is proved or the original gesture expires.
                    LastStatus = "Waiting for Windows taskbar selection"; return;
                }
                if (candidate.PreviewTransition && IsTaskbarPreviewWindow(activatedWindow) &&
                    DateTime.UtcNow - candidate.SelectionTime < TimeSpan.FromSeconds(1)) {
                    LastStatus = "Waiting for the previewed app to activate";
                    return;
                }
                if (candidate.Grouped && !candidate.SelectionStarted) {
                    LastStatus = "Choose a window from the taskbar preview";
                    return;
                }
                LastStatus = "Ignored an unrelated window activation" + (AppProfile.IsTest ? " (" + TaskbarTargets.FailureDescription(candidate.Verification) + ")" : "");
                gestureDiagnostics.Complete(TaskbarGestureRoute.UnrelatedActivation, false, false);
                StopProcessing();
                return;
            }
            // Explorer can publish foreground before a minimized app is
            // restored. Only an exact verified ordinary button can wait.
            if (IsIconic(activatedWindow) && TryWaitForOrdinaryRestore(candidate, fallback, activatedWindow)) return;
            if (!IsCurrentForeground(activatedWindow)) {
                gestureDiagnostics.Complete(TaskbarGestureRoute.Cancelled, false, false);
                StopProcessing(); LastStatus = "Activation changed; kept normal Windows behavior"; return;
            }
            bool moved = MoveFromTaskbar(activatedWindow, candidate.TargetMonitor);
            gestureDiagnostics.Complete(TaskbarGestureRoute.NativeActivation, moved, false);
            StopProcessing();
            SetMoveStatus(moved, "Moved the activated window", "The activated window could not be moved");
        }

        public void Dispose()
        {
            if (disposed) return;
            CancelPending(); disposed = true; movement.Dispose();
            fullscreenObservation.Dispose();
            ShelfMinimizes.Dispose();
            targets.Dispose();
            hoverTimer.Stop(); hoverTimer.Dispose();
            timer.Stop(); timer.Dispose();
            DisposeMouseHookService();
            if (foregroundHook != IntPtr.Zero) UnhookWinEvent(foregroundHook);
            if (shelfRestoreHook != IntPtr.Zero) UnhookWinEvent(shelfRestoreHook);
        }

        internal static bool PreviewMatches(Click candidate, IntPtr window)
        {
            uint process;
            return candidate.SelectedWindow != IntPtr.Zero && candidate.SelectedWindow == window && IsWindow(window) &&
                IsWindowVisible(window) && Native.GetWindowThreadProcessId(window, out process) != 0 &&
                process == candidate.SelectedProcess && MatchesApp(candidate, window);
        }
    }
}
