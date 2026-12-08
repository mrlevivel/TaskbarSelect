using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace TaskbarSelect
{
    internal sealed class ShelfLocationOutline : IDisposable
    {
        const uint PreviousWindow = 3, RootWindow = 2, ExtendedFrame = 9, Cloaked = 14;
        const int MaximumWindowsAboveSource = 256;
        [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr window, uint command);
        [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr window, uint command);
        [DllImport("user32.dll")] static extern bool IsIconic(IntPtr window);
        [DllImport("user32.dll")] static extern uint GetDpiForWindow(IntPtr window);
        [DllImport("kernel32.dll")] static extern uint GetCurrentProcessId();
        [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr window, uint attribute, out int value, int size);

        readonly OutlineStrip[] strips = { new OutlineStrip(), new OutlineStrip(), new OutlineStrip(), new OutlineStrip() };
        readonly OutlineStrip monitorCue = new OutlineStrip();
        static readonly uint OwnProcess = GetCurrentProcessId();
        static readonly int FrameSize = Marshal.SizeOf(typeof(Native.Rect));
        IntPtr source;
        Rectangle[][] shownEdges;
        Color shownColor;
        ShelfWindow cueSource;
        Rectangle cueBounds;
        string cueLabel;
        Color cueColor;
        long retryOutlineAt;
        bool disposed;
        internal string LastResult { get; private set; }
        internal IntPtr MonitorCueHandle { get { return monitorCue.Visible ? monitorCue.Handle : IntPtr.Zero; } }

        internal bool Show(ShelfWindow window, string expectedSourceDevice, Color accent, bool allowOutline = true)
        {
            try
            {
                if (disposed || accent.IsEmpty || accent.A == 0 || SystemInformation.HighContrast || !FocusIndicatorNative.DesktopAllowed())
                    return HideAndFail("desktop policy");
                Native.MonitorInfo monitor;
                bool minimized;
                if (!TryReadLocation(window, expectedSourceDevice, out monitor, out minimized)) return HideAndFail("source eligibility");
                uint dpi = GetDpiForWindow(window.Handle);
                int scaleDpi = dpi == 0 ? 96 : (int)Math.Min(384u, dpi);
                if (minimized || !allowOutline) {
                    retryOutlineAt = 0;
                    HideOutline();
                    return ShowMonitorCue(window, monitor, minimized, accent, scaleDpi);
                }
                long now = Stopwatch.GetTimestamp();
                if (WindowShelfPolicy.SameWindow(cueSource, window) && now < retryOutlineAt)
                    return ShowMonitorCue(window, monitor, false, accent, scaleDpi);
                if (dpi == 0) return HideAndFail("source DPI");
                if (ShowOutline(window, monitor, accent, scaleDpi)) {
                    HideMonitorCue();
                    return true;
                }
                if (LastResult != "positioning" && LastResult != "stack position") {
                    HideMonitorCue();
                    return false;
                }
                // Retry transient stack failures without rebuilding the outline on
                // every hover tick when Windows refuses placement for this window.
                retryOutlineAt = now + Stopwatch.Frequency;
                return ShowMonitorCue(window, monitor, false, accent, scaleDpi);
            }
            catch (Exception) { return HideAndFail("native exception"); }
        }

        bool ShowOutline(ShelfWindow window, Native.MonitorInfo monitor, Color accent, int dpi)
        {
            Rectangle frame, screen;
            if (!TryReadFrame(window.Handle, monitor, out frame, out screen)) return HideOutlineAndFail("source frame");
            int stroke = WindowShelfPolicy.Scale(4, dpi);
            var color = Color.FromArgb(240, accent);
            Rectangle[][] edges;
            if (!TryReadEdges(window.Handle, frame, screen, stroke, out edges)) return HideOutlineAndFail(LastResult);

            // Do not reuse stale pixels or a strip that has drifted above another window.
            if (source == window.Handle && SameEdges(shownEdges, edges) &&
                shownColor.ToArgb() == color.ToArgb() && StripsAreAdjacent(window.Handle, edges))
                return true;

            HideOutline();
            for (int i = 0; i < strips.Length; i++)
                if (edges[i].Length > 0 && !strips[i].Prepare(edges[i], color)) return HideOutlineAndFail("drawing");

            Rectangle currentFrame, currentScreen;
            Rectangle[][] currentEdges;
            if (!TryReadSource(window, monitor.Device, out currentFrame, out currentScreen) ||
                !TryReadEdges(window.Handle, currentFrame, currentScreen, stroke, out currentEdges) || !SameEdges(edges, currentEdges))
                return HideOutlineAndFail("changed before display");
            for (int i = 0; i < strips.Length; i++)
                if (edges[i].Length > 0 && !strips[i].ShowAbove(window.Handle)) return HideOutlineAndFail("positioning");

            if (!StripsAreAdjacent(window.Handle, edges)) return HideOutlineAndFail("stack position");
            if (!TryReadSource(window, monitor.Device, out currentFrame, out currentScreen) ||
                !TryReadEdges(window.Handle, currentFrame, currentScreen, stroke, out currentEdges) || !SameEdges(edges, currentEdges))
                return HideOutlineAndFail("changed after display");

            source = window.Handle;
            shownEdges = edges;
            shownColor = color;
            LastResult = "shown";
            return true;
        }

        static bool TryReadSource(ShelfWindow window, string expectedDevice, out Rectangle frame, out Rectangle screen)
        {
            frame = screen = Rectangle.Empty;
            Native.MonitorInfo monitor;
            bool minimized;
            return TryReadLocation(window, expectedDevice, out monitor, out minimized) && !minimized &&
                TryReadFrame(window.Handle, monitor, out frame, out screen);
        }

        static bool TryReadLocation(ShelfWindow window, string expectedDevice, out Native.MonitorInfo monitor, out bool minimized)
        {
            monitor = new Native.MonitorInfo { Size = Marshal.SizeOf(typeof(Native.MonitorInfo)) };
            minimized = false;
            if (!WindowShelfPolicy.SameWindow(window, window) || String.IsNullOrWhiteSpace(expectedDevice) ||
                !Native.IsWindow(window.Handle) || GetAncestor(window.Handle, RootWindow) != window.Handle)
                return false;
            minimized = IsIconic(window.Handle);
            if (!minimized && !Native.IsWindowVisible(window.Handle)) return false;

            uint process;
            int cloaked;
            if (Native.GetWindowThreadProcessId(window.Handle, out process) == 0 || process != window.Process ||
                NativeProcessIdentity.Started(process) != window.ProcessStarted ||
                DwmGetWindowAttribute(window.Handle, Cloaked, out cloaked, sizeof(int)) != 0 || cloaked != 0)
                return false;

            // For an iconic window this is its pre-minimize monitor.
            IntPtr handle = Native.MonitorFromWindow(window.Handle, 0);
            return handle != IntPtr.Zero && Native.GetMonitorInfo(handle, ref monitor) &&
                String.Equals(monitor.Device, expectedDevice, StringComparison.OrdinalIgnoreCase) &&
                minimized == IsIconic(window.Handle);
        }

        static bool TryReadFrame(IntPtr window, Native.MonitorInfo monitor, out Rectangle frame, out Rectangle screen)
        {
            frame = screen = Rectangle.Empty;
            Native.Rect nativeFrame;
            if (Native.DwmGetWindowAttribute(window, ExtendedFrame, out nativeFrame, FrameSize) != 0 ||
                !TryRectangle(nativeFrame, out frame))
                return false;

            return TryRectangle(monitor.Monitor, out screen) && screen.IntersectsWith(frame);
        }

        bool ShowMonitorCue(ShelfWindow window, Native.MonitorInfo monitor, bool minimized, Color accent, int dpi)
        {
            Rectangle work;
            if (!TryRectangle(monitor.Work, out work)) return HideAndFail("no monitor work area");
            string label = ShelfPreviewAction.FormatLocationLabel(new Display {
                Device = monitor.Device, Width = work.Width, Height = work.Height
            }, minimized);
            int inset = WindowShelfPolicy.Scale(12, dpi);
            int width = Math.Min(WindowShelfPolicy.Scale(minimized ? 176 : 108, dpi), work.Width - 2 * inset);
            int height = WindowShelfPolicy.Scale(34, dpi);
            if (String.IsNullOrEmpty(label) || width < WindowShelfPolicy.Scale(80, dpi) || work.Height < height + 2 * inset)
                return HideAndFail("monitor cue placement");
            var bounds = new Rectangle(work.Left + (work.Width - width) / 2, work.Top + inset, width, height);
            if (WindowShelfPolicy.SameWindow(cueSource, window) && cueBounds == bounds && cueLabel == label &&
                cueColor == accent && monitorCue.Visible) return true;

            monitorCue.Hide();
            using (var pixels = ShelfPaint.Canvas(bounds.Size, dpi))
            using (var graphics = Graphics.FromImage(pixels))
            using (var background = new SolidBrush(Color.FromArgb(250, 28, 33, 39)))
            using (var border = new Pen(accent))
            using (var font = new Font("Segoe UI", 10f, FontStyle.Bold))
            using (var path = ShelfPaint.Round(new RectangleF(1, 1, width - 2, height - 2), WindowShelfPolicy.Scale(8, dpi))) {
                graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                graphics.FillPath(background, path);
                graphics.DrawPath(border, path);
                ShelfPaint.Text(graphics, label, font, new Rectangle(0, 0, width, height), Color.White, true);
                if (!monitorCue.Prepare(pixels, bounds)) return HideAndFail("monitor cue drawing");
            }
            if (!MonitorCueLocationCurrent(window, monitor, minimized) || !monitorCue.ShowTopmost() ||
                !MonitorCueLocationCurrent(window, monitor, minimized))
                return HideAndFail("monitor cue changed");
            cueSource = window;
            cueBounds = bounds;
            cueLabel = label;
            cueColor = accent;
            LastResult = minimized ? "minimized monitor cue" : "monitor cue";
            return true;
        }

        static bool MonitorCueLocationCurrent(ShelfWindow window, Native.MonitorInfo monitor, bool minimized)
        {
            Native.MonitorInfo current;
            bool stillMinimized;
            return TryReadLocation(window, monitor.Device, out current, out stillMinimized) &&
                minimized == stillMinimized && AreaPolicy.Equal(monitor.Work, current.Work);
        }

        static bool TryRectangle(Native.Rect value, out Rectangle bounds)
        {
            bounds = Rectangle.Empty;
            long width = (long)value.Right - value.Left, height = (long)value.Bottom - value.Top;
            if (width <= 0 || height <= 0 || width > Int32.MaxValue || height > Int32.MaxValue) return false;
            bounds = new Rectangle(value.Left, value.Top, (int)width, (int)height);
            return true;
        }

        bool TryReadEdges(IntPtr window, Rectangle frame, Rectangle screen, int stroke, out Rectangle[][] edges)
        {
            edges = null;
            Rectangle visibleFrame = Rectangle.Intersect(frame, screen);
            var blockers = new List<Rectangle>();
            var seen = new HashSet<IntPtr> { window };
            IntPtr current = window;
            for (int i = 0; i < MaximumWindowsAboveSource; i++)
            {
                IntPtr above = GetWindow(current, PreviousWindow);
                if (above == IntPtr.Zero) {
                    if (!Native.IsWindow(current)) { LastResult = "window closed during stack read"; return false; }
                    edges = VisibleEdges(frame, screen, stroke, blockers);
                    if (Array.Exists(edges, edge => edge.Length != 0)) return true;
                    LastResult = "no visible edges (" + blockers.Count + " overlapping windows)";
                    return false;
                }
                if (!seen.Add(above) || !Native.IsWindow(above)) { LastResult = "window stack changed"; return false; }
                current = above;
                if (!Native.IsWindowVisible(above) || IsIconic(above) || StripIndex(above) >= 0 || above == monitorCue.Handle) continue;

                Native.Rect outer;
                Rectangle bounds;
                if (!Native.GetWindowRect(above, out outer)) { LastResult = "higher window bounds unavailable"; return false; }
                if (!TryRectangle(outer, out bounds) || !bounds.IntersectsWith(visibleFrame)) continue;

                int cloaked;
                if (DwmGetWindowAttribute(above, Cloaked, out cloaked, sizeof(int)) == 0 && cloaked != 0) continue;
                if (IsOwnFocusSurface(above, window)) continue;

                Native.Rect compositorFrame;
                Rectangle visibleBounds;
                if (Native.DwmGetWindowAttribute(above, ExtendedFrame, out compositorFrame, FrameSize) == 0 &&
                    TryRectangle(compositorFrame, out visibleBounds))
                    bounds = visibleBounds;
                if (bounds.IntersectsWith(visibleFrame)) blockers.Add(bounds);
            }
            LastResult = "window stack limit";
            return false;
        }

        // Cut only the covered portions of each true edge. Plan all cuts before making any
        // layer visible so a covered window never acquires an outline over the app above it.
        internal static Rectangle[][] VisibleEdges(Rectangle frame, Rectangle screen, int stroke, IList<Rectangle> blockers)
        {
            var edges = new[] { Rectangle.Empty, Rectangle.Empty, Rectangle.Empty, Rectangle.Empty };
            if (stroke > 0 && frame.Width > stroke * 2 && frame.Height > stroke * 2) {
                edges[0] = Rectangle.FromLTRB(frame.Left, frame.Top, frame.Right, frame.Top + stroke);
                edges[1] = Rectangle.FromLTRB(frame.Left, frame.Bottom - stroke, frame.Right, frame.Bottom);
                edges[2] = Rectangle.FromLTRB(frame.Left, frame.Top + stroke, frame.Left + stroke, frame.Bottom - stroke);
                edges[3] = Rectangle.FromLTRB(frame.Right - stroke, frame.Top + stroke, frame.Right, frame.Bottom - stroke);
            }
            var visible = new Rectangle[edges.Length][];
            for (int i = 0; i < edges.Length; i++) {
                Rectangle edge = Rectangle.Intersect(edges[i], screen);
                visible[i] = ClipEdge(edge, i < 2, blockers);
            }
            return visible;
        }

        static Rectangle[] ClipEdge(Rectangle edge, bool horizontal, IList<Rectangle> blockers)
        {
            if (edge.Width <= 0 || edge.Height <= 0) return new Rectangle[0];
            var remaining = new List<Rectangle> { edge };
            foreach (Rectangle blocker in blockers) {
                if (!blocker.IntersectsWith(edge)) continue;
                var next = new List<Rectangle>(remaining.Count + 1);
                foreach (Rectangle segment in remaining) {
                    Rectangle covered = Rectangle.Intersect(segment, blocker);
                    if (covered.Width <= 0 || covered.Height <= 0) { next.Add(segment); continue; }
                    if (horizontal) {
                        if (covered.Left > segment.Left)
                            next.Add(Rectangle.FromLTRB(segment.Left, segment.Top, covered.Left, segment.Bottom));
                        if (covered.Right < segment.Right)
                            next.Add(Rectangle.FromLTRB(covered.Right, segment.Top, segment.Right, segment.Bottom));
                    } else {
                        if (covered.Top > segment.Top)
                            next.Add(Rectangle.FromLTRB(segment.Left, segment.Top, segment.Right, covered.Top));
                        if (covered.Bottom < segment.Bottom)
                            next.Add(Rectangle.FromLTRB(segment.Left, covered.Bottom, segment.Right, segment.Bottom));
                    }
                }
                remaining = next;
                if (remaining.Count == 0) break;
            }
            return remaining.ToArray();
        }

        static bool SameEdges(Rectangle[][] first, Rectangle[][] second)
        {
            if (first == null) return false;
            for (int i = 0; i < first.Length; i++) {
                if (first[i].Length != second[i].Length) return false;
                for (int segment = 0; segment < first[i].Length; segment++)
                    if (first[i][segment] != second[i][segment]) return false;
            }
            return true;
        }

        int StripIndex(IntPtr window)
        {
            if (window != IntPtr.Zero)
                for (int i = 0; i < strips.Length; i++) if (strips[i].Handle == window) return i;
            return -1;
        }

        static bool IsOwnFocusSurface(IntPtr candidate, IntPtr target)
        {
            uint process;
            return Native.GetWindowThreadProcessId(candidate, out process) != 0 && process == OwnProcess &&
                FocusIndicatorSurface.MarksFocusSurface(candidate, target);
        }

        bool StripsAreAdjacent(IntPtr window, Rectangle[][] edges)
        {
            int expected = 0, found = 0;
            for (int i = 0; i < strips.Length; i++)
                if (edges[i].Length != 0) expected |= 1 << i;
            IntPtr next = window;
            for (int i = 0; i < MaximumWindowsAboveSource && found != expected; i++) {
                next = GetWindow(next, PreviousWindow);
                if (next == IntPtr.Zero || next == window || !Native.IsWindow(next)) return false;
                if (!Native.IsWindowVisible(next) || IsIconic(next) || next == monitorCue.Handle || IsOwnFocusSurface(next, window)) continue;
                int strip = StripIndex(next);
                if (strip < 0 || (found & (1 << strip)) != 0 || (expected & (1 << strip)) == 0) return false;
                found |= 1 << strip;
            }
            return found == expected;
        }

        bool HideAndFail(string reason) { Hide(); LastResult = reason; return false; }
        bool HideOutlineAndFail(string reason) { HideOutline(); LastResult = reason; return false; }

        internal void Hide()
        { HideOutline(); HideMonitorCue(); }

        void HideMonitorCue()
        {
            monitorCue.Hide();
            cueSource = null;
            retryOutlineAt = 0;
        }

        void HideOutline()
        {
            source = IntPtr.Zero;
            shownEdges = null;
            foreach (OutlineStrip strip in strips) strip.Hide();
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            foreach (OutlineStrip strip in strips) strip.Dispose();
            monitorCue.Dispose();
        }

        sealed class OutlineStrip : NativeWindow, IDisposable
        {
            const int Topmost = 0x8;
            const uint NoSize = 0x1, NoMove = 0x2, NoZOrder = 0x4, NoActivate = 0x10, ShowWindowFlag = 0x40,
                HideWindowFlag = 0x80, NoOwnerZOrder = 0x200;
            [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);
            [DllImport("user32.dll")] static extern bool ValidateRect(IntPtr window, IntPtr rectangle);
            internal bool Visible { get { return Handle != IntPtr.Zero && Native.IsWindowVisible(Handle); } }

            internal bool Prepare(Rectangle[] segments, Color color)
            {
                Rectangle bounds = segments[0];
                for (int i = 1; i < segments.Length; i++) bounds = Rectangle.Union(bounds, segments[i]);
                using (var pixels = new Bitmap(bounds.Width, bounds.Height, PixelFormat.Format32bppPArgb))
                {
                    using (Graphics graphics = Graphics.FromImage(pixels))
                    using (var brush = new SolidBrush(color))
                        foreach (Rectangle segment in segments)
                            graphics.FillRectangle(brush, segment.X - bounds.X, segment.Y - bounds.Y, segment.Width, segment.Height);
                    return Prepare(pixels, bounds);
                }
            }

            internal bool Prepare(Bitmap pixels, Rectangle bounds)
            {
                if (Handle == IntPtr.Zero)
                    CreateHandle(new CreateParams {
                        Caption = "Taskbar Select window location",
                        Style = unchecked((int)0x88000000), // popup and disabled
                        ExStyle = 0x20 | 0x80 | 0x80000 | 0x08000000, // transparent, tool, layered, no activate
                        X = bounds.X, Y = bounds.Y, Width = bounds.Width, Height = bounds.Height
                    });
                return Handle != IntPtr.Zero && ShelfPaint.PresentLayered(Handle, pixels, bounds.Location);
            }

            internal bool ShowTopmost()
            {
                return Handle != IntPtr.Zero && SetWindowPos(Handle, new IntPtr(-1), 0, 0, 0, 0,
                    NoSize | NoMove | NoActivate | NoOwnerZOrder | ShowWindowFlag);
            }

            internal bool ShowAbove(IntPtr source)
            {
                if (Handle == IntPtr.Zero || !Native.IsWindow(source)) return false;
                uint flags = NoSize | NoMove | NoActivate | NoOwnerZOrder;
                bool sourceTopmost = (FocusIndicatorSurface.ExtendedStyle(source) & Topmost) != 0;
                bool stripTopmost = (FocusIndicatorSurface.ExtendedStyle(Handle) & Topmost) != 0;
                if (sourceTopmost != stripTopmost &&
                    !SetWindowPos(Handle, new IntPtr(sourceTopmost ? -1 : -2), 0, 0, 0, 0, flags))
                    return false;
                IntPtr previous = GetWindow(source, PreviousWindow);
                if (previous == Handle) flags |= NoZOrder;
                else if (previous != IntPtr.Zero && !sourceTopmost && (FocusIndicatorSurface.ExtendedStyle(previous) & Topmost) != 0)
                    previous = IntPtr.Zero;
                return SetWindowPos(Handle, previous, 0, 0, 0, 0, flags | ShowWindowFlag);
            }

            internal void Hide()
            {
                if (Handle != IntPtr.Zero && Native.IsWindowVisible(Handle))
                    SetWindowPos(Handle, IntPtr.Zero, 0, 0, 0, 0, NoSize | NoMove | NoZOrder | NoActivate | HideWindowFlag | NoOwnerZOrder);
            }

            public void Dispose()
            {
                if (Handle != IntPtr.Zero) { Hide(); DestroyHandle(); }
            }

            protected override void WndProc(ref Message message)
            {
                if (message.Msg == 0x84) { message.Result = new IntPtr(-1); return; } // HTTRANSPARENT
                if (message.Msg == 0x21) { message.Result = new IntPtr(3); return; } // MA_NOACTIVATE
                if (message.Msg == 0x14) { message.Result = new IntPtr(1); return; } // no background fill
                if (message.Msg == 0x0F) { ValidateRect(Handle, IntPtr.Zero); message.Result = IntPtr.Zero; return; }
                base.WndProc(ref message);
            }
        }
    }
}
