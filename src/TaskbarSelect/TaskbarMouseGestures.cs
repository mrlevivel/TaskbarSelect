using System;
using System.Diagnostics;
using System.Text;
using System.Windows.Forms;

namespace TaskbarSelect
{
    internal sealed partial class TaskbarMover
    {
        static bool IsTaskbar(IntPtr window)
        {
            var name = new StringBuilder(128); GetClassName(window, name, name.Capacity);
            return name.ToString() == "Shell_TrayWnd" || name.ToString() == "Shell_SecondaryTrayWnd";
        }

        internal event Action<System.Drawing.Point> PointerDown;
        internal Func<Point, PreviewTester.HoverSnapshot> MainThumbnailCardAt;
        internal Func<long> MainThumbnailInputVersion = () => 0;
        void ObserveHookDown(MouseData input, bool left)
        {
            if (left) diagnosticGestureBegan = false;
            IntPtr root = GetAncestor(WindowFromPoint(input.Position), GaRoot);
            TaskbarHookRoot kind = TaskbarHookRoot.Missing;
            if (root != IntPtr.Zero) {
                var name = new StringBuilder(128); GetClassName(root, name, name.Capacity);
                if (name.ToString() == "Shell_TrayWnd") kind = TaskbarHookRoot.Primary;
                else if (name.ToString() == "Shell_SecondaryTrayWnd") kind = TaskbarHookRoot.Secondary;
                else {
                    uint process, shell;
                    bool shellOwned = GetWindowThreadProcessId(root, out process) != 0 &&
                        GetWindowThreadProcessId(Native.GetShellWindow(), out shell) != 0 && process != 0 && process == shell;
                    kind = shellOwned ? (name.ToString() == "Progman" || name.ToString() == "WorkerW" ?
                        TaskbarHookRoot.ShellDesktop : TaskbarHookRoot.ShellOther) : TaskbarHookRoot.App;
                }
            }
            hookDiagnostics.Record(TaskbarNativeSelection.IsPhysicalPointer(input.Flags), left, kind, Stopwatch.GetTimestamp());
            if (left && (kind == TaskbarHookRoot.Primary || kind == TaskbarHookRoot.Secondary)) {
                gestureDiagnostics.Begin(kind == TaskbarHookRoot.Primary, false, TaskbarNativeSelection.IsPhysicalPointer(input.Flags),
                    false, false, false, false, false, 0, null);
                diagnosticGestureBegan = true;
                if (movement.Busy || !Enabled) {
                    gestureDiagnostics.Direct(movement.Busy ? TaskbarDirectDecision.Busy : TaskbarDirectDecision.Disabled);
                    gestureDiagnostics.Complete(TaskbarGestureRoute.Cancelled, false, false);
                }
            }
        }
        void BeginTaskbarGesture(IntPtr taskbar, IntPtr monitor, TaskbarTargets.Target target, bool physical)
        {
            var name = new StringBuilder(128); GetClassName(taskbar, name, name.Capacity);
            bool found = target != null;
            bool currentProof = found && TaskManagerShellIdentity.ProofFreshAt(target.ShellProof, Stopwatch.GetTimestamp(), Stopwatch.Frequency);
            int age = found ? (int)Math.Max(0, Math.Min(9999, (DateTime.UtcNow - target.Captured).TotalMilliseconds)) : 0;
            if (!diagnosticGestureBegan) gestureDiagnostics.Begin(name.ToString() == "Shell_TrayWnd", false, physical,
                false, false, false, false, false, 0, null);
            gestureDiagnostics.Cache(found, found && target.NeedsNativeSelection, found && target.ShellProof != null,
                currentProof, age, found ? target.Diagnostics : null);
        }
        void ObserveGestureProbe(TaskbarTargets.Probe probe)
        {
            if (probe == null || !probe.Complete) return;
            var target = probe.Result;
            gestureDiagnostics.Probe(probe.Diagnostics, target != null, target == null || target.Windows == null ? 0 : target.Windows.Length,
                target != null && target.NeedsNativeSelection, target != null && target.ShellProof != null,
                target != null && TaskManagerShellIdentity.ProofFreshAt(target.ShellProof, Stopwatch.GetTimestamp(), Stopwatch.Frequency));
        }
        // The hook service has decoded and checked this packet. Preserve the
        // original pointer only for forwarding through the native hook chain.
        IntPtr MouseEvent(int code, IntPtr message, IntPtr data, MouseData input)
        {
            if (disposed || code < 0) return CallNextHookEx(mouseHook, code, message, data);
            if (input.ExtraInfo == TaskbarInput.ReplayTag) return CallNextHookEx(mouseHook, code, message, data);
            int pointerMessage = message.ToInt32();
            if (pointerMessage >= LeftButtonDown && pointerMessage <= 0x020E) settingsRestoreGesture = null;
            bool otherButtonDown = pointerMessage == 0x204 || pointerMessage == 0x207 || pointerMessage == 0x20B;
            bool buttonDown = pointerMessage == LeftButtonDown || otherButtonDown;
            if (deferredClick != null) {
                if (buttonDown)
                    AbortDeferredClick();
                else if (pointerMessage == LeftButtonUp && !deferredClick.State.Released) {
                    ReleaseDeferredClick(input);
                    return new IntPtr(1);
                } else if (pointerMessage == MouseMove && !deferredClick.State.Released &&
                    (ModifiedClick() || TaskbarInput.IsDirectDrag(deferredClick.Origin, input.Position, deferredClick.DragThreshold))) {
                    var pending = deferredClick; pending.End = input.Position;
                    FinishDeferredClick(pending, pending.State.Abort(DeferredGeometryCurrent(pending)), false);
                    return new IntPtr(1);
                }
            }
            if (buttonDown) {
                ObserveHookDown(input, pointerMessage == LeftButtonDown);
                var observer = PointerDown;
                if (observer != null) try { observer(new System.Drawing.Point(input.Position.X, input.Position.Y)); } catch (Exception) { }
            }
            if (movement.Busy) {
                if (buttonDown) CancelPending();
                return CallNextHookEx(mouseHook, code, message, data);
            }
            if (otherButtonDown) StopProcessing();
            if (click != null && click.MinimizedThumbnail != null && (pointerMessage == 0x20A || pointerMessage == 0x20E))
                StopProcessing();
            if (pointerMessage == MouseMove && directPress != null &&
                TaskbarInput.IsDirectDrag(directOrigin, input.Position, directDragThreshold)) {
                HandOffDrag(input.Position, false);
                return new IntPtr(1);
            }
            if (pointerMessage == LeftButtonUp && directPress != null) {
                var pressed = directPress;
                directEnd = input.Position;
                if (TaskbarInput.IsDirectDrag(directOrigin, input.Position, directDragThreshold)) HandOffDrag(input.Position, true);
                else CompleteDirectPress(Contains(pressed.Button.ButtonBounds, input.Position),
                    TaskbarNativeSelection.IsPhysicalPointer(input.Flags), input.Time);
                return new IntPtr(1);
            }
            if (Enabled && pointerMessage == MouseMove) {
                TrackHover(input.Position);
                if (click != null) {
                    if (click.MinimizedThumbnail != null && click.ReleasedAt == DateTime.MinValue &&
                        (ModifiedClick() || !InsideTrackedThumbnail(click, input.Position))) StopProcessing();
                    else if (!click.SelectionStarted && TaskbarInput.IsDrag(click.Position, input.Position, SystemInformation.DragSize) &&
                        (GetAsyncKeyState(1) & 0x8000) != 0) StopProcessing();
                }
            }
            if (Enabled && pointerMessage == LeftButtonUp && click != null)
                return ReleaseTrackedClick(code, message, data, input);
            if (Enabled && pointerMessage == LeftButtonDown && BeginPointerClick(input))
                return new IntPtr(1);
            return CallNextHookEx(mouseHook, code, message, data);
        }

