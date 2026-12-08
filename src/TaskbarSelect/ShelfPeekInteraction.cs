using System;
using System.Drawing;
using System.Runtime.InteropServices;

namespace TaskbarSelect
{
    internal sealed class ShelfPeekDwell
    {
        internal const int DelayMilliseconds = 300;
        int candidate = -1;
        long entered;
        bool attempted;
        internal void Reset() { candidate = -1; entered = 0; attempted = false; }
        internal bool Update(int item, long now, bool quiet)
        {
            if (item < 0 || !quiet) { Reset(); return false; }
            if (candidate != item || now < entered) { candidate = item; entered = now; attempted = false; return false; }
            if (attempted || now - entered < DelayMilliseconds) return false;
            attempted = true; return true;
        }
    }

    internal sealed class ShelfFocusHandoff
    {
        internal const int TimeoutMilliseconds = 700;
        const int HiddenRestoreMilliseconds = 200;
        readonly IntPtr previous, selected;
        readonly long started;
        readonly int settleMilliseconds;
        readonly bool restoring;
        readonly Func<IntPtr, bool> transientForeground;
        Rectangle settledFrame;
        long settledAt;
        internal bool Ready { get; private set; }
        internal string ObservationFailure { get; private set; }

        internal ShelfFocusHandoff(IntPtr previous, IntPtr selected, long started, bool restoring,
            Func<IntPtr, bool> transientForeground = null)
        {
            this.previous = previous;
            this.selected = selected;
            this.started = started;
            this.restoring = restoring;
            this.transientForeground = transientForeground;
            settleMilliseconds = restoring ? 100 : 40;
        }

        internal bool AllowsForeground(IntPtr foreground)
        {
            return foreground == IntPtr.Zero || foreground == previous || foreground == selected ||
                (transientForeground != null && transientForeground(foreground));
        }

        internal bool MayBeRestoringHidden(long now)
        { return restoring && now >= started && unchecked((ulong)now - (ulong)started) < HiddenRestoreMilliseconds; }

        internal bool AllowsSourceMonitor(string expected, string current, long now)
        {
            return String.Equals(expected, current, StringComparison.OrdinalIgnoreCase) ||
                (String.IsNullOrEmpty(current) && MayBeRestoringHidden(now));
        }

        internal void StartObservation()
        {
            Ready = false;
            ObservationFailure = null;
        }

        internal bool RejectObservation(string reason)
        {
            Ready = false;
            settledFrame = Rectangle.Empty;
            ObservationFailure = reason;
            return false;
        }

        internal bool Keep(IntPtr foreground, Rectangle visibleFrame, long now)
        {
            StartObservation();
            if (!AllowsForeground(foreground)) return RejectObservation("foreground");
            if (now < started) return RejectObservation("clock");
            if (unchecked((ulong)now - (ulong)started) >= TimeoutMilliseconds) return RejectObservation("timeout");
            if (foreground != selected || visibleFrame.IsEmpty) {
                settledFrame = Rectangle.Empty;
                return true;
            }
            if (visibleFrame != settledFrame) {
                settledFrame = visibleFrame;
                settledAt = now;
            }
            Ready = now >= settledAt && now - settledAt >= settleMilliseconds;
            return !Ready;
        }
    }

    internal static class ShelfPeekPlacement
    {
        [DllImport("user32.dll")] static extern bool IsIconic(IntPtr window);
        internal static Rectangle Place(Rectangle source, Rectangle work, bool local)
        {
            if (source.Width < 1 || source.Height < 1 || work.Width < 1 || work.Height < 1) return Rectangle.Empty;
            double scale = Math.Min(1, Math.Min(work.Width / (double)source.Width, work.Height / (double)source.Height));
            int width = Math.Max(1, (int)Math.Floor(source.Width * scale));
            int height = Math.Max(1, (int)Math.Floor(source.Height * scale));
            int x = local ? Math.Max(work.Left, Math.Min(source.Left, work.Right - width)) : work.Left + (work.Width - width) / 2;
            int y = local ? Math.Max(work.Top, Math.Min(source.Top, work.Bottom - height)) : work.Top + (work.Height - height) / 2;
            return new Rectangle(x, y, width, height);
        }

