using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace TaskbarSelect
{
    internal sealed partial class TaskbarMover
    {
        bool CanDirectMove(TaskbarTargets.Target target, IntPtr monitor, bool physicalNativeInput = false)
        {
            lastDirectCheck = TaskbarDirectDecision.Accepted;
            if (target == null) return RejectDirectCheck(TaskbarDirectDecision.NoTarget);
            if (target.Button == null) return RejectDirectCheck(TaskbarDirectDecision.MissingButton);
            if (!TaskbarNativeSelection.DirectTargetShape(target)) return RejectDirectCheck(target.NeedsNativeSelection && target.ShellProof == null ?
                TaskbarDirectDecision.MissingShellProof : TaskbarDirectDecision.Shape);
            if (target.NeedsNativeSelection && (!physicalNativeInput || !TaskManagerShellIdentity.ProofIsCurrent(target.ShellProof)))
                return RejectDirectCheck(!physicalNativeInput ? TaskbarDirectDecision.Input : TaskbarDirectDecision.StaleShellProof);
            Native.Rect currentTaskbarBounds;
            if (target.NeedsNativeSelection && (!Native.GetWindowRect(target.Taskbar, out currentTaskbarBounds) ||
                !AreaPolicy.Equal(currentTaskbarBounds, target.TaskbarBounds))) return RejectDirectCheck(TaskbarDirectDecision.TaskbarChanged);
            uint pid; GetWindowThreadProcessId(target.Window, out pid);
            if (pid == 0 || pid != target.Process) return RejectDirectCheck(TaskbarDirectDecision.ProcessChanged);
            if (!IsWindowVisible(target.Window)) return RejectDirectCheck(TaskbarDirectDecision.Hidden);
            if (AppCatalog.Matches(ExcludedApps, target.AppKey)) return RejectDirectCheck(TaskbarDirectDecision.Excluded);
            IntPtr source = Native.MonitorFromWindow(target.Window, MonitorDefaultNearest);
            bool fullscreen = WindowShelfCatalog.IsFullscreenForMovement(target.Window);
            bool allowed = DirectMoveAllowed(target.Window != IntPtr.Zero, target.Button.Grouped, source, monitor, fullscreen, AllowMovingFullscreenApps);
            if (!allowed) lastDirectCheck = target.Button.Grouped ? TaskbarDirectDecision.Grouped :
                source == IntPtr.Zero || monitor == IntPtr.Zero ? TaskbarDirectDecision.MonitorUnknown :
                source == monitor ? TaskbarDirectDecision.SameMonitor : fullscreen && !AllowMovingFullscreenApps ?
                TaskbarDirectDecision.Fullscreen : TaskbarDirectDecision.Shape;
            return allowed;
        }
        bool RejectDirectCheck(TaskbarDirectDecision reason) { lastDirectCheck = reason; return false; }

        bool TryStartDeferredClick(TaskbarTargets.Target cached, IntPtr taskbar, IntPtr monitor, Point point, bool physical, uint downTime)
        {
            long began = Stopwatch.GetTimestamp();
            DateTime downUtc = DateTime.UtcNow;
            if (ModifiedClick() || disposed || movement.Busy || !Enabled || deferredClick != null) return false;
            if (!NativeTaskbarHandoff.WithinDeadline(downTime, unchecked((uint)Environment.TickCount))) return false;
            var support = WindowMoveWorker.Administrator;
            if (support != null && support.HasUncertainOperation) return false;
            IntPtr foreground = GetAncestor(foregroundWindow(), GaRoot);
            if (foreground == IntPtr.Zero || !IsCurrentForeground(foreground) || !WindowShelfCatalog.IsTaskbarCandidate(foreground)) return false;
            if (cached != null && (cached.Button == null || cached.Button.Grouped ||
                (cached.Window != IntPtr.Zero && cached.Window != foreground))) return false;
            if (cached != null && cached.NeedsNativeSelection && !physical) return false;
            if (lastDirectCheck == TaskbarDirectDecision.Excluded || lastDirectCheck == TaskbarDirectDecision.Fullscreen ||
                lastDirectCheck == TaskbarDirectDecision.Grouped || lastDirectCheck == TaskbarDirectDecision.SameMonitor) return false;
            uint process;
            if (GetWindowThreadProcessId(foreground, out process) == 0 || process == 0) return false;
            var identity = NativeProcessIdentity.Read(process);
            var caller = NativeProcessIdentity.Current;
            IntPtr sourceMonitor = Native.MonitorFromWindow(foreground, MonitorDefaultNearest);
            bool elevated = NativeProcessIdentity.RequiresAdministrator(caller, identity);
            // An unknown token is not evidence of an ordinary app. Bind the
            // original PID/start/integrity independently of later button flags.
            if (!DeferredTaskbarClick.IdentityCurrent(caller, identity, identity, elevated)) return false;
            if (!DeferredTaskbarClick.CanBegin(physical, ModifiedClick(), Enabled, movement.Busy, true, elevated,
                support != null && support.Active && !support.HasUncertainOperation,
                sourceMonitor != IntPtr.Zero && monitor != IntPtr.Zero && sourceMonitor != monitor, false,
                support != null && support.HasUncertainOperation)) return false;
            if (identity.Started <= 0 || (WindowShelfCatalog.IsFullscreenForMovement(foreground) && !AllowMovingFullscreenApps)) return false;
            uint shell; long shellStarted; Native.Rect taskbarBounds;
            var source = new Native.MonitorInfo { Size = Marshal.SizeOf(typeof(Native.MonitorInfo)) };
            var target = new Native.MonitorInfo { Size = Marshal.SizeOf(typeof(Native.MonitorInfo)) };
            if (!TaskManagerShellIdentity.ReadTaskbar(taskbar, out shell, out shellStarted) ||
                !Native.GetWindowRect(taskbar, out taskbarBounds) || !Contains(taskbarBounds, point) ||
                MonitorFromPoint(point, MonitorDefaultNearest) != monitor ||
                !Native.GetMonitorInfo(sourceMonitor, ref source) || !Native.GetMonitorInfo(monitor, ref target) ||
                NativeProcessIdentity.Started(process) != identity.Started || !IsCurrentForeground(foreground) || ModifiedClick()) return false;
            uint dpi;
            try { dpi = GetDpiForWindow(taskbar); } catch (EntryPointNotFoundException) { dpi = 96; }
            StopProcessing();
            deferredClick = new DeferredRequest(foreground, process, identity.Started, taskbar, shell, shellStarted,
                taskbarBounds, sourceMonitor, source, monitor, target, point,
                TaskbarInput.DirectDragThreshold(SystemInformation.DragSize, dpi), downTime, ExcludedApps,
                AllowMovingFullscreenApps, ScaleWindowSizeToMonitor, began, downUtc,
                physical, elevated, cached != null && cached.NeedsNativeSelection, identity);
            gestureDiagnostics.DownContext(true, false);
            gestureDiagnostics.Waiting(TaskbarGestureRoute.DeferredPending);
            LastStatus = "Verifying the taskbar icon before moving";
            timer.Start();
            return true;
        }
        bool DeferredGeometryCurrent(DeferredRequest request)
        {
            uint shell; long started; Native.Rect bounds;
            var source = new Native.MonitorInfo { Size = Marshal.SizeOf(typeof(Native.MonitorInfo)) };
            var target = new Native.MonitorInfo { Size = Marshal.SizeOf(typeof(Native.MonitorInfo)) };
            return TaskManagerShellIdentity.ReadTaskbar(request.Taskbar, out shell, out started) &&
                shell == request.ShellProcess && started == request.ShellStarted &&
                Native.GetWindowRect(request.Taskbar, out bounds) && AreaPolicy.Equal(bounds, request.TaskbarBounds) &&
                Native.GetMonitorInfo(request.SourceMonitor, ref source) && ReturnPlacement.SameMonitor(request.Source, source) &&
                Native.GetMonitorInfo(request.TargetMonitor, ref target) && ReturnPlacement.SameMonitor(request.Target, target) &&
                MonitorFromPoint(request.Origin, MonitorDefaultNearest) == request.TargetMonitor;
        }
        bool DeferredContextCurrent(DeferredRequest request)
        {
            var support = WindowMoveWorker.Administrator;
            uint process;
            if (disposed || !Enabled || ModifiedClick() || (support != null && support.HasUncertainOperation) ||
                (request.RequiresAdministrator && (!request.PhysicalDown || support == null || !support.Active)) ||
                request.FullscreenAllowed != AllowMovingFullscreenApps || request.RelativeSize != ScaleWindowSizeToMonitor ||
                !Object.ReferenceEquals(request.Rules, ExcludedApps) || request.RuleKeys.Count != ExcludedApps.Count ||
                !IsCurrentForeground(request.Window) || !WindowShelfCatalog.IsTaskbarCandidate(request.Window) ||
                GetWindowThreadProcessId(request.Window, out process) == 0 || process != request.Process ||
                !DeferredTaskbarClick.IdentityCurrent(NativeProcessIdentity.Current, request.Identity,
                    NativeProcessIdentity.Read(process), request.RequiresAdministrator) ||
                Native.MonitorFromWindow(request.Window, MonitorDefaultNearest) != request.SourceMonitor || !DeferredGeometryCurrent(request)) return false;
            for (int i = 0; i < request.RuleKeys.Count; i++)
                if (request.RuleKeys[i] != (ExcludedApps[i] == null ? null : ExcludedApps[i].Key)) return false;
            return true;
        }
        void ReleaseDeferredClick(MouseData input)
        {
            var request = deferredClick;
            if (request == null) return;
            request.End = input.Position; request.UpTime = input.Time;
            request.PhysicalUp = TaskbarNativeSelection.IsPhysicalPointer(input.Flags);
            bool dragged = TaskbarInput.IsDirectDrag(request.Origin, request.End, request.DragThreshold);
            request.State.Release(request.PhysicalUp, ModifiedClick(), Contains(request.TaskbarBounds, request.End), dragged, Stopwatch.GetTimestamp());
            if (request.PhysicalUp != request.PhysicalDown) {
                FinishDeferredClick(request, request.State.Abort(DeferredGeometryCurrent(request)), false); return;
            }
            if (dragged || ModifiedClick() || !Contains(request.TaskbarBounds, request.End)) {
                FinishDeferredClick(request, request.State.Abort(DeferredGeometryCurrent(request)), false); return;
            }
            request.Verification = targets.Verify(request.Taskbar, request.Origin,
                new TaskbarTargets.PreferredWindow(request.Window, request.Process, request.Started));
            timer.Start();
        }
        void AbortDeferredClick()
        {
            var request = deferredClick;
            if (request != null) FinishDeferredClick(request, request.State.Abort(DeferredGeometryCurrent(request)), false);
        }
        void FinishDeferredClick(DeferredRequest request, DeferredTaskbarAction action, bool allowLegacy)
        {
            if (action == DeferredTaskbarAction.None) return;
            if (Object.ReferenceEquals(deferredClick, request)) deferredClick = null;
            targets.CancelVerification(request.Verification);
            bool replayed = false;
            bool released = action == DeferredTaskbarAction.ReplayClick;
            bool resumeLegacy = allowLegacy && released && request.State.Released && request.PhysicalUp == request.PhysicalDown && !disposed && Enabled && !ModifiedClick() &&
                TaskbarNativeSelection.IsFreshGesture(request.DownTime, unchecked((uint)Environment.TickCount)) && DeferredContextCurrent(request);
            if (resumeLegacy) { activatedWindow = IntPtr.Zero; activatedAt = DateTime.MinValue; }
            if (action == DeferredTaskbarAction.ReplayDown || released) {
                Point? observedCursor = replayObservation.Cursor();
                if (DeferredGeometryCurrent(request) && observedCursor.HasValue) {
                    Point cursor = observedCursor.Value;
                    if (!released && !replayObservation.LeftButtonDown()) released = true;
                    bool safeReleased = !released || (replayObservation.RootAtPoint(cursor) == request.Taskbar &&
                        !TaskbarInput.IsDrag(request.End, cursor, SystemInformation.DragSize));
                    if (safeReleased) replayed = replayInput(request.Origin, released ? request.End : cursor, released);
                }
            }
            if (resumeLegacy && replayed && released && !disposed && Enabled && !ModifiedClick() &&
                TaskbarNativeSelection.IsFreshGesture(request.DownTime, unchecked((uint)Environment.TickCount)) && DeferredGeometryCurrent(request)) {
                // Explorer received a replay. The legacy selection path can
                // continue, but this click has no physical release at Explorer.
                click = new Click { Position = request.Origin, Taskbar = request.Taskbar, TargetMonitor = request.TargetMonitor,
                    PriorWindow = request.Window, PriorProcess = request.Process, PriorMonitor = request.SourceMonitor,
                    Time = request.DownUtc, ReleasedAt = DateTime.UtcNow, NativeGesture = request.PhysicalDown && request.PhysicalUp, NativeDownTime = request.DownTime,
                    Verification = targets.Verify(request.Taskbar, request.Origin,
                        new TaskbarTargets.PreferredWindow(request.Window, request.Process, request.Started)) };
                gestureDiagnostics.Waiting(TaskbarGestureRoute.NativePending); timer.Start();
                return;
            }
            gestureDiagnostics.Complete(action == DeferredTaskbarAction.ReplayClick || action == DeferredTaskbarAction.ReplayDown ?
                TaskbarGestureRoute.DeferredReplay : TaskbarGestureRoute.Deferred, false, replayed);
            if (!disposed && click == null && directRelease == null) timer.Stop();
        }
        void ProcessDeferredClick()
        {
            var request = deferredClick;
            if (request == null) return;
            if (!DeferredGeometryCurrent(request)) { FinishDeferredClick(request, request.State.Abort(false), false); return; }
            bool context = DeferredContextCurrent(request);
            bool complete = request.Verification != null && request.Verification.Complete;
            var target = complete ? request.Verification.Result : null;
            if (complete) ObserveGestureProbe(request.Verification);
            bool verified = false;
            if (request.State.Released && complete && context) {
                verified = DeferredTaskbarClick.MatchesTarget(target, request.Window, request.Process, request.Started) && target.Taskbar == request.Taskbar &&
                    target.Button != null && Contains(target.Button.ButtonBounds, request.Origin) && Contains(target.Button.ButtonBounds, request.End) &&
                    AreaPolicy.Equal(target.TaskbarBounds, request.TaskbarBounds) &&
                    (!request.NativeSelectionRequired || target.NeedsNativeSelection) &&
                    DeferredTaskbarClick.GestureCurrent(DeferredTaskbarClick.ProtectedInput(request.RequiresAdministrator,
                        request.NativeSelectionRequired, target.NeedsNativeSelection), request.PhysicalDown, request.PhysicalUp,
                        request.DownTime, request.UpTime, unchecked((uint)Environment.TickCount), ModifiedClick()) &&
                    CanDirectMove(target, request.TargetMonitor, request.PhysicalDown);
                gestureDiagnostics.Verified(verified);
            }
            DeferredTaskbarAction action = request.State.Evaluate(complete, verified, context, Stopwatch.GetTimestamp());
            if (action != DeferredTaskbarAction.Move) { FinishDeferredClick(request, action, context); return; }
            if (!DeferredContextCurrent(request)) { FinishDeferredClick(request, request.State.Abort(true), false); return; }
            bool moved = MoveFromTaskbar(request.Window, request.TargetMonitor);
            action = request.State.AfterMove(moved, movementMayHaveChanged, movementInterrupted);
            if (moved) gestureDiagnostics.Complete(TaskbarGestureRoute.Deferred, true, false);
            FinishDeferredClick(request, action, false);
            SetMoveStatus(moved, "Moved window after verifying its taskbar icon", "The verified window could not be moved");
        }

        static bool ModifiedClick()
        {
            return ModifierMask() != 0;
        }
        static int ModifierMask()
        {
            int result = 0;
            for (int index = 0; index < ModifierKeys.Length; index++) if ((GetAsyncKeyState(ModifierKeys[index]) & 0x8000) != 0) result |= 1 << index;
            return result;
        }

        internal bool TryStartDirectMove(TaskbarTargets.Target target, IntPtr monitor)
        {
            return TryStartDirectMove(target, monitor, target == null || target.Button == null ? new Point() : target.Button.Position);
        }

        internal bool TryStartDirectMove(TaskbarTargets.Target target, IntPtr monitor, Point pressPoint)
        { return TryStartDirectMove(target, monitor, pressPoint, false, unchecked((uint)Environment.TickCount)); }

        internal bool TryStartDirectMove(TaskbarTargets.Target target, IntPtr monitor, Point pressPoint, bool physicalNativeInput)
        { return TryStartDirectMove(target, monitor, pressPoint, physicalNativeInput, unchecked((uint)Environment.TickCount)); }

        internal bool TryStartDirectMove(TaskbarTargets.Target target, IntPtr monitor, Point pressPoint, bool physicalNativeInput, uint nativeDownTime)
        {
            // Inactive apps need Explorer's original click to receive foreground permission.
            bool native = target != null && target.NeedsNativeSelection;
            if (disposed || movement.Busy || !Enabled) {
                gestureDiagnostics.Direct(disposed ? TaskbarDirectDecision.Disposed : movement.Busy ? TaskbarDirectDecision.Busy : TaskbarDirectDecision.Disabled); return false;
            }
            if (!TaskbarNativeSelection.DirectGestureAllowed(native, physicalNativeInput, physicalNativeInput,
                nativeDownTime, nativeDownTime, unchecked((uint)Environment.TickCount), ModifiedClick())) {
                gestureDiagnostics.Direct(TaskbarDirectDecision.Input); return false;
            }
            if (!CanDirectMove(target, monitor, physicalNativeInput)) { gestureDiagnostics.Direct(lastDirectCheck); return false; }
            bool directForeground = IsCurrentForeground(target.Window);
            gestureDiagnostics.DownContext(directForeground, false);
            if (!directForeground) { gestureDiagnostics.Direct(TaskbarDirectDecision.Foreground); return false; }
            Native.Rect taskbarBounds;
            if (native && (!Contains(target.Button.ButtonBounds, pressPoint) ||
                MonitorFromPoint(pressPoint, MonitorDefaultNearest) != monitor ||
                !Native.GetWindowRect(target.Taskbar, out taskbarBounds) || !AreaPolicy.Equal(taskbarBounds, target.TaskbarBounds))) {
                gestureDiagnostics.Direct(TaskbarDirectDecision.PointChanged); return false;
            }
            gestureDiagnostics.Direct(TaskbarDirectDecision.Accepted);
            StopProcessing();
            directPress = target; directMonitor = monitor;
            directOrigin = pressPoint; directEnd = directOrigin; directCancelled = false;
            directSourceMonitor = Native.MonitorFromWindow(target.Window, MonitorDefaultNearest);
            directPhysicalDown = physicalNativeInput; directPhysicalUp = false;
            directNativeDownTime = nativeDownTime; directNativeUpTime = 0;
            uint dpi;
            try { dpi = GetDpiForWindow(target.Taskbar); }
            catch (EntryPointNotFoundException) { dpi = 96; }
            directDragThreshold = TaskbarInput.DirectDragThreshold(SystemInformation.DragSize, dpi);
            LastStatus = "Ready to move window";
            return true;
        }

        internal void CompleteDirectPress(bool inside)
        { CompleteDirectPress(inside, false, unchecked((uint)Environment.TickCount)); }

        internal void CompleteDirectPress(bool inside, bool physicalNativeInput, uint nativeUpTime)
        {
            var pressed = directPress; directPress = null;
            if (pressed != null && Enabled && inside && !directCancelled && !ModifiedClick()) {
                if (directPhysicalDown != physicalNativeInput ||
                    !TaskbarNativeSelection.DirectGestureAllowed(pressed.NeedsNativeSelection, directPhysicalDown,
                    physicalNativeInput, directNativeDownTime, nativeUpTime, unchecked((uint)Environment.TickCount), false)) {
                    gestureDiagnostics.Complete(TaskbarGestureRoute.Cancelled, false, false);
                    StopProcessing(); LastStatus = "Taskbar input changed; direct move cancelled"; return;
                }
                if (!IsCurrentForeground(pressed.Window)) {
                    gestureDiagnostics.Complete(TaskbarGestureRoute.Cancelled, false, false);
                    StopProcessing(); LastStatus = "Foreground changed; direct move cancelled"; return;
                }
                directRelease = pressed;
                directPhysicalUp = physicalNativeInput; directNativeUpTime = nativeUpTime;
                directReleasedAt = DateTime.UtcNow;
                directCheck = targets.Verify(pressed.Taskbar, directOrigin);
                timer.Start();
            } else if (pressed != null) gestureDiagnostics.Complete(TaskbarGestureRoute.Cancelled, false, false);
        }

        internal static bool DirectMoveAllowed(bool resolved, bool grouped, IntPtr source, IntPtr target, bool fullscreen, bool allowFullscreen = false)
        {
            return resolved && !grouped && (!fullscreen || allowFullscreen) && source != IntPtr.Zero && target != IntPtr.Zero && source != target;
        }

        internal static bool DirectReplayAllowed(bool success, bool interrupted, bool disposed, bool verified, bool mayHaveChanged)
        {
            // A failed proof did not attempt this gesture's move, even if an
            // earlier gesture left the diagnostic mutation flag set. After a
            // verified move starts, ordinary and elevated targets share the
            // same no-replay rule for a partial or uncertain mutation.
            return !success && !interrupted && !disposed && (!verified || !mayHaveChanged);
        }

        bool IsCurrentForeground(IntPtr window)
        {
            return window != IntPtr.Zero && !IsIconic(window) && GetAncestor(foregroundWindow(), GaRoot) == window;
        }
    }
}