        IntPtr ReleaseTrackedClick(int code, IntPtr message, IntPtr data, MouseData input)
        {
            if (click.MinimizedThumbnail != null) {
                bool drift = TaskbarInput.IsDirectDrag(click.Position, input.Position, click.PreviewDragThreshold);
                bool validInput = TaskbarNativeSelection.IsPhysicalPointer(input.Flags) && !ModifiedClick() &&
                    InsideTrackedThumbnail(click, input.Position) && (!drift || unchecked(input.Time - click.NativeDownTime) <= 250);
                var hit = validInput && MainThumbnailCardAt != null ? MainThumbnailCardAt(input.Position) : null;
                var pending = click;
                IntPtr releaseMonitor = MonitorFromPoint(input.Position, MonitorDefaultNearest);
                // Either hook may run first. Let the reader count this button-up
                // before recording the input version against which later input is checked.
                IntPtr next = CallNextHookEx(mouseHook, code, message, data);
                if (click != pending) return next;
                if (pending.MinimizedThumbnail.Release(hit, releaseMonitor, validInput, input.Time, MainThumbnailInputVersion())) {
                    click.ReleasedAt = DateTime.UtcNow;
                    var card = pending.MinimizedThumbnail.Card;
                    ArmSettingsRestore(card.Window, card.Owner, card.Started, releaseMonitor, input);
                    TraceGroupedQa("preview-minimized-card-released");
                } else {
                    TraceGroupedQa("preview-minimized-card-release-rejected");
                    StopProcessing();
                }
                return next;
            }
            bool samePopupRelease = false;
            if (click.PreviewOnly) {
                bool modified = ModifiedClick();
                bool cancelled = IsPreviewReleaseCancelled(click.Position, input.Position, click.PreviewDragThreshold, modified);
                if (!modified && (cancelled ? IsWithinExplorerPreviewReleaseRadius(click.Position, input.Position, click.PreviewDpi) :
                    click.NativeSelection != null && !click.NativeSelection.HasPopupProof)) {
                    // Some Explorer versions activate the window without raising a popup
                    // foreground event. Hit-testing the same popup can supply that context.
                    IntPtr releaseLeaf = WindowFromPoint(input.Position);
                    IntPtr releasePopup = PreviewAt(releaseLeaf, GetAncestor(releaseLeaf, GaRoot), input.Position);
                    samePopupRelease = CanFollowExplorerPreviewRelease(modified,
                        click.NativeGesture == TaskbarNativeSelection.IsPhysicalPointer(input.Flags), click.NativeDownTime, input.Time,
                        click.Preview, releasePopup, click.TargetMonitor, MonitorFromPoint(input.Position, MonitorDefaultNearest));
                    if (cancelled) {
                        click.RequireExplorerPreviewSelection = samePopupRelease;
                        cancelled = !samePopupRelease;
                    }
                }
                if (!String.IsNullOrEmpty(groupedQaTracePath)) TraceGroupedQa("preview-up-arrived modified=" + modified + " cancelled=" + cancelled +
                    " dx=" + Math.Min(999L, Math.Abs((long)input.Position.X - click.Position.X)) +
                    " dy=" + Math.Min(999L, Math.Abs((long)input.Position.Y - click.Position.Y)) +
                    " threshold=" + click.PreviewDragThreshold.Width + "x" + click.PreviewDragThreshold.Height +
                    " explorer-selection=" + click.RequireExplorerPreviewSelection + " release-popup=" + samePopupRelease);
                if (cancelled) {
                    StopProcessing();
                    return CallNextHookEx(mouseHook, code, message, data);
                }
                click.PreviewReleasePoint = input.Position;
            }
            if (!click.PreviewOnly) {
                // Bind only the original physical up. The later verifier checks
                // that both points still belong to the same taskbar button.
                if (click.ReleasedAt == DateTime.MinValue && click.NativeGesture &&
                    TaskbarNativeSelection.IsPhysicalPointer(input.Flags) && !ModifiedClick())
                    click.OrdinaryRelease = new OrdinaryRestoreRelease { Position = input.Position, Time = input.Time };
                ArmSettingsIconRestore(click, input);
            }
            click.ReleasedAt = DateTime.UtcNow;
            if (click.NativeSelection != null) {
                click.NativeSelection.Release(input.Time, samePopupRelease);
                TraceGroupedQa("preview-up ticks=" + unchecked((int)(input.Time - click.NativeDownTime)));
            }
            return CallNextHookEx(mouseHook, code, message, data);
        }