        internal static Rectangle PlaceOnSourceDisplay(Rectangle source, Rectangle work, Rectangle monitor, bool local)
        {
            // The work area can exclude a strip that the real window already
            // occupies. Clamping a local peek there introduces a jump on focus.
            return local && source.Width > 0 && source.Height > 0 && monitor.Contains(source) ? source : Place(source, work, local);
        }
        internal static bool TryRead(ShelfWindow source, Display target, bool onSourceMonitor, out Rectangle bounds,
            bool previewMinimized = false, Size cachedFrame = default(Size))
        {
            bounds = Rectangle.Empty;
            if (source == null || (!onSourceMonitor && target == null) || !Native.IsWindowVisible(source.Handle)) return false;
            bool minimized = IsIconic(source.Handle);
            if (minimized && !previewMinimized) return false;
            var current = new Native.MonitorInfo { Size = Marshal.SizeOf(typeof(Native.MonitorInfo)) };
            Native.MonitorInfo destination;
            // Windows reports the pre-minimize monitor for an iconic HWND.
            if (!Native.GetMonitorInfo(Native.MonitorFromWindow(source.Handle, minimized ? 0u : 2u), ref current)) return false;
            if (onSourceMonitor) destination = current;
            else if (!Native.TryMonitor(target.Device, out destination)) return false;
            var work = Rectangle.FromLTRB(destination.Work.Left, destination.Work.Top, destination.Work.Right, destination.Work.Bottom);
            Native.Rect frame;
            bool restoreMaximized = false;
            if (minimized) {
                // The iconic frame is offscreen. Use the normal placement only as
                // an area for the cached preview, never as a command to restore it.
                var placement = WindowHistory.ReadPlacement(source.Handle);
                bool toolWindow = (FocusIndicatorSurface.ExtendedStyle(source.Handle) & 0x80) != 0;
                if (!placement.HasValue ||
                    !FullscreenMovePolicy.TryRestoreBounds(placement.Value.NormalPosition, current, toolWindow, out frame))
                    return false;
                restoreMaximized = (placement.Value.Flags & 2) != 0;
            } else if (Native.DwmGetWindowAttribute(source.Handle, 9, out frame, Marshal.SizeOf(typeof(Native.Rect))) != 0 ||
                frame.Right <= frame.Left || frame.Bottom <= frame.Top) return false;
            var sourceBounds = Rectangle.FromLTRB(frame.Left, frame.Top, frame.Right, frame.Bottom);
            if (minimized) {
                var sourceWork = Rectangle.FromLTRB(current.Work.Left, current.Work.Top, current.Work.Right, current.Work.Bottom);
                sourceBounds = PredictedRestoreFrame(sourceBounds, sourceWork, cachedFrame, restoreMaximized);
            }
            var displayBounds = Rectangle.FromLTRB(destination.Monitor.Left, destination.Monitor.Top,
                destination.Monitor.Right, destination.Monitor.Bottom);
            bounds = PlaceOnSourceDisplay(sourceBounds, work, displayBounds,
                String.Equals(current.Device, destination.Device, StringComparison.OrdinalIgnoreCase));
            return !bounds.IsEmpty && Native.IsWindowVisible(source.Handle) && IsIconic(source.Handle) == minimized;
        }

        internal static Rectangle PredictedRestoreFrame(Rectangle placement, Rectangle work, Size cachedFrame, bool maximized)
        {
            if (maximized && cachedFrame == work.Size) return work;
            int horizontalInset = placement.Width - cachedFrame.Width;
            int bottomInset = placement.Height - cachedFrame.Height;
            // A standard captioned window's normal placement includes the
            // invisible resize borders at the sides and bottom. The DWM cache
            // gives us the visible width and height even while it is iconic.
            if (cachedFrame.Width > 0 && cachedFrame.Height > 0 && horizontalInset >= 0 && horizontalInset <= 64 &&
                bottomInset >= 0 && bottomInset <= 32)
                return new Rectangle(placement.Left + horizontalInset / 2, placement.Top, cachedFrame.Width, cachedFrame.Height);
            return placement;
        }
    }

    internal static class ShelfPeekInteractionChecks
    {
        internal static void Run(Action<bool, string> assert)
        {
            var dwell = new ShelfPeekDwell();
            assert(!dwell.Update(0, 100, true), "Peek never begins on the initial hover");
            assert(!dwell.Update(0, 399, true), "Peek waits for the complete dwell");
            assert(dwell.Update(0, 400, true), "A stable thumbnail hover opens one peek");
            assert(!dwell.Update(0, 1000, true), "A held hover cannot repeatedly create overlays");
            assert(!dwell.Update(1, 1000, true) && dwell.Update(1, 1300, true), "Another thumbnail starts a new dwell");
            assert(!dwell.Update(-2, 1400, true), "Paging arrows cancel thumbnail dwell");
            assert(!dwell.Update(1, 1500, false) && !dwell.Update(1, 1800, true), "Pressed or animating input resets dwell");
            assert(!dwell.Update(1, 1700, true) && dwell.Update(1, 2000, true), "A reversed clock restarts the bounded dwell");
            dwell.Reset();
            assert(!dwell.Update(1, 3000, true), "Dismissal clears the previous hover");
            var work = new Rectangle(-1920, 200, 1920, 1040);
            var local = new Rectangle(-1700, 350, 900, 600);
            assert(ShelfPeekPlacement.Place(local, work, true) == local, "Local peek preserves visible source placement");
            assert(ShelfPeekPlacement.Place(local, work, false) == new Rectangle(-1410, 420, 900, 600), "Remote peek centers without enlarging the source");
            var oversized = ShelfPeekPlacement.Place(new Rectangle(2000, 0, 2560, 1440), work, false);
            assert(work.Contains(oversized) && oversized.Width == 1848 && oversized.Height == 1040, "Large remote previews fit the usable area without distortion");
            var clipped = ShelfPeekPlacement.Place(new Rectangle(-2000, 100, 900, 600), work, true);
            assert(clipped == new Rectangle(-1920, 200, 900, 600), "Partially offscreen sources keep their size while fitting the preview");
            var monitor = new Rectangle(-1920, 200, 1920, 1080);
            var atEdge = new Rectangle(-1700, 930, 900, 350);
            assert(ShelfPeekPlacement.PlaceOnSourceDisplay(atEdge, work, monitor, true) == atEdge &&
                work.Contains(ShelfPeekPlacement.PlaceOnSourceDisplay(atEdge, work, monitor, false)),
                "A source-monitor preview keeps the live rectangle through the reserved strip while remote previews fit their work area");
            assert(ShelfPeekPlacement.Place(Rectangle.Empty, work, true).IsEmpty && ShelfPeekPlacement.Place(local, Rectangle.Empty, false).IsEmpty,
                "Invalid source or work dimensions cannot create an overlay");
            assert(ShelfPeekPlacement.PredictedRestoreFrame(local, work, new Size(886, 593), false) == new Rectangle(-1693, 350, 886, 593),
                "An iconic preview omits the invisible resize borders found in normal placement");
            assert(ShelfPeekPlacement.PredictedRestoreFrame(local, work, work.Size, true) == work,
                "A maximized restore preview fills its source monitor work area");
            assert(ShelfPeekPlacement.PredictedRestoreFrame(local, work, new Size(620, 350), false) == local,
                "Uncertain window geometry keeps its original placement hint");
            FocusHandoffChecks(assert);
        }

