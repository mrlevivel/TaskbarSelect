using System;
using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace TaskbarSelect
{
    internal sealed partial class TaskbarMover
    {
        // Keep the last ten verified moves, the same depth as Undo. The
        // rectangles are only hints. TryMapRelative rechecks the owner,
        // process lifetime, monitor, work area, snap state and actual bounds.
        internal sealed class ReturnPlacements
        {
            readonly ReturnPlacement[] recent = new ReturnPlacement[10];
            int next;

            internal ReturnPlacement Find(IntPtr window)
            {
                foreach (var item in recent)
                    if (item != null && item.After.Window == window) return item;
                return null;
            }

            internal void Forget(IntPtr window)
            {
                for (int i = 0; i < recent.Length; i++)
                    if (recent[i] != null && recent[i].After.Window == window) recent[i] = null;
            }

            internal void Clear() { Array.Clear(recent, 0, recent.Length); next = 0; }

            internal void Remember(ReturnPlacement item)
            {
                // Discard sizing hints when final placement cannot be verified.
                if (item == null) { Clear(); return; }
                // Keep-size mode has always used a single immediate return.
                if (item.HasRelativeAnchor) Forget(item.After.Window);
                else Clear();
                recent[next] = item;
                next = (next + 1) % recent.Length;
            }
        }

        [DllImport("shcore.dll")] static extern int GetDpiForMonitor(IntPtr monitor, int type, out uint x, out uint y);

        // An iconic window's physical rectangle is the minimized icon, not
        // the size the user chose. Use only a validated restore rectangle for
        // sizing, keeping the real placement and state untouched for Undo.
        internal static WindowHistory.Entry RelativeRestoreSource(WindowHistory.Entry entry, Native.MonitorInfo source)
        {
            Native.Rect normal;
            if (entry == null || entry.IsNormal || entry.Placement.ShowCommand != 1 || entry.FullscreenBounds.HasValue ||
                !ReturnPlacement.SameMonitor(entry.Monitor, source) ||
                !FullscreenMovePolicy.TryRestoreBounds(entry.Placement.NormalPosition, source, false, out normal) ||
                !OverlapsWorkArea(normal, source.Work)) return null;
            var copy = entry.Copy();
            copy.IsNormal = true;
            copy.ArrangedBounds = null;
            copy.VisibleBounds = normal;
            return copy;
        }

        static ReturnPlacement ContinueRelativeMove(ReturnPlacement previous, WindowHistory.Entry before,
            Native.Rect outer, ref Native.Rect visible, Native.MonitorInfo target, out Native.Rect mapped, bool restoring = false)
        {
            Native.MonitorInfo origin;
            mapped = new Native.Rect();
            if (previous == null || !previous.HasRelativeAnchor || !Native.TryMonitor(previous.Before.Monitor.Device, out origin)) return null;
            var frame = previous.SizingFrame(visible, restoring);
            if (!ReturnPlacement.TryMapRelative(previous, before, outer, frame, target, origin, out mapped)) return null;
            visible = frame;
            return previous;
        }

        // The app may enforce its own minimum on a smaller monitor. Ask for
        // a hint only if keeping the current size could push an edge offscreen.
        internal static bool ShrinkMayOverflow(Native.Rect outer, Native.Rect visible, Native.Rect requested, Native.Rect work)
        {
            if (!ValidVisibleFrame(outer, visible) || !ValidVisibleFrame(requested, requested) || !ValidVisibleFrame(work, work))
                return false;
            if ((long)outer.Right - outer.Left > Int32.MaxValue || (long)outer.Bottom - outer.Top > Int32.MaxValue ||
                (long)requested.Right - requested.Left > Int32.MaxValue || (long)requested.Bottom - requested.Top > Int32.MaxValue)
                return false;
            long right = requested.Left + ((long)visible.Right - outer.Left);
            long bottom = requested.Top + ((long)visible.Bottom - outer.Top);
            return (right > work.Right && (long)requested.Right - requested.Left < (long)outer.Right - outer.Left) ||
                (bottom > work.Bottom && (long)requested.Bottom - requested.Top < (long)outer.Bottom - outer.Top);
        }

        internal static Native.Rect FitMinimumBeforeMove(Native.Rect outer, Native.Rect visible, Native.Rect requested,
            Native.Rect work, Size minimum)
        {
            if (!ShrinkMayOverflow(outer, visible, requested, work) || minimum.Width <= 0 || minimum.Height <= 0 ||
                minimum.Width > (long)outer.Right - outer.Left || minimum.Height > (long)outer.Bottom - outer.Top)
                return requested;
            long right = Math.Max(requested.Right, (long)requested.Left + minimum.Width);
            long bottom = Math.Max(requested.Bottom, (long)requested.Top + minimum.Height);
            if (right > Int32.MaxValue || bottom > Int32.MaxValue || (right == requested.Right && bottom == requested.Bottom))
                return requested;
            var accepted = requested;
            accepted.Right = (int)right; accepted.Bottom = (int)bottom;
            if ((long)accepted.Right - accepted.Left <= (visible.Left - outer.Left) + (outer.Right - visible.Right) ||
                (long)accepted.Bottom - accepted.Top <= (visible.Top - outer.Top) + (outer.Bottom - visible.Bottom))
                return requested;
            var frame = new Native.Rect {
                Left = accepted.Left + (visible.Left - outer.Left), Top = accepted.Top + (visible.Top - outer.Top),
                Right = accepted.Right - (outer.Right - visible.Right), Bottom = accepted.Bottom - (outer.Bottom - visible.Bottom)
            };
            Native.Rect fitted;
            // Preserve the user's relative size whenever an origin correction
            // is unnecessary. The real post-move bounds are always checked.
            return ValidVisibleFrame(accepted, frame) && TryFitMovedWindow(accepted, frame, work, out fitted) ? fitted : requested;
        }

        Native.Rect FitBeforeShrink(WindowHistory.Entry before, Native.Rect outer, Native.Rect visible, Native.Rect requested,
            IntPtr source, IntPtr destination, Native.Rect work)
        {
            if (!ShrinkMayOverflow(outer, visible, requested, work)) return requested;
            uint sx, sy, dx, dy;
            if (GetDpiForMonitor(source, 0, out sx, out sy) != 0 || GetDpiForMonitor(destination, 0, out dx, out dy) != 0 ||
                sx == 0 || sy == 0 || sx != dx || sy != dy) return requested;
            Size minimum = ReadMoveMinimum(before);
            EnsureMovementCurrent();
            return FitMinimumBeforeMove(outer, visible, requested, work, minimum);
        }

        // If the restore landed at the requested origin but the app applied
        // its own minimum, repeating the same resize cannot improve it.
        bool RestoredAtMinimum(WindowHistory.Entry source, Native.Rect requested, Native.Rect actual)
        {
            if (source == null || requested.Left != actual.Left || requested.Top != actual.Top ||
                actual.Right < requested.Right || actual.Bottom < requested.Bottom) return false;
            Size minimum = ReadMoveMinimum(source);
            EnsureMovementCurrent();
            return MatchesMoveMinimum(requested, actual, minimum);
        }

        internal static bool MatchesMoveMinimum(Native.Rect requested, Native.Rect actual, Size minimum)
        {
            return minimum.Width > 0 && minimum.Height > 0 && ValidVisibleFrame(actual, requested) &&
                actual.Left == requested.Left && actual.Top == requested.Top &&
                actual.Right == Math.Max(requested.Right, (long)requested.Left + minimum.Width) &&
                actual.Bottom == Math.Max(requested.Bottom, (long)requested.Top + minimum.Height);
        }

        static Size ReadMoveMinimum(WindowHistory.Entry before)
        {
            if (before.Process == NativeProcessIdentity.Current.Process) {
                var form = Control.FromHandle(before.Window) as Form;
                return form != null && !form.InvokeRequired && !form.IsDisposed ? form.MinimumSize : Size.Empty;
            }
            if (!NativeProcessIdentity.CurrentIsStandardUser || before.ProcessStarted <= 0) return Size.Empty;
            // A foreign window can be unresponsive. Bound the caller's wait
            // and make this read-only request on an independent queue.
            // No action, continuation or desktop mutation is queued on timeout.
            const int budget = 12;
            long expires = Stopwatch.GetTimestamp() + Stopwatch.Frequency * budget / 1000;
            var read = Task.Run(delegate {
                try {
                    if (Stopwatch.GetTimestamp() >= expires) return Size.Empty;
                    var identity = NativeProcessIdentity.Read(before.Process);
                    uint pid;
                    if (!identity.IsStandardUser || identity.Started != before.ProcessStarted ||
                        Native.GetWindowThreadProcessId(before.Window, out pid) == 0 || pid != before.Process ||
                        Stopwatch.GetTimestamp() >= expires) return Size.Empty;
                    var result = WindowTilingNative.ReadMinimum(before.Window, budget);
                    return result.Available ? result.Minimum : Size.Empty;
                } catch (Exception) { return Size.Empty; }
            });
            return read.Wait(budget) && Stopwatch.GetTimestamp() <= expires ? read.Result : Size.Empty;
        }
    }
}