        // Return true only when the direct or deferred path owns this down.
        bool BeginPointerClick(MouseData mouse)
        {
            if (ModifiedClick()) { StopProcessing(); return false; }
            IntPtr leaf = WindowFromPoint(mouse.Position), root = GetAncestor(leaf, GaRoot);
            IntPtr preview = PreviewAt(leaf, root, mouse.Position);
            if (preview != IntPtr.Zero) {
                if (TryTrackMinimizedThumbnail(mouse, preview)) return false;
                var now = DateTime.UtcNow;
                IntPtr monitor = MonitorFromPoint(mouse.Position, MonitorDefaultNearest);
                IntPtr foreground = GetForegroundWindow();
                if (foreground != preview) foreground = GetAncestor(foreground, GaRoot);
                var preceding = click;
                var groupProbe = foreground == preview && CanUseGroupButton(preceding, monitor, now) ? preceding.Verification : null;
                var origin = lastHoverTarget != null && now - lastHoverAt <= TimeSpan.FromSeconds(8) &&
                    MonitorFromPoint(lastHoverPoint, MonitorDefaultNearest) == monitor ? lastHoverTarget : null;
                if (groupProbe != null && origin != null && origin.Taskbar == preceding.Taskbar &&
                    origin.Button != null && Contains(origin.Button.ButtonBounds, preceding.Position) &&
                    (!groupProbe.Complete || groupProbe.Result == null || TaskbarTargets.SameButton(origin, groupProbe.Result))) groupProbe = null;
                if (groupProbe != null) preceding.Verification = null;
                StopProcessing();
                if (origin == null && groupProbe == null) {
                    TraceGroupedQa("preview-rejected-at-origin");
                    return false;
                }
                TraceGroupedQa(groupProbe == null ? "preview-accepted-hover" : "preview-accepted-group-click");
                TraceGroupedQa("preview-foreground-at-press=" + (foreground == preview));
                click = NewClick(mouse.Position);
                click.NativeGesture = TaskbarNativeSelection.IsPhysicalPointer(mouse.Flags); click.NativeDownTime = mouse.Time;
                click.Preview = preview;
                uint dpi;
                try { dpi = GetDpiForWindow(preview); } catch (EntryPointNotFoundException) { dpi = 96; }
                click.PreviewDpi = dpi;
                click.PreviewDragThreshold = TaskbarInput.DirectDragThreshold(SystemInformation.DragSize, dpi);
                click.NativeSelection = new NativePreviewSelection(preview, mouse.Time, foreground);
                if (groupProbe != null) {
                    click.GroupButtonClick = preceding;
                    click.PendingGroupOrigin = groupProbe;
                } else {
                    click.Origin = origin;
                    click.Verification = targets.VerifyPreview(origin, preview, mouse.Position);
                }
                click.SelectionStarted = true;
                click.SelectionTime = click.Time;
                click.PreviewTransition = true;
                click.PreviewOnly = true;
                activatedWindow = IntPtr.Zero;
                activatedAt = DateTime.MinValue;
                LastStatus = "Taskbar preview selection detected";
                timer.Start();
            } else if (IsTaskbar(root)) {
                Native.Rect taskbarBounds;
                bool insideTaskbar = Native.GetWindowRect(root, out taskbarBounds) && Contains(taskbarBounds, mouse.Position);
                if (!insideTaskbar && click != null) {
                    StopProcessing();
                } else if (insideTaskbar) {
                    var target = targets.Find(root, mouse.Position);
                    IntPtr monitor = MonitorFromPoint(mouse.Position, MonitorDefaultNearest);
                    BeginTaskbarGesture(root, monitor, target, TaskbarNativeSelection.IsPhysicalPointer(mouse.Flags));
                    if (TryStartDirectMove(target, monitor, mouse.Position,
                        TaskbarNativeSelection.IsPhysicalPointer(mouse.Flags), mouse.Time)) {
                        return true;
                    }
                    if (TryStartDeferredClick(target, root, monitor, mouse.Position,
                        TaskbarNativeSelection.IsPhysicalPointer(mouse.Flags), mouse.Time)) return true;
                    StopProcessing();
                    click = NewClick(mouse.Position);
                    gestureDiagnostics.DownContext(target != null && click.PriorWindow == target.Window && !click.PriorWasMinimized,
                        target != null && click.PriorWindow == target.Window && click.PriorMonitor == monitor);
                    click.NativeGesture = TaskbarNativeSelection.IsPhysicalPointer(mouse.Flags); click.NativeDownTime = mouse.Time;
                    click.Taskbar = root;
                    click.Origin = target;
                    click.Verification = targets.Verify(root, mouse.Position);
                    activatedWindow = IntPtr.Zero; activatedAt = DateTime.MinValue;
                    LastStatus = "Taskbar click detected";
                    TraceGroupedQa("button-down");
                    timer.Start();
                }
            } else if (click != null) {
                StopProcessing();
            }
            return false;
        }