        static void FocusHandoffChecks(Action<bool, string> assert)
        {
            var before = new IntPtr(10);
            var selected = new IntPtr(11);
            var bounds = new Rectangle(-1200, 300, 600, 500);
            var ready = new ShelfFocusHandoff(before, selected, 100, false);
            assert(ready.Keep(before, Rectangle.Empty, 101) && ready.Keep(IntPtr.Zero, Rectangle.Empty, 125),
                "The same peek remains visible while Windows changes foreground");
            assert(ready.Keep(selected, bounds, 130) && ready.Keep(selected, bounds, 169) && !ready.Keep(selected, bounds, 170),
                "An open window replaces its peek after one stable visible frame");

            var restore = new ShelfFocusHandoff(before, selected, 100, true);
            assert(restore.MayBeRestoringHidden(299) && !restore.MayBeRestoringHidden(300) && !ready.MayBeRestoringHidden(130),
                "A transiently hidden source is tolerated only briefly during an iconic restore");
            assert(restore.AllowsSourceMonitor("DISPLAY2", null, 299) && !restore.AllowsSourceMonitor("DISPLAY2", null, 300) &&
                !restore.AllowsSourceMonitor("DISPLAY2", "DISPLAY3", 130) && ready.AllowsSourceMonitor("DISPLAY2", "display2", 130) &&
                !ready.AllowsSourceMonitor("DISPLAY2", null, 130),
                "Missing monitor data during restore can recover, while a confirmed monitor change or a late unknown monitor cancels");
            assert(restore.Keep(selected, Rectangle.Empty, 150) && restore.Keep(selected, bounds, 200),
                "Foreground alone does not close the peek while the source is still restoring");
            bounds.Offset(50, 10);
            assert(restore.Keep(selected, bounds, 280) && restore.Keep(selected, bounds, 379) && !restore.Keep(selected, bounds, 380),
                "A restore's final bounds must settle before the retained peek closes");

            var cancelled = new ShelfFocusHandoff(before, selected, 100, false);
            assert(!cancelled.Keep(new IntPtr(12), bounds, 200), "Switching to an unrelated window drops the peek immediately");
            assert(!cancelled.Keep(before, Rectangle.Empty, 100 + ShelfFocusHandoff.TimeoutMilliseconds),
                "A focus request that never arrives cannot keep the preview open indefinitely");
            assert(!cancelled.Keep(before, Rectangle.Empty, 99), "An invalid monotonic sample ends the hold");

            var popup = new IntPtr(13);
            var native = new ShelfFocusHandoff(before, selected, 100, false, window => window == popup);
            assert(native.Keep(selected, bounds, 130) && native.Keep(popup, bounds, 170) && !native.Ready &&
                native.ObservationFailure == null && !cancelled.AllowsForeground(popup),
                "An explicitly allowed transient window can hold a native preview while target settlement resets");
            assert(native.Keep(selected, bounds, 171) && !native.Keep(selected, bounds, 211) && native.Ready,
                "Only the selected foreground can settle the frame after a transient window");
            assert(!native.RejectObservation("desktop") && !native.Ready && native.ObservationFailure == "desktop" &&
                native.Keep(selected, bounds, 212) && !native.Ready && native.ObservationFailure == null,
                "A failed native guard clears prior readiness and requires a fresh settlement");
        }
    }
}
