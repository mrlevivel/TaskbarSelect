using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace TaskbarSelect
{
    internal sealed partial class TaskbarMover
    {
        internal bool MoveToMonitor(IntPtr window, IntPtr targetMonitor)
        { return MoveToMonitor(window, targetMonitor, null); }
        internal bool MoveFromTaskbar(IntPtr window, IntPtr targetMonitor)
        { return MoveToMonitor(window, targetMonitor, null, true); }
        bool AuthorizedHiddenMinimize(ShelfWindow expected)
        {
            ShelfWindow current;
            return expected != null && ShelfMinimizes.TryRead(expected, ExcludedApps, out current) &&
                !IsWindowVisible(current.Handle) && IsIconic(current.Handle);
        }
        bool MoveToMonitor(IntPtr window, IntPtr targetMonitor, ShelfWindow shelfSelection, bool fromTaskbar = false,
            PreviewTester.HoverSnapshot thumbnailSelection = null)
        {
            if (!BeginMovement(shelfSelection != null, false)) return false;
            fullscreenObservation.Stop(); observedFullscreen = null;
            bool completed = false;
            try {
                completed = MoveToMonitorCore(window, targetMonitor, shelfSelection, fromTaskbar, thumbnailSelection);
                return completed;
            }
            catch (MovementInterruptedException) {
                movementInterrupted = true;
                returns.Clear();
                if (!disposed) LastStatus = movement.Expired ? "Window move timed out; no further move was queued" : "Window move cancelled";
                return false;
            } finally {
                // A partial native change must never become a sizing hint.
                if (!completed && movementRemembered) returns.Clear();
                movingWindow = IntPtr.Zero;
                EndMovement();
            }
        }
        bool MoveToMonitorCore(IntPtr window, IntPtr targetMonitor, ShelfWindow shelfSelection, bool fromTaskbar,
            PreviewTester.HoverSnapshot thumbnailSelection)
        {
            var previousMove = ReturnFor(window);
            bool hidden = !IsWindowVisible(window);
            if (!IsWindow(window) || (hidden && (shelfSelection == null || shelfSelection.Handle != window || !AuthorizedHiddenMinimize(shelfSelection)))) return false;
            if (IsExcluded(window)) { LastStatus = "App excluded from window movement"; return false; }
            // Taskbar, Ghost Bar and shortcut moves share the catalog's classifier,
            // including captionless maximized windows. Recovery Undo remains usable.
            bool fullscreen; Native.Rect fullscreenBounds;
            if (!WindowShelfCatalog.TryReadFullscreenMovement(window, out fullscreen, out fullscreenBounds)) {
                preserveMoveStatus = true;
                LastStatus = "Restore this window first, then retry the move; its fullscreen restore bounds are unavailable";
                return false;
            }
            if (fullscreen && !AllowMovingFullscreenApps) { LastStatus = "Enable Allow moving fullscreen apps first"; return false; }
            IntPtr sourceMonitor = Native.MonitorFromWindow(window, MonitorDefaultNearest);
            if (sourceMonitor == IntPtr.Zero || targetMonitor == IntPtr.Zero) return false;
            if (sourceMonitor == targetMonitor) return true;
            // Every route pumps messages while the app negotiates its size.
            // Don't start a focus reveal in the middle of a move or a refit.
            movingWindow = window;
            var source = new Native.MonitorInfo { Size = Marshal.SizeOf(typeof(Native.MonitorInfo)) };
            var target = new Native.MonitorInfo { Size = Marshal.SizeOf(typeof(Native.MonitorInfo)) };
            Native.Rect current;
            if (!Native.GetMonitorInfo(sourceMonitor, ref source) || !Native.GetMonitorInfo(targetMonitor, ref target) || !Native.GetWindowRect(window, out current)) return false;
            movementSource = source; movementDestination = target; movementTopology = true;
            var before = MoveApi.Capture(window);
            // Every native mutation needs a usable recovery snapshot, including
            // visible windows. A rejected move must leave the earlier move intact.
            if (before == null) return false;
            if (shelfSelection != null && (before.Process != shelfSelection.Process || before.ProcessStarted != shelfSelection.ProcessStarted)) return false;
            if (thumbnailSelection != null && (before.Window != thumbnailSelection.Window || before.Process != thumbnailSelection.Owner ||
                before.ProcessStarted != thumbnailSelection.Started || !ThumbnailWindowIsCurrent(thumbnailSelection) ||
                !IsCurrentForeground(window))) return false;
            movementBefore = before; EnsureMovementCurrent();
            if (fullscreen) {
                ShelfWindow identity;
                if (!WindowShelfCatalog.TryReadWindow(window, true, out identity) || identity.Process != before.Process || identity.ProcessStarted != before.ProcessStarted ||
                    (shelfSelection != null && !WindowShelfPolicy.SameWindow(shelfSelection, identity))) return false;
                before.FullscreenBounds = fullscreenBounds;
                bool recorded = false;
                if (IsIconic(window)) {
                    // Restore only after the shared gate and recovery capture.
                    // WINDOWPLACEMENT retains source restore geometry; subsequent
                    // positioning requests the full destination bounds, never a
                    // work-area resize of a minimized fullscreen app.
                    var restore = before.Placement;
                    restore.ShowCommand = restore.ShowCommand == 3 ? 3 : 4;
                    if (!PlaceWindow(window, ref restore)) return false;
                    RememberMove(before, ref recorded);
                    while (IsIconic(window)) {
                        EnsureMovementCurrent(); Application.DoEvents();
                        EnsureMovementCurrent(); System.Threading.Thread.Sleep(5);
                    }
                }
                // Use the unchanged worker/coordinator and the same identity/deadline
                // authorization as every native move; only the requested bounds differ.
                var bounds = target.Monitor;
                bool fullMoved = PositionWindow(window, IntPtr.Zero, bounds.Left, bounds.Top, bounds.Right - bounds.Left, bounds.Bottom - bounds.Top,
                    SwpNoActivate | SwpNoOwnerZOrder | SwpNoZOrder);
                if (fullMoved) {
                    RememberMove(before, ref recorded);
                    FocusWindow(window);
                    StartFullscreenObservation(identity, target);
                }
                return fullMoved;
            }
            if (shelfSelection != null && ShelfMinimizes.RestoreMaximized(shelfSelection, ExcludedApps))
                before.Placement.ShowCommand = 3;
            bool moved;
            bool remembered = false;
            bool wasMinimized = IsIconic(window);
            bool wasMaximized = IsZoomed(window);
            bool shouldBeMaximized = wasMaximized;
            if (wasMinimized || wasMaximized) {
                Native.Rect normalScreen;
                var placement = MapRestorePlacement(window, before.Placement, source, target, out normalScreen);
                var restoreSource = wasMinimized && ScaleWindowSizeToMonitor ? RelativeRestoreSource(before, source) : null;
                ReturnPlacement continued = null;
                if (restoreSource != null) {
                    var normal = restoreSource.VisibleBounds.Value;
                    var visible = normal;
                    Native.Rect mapped;
                    continued = ContinueRelativeMove(previousMove, restoreSource, normal, ref visible, target, out mapped, true);
                    if (continued != null) normalScreen = mapped;
                    normalScreen = FitBeforeShrink(before, normal, visible, normalScreen, sourceMonitor, targetMonitor, target.Work);
                    placement.NormalPosition = ToWorkspace(normalScreen, target);
                }
                shouldBeMaximized = placement.ShowCommand == 3;
                if (!wasMinimized) {
                    if (!PositionWindow(window, IntPtr.Zero, target.Work.Left, target.Work.Top,
                        target.Work.Right - target.Work.Left, target.Work.Bottom - target.Work.Top,
                        SwpNoActivate | SwpNoOwnerZOrder | SwpNoZOrder)) return false;
                    RememberMove(before, ref remembered);
                }
                if (hidden && !AuthorizedHiddenMinimize(shelfSelection)) return false;
                moved = PlaceWindow(window, ref placement);
                if (moved) RememberMove(before, ref remembered);
                // Some apps reapply their own floating bounds during the normal restore.
                // Complete this move once after restoration; never unmaximize a restore.
                Native.Rect restoredBounds;
                if (moved && wasMinimized && placement.ShowCommand == 1 && !IsIconic(window) && !IsZoomed(window) &&
                    Native.GetWindowRect(window, out restoredBounds) && !AreaPolicy.Equal(restoredBounds, normalScreen) &&
                    !RestoredAtMinimum(restoreSource, normalScreen, restoredBounds))
                    moved = PositionWindow(window, IntPtr.Zero, normalScreen.Left, normalScreen.Top,
                        normalScreen.Right - normalScreen.Left, normalScreen.Bottom - normalScreen.Top,
                        SwpNoActivate | SwpNoOwnerZOrder | SwpNoZOrder);
                if (moved && restoreSource != null) {
                    var normal = restoreSource.VisibleBounds.Value;
                    returns.Remember(CompleteRelativeMove(window, continued, restoreSource, normal, normal, normalScreen, source, target, true));
                }
            } else {
                bool arranged = before.ArrangedBounds.HasValue;
                bool relative = ScaleWindowSizeToMonitor;
                // Keep the source geometry and identity from the same capture.
                if (relative && before.VisibleBounds.HasValue) current = before.VisibleBounds.Value;
                Native.Rect visible;
                // This process is PerMonitorV2: GetWindowRect and DWM bounds are physical
                // screen pixels. Never use minimized/maximized DWM bounds for restore geometry.
                bool verifiedFrame = Native.DwmGetWindowAttribute(window, 9, out visible, Marshal.SizeOf(typeof(Native.Rect))) == 0 &&
                    ValidVisibleFrame(current, visible);
                if (!verifiedFrame)
                    visible = current;
                ReturnPlacement continued = null;
                Native.Rect mapped = new Native.Rect();
                if (relative) continued = ContinueRelativeMove(previousMove, before, current, ref visible, target, out mapped);
                if (continued == null && !ReturnPlacement.Take(ref previousMove, before, current, target, relative, out mapped))
                    mapped = MapFramedWindow(current, visible, source.Work, target.Work, ScaleWindowSizeToMonitor, arranged);
                if (relative) mapped = FitBeforeShrink(before, current, visible, mapped, sourceMonitor, targetMonitor, target.Work);
                moved = PositionOrdinaryWindow(window, mapped, before);
                if (moved) {
                    RememberMove(before, ref remembered);
                    if (relative) returns.Remember(CompleteRelativeMove(window, continued, before, current, visible, mapped, source, target));
                    else {
                        Native.Rect actual;
                        var after = MoveApi.Capture(window);
                        EnsureMovementCurrent();
                        if (foregroundHook != IntPtr.Zero && verifiedFrame && ReturnPlacement.SameMonitor(before.Monitor, source) &&
                            Native.GetWindowRect(window, out actual))
                            returns.Remember(ReturnPlacement.Create(before, after, current, visible, mapped, actual, target, ScaleWindowSizeToMonitor, arranged));
                    }
                }
            }
            if (!moved) return false;
            EnsureMovementCurrent();
            if (Native.MonitorFromWindow(window, MonitorDefaultNearest) != targetMonitor ||
                !IsWindowVisible(window) || IsIconic(window) || IsZoomed(window) != shouldBeMaximized ||
                NativeProcessIdentity.Started(before.Process) != before.ProcessStarted)
                return MoveNotConfirmed();
            // Explorer's activation usually carried through the nonactivating move.
            if (!fromTaskbar || foregroundWindow() != window) FocusWindow(window);
            return true;
        }

        WindowHistory.Placement MapRestorePlacement(IntPtr window, WindowHistory.Placement placement, Native.MonitorInfo source,
            Native.MonitorInfo target, out Native.Rect normalScreen)
        {
            // WINDOWPLACEMENT uses workspace coordinates for ordinary app windows.
            var normal = placement.NormalPosition;
            Offset(ref normal, source.Work.Left - source.Monitor.Left, source.Work.Top - source.Monitor.Top);
            normalScreen = MapWindow(normal, source.Work, target.Work);
            var settings = SettingsForm.IsSettingsWindow(window) && IsIconic(window) ? Control.FromHandle(window) as SettingsForm : null;
            if (settings != null && !settings.InvokeRequired) {
                var minimum = settings.MinimumSize;
                if (normalScreen.Right - normalScreen.Left < minimum.Width || normalScreen.Bottom - normalScreen.Top < minimum.Height) {
                    normalScreen.Right = Math.Max(normalScreen.Right, normalScreen.Left + minimum.Width);
                    normalScreen.Bottom = Math.Max(normalScreen.Bottom, normalScreen.Top + minimum.Height);
                    Native.Rect fitted;
                    if (TryFitMovedWindow(normalScreen, normalScreen, target.Work, out fitted)) normalScreen = fitted;
                }
            }
            placement.NormalPosition = ToWorkspace(normalScreen, target);
            placement.MaxPosition = new WindowHistory.Point { X = -1, Y = -1 };
            return placement;
        }

        static Native.Rect ToWorkspace(Native.Rect bounds, Native.MonitorInfo monitor)
        {
            Offset(ref bounds, monitor.Monitor.Left - monitor.Work.Left, monitor.Monitor.Top - monitor.Work.Top);
            return bounds;
        }

        // Explorer is already restoring this exact Settings window. Stage its restore
        // rectangle while iconic, leaving foreground and show state to Explorer.
        internal void StageSettingsRestore(SettingsForm form, IntPtr destination)
        {
            var window = form.Handle;
            if (!SettingsForm.IsSettingsWindow(window) || form.InvokeRequired || !IsIconic(window)) return;
            var before = MoveApi.Capture(window);
            var target = new Native.MonitorInfo { Size = Marshal.SizeOf(typeof(Native.MonitorInfo)) };
            if (before == null || !Native.GetMonitorInfo(destination, ref target) || before.Monitor.Device == target.Device) return;
            Native.Rect normal;
            var placement = MapRestorePlacement(window, before.Placement, before.Monitor, target, out normal);
            var bounds = System.Drawing.Rectangle.FromLTRB(normal.Left, normal.Top, normal.Right, normal.Bottom);
            var previous = form.RestoreBounds;
            bool maximized = placement.ShowCommand == 3;
            placement.ShowCommand = 7; // SW_SHOWMINNOACTIVE
            form.Bounds = bounds;
            if (!WindowHistory.SetWindowPlacement(window, ref placement)) { form.Bounds = previous; return; }
            StopProcessing();
            form.ExpectNativeRestore(bounds, maximized, before.Monitor, target, delegate {
                if (disposed || !SettingsForm.IsSettingsWindow(window)) return;
                var current = WindowHistory.ReadPlacement(window);
                if (IsIconic(window) && current.HasValue && AreaPolicy.Equal(current.Value.NormalPosition, placement.NormalPosition)) {
                    // Windows abandoned this restore. Revert only our still-pending placement.
                    var rollback = before.Placement;
                    rollback.ShowCommand = 7;
                    form.Bounds = previous;
                    if (!WindowHistory.SetWindowPlacement(window, ref rollback)) form.Bounds = bounds;
                }
                var after = MoveApi.Capture(window);
                bool reachedDestination = RestoredOnMonitor(window, destination);
                var outcome = ObserveSettingsRestore(before, after, target, reachedDestination, IsZoomed(window));
                if (outcome == SettingsRestoreOutcome.Moved || outcome == SettingsRestoreOutcome.Changed) {
                    history.Remember(before);
                    returns.Clear();
                }
                LastStatus = outcome == SettingsRestoreOutcome.Moved ? "Moved Settings to the selected monitor" :
                    outcome == SettingsRestoreOutcome.Changed ? "Settings restore did not reach the requested display and state; Undo is available" :
                    "Settings restore to the selected monitor could not be confirmed";
            });
        }

        internal enum SettingsRestoreOutcome { Unconfirmed, Changed, Moved }

        internal static SettingsRestoreOutcome ObserveSettingsRestore(WindowHistory.Entry before, WindowHistory.Entry after,
            Native.MonitorInfo target, bool restoredOnDestination, bool maximized)
        {
            if (after == null || after.Window != before.Window || after.Process != before.Process ||
                after.ProcessStarted != before.ProcessStarted) return SettingsRestoreOutcome.Unconfirmed;
            bool expectedMaximized = before.Placement.ShowCommand == 3;
            if (restoredOnDestination && maximized == expectedMaximized && ReturnPlacement.SameMonitor(after.Monitor, target))
                return SettingsRestoreOutcome.Moved;
            // The native click can restore Settings normally on the source display
            // even when our move failed. Only a changed placement needs move Undo.
            if (!String.Equals(after.Monitor.Device, before.Monitor.Device, StringComparison.OrdinalIgnoreCase) ||
                !AreaPolicy.Equal(after.Placement.NormalPosition, before.Placement.NormalPosition) ||
                (after.Placement.ShowCommand == 3) != expectedMaximized)
                return SettingsRestoreOutcome.Changed;
            return SettingsRestoreOutcome.Unconfirmed;
        }

        bool PositionOrdinaryWindow(IntPtr window, Native.Rect bounds, WindowHistory.Entry before)
        {
            const uint flags = SwpNoActivate | SwpNoOwnerZOrder | SwpNoZOrder;
            bool accepted = PositionWindow(window, IntPtr.Zero, bounds.Left, bounds.Top,
                bounds.Right - bounds.Left, bounds.Bottom - bounds.Top, flags);
            if (!OrdinaryPositionUnchanged(before)) return accepted;
            if (accepted) {
                // The native request finished but the window kept every part of
                // its original placement. Retry once in this movement's budget.
                accepted = PositionWindow(window, IntPtr.Zero, bounds.Left, bounds.Top,
                    bounds.Right - bounds.Left, bounds.Bottom - bounds.Top, flags);
                if (!OrdinaryPositionUnchanged(before)) return accepted;
            }
            // There is no mutation to undo. Ambiguous or partial observations
            // never reach this path, so the recovery entry is retained for those.
            movementMayHaveChanged = false;
            return MoveNotConfirmed();
        }

        bool OrdinaryPositionUnchanged(WindowHistory.Entry before)
        {
            if (!before.IsNormal || !before.VisibleBounds.HasValue) return false;
            var after = MoveApi.Capture(before.Window);
            EnsureMovementCurrent();
            if (after == null || !after.IsNormal || !after.VisibleBounds.HasValue || !IsWindowVisible(before.Window) ||
                after.Window != before.Window || after.Process != before.Process || after.ProcessStarted != before.ProcessStarted ||
                !ReturnPlacement.SameMonitor(before.Monitor, after.Monitor) ||
                !AreaPolicy.Equal(before.VisibleBounds.Value, after.VisibleBounds.Value) ||
                before.ArrangedBounds.HasValue != after.ArrangedBounds.HasValue ||
                (before.ArrangedBounds.HasValue && !AreaPolicy.Equal(before.ArrangedBounds.Value, after.ArrangedBounds.Value)))
                return false;
            var prior = before.Placement;
            var read = after.Placement;
            return prior.ShowCommand == read.ShowCommand && prior.Flags == read.Flags &&
                prior.MinPosition.X == read.MinPosition.X && prior.MinPosition.Y == read.MinPosition.Y &&
                prior.MaxPosition.X == read.MaxPosition.X && prior.MaxPosition.Y == read.MaxPosition.Y &&
                AreaPolicy.Equal(prior.NormalPosition, read.NormalPosition);
        }

        bool MoveNotConfirmed()
        {
            preserveMoveStatus = true;
            LastStatus = "The app did not reach the selected display";
            return false;
        }

        ReturnPlacement CompleteRelativeMove(IntPtr window, ReturnPlacement continued, WindowHistory.Entry before, Native.Rect original,
            Native.Rect originalVisible, Native.Rect requested, Native.MonitorInfo source, Native.MonitorInfo target, bool restoring = false)
        {
            WindowHistory.Entry after;
            Native.Rect actual, visible;
            if (!ObserveRelativeMove(window, before, out after, out actual, out visible)) return null;
            bool onTarget = ReturnPlacement.SameMonitor(after.Monitor, target);
            bool atRequestedOrigin = actual.Left == requested.Left && actual.Top == requested.Top &&
                OverlapsWorkArea(visible, target.Work);
            Native.Rect fitted;
            if ((onTarget || atRequestedOrigin) && TryFitMovedWindow(actual, visible, target.Work, out fitted)) {
                // Keep the size the app actually accepted. This uses the same
                // bounded worker, deadline, and Undo snapshot as the first move.
                Native.Rect latest;
                if (Native.GetWindowRect(window, out latest) && AreaPolicy.Equal(latest, actual))
                    PositionWindow(window, IntPtr.Zero, fitted.Left, fitted.Top, fitted.Right - fitted.Left, fitted.Bottom - fitted.Top,
                        SwpNoActivate | SwpNoOwnerZOrder | SwpNoZOrder);
                if (!ObserveRelativeMove(window, before, out after, out actual, out visible)) return null;
            }
            if (!ValidVisibleFrame(target.Work, visible)) {
                preserveMoveStatus = true;
                LastStatus = "The app did not fit within this display; Undo is available";
            }
            if (!ReturnPlacement.SameMonitor(before.Monitor, source)) return null;
            return ReturnPlacement.CreateRelative(continued, before, after, original, originalVisible, actual, visible, target, restoring);
        }

        bool ObserveRelativeMove(IntPtr window, WindowHistory.Entry before, out WindowHistory.Entry after,
            out Native.Rect actual, out Native.Rect visible)
        {
            after = MoveApi.Capture(window);
            EnsureMovementCurrent();
            actual = visible = new Native.Rect();
            if (after == null || after.Window != before.Window || after.Process != before.Process ||
                after.ProcessStarted != before.ProcessStarted || !after.IsNormal || after.FullscreenBounds.HasValue) return false;
            if (after.VisibleBounds.HasValue) actual = after.VisibleBounds.Value;
            else if (!Native.GetWindowRect(window, out actual)) return false;
            if (!ValidVisibleFrame(actual, actual)) return false;
            if (Native.DwmGetWindowAttribute(window, 9, out visible, Marshal.SizeOf(typeof(Native.Rect))) != 0 || !ValidVisibleFrame(actual, visible))
                visible = actual;
            return true;
        }

        void RememberMove(WindowHistory.Entry before, ref bool remembered)
        {
            if (remembered) return;
            // Preserve recovery as soon as the first native change succeeds. A
            // later placement/restore correction may fail or throw after that.
            history.Remember(before);
            if (ScaleWindowSizeToMonitor) returns.Forget(before.Window);
            else returns.Clear();
            remembered = true; movementRemembered = true;
        }

        static void Offset(ref Native.Rect rect, int x, int y)
        {
            rect.Left += x; rect.Right += x; rect.Top += y; rect.Bottom += y;
        }
    }
}