        void RememberHover(IntPtr taskbar, Point point)
        {
            var target = targets.Find(taskbar, point);
            if (target == null) return;
            lastHoverPoint = point; lastHoverAt = DateTime.UtcNow;
            lastHoverTarget = target;
        }

        bool TryTrackMinimizedThumbnail(MouseData input, IntPtr preview)
        {
            if (MainThumbnailCardAt == null || !TaskbarNativeSelection.IsPhysicalPointer(input.Flags)) return false;
            var card = MainThumbnailCardAt(input.Position);
            if (card == null || card.Popup != preview || !IsIconic(card.Window) || !ThumbnailWindowIsCurrent(card)) return false;
            IntPtr monitor = MonitorFromPoint(input.Position, MonitorDefaultNearest);
            IntPtr source = Native.MonitorFromWindow(card.Window, MonitorDefaultNearest);
            if (monitor == IntPtr.Zero || source == IntPtr.Zero || source == monitor) return false;

            // Capture the exact card while Explorer still exposes it. Keep both
            // packets native so Explorer can restore the selected window.
            StopProcessing();
            click = NewClick(input.Position);
            click.TargetMonitor = monitor;
            click.NativeDownTime = input.Time;
            click.PreviewOnly = true;
            click.SelectionStarted = true;
            click.MinimizedThumbnail = new NativeThumbnailLeftSelection(card, monitor, input.Time);
            uint dpi;
            try { dpi = GetDpiForWindow(card.Popup); } catch (EntryPointNotFoundException) { dpi = 96; }
            click.PreviewDpi = dpi;
            click.PreviewDragThreshold = TaskbarInput.DirectDragThreshold(SystemInformation.DragSize, dpi);
            activatedWindow = IntPtr.Zero;
            activatedAt = DateTime.MinValue;
            LastStatus = "Waiting for Windows to restore the selected preview";
            TraceGroupedQa("preview-minimized-card-pressed");
            timer.Start();
            return true;
        }

