using System;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace TaskbarSelect
{
    internal sealed partial class TaskbarMover
    {
        internal static Native.Rect MapToWorkArea(Native.Rect current, Native.Rect source, Native.Rect target)
        {
            return MapWorkArea(current, source, target, false);
        }

        internal static Native.Rect MapRelativeToWorkArea(Native.Rect current, Native.Rect source, Native.Rect target, bool arranged = false)
        {
            return MapWorkArea(current, source, target, true, arranged);
        }

        static Native.Rect MapWorkArea(Native.Rect current, Native.Rect source, Native.Rect target, bool relativeSize, bool arranged = false)
        {
            long sourceWidth = Math.Max(1L, (long)source.Right - source.Left);
            long sourceHeight = Math.Max(1L, (long)source.Bottom - source.Top);
            long targetWidth = Math.Max(1L, (long)target.Right - target.Left);
            long targetHeight = Math.Max(1L, (long)target.Bottom - target.Top);
            long originalWidth = Math.Max(1L, (long)current.Right - current.Left);
            long originalHeight = Math.Max(1L, (long)current.Bottom - current.Top);
            double desiredWidth = originalWidth, desiredHeight = originalHeight;
            if (relativeSize && arranged) {
                // An arranged window uses the destination's snap proportions.
                desiredWidth = (double)originalWidth * targetWidth / sourceWidth;
                desiredHeight = (double)originalHeight * targetHeight / sourceHeight;
            } else if (relativeSize) {
                // Preserve the share of usable screen area with a uniform scale.
                // If the window would overflow, reduce both axes to fit together.
                double areaScale = Math.Sqrt(((double)targetWidth / sourceWidth) * ((double)targetHeight / sourceHeight));
                double fitScale = Math.Min((double)Math.Min(targetWidth, Int32.MaxValue) / originalWidth,
                    (double)Math.Min(targetHeight, Int32.MaxValue) / originalHeight);
                double scale = Math.Min(areaScale, fitScale);
                desiredWidth *= scale;
                desiredHeight *= scale;
            }
            int width = ClampWindowSize(desiredWidth, targetWidth);
            int height = ClampWindowSize(desiredHeight, targetHeight);
            long availableX = Math.Max(0L, targetWidth - width);
            long availableY = Math.Max(0L, targetHeight - height);
            // Position is a fraction of the ORIGINAL free travel, before any size clamp.
            // Exact end points remain flush; a full-span source has no position to retain.
            double rx = RelativePosition((long)current.Left - source.Left, sourceWidth - originalWidth);
            double ry = RelativePosition((long)current.Top - source.Top, sourceHeight - originalHeight);
            long x = target.Left + (long)Math.Round(rx * availableX);
            long y = target.Top + (long)Math.Round(ry * availableY);
            return new Native.Rect { Left = (int)x, Top = (int)y, Right = (int)(x + width), Bottom = (int)(y + height) };
        }

        static double RelativePosition(long offset, long travel)
        {
            return travel <= 0 ? 0 : Math.Max(0, Math.Min(1, (double)offset / travel));
        }

        static int ClampWindowSize(double size, long target)
        {
            return (int)Math.Max(1, Math.Min(Math.Min(target, Int32.MaxValue), Math.Round(size)));
        }

        Native.Rect MapWindow(Native.Rect current, Native.Rect source, Native.Rect target)
        {
            return ScaleWindowSizeToMonitor ? MapRelativeToWorkArea(current, source, target) : MapToWorkArea(current, source, target);
        }

        internal static bool ValidVisibleFrame(Native.Rect outer, Native.Rect visible)
        {
            return visible.Right > visible.Left && visible.Bottom > visible.Top &&
                visible.Left >= outer.Left && visible.Top >= outer.Top &&
                visible.Right <= outer.Right && visible.Bottom <= outer.Bottom;
        }

        static bool OverlapsWorkArea(Native.Rect frame, Native.Rect work)
        {
            return work.Right > work.Left && work.Bottom > work.Top && frame.Left < work.Right &&
                frame.Right > work.Left && frame.Top < work.Bottom && frame.Bottom > work.Top;
        }

        internal static bool TryFitMovedWindow(Native.Rect outer, Native.Rect visible, Native.Rect work, out Native.Rect fitted)
        {
            fitted = outer;
            if (!ValidVisibleFrame(outer, outer) || !ValidVisibleFrame(work, work)) return false;
            if (!ValidVisibleFrame(outer, visible)) visible = outer;
            // The app has already chosen its size. Fit each axis where possible,
            // and keep the top or left edge accessible if the window is too large.
            long width = (long)visible.Right - visible.Left, height = (long)visible.Bottom - visible.Top;
            long x = Math.Max(work.Left, Math.Min((long)visible.Left, (long)work.Right - width));
            long y = Math.Max(work.Top, Math.Min((long)visible.Top, (long)work.Bottom - height));
            long dx = x - visible.Left, dy = y - visible.Top;
            if ((dx == 0 && dy == 0) || (long)outer.Right - outer.Left > Int32.MaxValue ||
                (long)outer.Bottom - outer.Top > Int32.MaxValue || outer.Left + dx < Int32.MinValue ||
                outer.Top + dy < Int32.MinValue || outer.Right + dx > Int32.MaxValue || outer.Bottom + dy > Int32.MaxValue) return false;
            fitted = new Native.Rect { Left = (int)(outer.Left + dx), Top = (int)(outer.Top + dy),
                Right = (int)(outer.Right + dx), Bottom = (int)(outer.Bottom + dy) };
            return true;
        }

        internal static Native.Rect MapFramedWindow(Native.Rect outer, Native.Rect visible,
            Native.Rect source, Native.Rect target, bool relativeSize, bool arranged = false)
        {
            if (!ValidVisibleFrame(outer, visible)) visible = outer;
            var mapped = MapWorkArea(visible, source, target, relativeSize, arranged);
            if (arranged) AlignArrangedEdges(ref mapped, outer, source, target);
            // SetWindowPos still needs outer bounds. Invisible resize borders may extend
            // beyond the work area, while the visible frame fits it without artificial gaps.
            Native.Rect framed;
            return ReturnPlacement.TryAddFrameMargins(mapped, outer, visible, out framed) ? framed :
                MapWorkArea(outer, source, target, relativeSize, arranged);
        }

        static void AlignArrangedEdges(ref Native.Rect mapped, Native.Rect outer, Native.Rect source, Native.Rect target)
        {
            // A snapped window can align its outer edge instead of its visible
            // edge. Normalize only exact work-area contacts.
            int dx = outer.Left == source.Left ? target.Left - mapped.Left :
                outer.Right == source.Right ? target.Right - mapped.Right : 0;
            int dy = outer.Top == source.Top ? target.Top - mapped.Top :
                outer.Bottom == source.Bottom ? target.Bottom - mapped.Bottom : 0;
            Offset(ref mapped, dx, dy);
        }

        internal static bool Arranged(IntPtr window)
        {
            try { return IsWindowArranged(window); }
            catch (EntryPointNotFoundException) { return false; }
        }

        // One verified sequence for the current window. Actual bounds guard continuity,
        // while the relative layout stays anchored to the original work area.
        internal sealed class ReturnPlacement
        {
            internal WindowHistory.Entry Before, After;
            internal Native.Rect Original, ReturnBounds, Moved;
            internal bool RelativeSize;
            internal bool HasRelativeAnchor { get; private set; }
            Native.Rect originalVisible, lastVisible;
            bool restoreOrigin;

            internal Native.Rect SizingFrame(Native.Rect measured, bool restoring)
            {
                // A move chain that began minimized only knows outer bounds.
                // Mixing those with DWM margins later makes a window jump by
                // two border widths even between identical work areas.
                if (restoreOrigin) return Moved;
                return restoring ? lastVisible : measured;
            }

            internal static bool SameMonitor(Native.MonitorInfo a, Native.MonitorInfo b)
            {
                return a.Device == b.Device && a.Flags == b.Flags &&
                    AreaPolicy.Equal(a.Monitor, b.Monitor) && AreaPolicy.Equal(a.Work, b.Work);
            }

            static bool SameWindow(WindowHistory.Entry a, WindowHistory.Entry b)
            {
                return a != null && b != null && a.Window == b.Window && a.Process != 0 &&
                    a.Process == b.Process && a.ProcessStarted != 0 && a.ProcessStarted == b.ProcessStarted;
            }

            static bool RelativeCandidate(WindowHistory.Entry entry)
            {
                return entry.IsNormal && !entry.FullscreenBounds.HasValue;
            }

            static bool MatchesRelativeSource(ReturnPlacement saved, WindowHistory.Entry current, Native.Rect outer)
            {
                // DWM frame margins can settle separately after a move. The
                // outer bounds and manual-move events guard continuity.
                return saved != null && saved.HasRelativeAnchor && SameWindow(saved.After, current) && RelativeCandidate(current) &&
                    saved.After.ArrangedBounds.HasValue == current.ArrangedBounds.HasValue &&
                    SameMonitor(saved.After.Monitor, current.Monitor) && AreaPolicy.Equal(outer, saved.Moved) &&
                    (!current.VisibleBounds.HasValue || AreaPolicy.Equal(current.VisibleBounds.Value, outer));
            }

            internal static bool TryMapRelative(ReturnPlacement saved, WindowHistory.Entry current,
                Native.Rect outer, Native.Rect visible, Native.MonitorInfo target, Native.MonitorInfo originNow,
                out Native.Rect mapped)
            {
                mapped = new Native.Rect();
                if (!MatchesRelativeSource(saved, current, outer) || !SameMonitor(saved.Before.Monitor, originNow) ||
                    target.Work.Right <= target.Work.Left || target.Work.Bottom <= target.Work.Top) return false;
                if (SameMonitor(target, saved.Before.Monitor)) {
                    mapped = saved.ReturnBounds;
                    return true;
                }
                if (!ValidVisibleFrame(outer, visible)) visible = outer;
                var originWork = saved.Before.Monitor.Work;
                bool arranged = saved.Before.ArrangedBounds.HasValue;
                var relativeVisible = MapRelativeToWorkArea(saved.originalVisible, originWork, target.Work, arranged);
                if (arranged) AlignArrangedEdges(ref relativeVisible, saved.Original, originWork, target.Work);
                return TryAddFrameMargins(relativeVisible, outer, visible, out mapped);
            }

            internal static bool TryAddFrameMargins(Native.Rect mapped, Native.Rect outer, Native.Rect visible, out Native.Rect framed)
            {
                long left = mapped.Left - (visible.Left - (long)outer.Left);
                long top = mapped.Top - (visible.Top - (long)outer.Top);
                long right = mapped.Right + (outer.Right - (long)visible.Right);
                long bottom = mapped.Bottom + (outer.Bottom - (long)visible.Bottom);
                if (left < Int32.MinValue || top < Int32.MinValue || right > Int32.MaxValue || bottom > Int32.MaxValue ||
                    right - left > Int32.MaxValue || bottom - top > Int32.MaxValue) {
                    framed = new Native.Rect();
                    return false;
                }
                framed = new Native.Rect { Left = (int)left, Top = (int)top, Right = (int)right, Bottom = (int)bottom };
                return true;
            }

            internal static ReturnPlacement CreateRelative(ReturnPlacement continued, WindowHistory.Entry before,
                WindowHistory.Entry after, Native.Rect original, Native.Rect originalVisible, Native.Rect actual,
                Native.Rect actualVisible, Native.MonitorInfo target, bool restoring = false)
            {
                if (!SameWindow(before, after) || !RelativeCandidate(before) || !RelativeCandidate(after) || !SameMonitor(after.Monitor, target) ||
                    !ValidVisibleFrame(actual, actualVisible) ||
                    (after.VisibleBounds.HasValue && !AreaPolicy.Equal(after.VisibleBounds.Value, actual))) return null;
                if (!OverlapsWorkArea(actualVisible, target.Work)) return null;
                if (continued != null) {
                    if (!MatchesRelativeSource(continued, before, original)) return null;
                    before = continued.Before;
                    original = continued.Original;
                    originalVisible = continued.originalVisible;
                } else if (!ValidVisibleFrame(original, originalVisible) || !OverlapsWorkArea(originalVisible, before.Monitor.Work) ||
                    (before.VisibleBounds.HasValue && !AreaPolicy.Equal(before.VisibleBounds.Value, original))) return null;
                var work = before.Monitor.Work;
                var returnBounds = before.ArrangedBounds.HasValue && ValidVisibleFrame(work, originalVisible) ?
                    MapFramedWindow(original, originalVisible, work, work, false, true) : original;
                return new ReturnPlacement { Before = before, After = after, Original = original, ReturnBounds = returnBounds,
                    Moved = actual, RelativeSize = true, HasRelativeAnchor = true,
                    originalVisible = originalVisible, lastVisible = actualVisible,
                    restoreOrigin = continued == null ? restoring : continued.restoreOrigin };
            }

            internal static ReturnPlacement Create(WindowHistory.Entry before, WindowHistory.Entry after,
                Native.Rect original, Native.Rect visible, Native.Rect requested, Native.Rect actual,
                Native.MonitorInfo target, bool relativeSize, bool arranged = false)
            {
                if (!SameWindow(before, after) || !before.IsNormal || !after.IsNormal ||
                    !SameMonitor(after.Monitor, target) || !AreaPolicy.Equal(requested, actual) ||
                    !ValidVisibleFrame(original, visible) || !ValidVisibleFrame(before.Monitor.Work, visible)) return null;
                // Retain the measured source, but do not reintroduce a known invisible-
                // border inset at an arranged outer-edge contact. No source size changes.
                var returnBounds = arranged ? MapFramedWindow(original, visible, before.Monitor.Work, before.Monitor.Work, false, true) : original;
                return new ReturnPlacement { Before = before, After = after, Original = original,
                    ReturnBounds = returnBounds, Moved = actual, RelativeSize = relativeSize };
            }

            internal static bool Take(ref ReturnPlacement saved, WindowHistory.Entry current,
                Native.Rect outer, Native.MonitorInfo target, bool relativeSize, out Native.Rect original)
            {
                var record = saved; saved = null; original = new Native.Rect();
                if (record == null || record.HasRelativeAnchor || !SameWindow(record.After, current) || !current.IsNormal ||
                    relativeSize != record.RelativeSize || !AreaPolicy.Equal(outer, record.Moved) ||
                    !SameMonitor(current.Monitor, record.After.Monitor) || !SameMonitor(target, record.Before.Monitor)) return false;
                original = record.ReturnBounds;
                return true;
            }
        }
    }
}
