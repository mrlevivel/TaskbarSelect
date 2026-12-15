using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace TaskbarSelect
{
    internal sealed partial class TaskbarMover
    {
        bool BeginMovement(bool shelf, bool undo)
        {
            if (disposed || !ActionAllowed || minimizeAction.Pending || !movement.TryEnter()) return false;
            NotifyControllerActionStarting();
            shelfMovement = shelf; undoMovement = undo;
            movementInterrupted = movementRemembered = movementMayHaveChanged = movementKnownFailure = false;
            preserveMoveStatus = false;
            movementBefore = null;
            movementTopology = false;
            movementForeground = foregroundWindow();
            movementForegroundEstablished = movementForeground != IntPtr.Zero;
            movementModifiers = MoveApi.Modifiers();
            movementRules = ExcludedApps;
            movementRuleKeys.Clear();
            foreach (var rule in ExcludedApps) movementRuleKeys.Add(rule == null ? null : rule.Key);
            return true;
        }
        internal enum MovementValidityReason
        { None, MovementLifetime, Disposed, ExclusionIdentity, NewModifier, ExclusionRules, MonitorTopology, WindowIdentity, Foreground, OwnedSnapGuard }
        int lastValidityReason;
        int AdministratorSupport.IValidityDiagnostic.LastValidityReason { get { return lastValidityReason; } }
        bool InvalidMovement(MovementValidityReason reason)
        { lastValidityReason = (int)reason; return false; }
        bool MovementCurrent()
        {
            lastValidityReason = 0;
            if (!movement.Current) return InvalidMovement(MovementValidityReason.MovementLifetime);
            if (disposed || !ActionAllowed) return InvalidMovement(MovementValidityReason.Disposed);
            if (ownedMovementGuard != null && !OwnedSnapMovementGeometry.GuardCurrent(ownedMovementGuard))
                return InvalidMovement(MovementValidityReason.OwnedSnapGuard);
            if (!Object.ReferenceEquals(movementRules, ExcludedApps)) return InvalidMovement(MovementValidityReason.ExclusionIdentity);
            int modifiers = MoveApi.Modifiers();
            if ((modifiers & ~movementModifiers) != 0) return InvalidMovement(MovementValidityReason.NewModifier);
            movementModifiers &= modifiers;
            if (movementRuleKeys.Count != ExcludedApps.Count) return InvalidMovement(MovementValidityReason.ExclusionRules);
            for (int i = 0; i < movementRuleKeys.Count; i++)
                if (movementRuleKeys[i] != (ExcludedApps[i] == null ? null : ExcludedApps[i].Key)) return InvalidMovement(MovementValidityReason.ExclusionRules);
            Native.MonitorInfo sourceNow, destinationNow;
            if (movementTopology && (!Native.TryMonitor(movementSource.Device, out sourceNow) ||
                !ReturnPlacement.SameMonitor(movementSource, sourceNow) ||
                !Native.TryMonitor(movementDestination.Device, out destinationNow) ||
                !ReturnPlacement.SameMonitor(movementDestination, destinationNow))) return InvalidMovement(MovementValidityReason.MonitorTopology);
            if (movementBefore == null) return true;
            uint pid;
            if (!Native.IsWindow(movementBefore.Window) || Native.GetWindowThreadProcessId(movementBefore.Window, out pid) == 0 || pid != movementBefore.Process) return InvalidMovement(MovementValidityReason.WindowIdentity);
            IntPtr current = foregroundWindow();
            // Minimizing a foreground window can briefly leave no foreground HWND.
            // Capture its first stable replacement once, then fence later changes.
            if (!movementForegroundEstablished && current != IntPtr.Zero) {
                movementForeground = current; movementForegroundEstablished = true;
            }
            if (current == IntPtr.Zero || current == movementForeground || current == movementBefore.Window) return true;
            return InvalidMovement(MovementValidityReason.Foreground);
        }
        void TrackMovementBefore(WindowHistory.Entry entry)
        {
            movementBefore = entry; movementSource = entry.Monitor;
            movementDestination = new Native.MonitorInfo { Size = Marshal.SizeOf(typeof(Native.MonitorInfo)) };
            movementTopology = true;
            if (!Native.GetMonitorInfo(Native.MonitorFromWindow(entry.Window, MonitorDefaultNearest), ref movementDestination)) movement.Cancel();
        }
        void EnsureMovementCurrent()
        {
            if (!MovementCurrent()) {
                movementInterrupted = true;
                if (!disposed) LastStatus = movement.Expired ? "Window move timed out; no further move was queued" : "Window move cancelled";
                throw new MovementInterruptedException();
            }
        }
        void EndMovement()
        {
            // A killed caller can have changed geometry before its native call returned.
            // Keep the pre-move state once, even when the final result is indeterminate.
            if (!undoMovement && movementMayHaveChanged && !movementRemembered && movementBefore != null &&
                (!movementKnownFailure || !UnchangedAfterFailure())) {
                history.Remember(movementBefore); returns.Clear();
            }
            movement.Exit();
            if (pendingUndo && !disposed) { pendingUndo = false; Undo(); movementInterrupted = true; }
        }
        bool UnchangedAfterFailure()
        {
            try {
                if (movementBefore.FullscreenBounds.HasValue) {
                    Native.Rect actual;
                    if (!Native.GetWindowRect(movementBefore.Window, out actual) || !AreaPolicy.Equal(actual, movementBefore.FullscreenBounds.Value)) return false;
                }
                var current = WindowHistory.Capture(movementBefore.Window);
                return current != null && current.Process == movementBefore.Process && current.ProcessStarted == movementBefore.ProcessStarted &&
                    current.IsNormal == movementBefore.IsNormal && current.Placement.ShowCommand == movementBefore.Placement.ShowCommand &&
                    current.Placement.Flags == movementBefore.Placement.Flags &&
                    AreaPolicy.Equal(current.Placement.NormalPosition, movementBefore.Placement.NormalPosition) &&
                    ReturnPlacement.SameMonitor(current.Monitor, movementBefore.Monitor) &&
                    current.ArrangedBounds.HasValue == movementBefore.ArrangedBounds.HasValue &&
                    (!current.ArrangedBounds.HasValue || AreaPolicy.Equal(current.ArrangedBounds.Value, movementBefore.ArrangedBounds.Value));
            } catch (Exception) { return false; }
        }
        bool AcceptNativeResult(WindowMoveWorker.Result result, bool geometry = true)
        {
            if (geometry) movementMayHaveChanged |= result.MutationAttempted;
            movementKnownFailure = result.Outcome == WindowMoveWorker.Outcome.Failed && result.CallerExited;
            if (result.Outcome == WindowMoveWorker.Outcome.TimedOut || result.Outcome == WindowMoveWorker.Outcome.Cancelled || !result.CallerExited) {
                movementInterrupted = true;
                LastStatus = result.Outcome == WindowMoveWorker.Outcome.TimedOut ?
                    "Window move timed out; no further move was queued" : "Window move cancelled";
                throw new MovementInterruptedException();
            }
            EnsureMovementCurrent();
            return result.Outcome == WindowMoveWorker.Outcome.Success;
        }
        bool BoundedPosition(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags)
        {
            EnsureMovementCurrent();
            return AcceptNativeResult(WindowMoveWorker.Position(window, movementBefore.Process, movementBefore.ProcessStarted,
                x, y, width, height, flags, movement.Deadline, MovementCurrent));
        }
        bool BoundedPlacement(IntPtr window, ref WindowHistory.Placement placement)
        {
            EnsureMovementCurrent();
            var form = SettingsForm.IsSettingsWindow(window) && IsIconic(window) ? Control.FromHandle(window) as SettingsForm : null;
            if (form != null && !form.InvokeRequired && (placement.ShowCommand == 1 || placement.ShowCommand == 3 ||
                placement.ShowCommand == 4 || placement.ShowCommand == 9)) {
                Native.Rect bounds;
                if (!FullscreenMovePolicy.TryRestoreBounds(placement.NormalPosition, undoMovement ? movementSource : movementDestination,
                    false, out bounds)) return false;
                // WinForms reapplies its own bounds during restore. Keep them in sync
                // with Windows for both a move and an Undo of a re-minimized window.
                var previous = form.RestoreBounds;
                form.Bounds = System.Drawing.Rectangle.FromLTRB(bounds.Left, bounds.Top, bounds.Right, bounds.Bottom);
                var restore = placement;
                // The move requests focus after landing. Avoid a second activation
                // half-way through a normal restore.
                if (!undoMovement && restore.ShowCommand == 1) restore.ShowCommand = 4;
                try { return WindowHistory.SetWindowPlacement(window, ref restore); }
                finally { if (SettingsForm.IsSettingsWindow(window) && IsIconic(window)) form.Bounds = previous; }
            }
            return AcceptNativeResult(WindowMoveWorker.Placement(window, movementBefore.Process, movementBefore.ProcessStarted,
                placement, movement.Deadline, MovementCurrent));
        }
        bool PositionWindow(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags)
        {
            EnsureMovementCurrent();
            bool result = MoveApi.Position(window, after, x, y, width, height, flags);
            movementMayHaveChanged |= result;
            EnsureMovementCurrent();
            return result;
        }
        bool PlaceWindow(IntPtr window, ref WindowHistory.Placement placement)
        {
            EnsureMovementCurrent();
            bool result = MoveApi.Placement(window, ref placement);
            movementMayHaveChanged |= result;
            EnsureMovementCurrent();
            return result;
        }
        void SetMoveStatus(bool moved, string success, string failure)
        {
            if (!movementInterrupted && !disposed && observedFullscreen == null && !preserveMoveStatus) LastStatus = moved ? success : failure;
            preserveMoveStatus = false;
        }
        static bool RestoredOnMonitor(IntPtr window, IntPtr monitor)
        {
            return monitor != IntPtr.Zero && IsWindowVisible(window) && !IsIconic(window) &&
                Native.MonitorFromWindow(window, 0) == monitor;
        }
        bool FocusFromShelf(IntPtr window, IntPtr restoreMonitor = default(IntPtr))
        {
            if (!BeginMovement(true, false)) return false;
            bool waitForRestore = restoreMonitor != IntPtr.Zero;
            try {
                movementBefore = MoveApi.Capture(window);
                if (movementBefore == null) return false;
                TrackMovementBefore(movementBefore);
                while (waitForRestore && !RestoredOnMonitor(window, restoreMonitor)) {
                    EnsureMovementCurrent();
                    Application.DoEvents();
                    EnsureMovementCurrent();
                    System.Threading.Thread.Sleep(5);
                }
                return FocusWindow(window) && (!waitForRestore || RestoredOnMonitor(window, restoreMonitor));
            } catch (MovementInterruptedException) {
                if (waitForRestore && !disposed && movement.Expired)
                    LastStatus = "Restore requested, but focus could not be confirmed";
                return false;
            }
            finally { EndMovement(); }
        }
        bool FocusWindow(IntPtr window)
        {
            EnsureMovementCurrent();
            if (MoveApi.Focus != null) { bool focused = MoveApi.Focus(window); EnsureMovementCurrent(); return focused; }
            // A nonactivating position change or a native restore often kept
            // keyboard focus. Do not start a second worker to focus it again.
            if (AlreadyFocused(window, GetForegroundWindow(), IsWindowVisible(window), IsIconic(window))) return true;
            bool accepted = AcceptNativeResult(WindowMoveWorker.Foreground(window, movementBefore.Process,
                movementBefore.ProcessStarted, movement.Deadline, MovementCurrent), false);
            if (!accepted) return false;
            // Cross-queue activation is asynchronous even after SetForegroundWindow
            // returns. Observe completion inside the existing operation budget.
            while (GetForegroundWindow() != window) {
                EnsureMovementCurrent(); Application.DoEvents();
                EnsureMovementCurrent(); System.Threading.Thread.Sleep(5);
            }
            EnsureMovementCurrent();
            return true;
        }
        internal static bool AlreadyFocused(IntPtr window, IntPtr foreground, bool visible, bool minimized)
        { return window != IntPtr.Zero && window == foreground && visible && !minimized; }
    }
}