        internal static bool InsideTrackedThumbnail(Click candidate, Point point)
        {
            return IsWithinExplorerPreviewReleaseRadius(candidate.Position, point, candidate.PreviewDpi) &&
                NativeTaskbar.Inside(candidate.MinimizedThumbnail.Card.Body, new NativeTaskbar.Pixel { X = point.X, Y = point.Y });
        }

        static bool ThumbnailWindowIsCurrent(PreviewTester.HoverSnapshot card)
        {
            uint process;
            return card.Owner != 0 && card.Thread != 0 && card.Started > 0 && IsWindowVisible(card.Window) &&
                GetAncestor(card.Window, GaRoot) == card.Window &&
                GetWindowThreadProcessId(card.Window, out process) == card.Thread && process == card.Owner &&
                NativeProcessIdentity.Started(process) == card.Started;
        }

        sealed class SettingsRestoreGesture
        {
            internal IntPtr Window, Source, Destination, OriginalForeground;
            internal uint Process, UpTime;
            internal long Started;
            internal Point ReleasePoint;
        }

        SettingsRestoreGesture settingsRestoreGesture;

        internal static bool IsSingleSettingsIcon(TaskbarTargets.Target icon)
        {
            uint process;
            return icon != null && icon.Button != null && !icon.Button.Grouped &&
                icon.Windows != null && icon.Windows.Length == 1 && SettingsForm.IsSettingsWindow(icon.Window) &&
                GetWindowThreadProcessId(icon.Window, out process) != 0 && process == icon.Process &&
                process == NativeProcessIdentity.Current.Process;
        }

        void ArmSettingsIconRestore(Click candidate, MouseData input)
        {
            var probe = candidate.Verification;
            var icon = probe != null && probe.Complete ? probe.Result : candidate.Origin;
            if (!IsSingleSettingsIcon(icon) || candidate.ReleasedAt != DateTime.MinValue ||
                !candidate.NativeGesture || !TaskbarNativeSelection.IsPhysicalPointer(input.Flags) ||
                !TaskbarNativeSelection.IsFreshGesture(candidate.NativeDownTime, input.Time) || ModifiedClick() ||
                TaskbarInput.IsDrag(candidate.Position, input.Position, SystemInformation.DragSize) ||
                GetAncestor(WindowFromPoint(input.Position), GaRoot) != icon.Taskbar ||
                MonitorFromPoint(input.Position, MonitorDefaultNearest) != candidate.TargetMonitor) return;
            var release = targets.Find(icon.Taskbar, input.Position);
            if (IsSingleSettingsIcon(release) && TaskbarTargets.SameButton(icon, release)) {
                // Ordinary taskbar resolution does not populate ProcessStarted.
                // The exact HWND is owned by this process, whose lifetime is known.
                ArmSettingsRestore(icon.Window, icon.Process, NativeProcessIdentity.Current.Started, candidate.TargetMonitor, input);
            }
        }

        void ArmSettingsRestore(IntPtr window, uint process, long started, IntPtr destination, MouseData input)
        {
            if (!SettingsForm.IsSettingsWindow(window) || started <= 0 || !IsIconic(window) || !ActionAllowed || MovementBusy) return;
            IntPtr source = Native.MonitorFromWindow(window, MonitorDefaultNearest);
            if (source == IntPtr.Zero || destination == IntPtr.Zero || source == destination) return;
            settingsRestoreGesture = new SettingsRestoreGesture { Window = window, Source = source, Destination = destination,
                Process = process, Started = started, UpTime = input.Time, ReleasePoint = input.Position,
                OriginalForeground = foregroundWindow() };
        }

        // Only Settings can consume this proof, while the native restore is still pending.
        internal bool TryTakeSettingsRestoreTarget(IntPtr window, out IntPtr monitor)
        {
            monitor = IntPtr.Zero;
            var gesture = settingsRestoreGesture;
            if (gesture == null || gesture.Window != window) return false;
            settingsRestoreGesture = null;
            uint process, lastInput = NativeTaskbar.InputTime();
            var current = foregroundWindow();
            if (current != IntPtr.Zero && current != gesture.OriginalForeground && current != window &&
                !IsTaskbar(current) && !IsTaskbarPreviewWindow(current)) return false;
            if (!Enabled || !ActionAllowed || MovementBusy || ModifiedClick() ||
                unchecked((uint)Environment.TickCount - gesture.UpTime) > 250 || lastInput == 0 ||
                unchecked((int)(lastInput - gesture.UpTime)) > 0 || !SettingsForm.IsSettingsWindow(window) || !IsIconic(window) ||
                GetWindowThreadProcessId(window, out process) == 0 || process != gesture.Process ||
                NativeProcessIdentity.Started(process) != gesture.Started || IsExcluded(window) ||
                Native.MonitorFromWindow(window, MonitorDefaultNearest) != gesture.Source ||
                MonitorFromPoint(gesture.ReleasePoint, MonitorDefaultNearest) != gesture.Destination) return false;
            monitor = gesture.Destination;
            return true;
        }

        void TrackHover(Point point)
        {
            IntPtr leaf = WindowFromPoint(point), root = GetAncestor(leaf, GaRoot);
            IntPtr preview = PreviewAt(leaf, root, point);
            if (preview != IntPtr.Zero && lastHoverTarget != null && DateTime.UtcNow - lastHoverAt < TimeSpan.FromSeconds(8)) {
                lastHoverAt = DateTime.UtcNow;
                targets.RequestPreview(lastHoverTarget, preview, point);
                hoverTimer.Start();
            } else if (IsTaskbar(root)) {
                targets.Request(root, point); RememberHover(root, point); hoverTimer.Start();
            } else { targets.LeaveHover(); hoverTimer.Stop(); }
        }

        static IntPtr PreviewAt(IntPtr leaf, IntPtr root, Point point)
        {
            if (IsTaskbarPreviewWindow(root)) return root;
            Native.Rect bounds;
            if (!IsTaskbar(root) || (Native.GetWindowRect(root, out bounds) && Contains(bounds, point))) return IntPtr.Zero;
            // Windows can parent a thumbnail popup to the taskbar. GA_ROOT then
            // returns the bar, so inspect the native child ancestry as well.
            for (int depth = 0; leaf != IntPtr.Zero && leaf != root && depth < 8; depth++, leaf = GetAncestor(leaf, 1))
                if (IsTaskbarPreviewWindow(leaf)) return leaf;
            return IntPtr.Zero;
        }

        internal bool HandOffDrag(Point point, bool released)
        {
            if (directPress == null) return false;
            Point origin = directOrigin;
            directPress = null;
            StopProcessing();
            bool replayed = replayInput(origin, point, released);
            LastStatus = replayed ? "Used normal Windows icon dragging" : "Windows could not resume this drag";
            return replayed;
        }

        internal static bool Contains(Native.Rect bounds, Point point)
        {
            return point.X >= bounds.Left && point.X < bounds.Right && point.Y >= bounds.Top && point.Y < bounds.Bottom;
        }

        Click NewClick(Point position)
        {
            IntPtr priorWindow = GetAncestor(foregroundWindow(), GaRoot);
            uint priorProcess;
            GetWindowThreadProcessId(priorWindow, out priorProcess);
            return new Click {
                Position = position,
                TargetMonitor = MonitorFromPoint(position, MonitorDefaultNearest),
                PriorWindow = priorWindow, PriorProcess = priorProcess, PriorWasMinimized = IsIconic(priorWindow),
                PriorMonitor = priorWindow == IntPtr.Zero ? IntPtr.Zero : Native.MonitorFromWindow(priorWindow, MonitorDefaultNearest),
                Time = DateTime.UtcNow
            };
        }

        static bool IsTaskbarPreviewWindow(IntPtr window)
        {
            if (window == IntPtr.Zero) return false;
            var name = new StringBuilder(128);
            GetClassName(window, name, name.Capacity);
            string className = name.ToString();
            if (!className.Equals("XamlExplorerHostIslandWindow", StringComparison.Ordinal) &&
                !className.Equals("TaskListThumbnailWnd", StringComparison.Ordinal)) return false;
            uint processId, shellProcessId;
            GetWindowThreadProcessId(window, out processId);
            GetWindowThreadProcessId(Native.GetShellWindow(), out shellProcessId);
            return processId != 0 && processId == shellProcessId;
        }
    }
}
